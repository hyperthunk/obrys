// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Application

open System
open Obrys.Store
open Obrys.Store.Commit
open Obrys.Store.Log
open Obrys.Store.Sqlite

/// Where a deployment keeps its log, as its configuration names it (OB-KDR-008, answer 42). It names a database and a path, and holds no secret.
[<CLIMutable>]
type StorageSettings =
    { /// The database, `sqlite` for the file database, the only one built so far.
      Database: string
      /// The log's file, a fully qualified path on local storage (answer 53).
      Path: string }

/// The application layer composes the store with the database its configuration names, so the store references no database project and the web layer references the application alone (OB-KDR-003, OB-KDR-008 answer 42).
module Storage =
    /// The name of the file database in configuration.
    [<Literal>]
    let Sqlite = "sqlite"

    /// How long an operation waits for the file's lock, within the 1 to 60 seconds the log takes.
    let private busyTimeout = TimeSpan.FromSeconds 5.0

    /// The log the settings name, opened, or why it was not. A missing file is refused, since creating one is a command of its own (answer 55).
    let openLog (settings: StorageSettings) : Result<ILog, string> =
        match settings.Database with
        | Sqlite ->
            SqliteLog.openFile { Path = settings.Path; Caps = Caps.Default; BusyTimeout = busyTimeout }
            |> Result.mapError (sprintf "The log at the configured path was not opened: %A")
        | other -> Error(sprintf "The configured database %s is not one Obrys has. It has %s." other Sqlite)

    /// The dataset the settings name, opened from its log and replayed, or why it was not. Disposing the dataset closes the log.
    let openDataset (settings: StorageSettings) (environment: HostEnvironment) : Result<SparqlEngine.Dataset, string> =
        openLog settings
        |> Result.bind (fun log -> SparqlEngine.openDataset log environment |> Result.mapError (sprintf "The dataset was not opened from its log: %A"))
