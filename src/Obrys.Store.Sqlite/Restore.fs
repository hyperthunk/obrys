// SPDX-License-Identifier: MPL-2.0
/// The operator's commands for the log over SQLite, create, backup and restore (OB-KDR-008, answers 9, 22, 53, 54 and 55, the OB-3c sketch's section 2). Each is run by an operator and never at start-up.
///
/// **Backup** copies the log through SQLite's backup interface on the connection that holds the file, so it runs beside a deployment that holds the log, between two appends. The copy is a file of its own in rollback journal mode, so it is one file and can be moved as one.
///
/// **Restore** puts a backup in place of the log and begins a new epoch at the next sequence. It holds the log's file exclusively for its length, so it is refused while a deployment holds the log. It copies the backup to a staging file beside the log and checks the copy there, by SQLite's check of its pages, as Obrys's log, and by the check of a replay its caller gives, before it reads the epoch record or touches the log. It allocates the new epoch from the epoch record, a file outside the database (`EpochFile`), so restoring one backup twice gives two epochs. It begins the epoch in the staging file and copies that over the log in one transaction, so the log holds either what it held or the backup in its new epoch, never the backup in an epoch it had before.
///
/// **Create** makes a new, empty log and its epoch record, and refuses where either exists.
module Obrys.Store.Sqlite.Restore

open System
open System.Globalization
open System.IO
open Microsoft.Data.Sqlite
open Obrys.Store.Log
open Obrys.Store.Sqlite.Settings
open Obrys.Store.Sqlite.SqliteLog
open Obrys.Store.Sqlite.EpochFile

/// Why a command refused, or a fault it met.
type CommandFailure =
    /// A path is not one the command takes.
    | InvalidPath of what: string * reason: string
    /// The log refused, for example since a file is already where create would make one, or the file is not Obrys's log.
    | LogRefused of OpenFailure
    /// Another process, a running deployment, holds the log, so a restore is refused (answer 53).
    | LogInUse
    /// A file is already where the backup would be written.
    | BackupExists of path: string
    /// The backup is missing, is not Obrys's log at this build's schema version, fails SQLite's check of its pages, or does not replay.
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

/// The position a backup holds, its epoch and its head, none for an empty log.
type Captured = { Epoch: Epoch; Head: Position option }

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

/// The statement that puts a backup in rollback journal mode, so it is one file.
[<Literal>]
let private SetRollbackJournal = "PRAGMA journal_mode = DELETE"

/// SQLite's check of every page, its answer `ok` when nothing is wrong.
[<Literal>]
let private QuickCheck = "PRAGMA quick_check"

/// The files SQLite keeps beside a database.
let private companions (path: string) : string list = [ path; path + "-wal"; path + "-shm"; path + "-journal" ]

/// The staging file a restore copies a backup to, beside the log.
let private stagingOf (log: string) : string = log + ".restoring"

/// Every file the commands manage for a log, its companions and its staging file with its companions, which a restore deletes.
let private logFiles (log: string) : string list = companions log @ companions (stagingOf log)

/// Every file the commands manage for an epoch record, the record and the pending file its write goes to first.
let private recordFiles (record: string) : string list = [ record; EpochFile.pending record ]

/// A path from configuration or from the operator, fully qualified, with no NUL. It is used as given and never joined with another value.
let private qualified (what: string) (path: string) : Result<string, CommandFailure> =
    if String.IsNullOrWhiteSpace path then Error(InvalidPath(what, "it is empty"))
    elif path.Contains '\000' then Error(InvalidPath(what, "it holds a NUL character"))
    elif not (Path.IsPathFullyQualified path) then Error(InvalidPath(what, sprintf "it is not fully qualified: %s" path))
    else Ok(Path.GetFullPath path)

/// Refuses a path that is one of the files given. Compared without case, so a file system that ignores case is covered.
let private apart (what: string) (path: string) (taken: string list) : Result<unit, CommandFailure> =

    match taken |> List.tryFind (fun other -> String.Equals(Path.GetFullPath other, path, StringComparison.OrdinalIgnoreCase)) with
    | Some other -> Error(InvalidPath(what, sprintf "it is %s, a file the log or another path of the command uses" other))
    | None -> Ok()

let private faultOf (e: exn) : CommandFailure = CommandFault(sprintf "%s: %s" (e.GetType().Name) e.Message)

/// Deletes the files of a database the command made. A file it did not make is never deleted.
let private remove (path: string) : unit =
    for file in companions path do
        try
            File.Delete file
        with
        | :? IOException
        | :? UnauthorizedAccessException -> ()

/// Claims a path for a new file, refusing one that exists, with no gap between the check and the create.
let private claim (path: string) (exists: string -> CommandFailure) : Result<unit, CommandFailure> =
    try
        use _ = new FileStream(path, FileMode.CreateNew, FileAccess.Write)
        Ok()
    with
    | :? IOException when File.Exists path -> Error(exists path)
    | :? IOException as e -> Error(faultOf e)
    | :? UnauthorizedAccessException as e -> Error(faultOf e)

/// A connection to a file that holds no log of a deployment, a backup or a staging file, opened with no pool so disposal releases it.
let private plain (path: string) (mode: SqliteOpenMode) : SqliteConnection =
    let builder = SqliteConnectionStringBuilder()
    builder.DataSource <- path
    builder.Mode <- mode
    builder.Cache <- SqliteCacheMode.Private
    builder.Pooling <- false
    new SqliteConnection(builder.ToString())

/// The position a connection's log holds, after it is checked as Obrys's log.
let private captured (connection: SqliteConnection) : Result<Captured, string> =
    match checkLog connection with
    | Error failure -> Error(sprintf "%A" failure)
    | Ok() ->
        match readEpoch connection None, readHead connection None with
        | Ok epoch, Ok head -> Ok { Epoch = epoch; Head = head }
        | Error failure, _
        | _, Error failure -> Error(sprintf "%A" failure)

/// The text of a time as the record of an epoch holds it, UTC to the tick.
let private timeText (time: DateTimeOffset) : string =
    time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture)

// ---------------------------------------------------------------------------------------------- create

/// The create command. Makes a new, empty log at the configured path in epoch 1, and the epoch record at its configured path saying epoch 1 is begun. A file at either path is refused, and nothing is made. The time is the one the operator's host supplied, written in the record of epoch 1.
let create (options: Options) (recordPath: string) (time: DateTimeOffset) : Result<unit, CommandFailure> =
    validate options
    |> Result.mapError LogRefused
    |> Result.bind (fun options ->
        qualified "the epoch record" recordPath
        |> Result.bind (fun recordPath ->
            apart "the epoch record" recordPath (logFiles options.Path)
            |> Result.bind (fun () -> apart "the log" options.Path (recordFiles recordPath))
            |> Result.bind (fun () ->
                if File.Exists recordPath then
                    Error(RecordExists recordPath)
                else
                    match LogText.create "record" (sprintf "{\"createdAt\":\"%s\",\"kind\":\"create\"}" (timeText time)) with
                    | Error failure -> Error(CommandFault(sprintf "%A" failure))
                    | Ok text ->
                        SqliteLog.create options text
                        |> Result.mapError LogRefused
                        |> Result.bind (fun () ->
                            match EpochFile.write recordPath false { Epoch = Epoch.first; State = Begun } with
                            | Ok() -> Ok()
                            | Error reason ->
                                // The log was made above by this command, so it is removed with the record that failed.
                                remove options.Path
                                if File.Exists recordPath then Error(RecordExists recordPath) else Error(CommandFault reason)))))

// ---------------------------------------------------------------------------------------------- backup

/// The backup command. Copies the open log through SQLite's backup interface to a new file at the destination, on the connection that holds the log and under the log's lock, so it takes the log between two appends. The copy is put in rollback journal mode, checked as Obrys's log, and its position given. A file at the destination is refused. A copy that fails is removed.
let backup (log: ILog) (destination: string) : Result<Captured, CommandFailure> =
    match log with
    | :? SqliteLog as sqlite ->
        qualified "the backup" destination
        |> Result.bind (fun destination ->
            sqlite.Run(fun connection -> Ok connection.DataSource)
            |> Result.mapError (fun failure -> CommandFault(sprintf "%A" failure))
            |> Result.bind (fun source -> apart "the backup" destination (logFiles source))
            |> Result.bind (fun () -> claim destination BackupExists)
            |> Result.bind (fun () ->
                let copied =
                    sqlite.Run(fun connection ->
                        use target = plain destination SqliteOpenMode.ReadWrite
                        target.Open()
                        connection.BackupDatabase target
                        execute target None SetRollbackJournal

                        match scalarText target "PRAGMA journal_mode" with
                        | "delete" -> captured target |> Result.mapError (fun reason -> Fault(sprintf "the copy is not a log: %s" reason))
                        | other -> Error(Fault(sprintf "the copy's journal mode read back as %s, not delete" other)))

                match copied with
                | Ok position -> Ok position
                | Error failure ->
                    remove destination
                    Error(CommandFault(sprintf "%A" failure))))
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
                remove options.Path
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

/// The backup, copied to the staging file and opened there, checked by SQLite's check of its pages, as Obrys's log at this build's schema version, and then by the check of a replay given, which reads the staging log and writes nothing. The backup itself is only read, by the copy. The staging log is the caller's to dispose.
let private stage (options: Options) (staging: string) (backupPath: string) (replays: ILog -> Result<unit, string>) : Result<SqliteLog * SqliteConnection * Captured, CommandFailure> =
    if not (File.Exists backupPath) then
        Error(BackupRefused(sprintf "no file is at %s" backupPath))
    elif File.Exists(backupPath + "-wal") then
        Error(BackupRefused "a write-ahead file is beside it, so it was copied while a deployment held the log, and its last commits may be in that file and not in the copy")
    else
        // The staging file is the command's own, named from the configured path, so one a failed restore left is removed.
        remove staging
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
                match captured connection with
                | Ok position ->
                    match replays staged with
                    | Ok() -> Ok(staged, connection, position)
                    | Error reason -> refuse (sprintf "it does not replay, %s" reason)
                | Error reason -> refuse reason
            | found -> refuse (sprintf "SQLite's check of its pages found %s" found))

/// The restore with the log's file held with the locking given. A deployment's is exclusive. The store's tests restore with the file shared, to show a dataset opened before a restore refuses to write after it.
let internal restoreHolding (locking: Locking) (options: Options) (recordPath: string) (backupPath: string) (replays: ILog -> Result<unit, string>) (time: DateTimeOffset) : Result<Restored, CommandFailure> =
    validate options
    |> Result.mapError LogRefused
    |> Result.bind (fun options ->
        let staging = stagingOf options.Path

        qualified "the epoch record" recordPath
        |> Result.bind (fun recordPath ->
            qualified "the backup" backupPath
            |> Result.bind (fun backupPath ->
                apart "the epoch record" recordPath (logFiles options.Path @ companions backupPath)
                |> Result.bind (fun () -> apart "the backup" backupPath (logFiles options.Path @ recordFiles recordPath))
                |> Result.bind (fun () -> apart "the log" options.Path (recordFiles recordPath))
                |> Result.map (fun () -> recordPath, backupPath)))
        |> Result.bind (fun (recordPath, backupPath) ->
            holdLog locking options
            |> Result.bind (fun (live, liveEpoch, madeHere) ->
                // Set once the copy over the log has committed, after which the log is the backup in its new epoch and is never removed.
                let copied = ref false

                let outcome =
                    try
                        try
                            stage options staging backupPath replays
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
                                    EpochFile.write recordPath true { Epoch = next; State = Allocated }
                                    |> Result.mapError CommandFault
                                    |> Result.bind (fun () ->
                                        LogText.create
                                            "record"
                                            (sprintf
                                                "{\"backup\":{\"epoch\":%d,\"head\":%d},\"kind\":\"restore\",\"restoredAt\":\"%s\"}"
                                                backup.Epoch.Value
                                                (backup.Head |> Option.map (fun p -> p.Sequence.Value) |> Option.defaultValue 0L)
                                                (timeText time))
                                        |> Result.bind (fun text -> (staged :> ILog).BeginEpoch(next, text))
                                        |> Result.mapError (fun failure -> CommandFault(sprintf "%A" failure)))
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
                        remove staging

                if Result.isError outcome && madeHere && not copied.Value then
                    remove options.Path

                outcome)))

/// The restore command. Puts the backup at the path given in place of the configured log and begins a new epoch, allocated from the epoch record and recorded there and in the log, at the sequence after the backup's head. Refused while a deployment holds the log, where the record is missing, malformed, behind the log or the backup, or ahead of the log, and where the backup is not Obrys's log, fails SQLite's check, or is refused by `replays`. `replays` is given the staged copy before the record is read or the log touched, and is the check opening a dataset applies, which this project does not know, so a refusal leaves the log, the record and the folder as they were. The time is the one the operator's host supplied, written in the record of the epoch.
let restore (options: Options) (recordPath: string) (backupPath: string) (replays: ILog -> Result<unit, string>) (time: DateTimeOffset) : Result<Restored, CommandFailure> =
    restoreHolding Exclusive options recordPath backupPath replays time
