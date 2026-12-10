// SPDX-License-Identifier: MPL-2.0
/// The log of changes over SQLite, through Microsoft.Data.Sqlite and plain ADO.NET (OB-KDR-008, answers 30, 37, 42, 53 and 54).
///
/// One connection holds the file, in exclusive locking mode, so a second process is refused at open. The log serialises every call on that connection with a lock of its own, since a connection is not safe for two threads. An append is one immediate transaction that reads the epoch and the head, compares them with what the writer expects, and inserts the row at the next sequence, so a lost race is refused and changes nothing. Each size is checked against its cap before any parameter is bound, and each row read is checked again, its sizes before its bytes.
module Obrys.Store.Sqlite.SqliteLog

open System
open System.IO
open System.Runtime.InteropServices
open Microsoft.Data.Sqlite
open Obrys.Store.Log
open Obrys.Store.Sqlite.Settings

/// Why a log could not be created or opened.
type OpenFailure =
    /// The options are not ones the log takes.
    | InvalidOptions of reason: string
    /// No file is at the path. Creating one is a command of its own, so a wrong path never starts an empty log (answer 55).
    | FileMissing of path: string
    /// A file is already at the path, so the create command refuses.
    | FileExists of path: string
    /// The file is not Obrys's log.
    | NotALog of reason: string
    /// The file's schema is at another version than this build's. A migration is an operator's command.
    | SchemaVersion of found: int64 * expected: int64
    /// A setting read back otherwise than it was set, named with the value expected and the value read.
    | SettingRefused of name: string * expected: string * actual: string
    /// Another process holds the file (answer 53).
    | HeldByAnotherProcess
    /// The database failed.
    | OpenFault of reason: string

/// Where the log is and how it behaves. The path names a file on local storage, since a network share may not honour the file's lock (answer 53).
type Options =
    { Path: string
      Caps: Caps
      /// How long an operation waits for the file's lock before it gives up, 1 to 60 whole seconds.
      BusyTimeout: TimeSpan }

/// The SQLite error codes the log tells apart.
module private Codes =
    let busy = 5
    let locked = 6
    let uniqueness = 2067
    let primaryKey = 1555
    let notADatabase = 26

let internal validate (options: Options) : Result<Options, OpenFailure> =
    let seconds = options.BusyTimeout.TotalSeconds

    if String.IsNullOrWhiteSpace options.Path then
        Error(InvalidOptions "the path is empty")
    elif options.Path.Contains '\000' then
        Error(InvalidOptions "the path holds a NUL character")
    elif not (Path.IsPathFullyQualified options.Path) then
        Error(InvalidOptions(sprintf "the path is not fully qualified: %s" options.Path))
    elif seconds < 1.0 || seconds > 60.0 || seconds <> Math.Floor seconds then
        Error(InvalidOptions(sprintf "the busy timeout is 1 to 60 whole seconds, and %O is not" options.BusyTimeout))
    else
        Ok options

/// The connection string, built by the driver's own builder so a path is a path and never a keyword.
let internal connectionString (options: Options) : string =
    let builder = SqliteConnectionStringBuilder()
    builder.DataSource <- options.Path
    builder.Mode <- SqliteOpenMode.ReadWrite
    builder.Cache <- SqliteCacheMode.Private
    // A pooled connection would keep the file and its lock after disposal.
    builder.Pooling <- false
    builder.DefaultTimeout <- int options.BusyTimeout.TotalSeconds
    builder.ToString()

let internal command (connection: SqliteConnection) (transaction: SqliteTransaction option) (text: string) : SqliteCommand =
    let command = connection.CreateCommand()
    command.CommandText <- text
    transaction |> Option.iter (fun t -> command.Transaction <- t)
    command

let internal parameter (command: SqliteCommand) (name: string) (kind: SqliteType) (value: objnull) : unit =
    command.Parameters.Add(name, kind).Value <- value

let internal scalarText (connection: SqliteConnection) (text: string) : string =
    use command = command connection None text

    match command.ExecuteScalar() with
    | null -> ""
    | value -> string value

let internal execute (connection: SqliteConnection) (transaction: SqliteTransaction option) (text: string) : unit =
    use command = command connection transaction text
    command.ExecuteNonQuery() |> ignore

let internal isBusy (e: SqliteException) = e.SqliteErrorCode = Codes.busy || e.SqliteErrorCode = Codes.locked

/// Opens a connection to an existing file, sets each setting and reads every setting back. In exclusive locking mode the reads take the file's lock and hold it.
let internal connect (options: Options) (wanted: Setting list) : Result<SqliteConnection, OpenFailure> =
    // A connection of the boundary with ADO.NET, which is imperative by design. It is disposed on every path that does not return it.
    let connection = new SqliteConnection(connectionString options)

    let refuse (failure: OpenFailure) =
        connection.Dispose()
        Error failure

    try
        connection.Open()
        wanted |> List.iter (fun setting -> setting.Set |> Option.iter (execute connection None))
        let read = wanted |> List.map (fun setting -> setting.Name, scalarText connection setting.Read) |> Map.ofList

        match differences wanted read with
        | [] -> Ok connection
        | (name, expected, actual) :: _ -> refuse (SettingRefused(name, expected, actual))
    with
    | :? SqliteException as e when isBusy e -> refuse HeldByAnotherProcess
    | :? SqliteException as e when e.SqliteErrorCode = Codes.notADatabase -> refuse (NotALog "the file is not a SQLite database")
    | :? SqliteException as e -> refuse (OpenFault e.Message)

let internal readEpoch (connection: SqliteConnection) (transaction: SqliteTransaction option) : Result<Epoch, LogFailure> =
    use command = command connection transaction Schema.SelectEpoch

    match command.ExecuteScalar() with
    | :? int64 as value -> Epoch.create value |> Result.mapError (fun _ -> Fault(sprintf "the log's epoch is %d, which is not an epoch" value))
    | _ -> Error(Fault "the log has no epoch")

let internal readHead (connection: SqliteConnection) (transaction: SqliteTransaction option) : Result<Position option, LogFailure> =
    use command = command connection transaction Schema.SelectHead
    use reader = command.ExecuteReader()

    if reader.Read() then
        match Epoch.create (reader.GetInt64 0), Sequence.create (reader.GetInt64 1) with
        | Ok epoch, Ok sequence -> Ok(Some { Epoch = epoch; Sequence = sequence })
        | _ -> Error(RowMalformed(reader.GetInt64 1, "the head's position is not positive"))
    else
        Ok None

let private sequenceOf (position: Position option) : int64 option = position |> Option.map (fun p -> p.Sequence.Value)

/// The array behind a patch's bytes, with no copy where the bytes are a whole array, as they are when the patch was made.
let private arrayOf (bytes: ReadOnlyMemory<byte>) : byte array =
    match MemoryMarshal.TryGetArray bytes with
    | true, segment when segment.Offset = 0 ->
        match segment.Array with
        | null -> bytes.ToArray()
        | array when segment.Count = array.Length -> array
        | _ -> bytes.ToArray()
    | _ -> bytes.ToArray()

/// Checks the file is Obrys's log at this build's schema version.
let internal checkLog (connection: SqliteConnection) : Result<unit, OpenFailure> =
    try
        let identifier = scalarText connection applicationId.Read

        if identifier <> applicationId.Expected then
            Error(NotALog(sprintf "its application identifier is %s, not Obrys's log's %s" identifier applicationId.Expected))
        else
            use command = command connection None Schema.SelectDataset
            use reader = command.ExecuteReader()

            if not (reader.Read()) then
                Error(NotALog "it has no dataset row")
            elif reader.IsDBNull 0 || reader.GetString 0 <> Schema.Application then
                Error(NotALog "its dataset row does not name Obrys's log")
            elif reader.GetInt64 1 <> Schema.Version then
                Error(SchemaVersion(reader.GetInt64 1, Schema.Version))
            else
                Ok()
    with :? SqliteException as e ->
        Error(OpenFault e.Message)

/// The position a connection's log holds, after it is checked as Obrys's log.
let internal capturedBy (connection: SqliteConnection) : Result<Captured, string> =
    match checkLog connection with
    | Error failure -> Error(sprintf "%A" failure)
    | Ok() ->
        match readEpoch connection None, readHead connection None with
        | Ok epoch, Ok head -> Ok({ Epoch = epoch; Head = head }: Captured)
        | Error failure, _
        | _, Error failure -> Error(sprintf "%A" failure)

// ---------------------------------------------------------------------------------------------- the files of the operator's commands

/// The files SQLite keeps beside a database.
let internal companions (path: string) : string list = [ path; path + "-wal"; path + "-shm"; path + "-journal" ]

/// Why a path from configuration or from the operator is not one a command takes, if it is not. A path is used fully qualified as given, and never joined with another value.
let internal pathRefusal (path: string) : string option =
    if String.IsNullOrWhiteSpace path then Some "it is empty"
    elif path.Contains '\000' then Some "it holds a NUL character"
    elif not (Path.IsPathFullyQualified path) then Some(sprintf "it is not fully qualified: %s" path)
    else None

/// Why a path is refused as one of the other paths' files or their companions, if it is. Compared without case, so a file system that ignores case is covered.
let internal sharedRefusal (path: string) (others: string list) : string option =
    others
    |> List.collect companions
    |> List.tryFind (fun other -> String.Equals(Path.GetFullPath other, path, StringComparison.OrdinalIgnoreCase))
    |> Option.map (sprintf "it is %s, a file the log or another path of the command uses")

/// Deletes the files of a database a command made. A file it did not make is never deleted.
let internal removeMade (path: string) : unit =
    for file in companions path do
        try
            File.Delete file
        with
        | :? IOException
        | :? UnauthorizedAccessException -> ()

/// Why a command could not claim a path for a new file.
type internal ClaimFailure =
    /// A file is already at the path.
    | Taken
    /// The file system failed, for this reason.
    | ClaimFault of reason: string

/// Claims a path for a new file, refusing one that exists, with no gap between the check and the create.
let internal claimPath (path: string) : Result<unit, ClaimFailure> =
    let fault (e: exn) = Error(ClaimFault(sprintf "%s: %s" (e.GetType().Name) e.Message))

    try
        use _ = new FileStream(path, FileMode.CreateNew, FileAccess.Write)
        Ok()
    with
    | :? IOException when File.Exists path -> Error Taken
    | :? IOException as e -> fault e
    | :? UnauthorizedAccessException as e -> fault e

/// A connection to a file that holds no log of a deployment, a backup or a staging file, opened with no pool so disposal releases it.
let internal plainConnection (path: string) (mode: SqliteOpenMode) : SqliteConnection =
    let builder = SqliteConnectionStringBuilder()
    builder.DataSource <- path
    builder.Mode <- mode
    builder.Cache <- SqliteCacheMode.Private
    builder.Pooling <- false
    new SqliteConnection(builder.ToString())

/// The statement that puts a backup in rollback journal mode, so it is one file.
[<Literal>]
let private SetRollbackJournal = "PRAGMA journal_mode = DELETE"

/// The log over one open connection.
[<Sealed>]
type internal SqliteLog(connection: SqliteConnection, caps: Caps) =
    // One lock serialises every use of the connection, which is not safe for two threads. Mutation of the boundary with ADO.NET, contained here.
    let gate = obj ()
    let mutable closed = false

    /// Runs an operation on the connection under the lock, with a database failure as a fault and a disposed log as a refusal.
    let withConnection (operation: SqliteConnection -> Result<'a, LogFailure>) : Result<'a, LogFailure> =
        lock gate (fun () ->
            if closed then
                Error Closed
            else
                try
                    operation connection
                with :? SqliteException as e ->
                    Error(Fault e.Message))

    /// The next row after a sequence up to a last one, its shape and sizes read and checked before its bytes.
    let nextRow (after: int64) (last: int64) (previousEpoch: int64) : Result<Row option, LogFailure> =
        withConnection (fun connection ->
            let shape =
                use command = command connection None Schema.SelectNextShape
                parameter command "$after" SqliteType.Integer (box after)
                parameter command "$last" SqliteType.Integer (box last)
                use reader = command.ExecuteReader()

                if reader.Read() then
                    let sequence = reader.GetInt64 1
                    let malformed reason = Error(RowMalformed(sequence, reason))

                    if reader.IsDBNull 0 || reader.IsDBNull 2 || reader.IsDBNull 3 || reader.IsDBNull 4 then
                        malformed "a column is empty"
                    else
                        let epoch = reader.GetInt64 0
                        let metadataSize = reader.GetInt64 2
                        let patchSize = reader.GetInt64 3

                        if sequence <= after then malformed (sprintf "it follows %d out of order" after)
                        elif epoch < previousEpoch then malformed (sprintf "its epoch %d is before the epoch %d of an earlier row" epoch previousEpoch)
                        elif metadataSize > int64 caps.Metadata then Error(TooLarge(Field.Metadata, metadataSize, int64 caps.Metadata))
                        elif patchSize > int64 caps.Patch then Error(TooLarge(Field.Patch, patchSize, int64 caps.Patch))
                        else
                            match Epoch.create epoch, Sequence.create sequence, PatchDigest.create (reader.GetString 4) with
                            | Ok epoch, Ok sequence, Ok digest -> Ok(Some({ Epoch = epoch; Sequence = sequence }, digest, patchSize))
                            | Error(Malformed(field, reason)), _, _
                            | _, Error(Malformed(field, reason)), _
                            | _, _, Error(Malformed(field, reason)) -> malformed (sprintf "%s: %s" field reason)
                            | _ -> malformed "its shape is not the log's"
                else
                    Ok None

            match shape with
            | Error failure -> Error failure
            | Ok None -> Ok None
            | Ok(Some(position, digest, patchSize)) ->
                use command = command connection None Schema.SelectContent
                parameter command "$sequence" SqliteType.Integer (box position.Sequence.Value)
                use reader = command.ExecuteReader()
                let malformed reason = Error(RowMalformed(position.Sequence.Value, reason))

                if not (reader.Read()) then
                    malformed "it was not found by its sequence"
                else
                    let bytes = reader.GetFieldValue<byte array> 1

                    if int64 bytes.Length <> patchSize then
                        malformed "its patch changed while it was read"
                    else
                        match LogText.create "metadata" (reader.GetString 0), CompressedPatch.Create(ReadOnlySpan bytes) with
                        | Ok metadata, Ok patch -> Ok(Some { Position = position; Entry = { Metadata = metadata; Patch = patch; Digest = digest } })
                        | Error(Malformed(field, reason)), _
                        | _, Error(Malformed(field, reason)) -> malformed (sprintf "%s: %s" field reason)
                        | _ -> malformed "its content is not the log's")

    /// The backup (OB-3c5, item T14 of the review of 2026-12-08). Copies the log through SQLite's backup interface to a new file at the destination, on this connection and under the log's lock, so it takes the log between two appends and an append waits for it. The copy is put in rollback journal mode, checked as Obrys's log, and its position given. A file at the destination is refused and left as it was. A copy that fails is removed.
    let backupTo (destination: string) : Result<Captured, BackupFailure> =
        match pathRefusal destination with
        | Some reason -> Error(DestinationRefused reason)
        | None ->
            let destination = Path.GetFullPath destination

            match withConnection (fun connection -> Ok connection.DataSource) with
            | Error failure -> Error(BackupLogFailed failure)
            | Ok source ->
                match sharedRefusal destination [ source ] with
                | Some reason -> Error(DestinationRefused reason)
                | None ->
                    match claimPath destination with
                    | Error Taken -> Error(DestinationExists destination)
                    | Error(ClaimFault reason) -> Error(BackupLogFailed(Fault reason))
                    | Ok() ->
                        let copied =
                            withConnection (fun connection ->
                                use target = plainConnection destination SqliteOpenMode.ReadWrite
                                target.Open()
                                connection.BackupDatabase target
                                execute target None SetRollbackJournal

                                match scalarText target "PRAGMA journal_mode" with
                                | "delete" -> capturedBy target |> Result.mapError (fun reason -> Fault(sprintf "the copy is not a log: %s" reason))
                                | other -> Error(Fault(sprintf "the copy's journal mode read back as %s, not delete" other)))

                        match copied with
                        | Ok position -> Ok position
                        | Error failure ->
                            removeMade destination
                            Error(BackupLogFailed failure)

    member _.NativeVersion() : Result<string, LogFailure> = withConnection (fun connection -> Ok(scalarText connection Schema.SelectNativeVersion))

    member _.Dispose() =
        lock gate (fun () ->
            if not closed then
                closed <- true
                connection.Dispose())

    interface ILog with
        member _.Caps = caps

        member _.Head() = withConnection (fun connection -> readHead connection None)

        member _.Epoch() = withConnection (fun connection -> readEpoch connection None)

        member _.Append(expected, entry) =
            let expectedHead = expected.Head |> Option.map (fun s -> s.Value)

            match Entry.checkCaps caps entry with
            | Error failure -> Error failure
            | Ok entry ->
                withConnection (fun connection ->
                    // An immediate transaction takes the write lock at its start, so the read of the head and the insert are one write.
                    use transaction = connection.BeginTransaction(deferred = false)
                    let inside = Some transaction
                    // Set when the insert finds a row at its sequence or position, a lost race the guard did not see.
                    let mutable lost = false

                    let inserted =
                        readEpoch connection inside
                        |> Result.bind (fun epoch ->
                            readHead connection inside
                            |> Result.bind (fun head ->
                                if epoch <> expected.Epoch then
                                    Error(EpochMoved(expected.Epoch.Value, epoch.Value))
                                elif sequenceOf head <> expectedHead then
                                    Error(HeadMoved(expectedHead, sequenceOf head))
                                else
                                    let next =
                                        match head with
                                        | None -> Sequence.first
                                        | Some position -> position.Sequence.Next

                                    use insert = command connection inside Schema.InsertEntry
                                    parameter insert "$epoch" SqliteType.Integer (box epoch.Value)
                                    parameter insert "$sequence" SqliteType.Integer (box next.Value)
                                    parameter insert "$metadata" SqliteType.Text (box entry.Metadata.Text)
                                    parameter insert "$patch" SqliteType.Blob (box (arrayOf entry.Patch.Bytes))
                                    parameter insert "$digest" SqliteType.Text (box entry.Digest.Hex)

                                    try
                                        insert.ExecuteNonQuery() |> ignore
                                        Ok { Epoch = epoch; Sequence = next }
                                    with :? SqliteException as e when e.SqliteExtendedErrorCode = Codes.uniqueness || e.SqliteExtendedErrorCode = Codes.primaryKey ->
                                        lost <- true
                                        Error(Fault e.Message)))

                    match inserted with
                    | Ok position ->
                        transaction.Commit()
                        Ok position
                    | Error failure ->
                        transaction.Rollback()

                        if lost then
                            readHead connection None |> Result.bind (fun head -> Error(HeadMoved(expectedHead, sequenceOf head)))
                        else
                            Error failure)

        member _.ReadFrom(first) =
            withConnection (fun connection -> readHead connection None)
            |> Result.map (fun head ->
                let last = sequenceOf head |> Option.defaultValue 0L
                // The cursor's place, mutated by each call of Next. It holds no row and no statement between calls.
                let mutable after = first.Value - 1L
                let mutable previousEpoch = 1L
                let mutable ended = false

                { new IRowCursor with
                    member _.Next() =
                        if ended then
                            Ok None
                        else
                            match nextRow after last previousEpoch with
                            | Ok(Some row) ->
                                after <- row.Position.Sequence.Value
                                previousEpoch <- row.Position.Epoch.Value
                                Ok(Some row)
                            | Ok None ->
                                ended <- true
                                Ok None
                            | Error failure -> Error failure

                    member _.Dispose() = ended <- true })

        member _.BeginEpoch(epoch, record) =
            if record.Size > int64 caps.Metadata then
                Error(TooLarge(EpochRecord, record.Size, int64 caps.Metadata))
            else
                withConnection (fun connection ->
                    use transaction = connection.BeginTransaction(deferred = false)
                    let inside = Some transaction

                    let begun =
                        readEpoch connection inside
                        |> Result.bind (fun current ->
                            if epoch.Value <= current.Value then
                                Error(EpochNotAfter(epoch.Value, current.Value))
                            else
                                readHead connection inside
                                |> Result.map (fun head ->
                                    let began = (sequenceOf head |> Option.defaultValue 0L) + 1L
                                    use insert = command connection inside Schema.InsertEpoch
                                    parameter insert "$epoch" SqliteType.Integer (box epoch.Value)
                                    parameter insert "$began" SqliteType.Integer (box began)
                                    parameter insert "$record" SqliteType.Text (box record.Text)
                                    insert.ExecuteNonQuery() |> ignore
                                    use update = command connection inside Schema.UpdateEpoch
                                    parameter update "$epoch" SqliteType.Integer (box epoch.Value)
                                    update.ExecuteNonQuery() |> ignore))

                    match begun with
                    | Ok() ->
                        transaction.Commit()
                        Ok()
                    | Error failure ->
                        transaction.Rollback()
                        Error failure)

        member this.Dispose() = this.Dispose()

    interface ILogBackup with
        member _.Backup(destination) = backupTo destination

/// Opens a log expecting the settings given to read back as they say. The tests give a setting a value it cannot read back as, to show the open refuses it.
let internal openExpecting (wanted: Setting list) (options: Options) : Result<ILog, OpenFailure> =
    validate options
    |> Result.bind (fun options ->
        if not (File.Exists options.Path) then
            Error(FileMissing options.Path)
        else
            connect options wanted
            |> Result.bind (fun connection ->
                match checkLog connection with
                | Ok() -> Ok(new SqliteLog(connection, options.Caps) :> ILog)
                | Error failure ->
                    connection.Dispose()
                    Error failure))

/// Opens the log at the path, holding the file exclusively. A missing file, a file that is not Obrys's log, another schema version, a setting that reads back otherwise and a file another process holds are each refused.
let openFile (options: Options) : Result<ILog, OpenFailure> = openExpecting (settings Exclusive) options

/// Opens the log with the file shared, for the tests that race two connections or two processes at the guard. No deployment opens a log this way (answer 53).
let internal openShared (options: Options) : Result<ILog, OpenFailure> = openExpecting (settings Shared) options

/// The create command. Makes a new log at the path, empty, in epoch 1 with the record given, and closes it. A file already at the path is refused, and a log half made is removed.
let create (options: Options) (record: LogText) : Result<unit, OpenFailure> =
    validate options
    |> Result.bind (fun options ->
        if record.Size > int64 options.Caps.Metadata then
            Error(InvalidOptions(sprintf "the epoch's record is %d bytes, over its cap of %d" record.Size options.Caps.Metadata))
        else
            let made =
                try
                    // CreateNew refuses a file that exists, with no gap between the check and the create.
                    use _ = new FileStream(options.Path, FileMode.CreateNew, FileAccess.Write)
                    Ok()
                with
                | :? IOException when File.Exists options.Path -> Error(FileExists options.Path)
                | :? IOException as e -> Error(OpenFault e.Message)
                | :? UnauthorizedAccessException as e -> Error(OpenFault e.Message)

            made
            |> Result.bind (fun () ->
                let result =
                    connect options (settings Exclusive)
                    |> Result.bind (fun connection ->
                        use connection = connection

                        try
                            use transaction = connection.BeginTransaction(deferred = false)
                            let inside = Some transaction
                            Schema.create |> List.iter (execute connection inside)
                            execute connection inside Schema.SetApplicationId

                            (use insert = command connection inside Schema.InsertFirstEpoch
                             parameter insert "$record" SqliteType.Text (box record.Text)
                             insert.ExecuteNonQuery() |> ignore)

                            (use insert = command connection inside Schema.InsertDataset
                             parameter insert "$application" SqliteType.Text (box Schema.Application)
                             parameter insert "$version" SqliteType.Integer (box Schema.Version)
                             insert.ExecuteNonQuery() |> ignore)

                            transaction.Commit()
                            checkLog connection
                        with :? SqliteException as e ->
                            Error(OpenFault e.Message))

                match result with
                | Ok() -> Ok()
                | Error failure ->
                    // The file is ours, made above, so a log half made does not block the next attempt.
                    for suffix in [ ""; "-wal"; "-shm" ] do
                        File.Delete(options.Path + suffix)

                    Error failure))

/// The version of the native SQLite library the driver loaded, as SQLite reports it. The tests pin it (answer 29).
let nativeVersion (log: ILog) : Result<string, LogFailure> =
    match log with
    | :? SqliteLog as sqlite -> sqlite.NativeVersion()
    | _ -> Error(Malformed("log", "it is not a SQLite log"))
