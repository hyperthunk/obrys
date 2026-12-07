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

          testCase "a database Obrys does not have and paths that are not fully qualified are refused"
          <| fun () ->
              inFolder (fun folder ->
                  let operator = { EpochRecord = Path.Combine(folder, "log.epochs") }
                  Expect.isError (Operations.createLog { Database = "postgres"; Path = Path.Combine(folder, "log.db") } operator time) "An unknown database is refused."
                  Expect.isError (Operations.createLog { Database = Storage.Sqlite; Path = Path.Combine(folder, "log.db") } { EpochRecord = "log.epochs" } time) "A relative record path is refused."
                  Expect.isError (Operations.restore { Database = Storage.Sqlite; Path = Path.Combine(folder, "log.db") } operator "backup.db" time) "A relative backup path is refused."
                  Expect.isFalse (File.Exists(Path.Combine(folder, "log.db"))) "Nothing was made.") ]
