// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Application

open System
open Obrys.Store
open Obrys.Store.Commit
open Obrys.Store.Log
open Obrys.Store.Sqlite
open Obrys.Store.Terms

/// Where a deployment keeps its epoch record, as its configuration names it (OB-KDR-008, answer 54). A path on local storage outside the log's database, read by the operator's commands alone.
[<CLIMutable>]
type OperatorSettings =
    { /// The epoch record's file, a fully qualified path that is not the log's.
      EpochRecord: string }

/// The operator's commands, create, backup, restore and initialise (OB-KDR-008, answers 1, 9, 22, 53 to 55). Each is a function a host or a tool calls, never a step at start-up, and each takes its paths from configuration or from the operator and joins none with another value. The time each takes is the one its host supplied.
module Operations =
    let private sqliteOptions (settings: StorageSettings) : Result<SqliteLog.Options, string> =
        match settings.Database with
        | Storage.Sqlite -> Ok { Path = settings.Path; Caps = Caps.Default; BusyTimeout = TimeSpan.FromSeconds 5.0 }
        | other -> Error(sprintf "The configured database %s is not one Obrys has. It has %s." other Storage.Sqlite)

    /// Makes a new, empty log and its epoch record at the configured paths. Refused where a file is at either.
    let createLog (storage: StorageSettings) (operator: OperatorSettings) (time: DateTimeOffset) : Result<unit, string> =
        sqliteOptions storage
        |> Result.bind (fun options -> Restore.create options operator.EpochRecord time |> Result.mapError (sprintf "The log was not created: %A"))

    /// Backs up a log a running deployment holds, on its own connection, to a new file at the destination the operator names. Gives the position the backup holds.
    let backup (log: ILog) (destination: string) : Result<Restore.Captured, string> =
        Restore.backup log destination |> Result.mapError (sprintf "The backup was not made: %A")

    /// Backs up the configured log of a stopped deployment, opening it for the length of the copy.
    let backupStopped (storage: StorageSettings) (destination: string) : Result<Restore.Captured, string> =
        Storage.openLog storage
        |> Result.bind (fun log ->
            use log = log
            backup log destination)

    /// The store's replay with every check opening applies, as the restore's check of a staged backup.
    let private replays (log: ILog) : Result<unit, string> =
        SparqlEngine.checkReplay log
        |> Result.mapError (fun failure ->
            match failure with
            | SparqlEngine.Damaged(sequence, reason) -> sprintf "the entry at sequence %d fails a check, %s" sequence reason
            | SparqlEngine.LogUnreadable failure -> sprintf "the log could not be read, %A" failure
            | SparqlEngine.PackNotPinned -> "no LATTICE release is pinned")

    /// Restores the backup the operator names in place of the configured log, in a new epoch allocated from the configured epoch record. Refused while a deployment holds the log, and refused before the log or the record is touched where the backup would not open, by the replay with every check opening applies.
    let restore (storage: StorageSettings) (operator: OperatorSettings) (backupPath: string) (time: DateTimeOffset) : Result<Restore.Restored, string> =
        sqliteOptions storage
        |> Result.bind (fun options -> Restore.restore options operator.EpochRecord backupPath replays time |> Result.mapError (sprintf "The log was not restored: %A"))

    /// Writes the first entries of a new deployment's log from the content given, under the release as the cause. OB-3i gives it the shipped vocabularies.
    let initialise (dataset: SparqlEngine.Dataset) (release: string) (principal: string) (time: DateTimeOffset) (content: Quad list) : Result<Position list, string> =
        Initialise.initialise dataset release principal time content |> Result.mapError (sprintf "The log was not initialised: %A")
