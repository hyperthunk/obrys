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

/// The operator's commands, create, backup, restore and initialise (OB-KDR-008, answers 1, 9, 22, 53 to 55, items T13 and T14 of the review of 2026-12-08). Each is a function a host or a tool calls, never a step at start-up, and each takes its paths from configuration or from the operator and joins none with another value. The time each takes is the one its host supplied. Create and restore name the operator's principal, an opaque identifier, in the record of the epoch they begin, so an epoch is attributed as a write is.
module Operations =
    let private sqliteOptions (settings: StorageSettings) : Result<SqliteLog.Options, string> =
        match settings.Database with
        | Storage.Sqlite -> Ok { Path = settings.Path; Caps = Caps.Default; BusyTimeout = TimeSpan.FromSeconds 5.0 }
        | other -> Error(sprintf "The configured database %s is not one Obrys has. It has %s." other Storage.Sqlite)

    /// Makes a new, empty log and its epoch record at the configured paths, with the operator's principal in the record of epoch 1. Refused where a file is at either, and where the principal or the time is one an entry's metadata refuses.
    let createLog (storage: StorageSettings) (operator: OperatorSettings) (principal: string) (time: DateTimeOffset) : Result<unit, string> =
        sqliteOptions storage
        |> Result.bind (fun options -> Restore.create options operator.EpochRecord principal time |> Result.mapError (sprintf "The log was not created: %A"))

    /// Backs up a log a host holds, on its own connection, to a new file at the destination the operator names. Gives the position the backup holds. A host that opened through `Storage.openDataset` holds no log and uses `backupRunning`.
    let backup (log: ILog) (destination: string) : Result<Captured, string> =
        Restore.backup log destination |> Result.mapError (sprintf "The backup was not made: %A")

    /// Backs up the log of a running deployment through the dataset it opened, to a new file at the destination the operator names, beside its readers and writers. Gives the position the backup holds. Refused for a dataset with no log or a disposed one.
    let backupRunning (dataset: SparqlEngine.Dataset) (destination: string) : Result<Captured, string> =
        SparqlEngine.backup dataset destination |> Result.mapError (sprintf "The backup was not made: %A")

    /// Backs up the configured log of a stopped deployment, opening it for the length of the copy.
    let backupStopped (storage: StorageSettings) (destination: string) : Result<Captured, string> =
        Storage.openLog storage
        |> Result.bind (fun log ->
            use log = log
            backup log destination)

    /// Restores the backup the operator names in place of the configured log, in a new epoch allocated from the configured epoch record, with the operator's principal in the record of the epoch. Refused while a deployment holds the log, and where the principal or the time is one an entry's metadata refuses.
    let restore (storage: StorageSettings) (operator: OperatorSettings) (backupPath: string) (principal: string) (time: DateTimeOffset) : Result<Restore.Restored, string> =
        sqliteOptions storage
        |> Result.bind (fun options -> Restore.restore options operator.EpochRecord backupPath principal time |> Result.mapError (sprintf "The log was not restored: %A"))

    /// Writes the first entries of a new deployment's log from the content given, under the release as the cause. OB-3i gives it the shipped vocabularies.
    let initialise (dataset: SparqlEngine.Dataset) (release: string) (principal: string) (time: DateTimeOffset) (content: Quad list) : Result<Position list, string> =
        Initialise.initialise dataset release principal time content |> Result.mapError (sprintf "The log was not initialised: %A")
