// SPDX-License-Identifier: MPL-2.0
/// A dataset with a log (OB-KDR-008, answers 12, 40, 43, 44, 47, 49, 55, 56 and 58, the OB-3c sketch's sections 4, 5 and 8). The store agrees with its model on generated command sequences, the live dataset equals a replay of its log after every command, and replay gives the same dataset on a repeat and on a reopen. A lost race and a moved epoch change nothing, an apply that fails after its commit marks the dataset faulted, disposal releases the file, each door refuses what the sketch's table lists, and replay refuses each damaged entry, naming its sequence.
module Obrys.Store.Tests.LogDatasetTests

open System
open System.Threading.Tasks
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store
open Obrys.Store.Canonical
open Obrys.Store.Commit
open Obrys.Store.Log
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Generators
open Obrys.Store.Tests.LogSupport
open Obrys.Store.Tests.LogDatasetModel

// ---------------------------------------------------------------------------------------------- the model

/// The dataset under test and the log it was opened over, kept so the test can race it and read it.
type private Live = { Dataset: Dataset; Log: RacingLog }

let private openLive (path: string) : Live =
    let log = new RacingLog(openLog path)
    { Dataset = openDataset log Development |> ok "open the dataset"; Log = log }

let private sequenceOf (position: Position option) : int64 = position |> Option.map (fun p -> p.Sequence.Value) |> Option.defaultValue 0L

/// The quads and head a replay of the log gives, read through the log the dataset holds.
let private replayed (log: ILog) : Set<LogQuad> * int64 =
    let rebuilt = rebuild log |> ok "replay"
    let dataset = ofRebuilt rebuilt
    liveQuads dataset, sequenceOf rebuilt.RebuiltHead

/// Whether the store's result is the one the model expects.
let private agrees (expected: Outcome) (actual: Result<Position, DatasetFailure> option) : bool =
    match expected, actual with
    | Done, None -> true
    | Applied sequence, Some(Ok position) -> position.Sequence.Value = sequence
    | Refused, Some(Error(PatchRefused _)) -> true
    | Lost, Some(Error(LostRace(HeadMoved _))) -> true
    | StaleRefused, Some(Error(Stale _)) -> true
    | FaultedRefused, Some(Error(Faulted _)) -> true
    | _ -> false

/// Runs a scenario on a new log and on the model, comparing after every command, and gives the first disagreement.
let private run (scenario: Scenario) : string option =
    use folder = new TempFolder()
    let path = createLog folder "model.db"
    let mutable live = openLive path

    try
        scenario.Commands
        |> List.fold
            (fun (model, failure) command ->
                match failure with
                | Some _ -> model, failure
                | None ->
                    let next, expected = step model command

                    let actual =
                        match command with
                        | Change write ->
                            let added, removed, _ = resolve model.Live write
                            Some(change live.Dataset (metadataAt write.Millis) added removed)
                        | Race quad ->
                            live.Log.RaceNext quad
                            None
#if OBRYS_FAULT_INJECTION
                        | FailApply ->
                            applySeams.AddOrUpdate(live.Dataset, { FailNext = true })
                            None
#endif
                        | Reopen ->
                            dispose live.Dataset
                            live <- openLive path
                            None

                    let shown = liveQuads live.Dataset
                    let seen = position live.Dataset |> ok "position" |> sequenceOf
                    let logged, head = replayed live.Log

                    let problem =
                        if not (agrees expected actual) then Some(sprintf "expected %A, the store gave %A" expected actual)
                        elif shown <> next.Live then Some(sprintf "the dataset shows %d quads where the model has %d" shown.Count next.Live.Count)
                        elif seen <> next.Applied then Some(sprintf "readers see position %d where the model has %d" seen next.Applied)
                        elif logged <> next.Logged then Some(sprintf "a replay gives %d quads where the model's log has %d" logged.Count next.Logged.Count)
                        elif head <> next.Head then Some(sprintf "the log's head is %d where the model has %d" head next.Head)
                        elif not next.Behind && not next.Faulted && shown <> logged then Some "the live dataset differs from a replay of its log"
                        else None

                    next, problem |> Option.map (sprintf "after %A: %s" command))
            (initial, None)
        |> snd
    finally
        dispose live.Dataset

[<Tests>]
let modelTests =
    testList
        "A dataset with a log against its model"
        [ testTiers "after every command the store agrees with the model, and the live dataset with a replay of its log" scenarioArb (fun scenario ->
              match run scenario with
              | None -> true
              | Some problem -> failtestf "%s" problem) ]

// ---------------------------------------------------------------------------------------------- replay

let private writes: Arbitrary<(Quad list * Quad list * int64) list> =
    Arb.fromGenShrink (
        gen {
            let! count = Datasets.quadCount
            let! words = Datasets.vocabularyFor count |> Gen.map Datasets.Log.vocabulary
            let! quads = Gen.listOfLength count (Datasets.Log.quadOf words) |> Gen.map List.distinct
            let! batches = Gen.choose (1, 6)
            let size = max 1 (List.length quads / batches)
            let! times = Gen.listOfLength batches (Gen.choose (0, 5000))
            // Each batch adds its own quads and removes half of the batch before it, so later entries depend on earlier ones.
            let chunks = quads |> List.chunkBySize size

            return
                chunks
                |> List.mapi (fun index chunk ->
                    let removed = if index = 0 then [] else chunks[index - 1] |> List.indexed |> List.filter (fun (i, _) -> i % 2 = 0) |> List.map snd
                    chunk |> List.map toQuad, removed |> List.map toQuad, int64 (List.item (index % times.Length) times))
        },
        fun found -> Datasets.dropRuns found |> Seq.filter (List.isEmpty >> not)
    )

let private writeAll (dataset: Dataset) (entries: (Quad list * Quad list * int64) list) : unit =
    for added, removed, millis in entries do
        change dataset (metadataAt millis) added removed |> ok "a change" |> ignore

[<Tests>]
let replayTests =
    testList
        "Replay"
        [ testTiers "is deterministic, the same dataset on a repeat over the same log and on a reopen" writes (fun entries ->
              use folder = new TempFolder()
              let path = createLog folder "replay.db"
              let first = openAt path
              writeAll first entries
              let live = liveQuads first
              let livePosition = position first |> ok "position"
              dispose first
              let reopened = openAt path
              let once = liveQuads reopened
              let reopenedPosition = position reopened |> ok "position"
              dispose reopened
              let log = openLog path
              let repeat = rebuild log |> ok "replay" |> fun r -> liveQuads (ofRebuilt r), r.RebuiltHead
              let repeatTwice = rebuild log |> ok "replay" |> fun r -> liveQuads (ofRebuilt r), r.RebuiltHead
              log.Dispose()
              live = once && livePosition = reopenedPosition && repeat = repeatTwice && fst repeat = live && snd repeat = livePosition)

          testCase "a log whose epoch moved after the dataset opened refuses the next change, which changes nothing"
          <| fun () ->
              use folder = new TempFolder()
              let path = createLog folder "epoch.db"
              let log = new RacingLog(openLog path)
              let dataset = openDataset log Development |> ok "open"
              change dataset (metadataAt 0L) [ quad "a" "1" ] [] |> ok "a change" |> ignore
              (log :> ILog).BeginEpoch(Epoch.create 2L |> ok "epoch 2", LogText.create "record" "a restore by the test" |> ok "record") |> ok "begin epoch"

              match change dataset (metadataAt 1L) [ quad "b" "1" ] [] with
              | Error(LostRace(EpochMoved(1L, 2L))) -> ()
              | other -> failtestf "The change after the epoch moved gave %A." other

              Expect.equal (liveQuads dataset) (Set.ofList [ logQuad "a" "1" ]) "The dataset changed."
              Expect.equal (snd (replayed log)) 1L "The log changed."
              Expect.isTrue (match change dataset (metadataAt 2L) [ quad "c" "1" ] [] with Error(Stale(EpochMoved _)) -> true | _ -> false) "The dataset refuses writes until it is opened again."
              dispose dataset ]

// ---------------------------------------------------------------------------------------------- the order of append and apply

[<Tests>]
let orderTests =
    testList
        "The order of append and apply"
        [ testCase "a lost race changes nothing in the dataset, refuses every later write until a reopen, and the reopen shows the winner's entry"
          <| fun () ->
              use folder = new TempFolder()
              let path = createLog folder "race.db"
              let log = new RacingLog(openLog path)
              let dataset = openDataset log Development |> ok "open"
              let one = change dataset (metadataAt 0L) [ quad "a" "1" ] [] |> ok "a change"
              log.RaceNext(logQuad "rival" "1")

              match change dataset (metadataAt 1L) [ quad "b" "1" ] [ quad "a" "1" ] with
              | Error(LostRace(HeadMoved(Some 1L, Some 2L))) -> ()
              | other -> failtestf "The change that lost the race gave %A." other

              Expect.equal (liveQuads dataset) (Set.ofList [ logQuad "a" "1" ]) "The dataset changed."
              Expect.equal (position dataset) (Ok(Some one)) "Readers see a position that moved."
              Expect.equal (fst (replayed log)) (Set.ofList [ logQuad "a" "1"; logQuad "rival" "1" ]) "The log holds the loser's entry, or lacks the winner's."

              match change dataset (metadataAt 2L) [ quad "c" "1" ] [] with
              | Error(Stale(HeadMoved _)) -> ()
              | other -> failtestf "The change after a lost race gave %A." other

              dispose dataset
              let reopened = openAt path
              Expect.equal (liveQuads reopened) (Set.ofList [ logQuad "a" "1"; logQuad "rival" "1" ]) "The reopened dataset does not show the log."
              Expect.isOk (change reopened (metadataAt 3L) [ quad "c" "1" ] []) "The reopened dataset refuses a write."
              dispose reopened

#if OBRYS_FAULT_INJECTION
          // A fault injector's test, compiled into the Debug build alone (STD-2).
          testCase "an apply that fails after its append committed marks the dataset faulted, and a reopen rebuilds it from the log"
          <| fun () ->
              use folder = new TempFolder()
              let path = createLog folder "fault.db"
              let dataset = openAt path
              change dataset (metadataAt 0L) [ quad "a" "1" ] [] |> ok "a change" |> ignore
              applySeams.AddOrUpdate(dataset, { FailNext = true })

              match change dataset (metadataAt 1L) [ quad "b" "1" ] [] with
              | Error(Faulted reason) -> Expect.stringContains reason "at 2" "The fault names the entry."
              | other -> failtestf "The seeded apply gave %A." other

              Expect.equal (liveQuads dataset) (Set.ofList [ logQuad "a" "1" ]) "The graph shows the entry whose apply failed."
              Expect.equal (position dataset |> ok "position" |> sequenceOf) 1L "Readers see the position of an entry not applied."
              Expect.isTrue (match change dataset (metadataAt 2L) [ quad "c" "1" ] [] with Error(Faulted _) -> true | _ -> false) "A faulted dataset takes a write."
              dispose dataset
              let reopened = openAt path
              Expect.equal (liveQuads reopened) (Set.ofList [ logQuad "a" "1"; logQuad "b" "1" ]) "The reopen does not show the log."
              dispose reopened
#endif

          testCase "writers on several threads are serialised, each given its own position, beside readers"
          <| fun () ->
              use folder = new TempFolder()
              let path = createLog folder "threads.db"
              let dataset = openAt path

              let writers =
                  [ for thread in 0..3 ->
                        Task.Run(fun () ->
                            [ for n in 0..9 -> change dataset (metadataAt (int64 n)) [ quad (sprintf "t%d-%d" thread n) "1" ] [] |> ok "a change" ]) ]

              let readers = [ for _ in 0..1 -> Task.Run(fun () -> for _ in 0..50 do quads dataset |> ok "a read" |> ignore) ]
              Task.WaitAll(Array.ofList (readers @ (writers |> List.map (fun t -> t :> Task))))
              let positions = writers |> List.collect (fun t -> t.Result) |> List.map (fun p -> p.Sequence.Value) |> List.sort
              Expect.equal positions [ 1L .. 40L ] "The positions are not one for each write."
              Expect.equal (liveQuads dataset).Count 40 "A write was lost."
              dispose dataset ]

/// A resolution context with no scopes, at the tests' fixed instant.
let private nowhere: Obrys.Eligibility.ResolutionContext = { At = baseTime; Scopes = Set.empty }

// ---------------------------------------------------------------------------------------------- disposal

[<Tests>]
let disposalTests =
    testList
        "Disposal"
        [ testCase "a second process is refused while the dataset holds its log, and opens it once the dataset is disposed"
          <| fun () ->
              use folder = new TempFolder()
              let path = createLog folder "held.db"
              let dataset = openAt path
              change dataset (metadataAt 0L) [ quad "a" "1" ] [] |> ok "a change" |> ignore

              (use second = new Helper(path)
               Expect.equal (second.Greeting()) "refused HeldByAnotherProcess" "A second process opened the log the dataset holds.")

              dispose dataset
              use third = new Helper(path)
              Expect.equal (third.Greeting()) "opened" "The disposed dataset did not release its file."

          testCase "every operation on a disposed dataset is refused with a value, and a second disposal does nothing"
          <| fun () ->
              use folder = new TempFolder()
              let path = createLog folder "closed.db"
              let dataset = openAt path
              dispose dataset
              dispose dataset
              Expect.equal (change dataset (metadataAt 0L) [ quad "a" "1" ] []) (Error Closed) "change"
              Expect.equal (position dataset) (Error Closed) "position"
              Expect.isError (quads dataset) "quads"
              Expect.isTrue (match runQuery dataset "ASK { ?s ?p ?o }" with Error DatasetClosed -> true | _ -> false) "runQuery"

              match eligibilityPlan dataset (nowhere) (Obrys.Eligibility.Iri "https://example.org/condition") with
              | Error(StoreRefused reason) -> Expect.stringContains reason "disposed" "eligibilityPlan"
              | other -> failtestf "eligibilityPlan on a disposed dataset gave %A." other

              let plain = Dataset.Create()
              dispose plain
              Expect.isError (addTriples plain (Some "https://example.org/g") []) "addTriples on a disposed dataset with no log" ]

// ---------------------------------------------------------------------------------------------- the doors

/// A dataset with a log holding one quad, for the doors' tests.
let private withOne (test: Dataset -> unit) : unit =
    use folder = new TempFolder()
    let dataset = openAt (createLog folder "door.db")

    try
        change dataset (metadataAt 0L) [ quad "a" "1" ] [] |> ok "a change" |> ignore
        test dataset
    finally
        dispose dataset

let private unchanged (dataset: Dataset) : unit =
    Expect.equal (liveQuads dataset) (Set.ofList [ logQuad "a" "1" ]) "A refused write changed the dataset."
    Expect.equal (position dataset |> ok "position" |> sequenceOf) 1L "A refused write moved the position."

[<Tests>]
let doorTests =
    testList
        "The doors of a dataset with a log"
        [ testCase "change refuses each quad the door refuses, with the term named, and changes nothing"
          <| fun () ->
              withOne (fun dataset ->
                  for kind in 0..6 do
                      match change dataset (metadataAt 1L) [ doorRefused kind ] [] with
                      | Error(PatchRefused reason) ->
                          let expected = Patch.ofQuads [ doorRefused kind ] [] |> function Error refusal -> Patch.describe refusal | Ok _ -> "accepted"
                          Expect.equal reason expected (sprintf "kind %d" kind)
                      | other -> failtestf "The door took kind %d: %A" kind other

                      unchanged dataset)

          testCase "change refuses a literal as a subject, an empty patch, a quad in both parts, a duplicate, a removed quad absent and an added quad present"
          <| fun () ->
              withOne (fun dataset ->
                  let literalSubject = { quad "x" "1" with Triple = { (quad "x" "1").Triple with Subject = Literal("s", None, None) } }

                  let cases =
                      [ "a literal subject", [ literalSubject ], []
                        "an empty patch", [], []
                        "both parts", [ quad "b" "1" ], [ quad "b" "1" ]
                        "a duplicate", [ quad "b" "1"; quad "b" "1" ], []
                        "a removed quad absent", [], [ quad "b" "1" ]
                        "an added quad present", [ quad "a" "1" ], [] ]

                  for name, added, removed in cases do
                      Expect.isTrue (match change dataset (metadataAt 1L) added removed with Error(PatchRefused _) -> true | _ -> false) name
                      unchanged dataset)

          testPropertyWithConfig propertyConfig "change refuses every IRI the engine would rewrite, wherever it stands, and accepts every other"
          <| Prop.forAll (Arb.fromGen Datasets.Log.iriCandidate) (fun iri ->
              withOne (fun dataset ->
                  let base' = quad "b" "1"
                  let t = base'.Triple

                  let placed =
                      [ { base' with Triple = { t with Subject = Iri iri } }
                        { base' with Triple = { t with Predicate = Iri iri } }
                        { base' with Triple = { t with Object = Iri iri } }
                        { base' with Triple = { t with Object = Literal("1", None, Some iri) } }
                        { base' with Graph = Some iri } ]

                  for one in placed do
                      match acceptIri iri, change dataset (metadataAt 1L) [ one ] [] with
                      | Error _, Error(PatchRefused reason) -> Expect.stringContains reason iri "The refusal names the IRI."
                      | Ok _, Ok _ -> change dataset (metadataAt 2L) [] [ one ] |> ok "the removal" |> ignore
                      | Ok _, Error(PatchRefused reason) when iri = Canonical.rdfLangString || iri = Canonical.xsdString -> ignore reason
                      | verdict, result -> failtestf "The IRI %s, accepted %A, gave %A" iri (Result.isOk verdict) result

                  Expect.equal (liveQuads dataset) (Set.ofList [ logQuad "a" "1" ]) "A refused write, or a write and its removal, changed the dataset.")
              true)

          testCase "a dataset with a log refuses addTriples, loadTurtle and runUpdate, and a dataset with no log refuses change"
          <| fun () ->
              withOne (fun dataset ->
                  Expect.equal (addTriples dataset (Some "https://example.org/g") [ (quad "b" "1").Triple ]) (Error backedByLog) "addTriples"
                  Expect.isTrue (match loadTurtle dataset (Some "https://example.org/g") "<https://example.org/s> <https://example.org/p> 1 ." with Error BackedByLog -> true | _ -> false) "loadTurtle"
                  Expect.isTrue (match runUpdate dataset "INSERT DATA { GRAPH <https://example.org/g> { <https://example.org/s> <https://example.org/p> 1 } }" with Error BackedByLog -> true | _ -> false) "runUpdate"
                  unchanged dataset)

              let plain = Dataset.Create()
              Expect.equal (change plain (metadataAt 0L) [ quad "a" "1" ] []) (Error NotBackedByLog) "change on a dataset with no log"
              Expect.equal (position plain) (Ok None) "position on a dataset with no log"

          testCase "a query to a dataset with a log refuses an IRI the engine would rewrite, written or prefixed, and a BASE, and runs every other"
          <| fun () ->
              withOne (fun dataset ->
                  let refused =
                      [ "ASK { <https://EXAMPLE.org/obrys/log/a> ?p ?o }"
                        "PREFIX ex: <https://EXAMPLE.org/obrys/log/> ASK { ex:a ?p ?o }"
                        "PREFIX ex: <https://example.org/obrys/x/../log/> ASK { ex:a ?p ?o }"
                        "BASE <https://example.org/> ASK { <a> ?p ?o }"
                        "ASK { GRAPH <https://example.org:443/obrys/log/graph> { ?s ?p ?o } }" ]

                  for text in refused do
                      Expect.isTrue (match runQuery dataset text with Error(QueryIriRefused _) -> true | _ -> false) text

                  Expect.equal (runQuery dataset "PREFIX ex: <https://example.org/obrys/log/> ASK { GRAPH ?g { ex:a ex:p \"1\" } }") (Ok(Answer true)) "an accepted query"
                  // The same rewritten query on a dataset with no log runs and matches the rewritten form, which is what the refusal prevents.
                  let plain = Dataset.Create()
                  addTriples plain (Some "https://example.org/obrys/log/graph") [ (quad "a" "1").Triple ] |> ok "addTriples" |> ignore
                  Expect.equal (runQuery plain "ASK { GRAPH ?g { <https://EXAMPLE.org/obrys/log/a> ?p ?o } }") (Ok(Answer true)) "the engine matches the rewritten form in silence")

          testCase "a plan on a dataset with a log refuses a condition the engine would rewrite"
          <| fun () ->
              withOne (fun dataset ->
                  match eligibilityPlan dataset nowhere (Obrys.Eligibility.Iri "https://EXAMPLE.org/condition") with
                  | Error(StoreRefused reason) -> Expect.stringContains reason "EXAMPLE" "The refusal names the IRI."
                  | other -> failtestf "The plan gave %A." other)

          testCase "outside development a log is refused while no LATTICE release is pinned, and the log is closed"
          <| fun () ->
              use folder = new TempFolder()
              let path = createLog folder "pack.db"
              Expect.equal (openDataset (openLog path) OutsideDevelopment |> Result.map ignore) (Error PackNotPinned) "The log was opened outside development."
              (openLog path).Dispose() ]

// ---------------------------------------------------------------------------------------------- a damaged log

/// Rows of valid entries, each adding one quad, with stamps that rise.
let private validRows (count: int) : Row list =
    [ 1..count ]
    |> List.fold
        (fun (rows, stamp) n ->
            let text, next = metadataText (int64 n) stamp
            let row = { Position = positionAt 1L (int64 n); Entry = entryOf Caps.Default text (addOnly [ logQuad (sprintf "r%d" n) "1" ]) }
            row :: rows, Some next)
        ([], None)
    |> fst
    |> List.rev

/// Rows of valid entries, each adding one quad, with stamps that rise, their metadata written by the functions given in order, format 1 or format 2.
let private formatRows (writers: (int64 -> Stamp option -> string * Stamp) list) : Row list =
    writers
    |> List.indexed
    |> List.fold
        (fun (rows, stamp) (i, writer) ->
            let n = i + 1
            let text, next = writer (int64 n) stamp
            let row = { Position = positionAt 1L (int64 n); Entry = entryOf Caps.Default text (addOnly [ logQuad (sprintf "r%d" n) "1" ]) }
            row :: rows, Some next)
        ([], None)
    |> fst
    |> List.rev

let private replayOf (rows: Result<Row, LogFailure> list) (head: Position option) : Result<unit, OpenFailure> =
    let log = new RowsLog(rows, head, Epoch.first)
    let opened = openDataset log Development |> Result.map dispose
    Expect.isTrue log.Disposed "The log was not disposed."
    opened

let private damagedAt (sequence: int64) (fragment: string) (result: Result<unit, OpenFailure>) : unit =
    match result with
    | Error(Damaged(at, reason)) ->
        Expect.equal at sequence (sprintf "The refusal names another sequence: %s" reason)
        Expect.stringContains reason fragment "The refusal names another check."
    | other -> failtestf "A damaged log gave %A." other

[<Tests>]
let damageTests =
    testList
        "Replay of a damaged log"
        [ testCase "a log of good rows opens, at the last position"
          <| fun () ->
              let rows = validRows 3
              Expect.equal (replayOf (rows |> List.map Ok) (Some(positionAt 1L 3L))) (Ok()) "Good rows were refused."

          testCase "each damaged entry stops the replay at its sequence, by the check it fails"
          <| fun () ->
              let rows = validRows 4
              let at (n: int) = rows[n - 1]
              let withEntry (n: int) (entry: Entry) = rows |> List.mapi (fun i row -> if i = n - 1 then { row with Entry = entry } else row)
              let head = Some(positionAt 1L 4L)
              let ofRows (found: Row list) = found |> List.map Ok

              // A gap, an entry missing at 2.
              replayOf (ofRows [ at 1; at 3; at 4 ]) head |> damagedAt 3L "missing"
              // An epoch after the log's.
              replayOf (ofRows (rows |> List.mapi (fun i row -> if i = 2 then { row with Position = positionAt 2L 3L } else row))) head |> damagedAt 3L "epoch"
              // Metadata that is not canonical.
              replayOf (ofRows (withEntry 2 { (at 2).Entry with Metadata = LogText.create "m" ((at 2).Entry.Metadata.Text.Replace(",", ", ")) |> ok "text" })) head |> damagedAt 2L "metadata"
              // Metadata with the profile changed.
              replayOf (ofRows (withEntry 2 { (at 2).Entry with Metadata = LogText.create "m" ((at 2).Entry.Metadata.Text.Replace("noProfileDeclared", "aProfile")) |> ok "text" })) head |> damagedAt 2L "profile"
              // A stamp that does not rise, the first entry's metadata again.
              replayOf (ofRows (withEntry 2 { (at 2).Entry with Metadata = (at 1).Entry.Metadata })) head |> damagedAt 2L "does not rise"
              // A digest that is not the text's.
              replayOf (ofRows (withEntry 3 { (at 3).Entry with Digest = (at 2).Entry.Digest })) head |> damagedAt 3L "digest"
              // A text that is not canonical, sealed with its own digest.
              let notCanonical =
                  let text = "0:2:" + "<x"
                  let compressed = LogCompression.compress Caps.Default text |> ok "compress"
                  { (at 3).Entry with Patch = compressed; Digest = Patch.digestOfBytes (Text.Encoding.UTF8.GetBytes text) }

              replayOf (ofRows (withEntry 3 notCanonical)) head |> damagedAt 3L "framing"
              // A patch that removes a quad no entry added.
              replayOf (ofRows (withEntry 4 (entryOf Caps.Default (at 4).Entry.Metadata.Text (Patch.create [] [ logQuad "never" "1" ] |> ok "patch")))) head |> damagedAt 4L "not in the dataset"
              // A row the database found malformed, and one over a cap.
              replayOf [ Ok(at 1); Error(RowMalformed(2L, "a column is empty")) ] head |> damagedAt 2L "column"
              replayOf [ Ok(at 1); Error(TooLarge(Field.Patch, 99L, 1L)) ] head |> damagedAt 2L "cap"
              // A head the cursor did not reach.
              replayOf (ofRows [ at 1; at 2 ]) head |> damagedAt 4L "head"

          testCase "replay accepts a pack digest and a profile that are well formed and not the ones in force, in either format (answer 65)"
          <| fun () ->
              let rows = validRows 3
              let head = Some(positionAt 1L 3L)
              let pinned = "sha256:" + String('7', 64)
              let declared = "https://example.org/profiles/declared"
              let moved (text: string) = text.Replace(packInForce, pinned).Replace(profileInForce, declared)
              let changed = rows |> List.mapi (fun i row -> if i = 1 then { row with Entry = { row.Entry with Metadata = LogText.create "m" (moved row.Entry.Metadata.Text) |> ok "text" } } else row)
              Expect.stringContains changed[1].Entry.Metadata.Text pinned "The values were not moved."
              Expect.equal (replayOf (changed |> List.map Ok) head) (Ok()) "A well-formed pack digest and profile not in force were refused at replay."
              let older = formatRows [ format1Text; format1Text; metadataText ]
              let olderMoved = older |> List.mapi (fun i row -> if i = 0 then { row with Entry = { row.Entry with Metadata = LogText.create "m" (moved row.Entry.Metadata.Text) |> ok "text" } } else row)
              Expect.equal (replayOf (olderMoved |> List.map Ok) head) (Ok()) "A format 1 entry with values not in force was refused at replay."

          testCase "replay reads format 1 entries followed by format 2 entries, and refuses format 1 after format 2, at its position"
          <| fun () ->
              let head = Some(positionAt 1L 3L)
              Expect.equal (replayOf (formatRows [ format1Text; format1Text; metadataText ] |> List.map Ok) head) (Ok()) "Format 1 then format 2 was refused."
              Expect.equal (replayOf (formatRows [ format1Text; format1Text; format1Text ] |> List.map Ok) head) (Ok()) "A log of format 1 alone was refused."
              replayOf (formatRows [ format1Text; metadataText; format1Text ] |> List.map Ok) head |> damagedAt 3L "format 1 and follows an entry of format 2"

          testCase "replay refuses a malformed pack digest or profile, an unknown format or authority, a malformed source and an authority its patch does not give, each at its position"
          <| fun () ->
              let rows = validRows 3
              let head = Some(positionAt 1L 3L)

              let withText (change: string -> string) =
                  rows |> List.mapi (fun i row -> if i = 1 then { row with Entry = { row.Entry with Metadata = LogText.create "m" (change row.Entry.Metadata.Text) |> ok "text" } } else row) |> List.map Ok

              let replace (one: string) (two: string) (text: string) =
                  Expect.stringContains text one "The text to replace is missing."
                  text.Replace(one, two)

              replayOf (withText (replace packInForce ("sha256:" + String('G', 64)))) head |> damagedAt 2L "pack digest"
              replayOf (withText (replace packInForce (String('7', 64)))) head |> damagedAt 2L "pack digest"
              replayOf (withText (replace profileInForce "urn:example:profile")) head |> damagedAt 2L "profile"
              replayOf (withText (replace profileInForce packInForce)) head |> damagedAt 2L "profile"
              replayOf (withText (replace "\"format\":2" "\"format\":3")) head |> damagedAt 2L "format 3"
              replayOf (withText (replace "\"authoritative\"" "\"derived-cache\"")) head |> damagedAt 2L "authority derived-cache"
              replayOf (withText (replace "\"authoritative\"}" ("\"authoritative\",\"source\":\"" + String('a', 64) + "\"}"))) head |> damagedAt 2L "source"
              replayOf (withText (replace "\"authoritative\"" "\"derived-operational\"")) head |> damagedAt 2L "its authority is derived-operational where its patch gives authoritative"

          testCase "a log the database cannot read is refused as unreadable, not as damaged"
          <| fun () ->
              match replayOf [ Error(Fault "the disk failed") ] None with
              | Error(LogUnreadable(Fault _)) -> ()
              | other -> failtestf "A failing database gave %A." other ]

[<Tests>]
let datatypeTests =
    testList
        "The datatypes literals share"
        [ testCase "an XML Schema datatype gives one shared URI, another datatype a URI of its own, and a text that is no absolute URI none"
          <| fun () ->
              let integer = "http://www.w3.org/2001/XMLSchema#integer"
              let own = "https://example.org/datatype#money"

              match datatypeUri integer, datatypeUri integer, datatypeUri own, datatypeUri own with
              | Some one, Some two, Some three, Some four ->
                  Expect.isTrue (Object.ReferenceEquals(one, two)) "An XML Schema datatype was not shared."
                  Expect.equal one.AbsoluteUri integer "The shared URI names another datatype."
                  Expect.isFalse (Object.ReferenceEquals(three, four)) "A datatype outside the table was shared, so the table grows with what callers write."
                  Expect.equal three four "Two URIs of one datatype differ."
              | other -> failtestf "A datatype gave no URI: %A." other

              Expect.isNone (datatypeUri "not absolute") "A relative text gave a URI."

          testCase "literals over shared datatypes are held, found, removed and replayed as before"
          <| fun () ->
              use folder = new TempFolder()
              let path = createLog folder "datatypes.db"
              let dataset = openAt path

              let typed (subject: string) (lexical: string) (datatype: string) : Quad =
                  { Graph = Some "https://example.org/obrys/log/g"
                    Triple = { Subject = Iri("https://example.org/obrys/log/" + subject); Predicate = Iri "https://example.org/obrys/log/p"; Object = Literal(lexical, None, Some datatype) } }

              let xsd (name: string) = "http://www.w3.org/2001/XMLSchema#" + name
              let held = [ typed "a" "1" (xsd "integer"); typed "b" "1" (xsd "integer"); typed "c" "1" (xsd "decimal"); typed "d" "2026-12-07" (xsd "date"); typed "e" "1" "https://example.org/datatype#money" ]
              let accepted = held |> List.map (fun one -> acceptQuad one |> ok "a typed quad") |> Set.ofList
              change dataset (metadataAt 0L) held [] |> ok "the typed quads" |> ignore
              Expect.equal (liveQuads dataset) accepted "The dataset does not hold the typed quads as written."
              // Each removal is found by a literal made afresh over the shared datatype, and an addition of one held is refused, so equality holds both ways.
              Expect.isError (change dataset (metadataAt 1L) [ typed "a" "1" (xsd "integer") ] []) "A typed quad already held was added again."
              change dataset (metadataAt 2L) [] [ typed "a" "1" (xsd "integer"); typed "e" "1" "https://example.org/datatype#money" ] |> ok "the removals" |> ignore
              let left = accepted - Set.ofList [ acceptQuad (typed "a" "1" (xsd "integer")) |> ok "a"; acceptQuad (typed "e" "1" "https://example.org/datatype#money") |> ok "e" ]
              Expect.equal (liveQuads dataset) left "A removal over a shared datatype missed its quad."
              dispose dataset
              let reopened = openAt path
              Expect.equal (liveQuads reopened) left "Replay gives other typed quads."
              dispose reopened ]
