// SPDX-License-Identifier: MPL-2.0
/// The operator's commands as the application layer gives them, with paths from configuration (OB-KDR-008, answers 1, 53 to 55). Examples, since the laws are shown on the log and the store, and these show only that configuration reaches them.
module Obrys.Application.Tests.OperationsTests

open System
open System.IO
open Expecto
open Obrys.Application
open Obrys.Store
open Obrys.Store.Commit
open Obrys.Store.Terms

let private time = DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero)

/// The operator's principal, an opaque identifier.
let private principal = "operator-1"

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
                  Operations.createLog storage operator principal time |> ok "create"
                  Expect.isError (Operations.createLog storage operator principal time) "A second create is refused."

                  let log = Storage.openLog storage |> ok "open the log"
                  let dataset = SparqlEngine.openDataset log Development |> Result.mapError (sprintf "%A") |> ok "open the dataset"
                  let written = Operations.initialise dataset "obrys-0.1.0" "obrys-application" time [ quad "a"; quad "b" ] |> ok "initialise"
                  Expect.equal (written |> List.map (fun p -> p.Sequence.Value)) [ 1L; 2L ] "The content is one batch at sequence 1 and its publish at 2."
                  Expect.isError (Operations.initialise dataset "obrys-0.1.0" "obrys-application" time [ quad "c" ]) "A second initialise is refused."

                  let captured = Operations.backup log backupPath |> ok "the backup while open"
                  Expect.equal (captured.Head |> Option.map (fun p -> p.Sequence.Value)) (Some 2L) "The backup holds the head."
                  Expect.isError (Operations.restore storage operator backupPath principal time) "A restore is refused while the deployment holds the log."
                  (dataset :> IDisposable).Dispose()

                  let restored = Operations.restore storage operator backupPath principal time |> ok "the restore"
                  Expect.equal (restored.Epoch.Value, restored.BeganAt.Value) (2L, 3L) "The restore begins epoch 2 at sequence 3."
                  let again = Operations.restore storage operator backupPath principal time |> ok "the second restore"
                  Expect.equal again.Epoch.Value 3L "A second restore of the one backup begins epoch 3."

                  let stopped = Path.Combine(folder, "stopped.db")
                  let captured = Operations.backupStopped storage stopped |> ok "the backup of a stopped deployment"
                  Expect.equal (captured.Epoch.Value, captured.Head |> Option.map (fun p -> p.Sequence.Value)) (3L, Some 2L) "The stopped backup holds epoch 3 and the head."

                  match Storage.openDataset storage Development with
                  | Ok reopened ->
                      Expect.equal (SparqlEngine.position reopened |> Result.map (Option.map (fun p -> p.Epoch.Value, p.Sequence.Value))) (Ok(Some(1L, 2L))) "The replay shows the initialised entries."
                      (reopened :> IDisposable).Dispose()
                  | Error reason -> failtestf "The restored log did not open: %s" reason)

          testCase "a database Obrys does not have and paths that are not fully qualified are refused"
          <| fun () ->
              inFolder (fun folder ->
                  let operator = { EpochRecord = Path.Combine(folder, "log.epochs") }
                  Expect.isError (Operations.createLog { Database = "postgres"; Path = Path.Combine(folder, "log.db") } operator principal time) "An unknown database is refused."
                  Expect.isError (Operations.createLog { Database = Storage.Sqlite; Path = Path.Combine(folder, "log.db") } { EpochRecord = "log.epochs" } principal time) "A relative record path is refused."
                  Expect.isError (Operations.restore { Database = Storage.Sqlite; Path = Path.Combine(folder, "log.db") } operator "backup.db" principal time) "A relative backup path is refused."
                  Expect.isFalse (File.Exists(Path.Combine(folder, "log.db"))) "Nothing was made.")

          testCase "a principal or a time the metadata refuses is refused by create and restore, and nothing is made or changed"
          <| fun () ->
              inFolder (fun folder ->
                  let storage = { Database = Storage.Sqlite; Path = Path.Combine(folder, "log.db") }
                  let operator = { EpochRecord = Path.Combine(folder, "log.epochs") }
                  Expect.isError (Operations.createLog storage operator "" time) "An empty principal is refused."
                  Expect.isError (Operations.createLog storage operator "an operator" time) "A principal with a space is refused."
                  Expect.isError (Operations.createLog storage operator principal (DateTimeOffset(1969, 12, 31, 0, 0, 0, TimeSpan.Zero))) "A time before 1970 is refused."
                  Expect.isFalse (File.Exists storage.Path || File.Exists operator.EpochRecord) "Nothing was made."

                  Operations.createLog storage operator principal time |> ok "create"
                  let backupPath = Path.Combine(folder, "backup.db")
                  Operations.backupStopped storage backupPath |> ok "a backup" |> ignore
                  let before = File.ReadAllText operator.EpochRecord
                  Expect.isError (Operations.restore storage operator backupPath (String('p', 257)) time) "A principal over the limit is refused."
                  Expect.equal (File.ReadAllText operator.EpochRecord) before "The epoch record is unchanged."
                  Expect.isFalse (File.Exists(storage.Path + ".restoring")) "Nothing was staged.")

          testCase "a host that opened through Storage.openDataset backs up while running, and the backup restores"
          <| fun () ->
              inFolder (fun folder ->
                  let storage = { Database = Storage.Sqlite; Path = Path.Combine(folder, "log.db") }
                  let operator = { EpochRecord = Path.Combine(folder, "log.epochs") }
                  let backupPath = Path.Combine(folder, "running.db")
                  Operations.createLog storage operator principal time |> ok "create"
                  let dataset = Storage.openDataset storage Development |> ok "open the dataset"
                  Operations.initialise dataset "obrys-0.1.0" "obrys-application" time [ quad "a" ] |> ok "initialise" |> ignore
                  let captured = Operations.backupRunning dataset backupPath |> ok "the backup while running"
                  Expect.equal (captured.Epoch.Value, captured.Head |> Option.map (fun p -> p.Sequence.Value)) (1L, Some 2L) "The backup holds the head."
                  Expect.isError (Operations.backupRunning dataset backupPath) "A file at the destination is refused."
                  (dataset :> IDisposable).Dispose()
                  Expect.isError (Operations.backupRunning dataset (Path.Combine(folder, "late.db"))) "A disposed dataset is refused."
                  Expect.isFalse (File.Exists(Path.Combine(folder, "late.db"))) "Nothing is made for a disposed dataset."
                  Expect.isError (Operations.backupRunning (SparqlEngine.Dataset.Create()) (Path.Combine(folder, "none.db"))) "A dataset with no log is refused."

                  let restored = Operations.restore storage operator backupPath principal time |> ok "the restore of the running backup"
                  Expect.equal (restored.Epoch.Value, restored.BeganAt.Value) (2L, 3L) "The restore begins epoch 2 after the backup's head."

                  match Storage.openDataset storage Development with
                  | Ok reopened ->
                      Expect.equal (SparqlEngine.position reopened |> Result.map (Option.map (fun p -> p.Sequence.Value))) (Ok(Some 2L)) "The restored log replays to the backup's head."
                      (reopened :> IDisposable).Dispose()
                  | Error reason -> failtestf "The restored log did not open: %s" reason) ]
