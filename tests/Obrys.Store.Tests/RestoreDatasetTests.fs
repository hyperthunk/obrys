// SPDX-License-Identifier: MPL-2.0
/// A dataset across a restore, and `initialise` (OB-KDR-008, answers 1, 9, 54 and 55, the OB-3c sketch's sections 4, 5 and 8). A dataset opened before a restore refuses to write after it, since the epoch moved. A replay across an epoch boundary equals the model. `initialise` writes the first entries of a new log in batches within the caps, under its own cause, and refuses a log that holds an entry.
module Obrys.Store.Tests.RestoreDatasetTests

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store
open Obrys.Store.Canonical
open Obrys.Store.Commit
open Obrys.Store.Initialise
open Obrys.Store.Log
open Obrys.Store.Sqlite
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.LogSupport

let private config = { FsCheckConfig.defaultConfig with maxTest = 30 * Generators.scale; endSize = 20 }

/// The operator's principal the commands name, an opaque identifier.
let private operatorPrincipal = "operator-1"

/// A log and its epoch record made by the create command, and the record's path.
let private created (folder: TempFolder) (caps: Caps) : string * string =
    let path = folder.File "log.db"
    let recordPath = folder.File "log.epochs"
    Restore.create { options path with Caps = caps } recordPath operatorPrincipal baseTime |> ok "create"
    path, recordPath

let private restoreAt (path: string) (recordPath: string) (backupPath: string) =
    Restore.restore (options path) recordPath backupPath operatorPrincipal baseTime

/// The quads of the pool, one for each index, so a change toggles quads by index.
let private pooled (index: int) : LogQuad = logQuad (sprintf "s%d" index) (sprintf "v%d" index)

/// A change as the indices of the quads it toggles, each added where the model lacks it and removed where it holds it.
let private toggle (state: Set<LogQuad>) (indices: int list) : Quad list * Quad list =
    let quads = indices |> List.distinct |> List.map pooled
    let removed, added = quads |> List.partition state.Contains
    List.map toQuad added, List.map toQuad removed

let private applyModel (state: Set<LogQuad>) (indices: int list) : Set<LogQuad> =
    indices |> List.distinct |> List.map pooled |> List.fold (fun s q -> if Set.contains q s then Set.remove q s else Set.add q s) state

let private changesGen: Gen<int list list> =
    Gen.sized (fun size -> Gen.choose (0, max 0 (min 8 size)))
    |> Gen.bind (fun count -> Gen.listOfLength count (Gen.choose (1, 3) |> Gen.bind (fun n -> Gen.listOfLength n (Gen.choose (0, 11)))))

/// Changes before a backup, after it, and after the restore of it.
let private acrossArb: Arbitrary<int list list * int list list * int list list> =
    let shrinkList (changes: int list list) = seq { for i in 0 .. List.length changes - 1 -> List.removeAt i changes }

    Arb.fromGenShrink (
        Gen.zip3 changesGen changesGen changesGen,
        fun (before, between, after) ->
            seq {
                for b in shrinkList before -> b, between, after
                for b in shrinkList between -> before, b, after
                for a in shrinkList after -> before, between, a
            }
    )

/// Applies the changes to the dataset and the model, each at a time after the one before, and gives the model and the next time.
let private run (dataset: Dataset) (state: Set<LogQuad>) (millis: int64) (changes: int list list) : Set<LogQuad> * int64 =
    changes
    |> List.fold
        (fun (state, millis) indices ->
            let added, removed = toggle state indices
            change dataset (metadataAt millis) added removed |> ok "a change" |> ignore
            applyModel state indices, millis + 1L)
        (state, millis)

/// Content for `initialise`, quads in two graphs with literals long enough that a small cap needs several batches.
let private content (count: int) : Quad list =
    [ for i in 1..count ->
          { Graph = Some(if i % 2 = 0 then "https://example.org/obrys/vocabulary/one" else "https://example.org/obrys/vocabulary/two")
            Triple =
              { Subject = Iri(sprintf "https://example.org/obrys/vocabulary/c%d" i)
                Predicate = Iri "http://www.w3.org/2004/02/skos/core#prefLabel"
                Object = Literal(sprintf "concept %d %s" i (String('x', i % 40)), Some "en", None) } } ]

/// Caps small enough that the content needs several batches, with room in each beside the control quads an adoption's batch carries.
let private smallCaps: Caps = Caps.Create(2048, 2048) |> ok "small caps"

/// Every row of a log, read through its cursor.
let private rows (log: ILog) : Row list =
    let cursor = log.ReadFrom Sequence.first |> ok "the cursor"
    use cursor = cursor

    let rec gather (acc: Row list) =
        match cursor.Next() |> ok "a row" with
        | Some row -> gather (row :: acc)
        | None -> List.rev acc

    gather []

[<Tests>]
let tests =
    testList
        "A dataset across a restore, and initialise"
        [ testCase "a dataset opened before a restore refuses to write after it, changes nothing, and a reopen shows the backup in the new epoch"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder Caps.Default
              let backupPath = folder.File "backup.db"
              // The file shared, as no deployment opens it, so the restore can run while the dataset is open (answer 53 keeps it out otherwise).
              let log = SqliteLog.openShared (options path) |> ok "the shared open"
              let dataset = openDataset log Development |> ok "the dataset"
              change dataset (metadataAt 1L) [ quad "a" "1" ] [] |> ok "a change" |> ignore
              Restore.backup log backupPath |> ok "the backup" |> ignore
              change dataset (metadataAt 2L) [ quad "b" "1" ] [] |> ok "a change after the backup" |> ignore

              let restored = Restore.restoreHolding Settings.Shared (options path) recordPath backupPath operatorPrincipal baseTime |> ok "the restore beside the dataset"
              Expect.equal (restored.Epoch.Value, restored.BeganAt.Value) (2L, 2L) "The restore begins epoch 2 after the backup's head."

              match change dataset (metadataAt 3L) [ quad "c" "1" ] [] with
              | Error(LostRace(EpochMoved(1L, 2L))) -> ()
              | other -> failtestf "The stale dataset should refuse with the epoch moved, and gave %A." other

              Expect.equal (liveQuads dataset) (set [ logQuad "a" "1"; logQuad "b" "1" ]) "The stale dataset is as it was."

              match change dataset (metadataAt 4L) [ quad "c" "1" ] [] with
              | Error(Stale(EpochMoved _)) -> ()
              | other -> failtestf "The stale dataset should refuse every later write, and gave %A." other

              Expect.equal (rows log |> List.map (fun row -> row.Position.Epoch.Value, row.Position.Sequence.Value)) [ 1L, 1L ] "The log holds the backup's one row, and no write of the stale dataset."
              dispose dataset
              let reopened = openAt path
              Expect.equal (liveQuads reopened) (set [ logQuad "a" "1" ]) "The reopened dataset shows the backup."
              let position = change reopened (metadataAt 5L) [ quad "c" "1" ] [] |> ok "a change after the reopen"
              Expect.equal (position.Epoch.Value, position.Sequence.Value) (2L, 2L) "The next entry is in epoch 2 at the next sequence."
              dispose reopened

          testCase "a restore is refused while a dataset of this process holds the log"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder Caps.Default
              let backupPath = folder.File "backup.db"
              let log = openLog path
              let dataset = openDataset log Development |> ok "the dataset"
              Restore.backup log backupPath |> ok "the backup" |> ignore
              Expect.equal (restoreAt path recordPath backupPath |> Result.map ignore) (Error Restore.LogInUse) "The restore is refused while the dataset is open."
              dispose dataset
              Expect.isOk (restoreAt path recordPath backupPath) "The restore runs once the dataset is disposed."

          testPropertyWithConfig config "a replay across an epoch boundary equals the model of the changes before the backup and after the restore"
          <| Prop.forAll acrossArb (fun (before, between, after) ->
              use folder = new TempFolder()
              let path, recordPath = created folder Caps.Default
              let backupPath = folder.File "backup.db"
              let log = openLog path
              let dataset = openDataset log Development |> ok "the dataset"
              let atBackup, millis = run dataset Set.empty 1L before
              Restore.backup log backupPath |> ok "the backup" |> ignore
              run dataset atBackup millis between |> ignore
              dispose dataset
              restoreAt path recordPath backupPath |> ok "the restore" |> ignore
              let restored = openAt path
              Expect.equal (liveQuads restored) atBackup "The replay of the restored log is the model at the backup."
              let final, _ = run restored atBackup (millis + 1000L) after
              dispose restored
              let reopened = openAt path
              let shown = liveQuads reopened
              let head = position reopened |> ok "the position"
              dispose reopened
              Expect.equal shown final "The replay across the boundary is the model."

              Expect.equal
                  (head |> Option.map (fun p -> p.Epoch.Value, p.Sequence.Value))
                  (if List.isEmpty after then (if List.isEmpty before then None else Some(1L, int64 before.Length)) else Some(2L, int64 (before.Length + after.Length)))
                  "The head is in epoch 2 once an entry follows the restore, and the sequence continues.")

          testPropertyWithConfig config "a log of format 1 entries then format 2 entries replays to the model, and its backup and the log restored from it hold both formats and replay to the model at the backup"
          <| Prop.forAll acrossArb (fun (older, newer, after) ->
              use folder = new TempFolder()
              let path, recordPath = created folder Caps.Default
              let backupPath = folder.File "backup.db"

              // Format 1 entries appended to the log directly, as a build before answer 63 wrote them.
              let written, _, millis =
                  let log = openLog path

                  let result =
                      older
                      |> List.fold
                          (fun (state: Set<LogQuad>, stamp, millis) indices ->
                              let removed, added = indices |> List.distinct |> List.map pooled |> List.partition state.Contains
                              let text, next = format1Text millis stamp
                              let head = log.Head() |> ok "the head" |> Option.map (fun p -> p.Sequence)
                              log.Append({ Epoch = Epoch.first; Head = head }, entryOf log.Caps text (Patch.create added removed |> ok "a patch")) |> ok "a format 1 append" |> ignore
                              applyModel state indices, Some next, millis + 1L)
                          (Set.empty, None, 1L)

                  log.Dispose()
                  result

              let log = openLog path
              let dataset = openDataset log Development |> ok "the dataset"
              Expect.equal (liveQuads dataset) written "The replay of format 1 entries is the model."
              let atBackup, millis = run dataset written millis newer
              Restore.backup log backupPath |> ok "the backup" |> ignore
              run dataset atBackup millis after |> ignore
              dispose dataset
              restoreAt path recordPath backupPath |> ok "the restore" |> ignore

              let formats (log: ILog) = recordedIn log |> List.map (fun (_, recorded) -> formatNumber recorded.Form)
              let expected = List.replicate older.Length 1 @ List.replicate newer.Length 2
              let restoredLog = openLog path
              let restored = openDataset restoredLog Development |> ok "the restored log"
              Expect.equal (formats restoredLog) expected "The restored log holds the format 1 entries then the format 2 entries."
              Expect.equal (liveQuads restored) atBackup "The replay of the restored log is the model at the backup."
              let final, _ = run restored atBackup (millis + 1000L) after
              dispose restored
              let reopened = openAt path
              let shown = liveQuads reopened
              dispose reopened
              Expect.equal shown final "The replay of the restored log and the entries after it is the model."

              let backupLog = openLog backupPath
              let fromBackup = openDataset backupLog Development |> ok "the backup"
              Expect.equal (formats backupLog) expected "The backup holds the format 1 entries then the format 2 entries."
              Expect.equal (liveQuads fromBackup) atBackup "The replay of the backup is the model at the backup."
              dispose fromBackup)

          testPropertyWithConfig config "initialise writes the content in batches within the caps under its own cause, with the digest of the whole content as every entry's source, the same source for other batch boundaries, the same log for a permutation and a repeat, and a replay shows it"
          <| Prop.forAll (Arb.fromGen (Gen.zip (Gen.choose (1, 60)) (Gen.choose (0, Int32.MaxValue)))) (fun (count, seed) ->
              let quads = content count
              // A permutation from a source seeded by the generator.
              let random = Random seed
              let shuffled = quads |> List.map (fun quad -> random.Next(), quad) |> List.sortBy fst |> List.map snd

              let logOf (caps: Caps) (given: Quad list) =
                  use folder = new TempFolder()
                  let path, _ = created folder caps
                  let log = SqliteLog.openFile { options path with Caps = caps } |> ok "open"
                  let dataset = openDataset log Development |> ok "the dataset"
                  let positions = initialise dataset "obrys-0.1.0" "obrys-application" baseTime given |> ok "initialise"
                  let written = rows log
                  Expect.equal (liveQuads dataset) (quads |> List.map (fun q -> acceptQuad q |> ok "a quad") |> Set.ofList) "The dataset shows the content."
                  dispose dataset
                  let reopened = openDataset (SqliteLog.openFile { options path with Caps = caps } |> ok "reopen") Development |> ok "the replay"
                  Expect.equal (liveQuads reopened) (quads |> List.map (fun q -> acceptQuad q |> ok "a quad") |> Set.ofList) "A replay shows the content."
                  dispose reopened
                  positions, written

              let positions, written = logOf smallCaps quads
              Expect.equal (positions |> List.map (fun p -> p.Sequence.Value)) [ 1L .. int64 positions.Length ] "The batches are the first entries, in order."
              Expect.equal (written |> List.map (fun row -> row.Position)) positions "The log holds one entry for each batch."

              let control = Obrys.Domain.Namespaces.ControlGraph

              let publishes =
                  written
                  |> List.filter (fun row ->
                      let recorded = Commit.read row.Entry.Metadata.Text |> ok "the metadata"
                      Expect.equal (recorded.Kind, recorded.Cause, recorded.Principal) (Obrys.Domain.Namespaces.InitialiseCause, "obrys-0.1.0", "obrys-application") "Each entry's cause is initialise, naming the release."
                      let patch = Patch.unseal smallCaps row.Entry.Patch row.Entry.Digest |> ok "the patch"
                      Expect.isLessThanOrEqual (Patch.encode patch).Length smallCaps.PatchText "Each entry's text is within the cap."
                      Expect.all patch.Removed (fun quad -> quad.Graph.Text = control) "An entry removes control quads alone, so the content is only added."
                      patch.Added |> List.forall (fun quad -> quad.Graph.Text = control))

              let graphs = quads |> List.choose (fun quad -> quad.Graph) |> List.distinct |> List.length
              Expect.equal publishes.Length graphs "Each graph is made live by one entry of control quads alone, its adoption's publish, so readers see it whole or not at all."

              // The source every entry records is the digest of the whole content as one patch that adds it, reproduced here from the content alone (TD-25).
              let source = SourceDigest.ofContent (Patch.create (quads |> List.map (fun q -> acceptQuad q |> ok "a quad")) [] |> ok "the content's patch")

              let provenanceOf (row: Row) =
                  match (Commit.read row.Entry.Metadata.Text |> ok "the metadata").Form with
                  | Format2 provenance -> provenance
                  | Format1 -> failtest "The door wrote format 1."

              for row in written do
                  let provenance = provenanceOf row
                  let patch = Patch.unseal smallCaps row.Entry.Patch row.Entry.Digest |> ok "the patch"
                  Expect.equal provenance.Source (Some source) "An entry's source is not the digest of the whole content."
                  Expect.equal provenance.Authority (if patch.Added |> List.forall (fun quad -> quad.Graph.Text = control) then DerivedOperational else Authoritative) "A batch is authoritative and a publish derived-operational."

              // Other batch boundaries, one batch for each graph under the default cap.
              let _, whole = logOf Caps.Default shuffled
              Expect.isLessThanOrEqual whole.Length written.Length "The default cap cut more batches than the small one."
              Expect.all whole (fun row -> (provenanceOf row).Source = Some source) "Other batch boundaries and another order give another source."

              let again, rewritten = logOf smallCaps shuffled
              Expect.equal again positions "A permutation of the content gives the same positions."
              Expect.equal (rewritten |> List.map (fun row -> row.Entry.Digest, row.Entry.Metadata.Text)) (written |> List.map (fun row -> row.Entry.Digest, row.Entry.Metadata.Text)) "A permutation and a repeat give the same entries.")

          testCase "initialise is refused on a log that holds an entry, and writes nothing"
          <| fun () ->
              use folder = new TempFolder()
              let path, _ = created folder Caps.Default
              let log = openLog path
              let dataset = openDataset log Development |> ok "the dataset"
              let first = change dataset (metadataAt 1L) [ quad "a" "1" ] [] |> ok "a change"

              match initialise dataset "obrys-0.1.0" "obrys-application" baseTime (content 3) with
              | Error(LogNotEmpty head) -> Expect.equal head first "The refusal names the head."
              | other -> failtestf "Initialise on a log with an entry should be refused, and gave %A." other

              Expect.equal (rows log |> List.length) 1 "Nothing was written."
              Expect.equal (liveQuads dataset) (set [ logQuad "a" "1" ]) "The dataset is unchanged."
              dispose dataset

          testCase "initialise refuses content and metadata the doors refuse, and a dataset with no log, and writes nothing"
          <| fun () ->
              use folder = new TempFolder()
              let path, _ = created folder Caps.Default
              let log = openLog path
              let dataset = openDataset log Development |> ok "the dataset"

              let refused (given: Quad list) (release: string) (what: string) =
                  match initialise dataset release "obrys-application" baseTime given with
                  | Error(InputRefused _) -> ()
                  | other -> failtestf "%s should be refused, and gave %A." what other

              let one = content 1 |> List.head
              refused [] "obrys-0.1.0" "empty content"
              refused [ one; one ] "obrys-0.1.0" "a quad twice"
              refused [ { one with Graph = None } ] "obrys-0.1.0" "a quad in the default graph"
              refused [ { one with Triple = { one.Triple with Subject = Blank "b0" } } ] "obrys-0.1.0" "a blank node"
              refused [ { one with Triple = { one.Triple with Subject = Iri "https://EXAMPLE.org/c" } } ] "obrys-0.1.0" "an IRI the engine would rewrite"
              refused (content 2) "obrys 0.1.0" "a release with a space"
              refused (content 2) "" "an empty release"

              match initialise dataset "obrys-0.1.0" "obrys-application" baseTime [ { one with Triple = { one.Triple with Object = Literal(String('x', 2_000), None, None) } } ] with
              | Ok _ -> ()
              | other -> failtestf "A quad within the default cap should be written, and gave %A." other

              Expect.equal (rows log |> List.length) 2 "Only the accepted content was written, its one batch and its publish."
              dispose dataset

              let small = folder.File "small.db"
              Restore.create { options small with Caps = smallCaps } (folder.File "small.epochs") operatorPrincipal baseTime |> ok "create"
              let smallDataset = openDataset (SqliteLog.openFile { options small with Caps = smallCaps } |> ok "open") Development |> ok "the dataset"

              match initialise smallDataset "obrys-0.1.0" "obrys-application" baseTime [ { one with Triple = { one.Triple with Object = Literal(String('x', 2_000), None, None) } } ] with
              | Error(InputRefused reason) -> Expect.stringContains reason "over the cap" "The refusal names the cap."
              | other -> failtestf "A quad over the cap alone should be refused, and gave %A." other

              dispose smallDataset

              match initialise (Dataset.Create()) "obrys-0.1.0" "obrys-application" baseTime (content 1) with
              | Error(WriteFailed([], NotBackedByLog)) -> ()
              | other -> failtestf "A dataset with no log should be refused, and gave %A." other ]

// ---------------------------------------------------------------------------------------------- a backup of a running dataset (T14)

/// Changes applied before a backup, and changes a writer applies while it runs.
let private duringArb: Arbitrary<int list list * int list list> =
    let shrinkList (changes: int list list) = seq { for i in 0 .. List.length changes - 1 -> List.removeAt i changes }
    let many = Gen.choose (0, 40) |> Gen.bind (fun count -> Gen.listOfLength count (Gen.choose (1, 3) |> Gen.bind (fun n -> Gen.listOfLength n (Gen.choose (0, 11)))))

    Arb.fromGenShrink (
        Gen.zip changesGen many,
        fun (before, during) ->
            seq {
                for b in shrinkList before -> b, during
                for d in shrinkList during -> before, d
            }
    )

[<Tests>]
let backupTests =
    testList
        "A backup of a running dataset"
        [ testPropertyWithConfig { config with maxTest = 10 * Generators.scale } "a backup taken while a writer changes the dataset holds a position the log held, and restores to the state at that position, through every check of replay"
          <| Prop.forAll duringArb (fun (before, during) ->
              use folder = new TempFolder()
              let path, recordPath = created folder Caps.Default
              let backupPath = folder.File "running.db"
              let dataset = openAt path
              let state, millis = run dataset Set.empty 1L before
              let head = SparqlEngine.position dataset |> ok "the position" |> Option.map (fun p -> p.Sequence.Value) |> Option.defaultValue 0L

              // The state after each position the writer commits, from the writer's thread alone, read once it has finished.
              let states = Collections.Generic.Dictionary<int64, Set<LogQuad>>()
              states[head] <- state

              let writer =
                  Threading.Tasks.Task.Run(fun () ->
                      during
                      |> List.fold
                          (fun (state, millis) indices ->
                              let added, removed = toggle state indices
                              let position = change dataset (metadataAt millis) added removed |> ok "a change beside the backup"
                              let next = applyModel state indices
                              states[position.Sequence.Value] <- next
                              next, millis + 1L)
                          (state, millis)
                      |> ignore)

              let captured = backup dataset backupPath |> ok "the backup while the writer runs"
              writer.Wait()
              let last = SparqlEngine.position dataset |> ok "the last position" |> Option.map (fun p -> p.Sequence.Value) |> Option.defaultValue 0L
              dispose dataset

              let at = captured.Head |> Option.map (fun p -> p.Sequence.Value) |> Option.defaultValue 0L
              let restored = restoreAt path recordPath backupPath |> ok "the restore of the running backup"
              let reopened = openAt path
              let shown = liveQuads reopened
              let position = SparqlEngine.position reopened |> ok "the restored position" |> Option.map (fun p -> p.Sequence.Value) |> Option.defaultValue 0L
              dispose reopened

              captured.Epoch.Value = 1L
              && at >= head
              && at <= last
              && states.ContainsKey at
              && shown = states[at]
              && position = at
              && restored.BeganAt.Value = at + 1L)

          testCase "a backup is refused as a value for a dataset with no log, a disposed one, one whose log cannot copy itself, and a destination it does not take"
          <| fun () ->
              use folder = new TempFolder()
              let path, _ = created folder Caps.Default
              Expect.equal (backup (Dataset.Create()) (folder.File "none.db")) (Error NotBackedByLog) "A dataset with no log."

              let dataset = openAt path
              change dataset (metadataAt 1L) [ quad "a" "1" ] [] |> ok "a change" |> ignore
              let taken = folder.File "taken.db"
              Expect.isOk (backup dataset taken) "The first backup."
              Expect.equal (backup dataset taken) (Error(BackupFailed(DestinationExists taken))) "A file at the destination is refused and left."

              match backup dataset "relative.db" with
              | Error(BackupFailed(DestinationRefused reason)) -> Expect.stringContains reason "not fully qualified" "The reason names the path."
              | other -> failtestf "A relative destination should be refused, and gave %A." other

              match backup dataset path with
              | Error(BackupFailed(DestinationRefused _)) -> ()
              | other -> failtestf "The log's own file should be refused, and gave %A." other

              dispose dataset
              let late = folder.File "late.db"
              Expect.equal (backup dataset late) (Error Closed) "A disposed dataset."
              Expect.isFalse (IO.File.Exists late) "Nothing is made for a disposed dataset."

              let wrapped = openDataset (new RacingLog(openLog path) :> ILog) Development |> ok "a dataset over a log that does not copy itself"
              Expect.equal (backup wrapped (folder.File "wrapped.db")) (Error(BackupFailed BackupUnsupported)) "A log with no backup of its own."
              dispose wrapped

          testCase "a backup raced with the dataset's disposal gives the copy or Closed, and leaves no file when it gives Closed"
          <| fun () ->
              use folder = new TempFolder()
              let path, _ = created folder Caps.Default

              for round in 1..20 do
                  let dataset = openAt path
                  let destination = folder.File(sprintf "race-%d.db" round)
                  let disposing = Threading.Tasks.Task.Run(fun () -> dispose dataset)

                  match backup dataset destination with
                  | Ok _ -> Expect.isTrue (IO.File.Exists destination) "A copy given is on disk."
                  | Error Closed -> Expect.isFalse (IO.File.Exists destination) "No file is left when the dataset was disposed."
                  | Error other -> failtestf "Round %d gave %A, where only the copy or Closed is expected." round other

                  disposing.Wait() ]
