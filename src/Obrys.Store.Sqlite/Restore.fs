// SPDX-License-Identifier: MPL-2.0
/// The operator's commands for the log over SQLite, create, backup and restore (OB-KDR-008, answers 9, 22, 53, 54 and 55, the OB-3c sketch's section 2). Each is run by an operator and never at start-up.
///
/// **Backup** copies the log through SQLite's backup interface on the connection that holds the file, so it runs beside a deployment that holds the log, between two appends. The copy is a file of its own in rollback journal mode, so it is one file and can be moved as one. The log does the copy itself (`ILogBackup`), so a dataset that owns its log can back it up too (`SparqlEngine.backup`).
///
/// **Restore** puts a backup in place of the log and begins a new epoch at the next sequence. It holds the log's file exclusively for its length, so it is refused while a deployment holds the log. It allocates the new epoch from the epoch record, a file outside the database (`EpochFile`), so restoring one backup twice gives two epochs. It copies the backup to a staging file beside the log, begins the epoch there, and copies the staging file over the log in one transaction, so the log holds either what it held or the backup in its new epoch, never the backup in an epoch it had before.
///
/// **Create** makes a new, empty log and its epoch record, and refuses where either exists.
///
/// Create and restore each write the record of the epoch they begin in `log_epoch`, in format 2, naming the operator's principal and the time the host supplied (`EpochMetadata`), so an epoch is attributed as an entry is.
module Obrys.Store.Sqlite.Restore

open System
open System.IO
open Microsoft.Data.Sqlite
open Obrys.Store.Log
open Obrys.Store.Sqlite.Settings
open Obrys.Store.Sqlite.SqliteLog
open Obrys.Store.Sqlite.EpochFile
open Obrys.Store.Sqlite.EpochMetadata

/// Why a command refused, or a fault it met.
type CommandFailure =
    /// A path is not one the command takes.
    | InvalidPath of what: string * reason: string
    /// The principal or the time given for the record of the epoch is refused, for this reason, as an entry's metadata refuses it. Nothing changed.
    | MetadataRefused of reason: string
    /// The log refused, for example since a file is already where create would make one, or the file is not Obrys's log.
    | LogRefused of OpenFailure
    /// Another process, a running deployment, holds the log, so a restore is refused (answer 53).
    | LogInUse
    /// A file is already where the backup would be written.
    | BackupExists of path: string
    /// The backup is missing, is not Obrys's log at this build's schema version, or fails SQLite's check of its pages.
    | BackupRefused of reason: string
    /// A file is already where create would write the epoch record.
    | RecordExists of path: string
    /// No epoch record is at its path. The restore cannot know which epochs were allocated, so it refuses.
    | RecordMissing of path: string
    /// The epoch record is not in its form.
    | RecordMalformed of reason: string
    /// The epoch record holds an epoch before the log's or the backup's, so it is not this log's record or was put back from an older copy, and an epoch could be allocated twice.
    | RecordBehind of recorded: int64 * database: int64
    /// The epoch record says an epoch was begun that is after the log's, so the log was put back outside the restore command, for example by a copy of its file.
    | RecordAhead of recorded: int64 * log: int64
    /// The database or the file system failed. Nothing the command was given was wrong.
    | CommandFault of reason: string

/// What a restore did.
type Restored =
    { /// The epoch it began.
      Epoch: Epoch
      /// The sequence the next entry takes, one after the backup's head, so the sequence continues across the epoch.
      BeganAt: Sequence
      /// What the backup held.
      Backup: Captured
      /// An epoch an earlier restore allocated and did not begin in the log, which no entry will hold.
      Skipped: Epoch option }

/// SQLite's check of every page, its answer `ok` when nothing is wrong.
[<Literal>]
let private QuickCheck = "PRAGMA quick_check"

/// A path from configuration or from the operator, fully qualified, with no NUL. It is used as given and never joined with another value.
let private qualified (what: string) (path: string) : Result<string, CommandFailure> =
    match pathRefusal path with
    | Some reason -> Error(InvalidPath(what, reason))
    | None -> Ok(Path.GetFullPath path)

/// Refuses a path that is one of the log's files or their companions.
let private apart (what: string) (path: string) (others: string list) : Result<unit, CommandFailure> =
    match sharedRefusal path others with
    | Some reason -> Error(InvalidPath(what, reason))
    | None -> Ok()

let private faultOf (e: exn) : CommandFailure = CommandFault(sprintf "%s: %s" (e.GetType().Name) e.Message)

/// Claims a path for a new file, refusing one that exists, with no gap between the check and the create.
let private claim (path: string) (exists: string -> CommandFailure) : Result<unit, CommandFailure> =
    claimPath path
    |> Result.mapError (fun failure ->
        match failure with
        | Taken -> exists path
        | ClaimFault reason -> CommandFault reason)

/// The record of an epoch, sealed as the text `log_epoch` holds, or why its principal or time is refused.
let private recordText (beginning: Beginning) (principal: string) (time: DateTimeOffset) : Result<LogText, CommandFailure> =
    Obrys.Store.Sqlite.EpochMetadata.create beginning principal time
    |> Result.mapError MetadataRefused
    |> Result.bind (fun record -> seal record |> Result.mapError CommandFault)

// ---------------------------------------------------------------------------------------------- create

/// The create command. Makes a new, empty log at the configured path in epoch 1, and the epoch record at its configured path saying epoch 1 is begun. A file at either path is refused, and nothing is made. The principal is the operator's, an opaque identifier, and the time the one the operator's host supplied, both written in the record of epoch 1 and refused before anything is made where an entry's metadata would refuse them.
let create (options: Options) (recordPath: string) (principal: string) (time: DateTimeOffset) : Result<unit, CommandFailure> =
    validate options
    |> Result.mapError LogRefused
    |> Result.bind (fun options ->
        recordText Creation principal time
        |> Result.bind (fun text ->
            qualified "the epoch record" recordPath
            |> Result.bind (fun recordPath ->
                apart "the epoch record" recordPath [ options.Path ]
                |> Result.bind (fun () ->
                    if File.Exists recordPath then
                        Error(RecordExists recordPath)
                    else
                        SqliteLog.create options text
                        |> Result.mapError LogRefused
                        |> Result.bind (fun () ->
                            match EpochFile.write recordPath false { Epoch = Epoch.first; State = Begun } with
                            | Ok() -> Ok()
                            | Error reason ->
                                // The log was made above by this command, so it is removed with the record that failed.
                                removeMade options.Path
                                if File.Exists recordPath then Error(RecordExists recordPath) else Error(CommandFault reason))))))

// ---------------------------------------------------------------------------------------------- backup

/// The backup command. Copies the open log through SQLite's backup interface to a new file at the destination, on the connection that holds the log and under the log's lock, so it takes the log between two appends (`ILogBackup`). The copy is put in rollback journal mode, checked as Obrys's log, and its position given. A file at the destination is refused. A copy that fails is removed.
let backup (log: ILog) (destination: string) : Result<Captured, CommandFailure> =
    match log with
    | :? ILogBackup as copier ->
        copier.Backup destination
        |> Result.mapError (fun failure ->
            match failure with
            | DestinationRefused reason -> InvalidPath("the backup", reason)
            | DestinationExists path -> BackupExists path
            | BackupLogFailed failure -> CommandFault(sprintf "%A" failure)
            | BackupUnsupported -> CommandFault "the log is not a SQLite log")
    | _ -> Error(CommandFault "the log is not a SQLite log")

// ---------------------------------------------------------------------------------------------- restore

/// The log's file, held with the locking given for the length of the restore, and its epoch, or none where no file was there. A missing log is made empty here, since a restore after its loss is what the command is for.
let private holdLog (locking: Locking) (options: Options) : Result<SqliteConnection * Epoch option * bool, CommandFailure> =
    let held (connection: SqliteConnection) =
        match checkLog connection with
        | Error failure ->
            connection.Dispose()
            Error(LogRefused failure)
        | Ok() ->
            match readEpoch connection None with
            | Ok epoch -> Ok(connection, Some epoch, false)
            | Error failure ->
                connection.Dispose()
                Error(CommandFault(sprintf "%A" failure))

    let connected () =
        connect options (settings locking)
        |> Result.mapError (fun failure ->
            match failure with
            | HeldByAnotherProcess -> LogInUse
            | other -> LogRefused other)

    if File.Exists options.Path then
        connected () |> Result.bind held
    else
        claim options.Path (fun path -> CommandFault(sprintf "a file appeared at %s during the restore" path))
        |> Result.bind (fun () ->
            match connected () with
            | Ok connection -> Ok(connection, None, true)
            | Error failure ->
                removeMade options.Path
                Error failure)

/// The epoch the restore allocates from the record, the backup's epoch and the log's, or why the record is refused.
let private allocate (record: EpochRecord) (backup: Epoch) (live: Epoch option) : Result<Epoch * Epoch option, CommandFailure> =
    let database = max backup.Value (live |> Option.map (fun e -> e.Value) |> Option.defaultValue 0L)

    if record.Epoch.Value < database then
        Error(RecordBehind(record.Epoch.Value, database))
    else
        match record.State, live with
        | Begun, Some live when record.Epoch.Value > live.Value -> Error(RecordAhead(record.Epoch.Value, live.Value))
        | _ ->
            let skipped =
                match record.State, live with
                | Allocated, Some live when live = record.Epoch -> None
                | Allocated, _ -> Some record.Epoch
                | Begun, _ -> None

            match Epoch.create (record.Epoch.Value + 1L) with
            | Ok next -> Ok(next, skipped)
            | Error failure -> Error(CommandFault(sprintf "%A" failure))

/// The backup, copied to the staging file and opened there, checked by SQLite's check of its pages and as Obrys's log at this build's schema version. The backup itself is only read, by the copy. The staging log is the caller's to dispose.
let private stage (options: Options) (staging: string) (backupPath: string) : Result<SqliteLog * SqliteConnection * Captured, CommandFailure> =
    if not (File.Exists backupPath) then
        Error(BackupRefused(sprintf "no file is at %s" backupPath))
    elif File.Exists(backupPath + "-wal") then
        Error(BackupRefused "a write-ahead file is beside it, so it was copied while a deployment held the log, and its last commits may be in that file and not in the copy")
    else
        // The staging file is the command's own, named from the configured path, so one a failed restore left is removed.
        removeMade staging
        File.Copy(backupPath, staging, false)

        connect { options with Path = staging } (settings Exclusive)
        |> Result.mapError (fun failure -> BackupRefused(sprintf "%A" failure))
        |> Result.bind (fun connection ->
            // The staging log owns its connection from here, and closes it when disposed.
            let staged = new SqliteLog(connection, options.Caps)

            let refuse (reason: string) =
                (staged :> ILog).Dispose()
                Error(BackupRefused reason)

            match scalarText connection QuickCheck with
            | "ok" ->
                match capturedBy connection with
                | Ok position -> Ok(staged, connection, position)
                | Error reason -> refuse reason
            | found -> refuse (sprintf "SQLite's check of its pages found %s" found))

/// The restore with the log's file held with the locking given. A deployment's is exclusive. The store's tests restore with the file shared, to show a dataset opened before a restore refuses to write after it.
let internal restoreHolding (locking: Locking) (options: Options) (recordPath: string) (backupPath: string) (principal: string) (time: DateTimeOffset) : Result<Restored, CommandFailure> =
    validate options
    |> Result.mapError LogRefused
    // The principal and the time are checked before anything is held or copied, by the record of a creation, which takes the same checks.
    |> Result.bind (fun options -> recordText Creation principal time |> Result.map (fun _ -> options))
    |> Result.bind (fun options ->
        let staging = options.Path + ".restoring"

        qualified "the epoch record" recordPath
        |> Result.bind (fun recordPath ->
            qualified "the backup" backupPath
            |> Result.bind (fun backupPath ->
                apart "the epoch record" recordPath [ options.Path; backupPath; staging ]
                |> Result.bind (fun () -> apart "the backup" backupPath [ options.Path; staging ])
                |> Result.map (fun () -> recordPath, backupPath)))
        |> Result.bind (fun (recordPath, backupPath) ->
            holdLog locking options
            |> Result.bind (fun (live, liveEpoch, madeHere) ->
                // Set once the copy over the log has committed, after which the log is the backup in its new epoch and is never removed.
                let copied = ref false

                let outcome =
                    try
                        try
                            stage options staging backupPath
                            |> Result.bind (fun (staged, connection, backup) ->
                                use staged = staged

                                let allocated =
                                    match EpochFile.read recordPath with
                                    | Error Missing -> Error(RecordMissing recordPath)
                                    | Error(Malformed reason) -> Error(RecordMalformed reason)
                                    | Error(Unreadable reason) -> Error(CommandFault reason)
                                    | Ok record -> allocate record backup.Epoch liveEpoch

                                allocated
                                |> Result.bind (fun (next, skipped) ->
                                    // The record of the epoch is sealed before the epoch record moves, so a refusal leaves the epoch record as it was.
                                    recordText (Restoration(backup.Epoch, backup.Head |> Option.map (fun head -> head.Sequence))) principal time
                                    |> Result.map (fun text -> next, skipped, text))
                                |> Result.bind (fun (next, skipped, text) ->
                                    EpochFile.write recordPath true { Epoch = next; State = Allocated }
                                    |> Result.mapError CommandFault
                                    |> Result.bind (fun () -> (staged :> ILog).BeginEpoch(next, text) |> Result.mapError (fun failure -> CommandFault(sprintf "%A" failure)))
                                    |> Result.bind (fun () ->
                                        // One transaction on the log, so it holds what it held or the backup in its new epoch.
                                        connection.BackupDatabase live
                                        copied.Value <- true

                                        match checkLog live, readEpoch live None with
                                        | Ok(), Ok epoch when epoch = next ->
                                            EpochFile.write recordPath true { Epoch = next; State = Begun }
                                            |> Result.mapError CommandFault
                                            |> Result.map (fun () ->
                                                { Epoch = next
                                                  BeganAt =
                                                    match backup.Head with
                                                    | Some head -> head.Sequence.Next
                                                    | None -> Sequence.first
                                                  Backup = backup
                                                  Skipped = skipped })
                                        | _, found -> Error(CommandFault(sprintf "the log's epoch after the copy is %A, not %d" found next.Value)))))
                        with
                        | :? SqliteException as e -> Error(faultOf e)
                        | :? IOException as e -> Error(faultOf e)
                        | :? UnauthorizedAccessException as e -> Error(faultOf e)
                    finally
                        live.Dispose()
                        removeMade staging

                if Result.isError outcome && madeHere && not copied.Value then
                    removeMade options.Path

                outcome)))

/// The restore command. Puts the backup at the path given in place of the configured log and begins a new epoch, allocated from the epoch record and recorded there and in the log, at the sequence after the backup's head. Refused while a deployment holds the log, where the record is missing, malformed, behind the log or the backup, or ahead of the log, and where the backup is not Obrys's log or fails SQLite's check. The principal is the operator's, an opaque identifier, and the time the one the operator's host supplied, both written in the record of the epoch and refused before anything is held where an entry's metadata would refuse them.
let restore (options: Options) (recordPath: string) (backupPath: string) (principal: string) (time: DateTimeOffset) : Result<Restored, CommandFailure> =
    restoreHolding Exclusive options recordPath backupPath principal time
