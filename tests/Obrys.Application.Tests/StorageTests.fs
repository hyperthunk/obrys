// SPDX-License-Identifier: MPL-2.0
/// The application layer opens the dataset from the database its configuration names (OB-KDR-008, answer 42). Examples, since the choice is a lookup with no law beyond them.
module Obrys.Application.Tests.StorageTests

open System
open System.IO
open Expecto
open Obrys.Application
open Obrys.Store
open Obrys.Store.Commit
open Obrys.Store.Log
open Obrys.Store.Sqlite

/// A log made by the create command in a fresh folder, removed with the folder after the test.
let private withLog (test: string -> unit) : unit =
    let folder = Directory.CreateTempSubdirectory "obrys-app-"

    try
        let path = Path.Combine(folder.FullName, "log.db")

        match LogText.create "record" "{\"created\":\"by the tests\"}" with
        | Error failure -> failtestf "The record was refused: %A" failure
        | Ok record ->
            match SqliteLog.create { Path = path; Caps = Caps.Default; BusyTimeout = TimeSpan.FromSeconds 1.0 } record with
            | Error failure -> failtestf "The log was not created: %A" failure
            | Ok() -> test path
    finally
        folder.Delete true

[<Tests>]
let tests =
    testList
        "Storage chosen by configuration"
        [ testCase "the file database opens a dataset in development, and its disposal releases the file"
          <| fun () ->
              withLog (fun path ->
                  let settings = { Database = Storage.Sqlite; Path = path }

                  match Storage.openDataset settings Development with
                  | Error reason -> failtestf "The dataset was not opened: %s" reason
                  | Ok dataset ->
                      Expect.equal (SparqlEngine.position dataset) (Ok None) "A new log has no position."
                      Expect.isError (Storage.openLog settings) "A second open is refused while the dataset holds the file."
                      (dataset :> IDisposable).Dispose()

                      match Storage.openLog settings with
                      | Ok log -> log.Dispose()
                      | Error reason -> failtestf "The file was not released by disposal: %s" reason)

          testCase "outside development the dataset is refused while no LATTICE release is pinned"
          <| fun () ->
              withLog (fun path ->
                  match Storage.openDataset { Database = Storage.Sqlite; Path = path } OutsideDevelopment with
                  | Ok _ -> failtest "A dataset was opened outside development with no pack pinned."
                  | Error reason -> Expect.stringContains reason "PackNotPinned" "The refusal names the pack.")

          testCase "a database Obrys does not have is refused, and so is a missing file"
          <| fun () ->
              Expect.isError (Storage.openLog { Database = "postgres"; Path = "/nowhere/log.db" }) "An unknown database is refused."
              Expect.isError (Storage.openLog { Database = "SQLite"; Path = "/nowhere/log.db" }) "The name is matched exactly."

              match Storage.openLog { Database = Storage.Sqlite; Path = Path.Combine(Path.GetTempPath(), "obrys-missing-" + string (Guid.NewGuid()) + ".db") } with
              | Ok _ -> failtest "A missing file was opened."
              | Error reason -> Expect.stringContains reason "FileMissing" "The refusal names the missing file." ]
