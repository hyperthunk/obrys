// SPDX-License-Identifier: MPL-2.0
/// The operator's commands as the application layer gives them, with paths from configuration (OB-KDR-008, answers 1, 53 to 55). Examples, since the laws are shown on the log and the store, and these show only that configuration reaches them.
module Obrys.Application.Tests.OperationsTests

open System
open System.IO
open System.Security.Cryptography
open Expecto
open Obrys.Application
open Obrys.Store
open Obrys.Store.Commit
open Obrys.Store.Terms

let private time = DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero)

/// A fresh folder, removed with everything in it after the test.
let private inFolder (test: string -> unit) : unit =
    let folder = Directory.CreateTempSubdirectory "obrys-ops-"

    try
        test folder.FullName
    finally
        folder.Delete true

let private ok (what: string) (result: Result<'a, string>) : 'a =
    match result with
    | Ok value -> value
    | Error reason -> failtestf "%s failed: %s" what reason

let private quad (subject: string) : Quad =
    { Graph = Some "https://example.org/obrys/vocabulary"
      Triple = { Subject = Iri("https://example.org/obrys/" + subject); Predicate = Iri "http://www.w3.org/2004/02/skos/core#prefLabel"; Object = Literal(subject, Some "en", None) } }

/// The log's entries, read through its interface.
let private entriesOf (log: Obrys.Store.Log.ILog) : Obrys.Store.Log.Entry list =
    let cursor = log.ReadFrom Obrys.Store.Log.Sequence.first |> Result.mapError (sprintf "%A") |> ok "the cursor"
    use cursor = cursor

    let rec read (found: Obrys.Store.Log.Entry list) =
        match cursor.Next() |> Result.mapError (sprintf "%A") |> ok "a row" with
        | Some row -> read (row.Entry :: found)
        | None -> List.rev found

    read []

/// A backup written as a new log holding the entries given, appended through the log's interface, so a test damages a backup with no database driver of its own.
let private writeBackup (folder: string) (name: string) (entries: Obrys.Store.Log.Entry list) : string =
    let path = Path.Combine(folder, name)
    Operations.createLog { Database = Storage.Sqlite; Path = path } { EpochRecord = path + ".epochs" } time |> ok "create the backup"
    File.Delete(path + ".epochs")
    use log = Storage.openLog { Database = Storage.Sqlite; Path = path } |> ok "open the backup"

    for entry in entries do
        let expected: Obrys.Store.Log.Expectation =
            { Epoch = log.Epoch() |> Result.mapError (sprintf "%A") |> ok "the epoch"
              Head = log.Head() |> Result.mapError (sprintf "%A") |> ok "the head" |> Option.map (fun p -> p.Sequence) }

        log.Append(expected, entry) |> Result.mapError (sprintf "%A") |> ok "an append" |> ignore

    path

/// An entry's compressed text with one byte in the middle changed.
let private flipped (entry: Obrys.Store.Log.Entry) : Obrys.Store.Log.Entry =
    let bytes = entry.Patch.Bytes.ToArray()
    bytes[bytes.Length / 2] <- bytes[bytes.Length / 2] ^^^ 0x20uy
    { entry with Patch = Obrys.Store.Log.CompressedPatch.Create(ReadOnlySpan bytes) |> Result.mapError (sprintf "%A") |> ok "the patch" }

/// What a restore must leave as it was when it refuses: the log's bytes, the epoch record's text and the folder's files.
let private stateOf (folder: string) (storage: StorageSettings) (operator: OperatorSettings) =
    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes storage.Path)),
    File.ReadAllText operator.EpochRecord,
    Directory.GetFiles folder |> Array.map Path.GetFileName |> Array.sort |> List.ofArray

/// The ways a backup of three entries can be damaged inside its entries, each with the sequence a replay names. A sequence missing cannot be written through the log's interface, and the replay's tests in the store's project show it refused.
let private damages: (string * (Obrys.Store.Log.Entry list -> Obrys.Store.Log.Entry list) * int64) list =
    [ "a byte changed inside an entry's text", (fun es -> [ es[0]; flipped es[1]; es[2] ]), 2L
      "a digest that is not the entry's", (fun es -> [ es[0]; { es[1] with Digest = es[0].Digest }; es[2] ]), 2L
      "a stamp that does not rise", (fun es -> [ es[0]; es[1]; { es[2] with Metadata = es[1].Metadata } ]), 3L
      "a patch the rules refuse, the first entry's again", (fun es -> [ es[0]; es[1]; { es[2] with Patch = es[0].Patch; Digest = es[0].Digest } ]), 3L ]

[<Tests>]
let tests =
    testList
        "The operator's commands"
        [ testCase "create, initialise, backup while open, restore once stopped, and a second restore, each through configuration"
          <| fun () ->
              inFolder (fun folder ->
                  let storage = { Database = Storage.Sqlite; Path = Path.Combine(folder, "log.db") }
                  let operator = { EpochRecord = Path.Combine(folder, "log.epochs") }
                  let backupPath = Path.Combine(folder, "backup.db")
                  Operations.createLog storage operator time |> ok "create"
                  Expect.isError (Operations.createLog storage operator time) "A second create is refused."

                  let log = Storage.openLog storage |> ok "open the log"
                  let dataset = SparqlEngine.openDataset log Development |> Result.mapError (sprintf "%A") |> ok "open the dataset"
                  let written = Operations.initialise dataset "obrys-0.1.0" "obrys-application" time [ quad "a"; quad "b" ] |> ok "initialise"
                  Expect.equal (written |> List.map (fun p -> p.Sequence.Value)) [ 1L; 2L ] "The content is one batch at sequence 1 and its publish at 2."
                  Expect.isError (Operations.initialise dataset "obrys-0.1.0" "obrys-application" time [ quad "c" ]) "A second initialise is refused."

                  let captured = Operations.backup log backupPath |> ok "the backup while open"
                  Expect.equal (captured.Head |> Option.map (fun p -> p.Sequence.Value)) (Some 2L) "The backup holds the head."
                  Expect.isError (Operations.restore storage operator backupPath time) "A restore is refused while the deployment holds the log."
                  (dataset :> IDisposable).Dispose()

                  let restored = Operations.restore storage operator backupPath time |> ok "the restore"
                  Expect.equal (restored.Epoch.Value, restored.BeganAt.Value) (2L, 3L) "The restore begins epoch 2 at sequence 3."
                  let again = Operations.restore storage operator backupPath time |> ok "the second restore"
                  Expect.equal again.Epoch.Value 3L "A second restore of the one backup begins epoch 3."

                  let stopped = Path.Combine(folder, "stopped.db")
                  let captured = Operations.backupStopped storage stopped |> ok "the backup of a stopped deployment"
                  Expect.equal (captured.Epoch.Value, captured.Head |> Option.map (fun p -> p.Sequence.Value)) (3L, Some 2L) "The stopped backup holds epoch 3 and the head."

                  match Storage.openDataset storage Development with
                  | Ok reopened ->
                      Expect.equal (SparqlEngine.position reopened |> Result.map (Option.map (fun p -> p.Epoch.Value, p.Sequence.Value))) (Ok(Some(1L, 2L))) "The replay shows the initialised entries."
                      (reopened :> IDisposable).Dispose()
                  | Error reason -> failtestf "The restored log did not open: %s" reason)

          testList
              "a backup that does not replay is refused before the log is touched, and the log, the epoch record and the folder are as they were"
              [ for name, damage, sequence in damages ->
                    testCase name
                    <| fun () ->
                        inFolder (fun folder ->
                            let storage = { Database = Storage.Sqlite; Path = Path.Combine(folder, "log.db") }
                            let operator = { EpochRecord = Path.Combine(folder, "log.epochs") }
                            Operations.createLog storage operator time |> ok "create"
                            let dataset = Storage.openDataset storage Development |> ok "open"

                            for n in 1..3 do
                                let metadata = CommitMetadata.create "request-1" "principal-1" (time.AddMilliseconds(float n)) |> ok "metadata"
                                SparqlEngine.change dataset metadata [ quad (sprintf "q%d" n) ] [] |> Result.mapError (sprintf "%A") |> ok "a change" |> ignore

                            (dataset :> IDisposable).Dispose()

                            let good =
                                use log = Storage.openLog storage |> ok "open the log"
                                entriesOf log

                            let backupPath = writeBackup folder "backup.db" (damage good)

                            match Storage.openDataset storage Development with
                            | Ok reopened -> (reopened :> IDisposable).Dispose()
                            | Error reason -> failtestf "The good log did not open before the restore: %s" reason

                            let before = stateOf folder storage operator

                            match Operations.restore storage operator backupPath time with
                            | Ok restored -> failtestf "The damaged backup was restored, in epoch %d." restored.Epoch.Value
                            | Error reason -> Expect.stringContains reason (sprintf "does not replay, the entry at sequence %d fails a check" sequence) "The refusal names the entry that does not replay."

                            Expect.equal (stateOf folder storage operator) before "The refused restore changed the log, the record or the folder."

                            match Storage.openDataset storage Development with
                            | Ok reopened ->
                                Expect.equal (SparqlEngine.position reopened |> Result.map (Option.map (fun p -> p.Epoch.Value, p.Sequence.Value))) (Ok(Some(1L, 3L))) "The good log opens as it was."
                                (reopened :> IDisposable).Dispose()
                            | Error reason -> failtestf "The good log was lost to a damaged backup: %s" reason) ]

          testCase "a backup cut short as a file is refused and leaves the log as it was, and one whose last entries were removed restores as a backup of an earlier head, which nothing in the file can tell apart"
          <| fun () ->
              inFolder (fun folder ->
                  let storage = { Database = Storage.Sqlite; Path = Path.Combine(folder, "log.db") }
                  let operator = { EpochRecord = Path.Combine(folder, "log.epochs") }
                  let backupPath = Path.Combine(folder, "backup.db")
                  Operations.createLog storage operator time |> ok "create"
                  let dataset = Storage.openDataset storage Development |> ok "open"

                  // Literals long enough that the entries fill pages of their own, so cutting the file removes entries.
                  for n in 1..40 do
                      let metadata = CommitMetadata.create "request-1" "principal-1" (time.AddMilliseconds(float n)) |> ok "metadata"
                      let long = { quad (sprintf "q%d" n) with Triple = { (quad (sprintf "q%d" n)).Triple with Object = Literal(String('x', 2000) + string n, None, None) } }
                      SparqlEngine.change dataset metadata [ long ] [] |> Result.mapError (sprintf "%A") |> ok "a change" |> ignore

                  (dataset :> IDisposable).Dispose()
                  Operations.backupStopped storage backupPath |> ok "the backup" |> ignore

                  let cut = Path.Combine(folder, "cut.db")
                  let bytes = File.ReadAllBytes backupPath
                  File.WriteAllBytes(cut, bytes[.. bytes.Length / 2 - 1])
                  let before = stateOf folder storage operator

                  match Operations.restore storage operator cut time with
                  | Ok restored -> failtestf "A backup cut to half its file was restored, in epoch %d." restored.Epoch.Value
                  | Error reason -> Expect.stringContains reason "BackupRefused" "The refusal is the backup's."

                  Expect.equal (stateOf folder storage operator) before "The refused restore changed the log, the record or the folder."

                  let shorter =
                      use log = Storage.openLog storage |> ok "open the log"
                      writeBackup folder "shorter.db" (entriesOf log |> List.truncate 38)

                  let restored = Operations.restore storage operator shorter time |> ok "the restore of a backup missing its last entries"
                  Expect.equal (restored.Backup.Head |> Option.map (fun p -> p.Sequence.Value)) (Some 38L) "The restore reports the head the backup holds, which an operator compares with the head the backup command gave.")

          testCase "a database Obrys does not have and paths that are not fully qualified are refused"
          <| fun () ->
              inFolder (fun folder ->
                  let operator = { EpochRecord = Path.Combine(folder, "log.epochs") }
                  Expect.isError (Operations.createLog { Database = "postgres"; Path = Path.Combine(folder, "log.db") } operator time) "An unknown database is refused."
                  Expect.isError (Operations.createLog { Database = Storage.Sqlite; Path = Path.Combine(folder, "log.db") } { EpochRecord = "log.epochs" } time) "A relative record path is refused."
                  Expect.isError (Operations.restore { Database = Storage.Sqlite; Path = Path.Combine(folder, "log.db") } operator "backup.db" time) "A relative backup path is refused."
                  Expect.isFalse (File.Exists(Path.Combine(folder, "log.db"))) "Nothing was made.") ]
