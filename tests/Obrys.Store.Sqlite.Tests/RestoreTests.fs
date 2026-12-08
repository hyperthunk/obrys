// SPDX-License-Identifier: MPL-2.0
/// The operator's commands on the log, create, backup and restore (OB-KDR-008, answers 9, 53, 54 and 55, the OB-3c sketch's section 2). A restore begins a new epoch, allocated from the epoch record outside the database and recorded there and in the log, at the sequence after the backup's head. A second restore of one backup gets a further epoch. A restore is refused while another process holds the log, and where the record is missing, malformed, behind or ahead.
module Obrys.Store.Sqlite.Tests.RestoreTests

open System
open System.IO
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store.Log
open Obrys.Store.Sqlite
open Obrys.Store.Sqlite.EpochFile
open Obrys.Store.Sqlite.Restore
open Obrys.Store.Sqlite.Tests.Generators
open Obrys.Store.Sqlite.Tests.Support

/// A fixed instant, so no test reads the clock.
let private time = DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero)

/// A log and its epoch record, made by the create command in the folder, and the record's path.
let private created (folder: TempFolder) : string * string =
    let path = folder.File "log.db"
    let recordPath = folder.File "log.epochs"
    Restore.create (options path smallCaps) recordPath time |> ok "create"
    path, recordPath

let private openAt (path: string) : ILog = SqliteLog.openFile (options path smallCaps) |> ok "open"

let private appendMany (log: ILog) (count: int) : unit =
    for _ in 1..count do
        let expected = expectAt log
        let n = (expected.Head |> Option.map (fun s -> s.Value) |> Option.defaultValue 0L) + 1L
        log.Append(expected, entry n) |> ok "an append" |> ignore

let private positions (log: ILog) : (int64 * int64) list =
    readAll log Sequence.first |> ok "the read" |> List.map (fun row -> row.Position.Epoch.Value, row.Position.Sequence.Value)

let private epochOf (log: ILog) : int64 = (log.Epoch() |> ok "the epoch").Value

let private recordAt (path: string) : EpochRecord = EpochFile.read path |> ok "the record"

let private recordOf (epoch: int64) (state: EpochState) : EpochRecord = { Epoch = Epoch.create epoch |> ok "the epoch"; State = state }

/// The epochs a closed log's file records, each with the sequence it began at.
let private epochTable (path: string) : string =
    scalar path "SELECT group_concat(epoch || ':' || began_at, ',') FROM (SELECT epoch, began_at FROM log_epoch ORDER BY epoch)"

/// The check of a replay that accepts every log. This project does not know the store's replay, which the application gives the restore, and these tests' entries are not patches. The tests of a check that refuses are below.
let private anyLog (_: ILog) : Result<unit, string> = Ok()

let private restoreWith (replays: ILog -> Result<unit, string>) (path: string) (recordPath: string) (backupPath: string) : Result<Restored, CommandFailure> =
    Restore.restore (options path smallCaps) recordPath backupPath replays time

let private restoreAt (path: string) (recordPath: string) (backupPath: string) : Result<Restored, CommandFailure> = restoreWith anyLog path recordPath backupPath

/// The files of a folder by name, so a test sees a staging or pending file left behind.
let private filesIn (path: string) : string list =
    Directory.GetFiles(Path.GetDirectoryName path |> Option.ofObj |> Option.defaultValue "") |> Array.choose (Path.GetFileName >> Option.ofObj) |> Array.sort |> List.ofArray

// ---------------------------------------------------------------------------------------------- the model

/// A command of the operator's or a deployment's.
type Command =
    | Append of count: int
    | Backup
    /// Restores the backup at this index among those taken, modulo their number.
    | RestoreBackup of index: int
    /// Loses the log's file, then restores the backup at this index, so the restore has only the record and the backup to allocate from.
    | RestoreLost of index: int

/// What the log and its record should hold.
type private Model =
    { Rows: (int64 * int64) list
      Epoch: int64
      Recorded: int64
      Epochs: (int64 * int64) list
      Backups: ((int64 * int64) list * int64 * (int64 * int64) list) list }

let private commandGen: Gen<Command> =
    Gen.frequency [ 3, Gen.choose (1, 3) |> Gen.map Append; 2, Gen.constant Backup; 2, Gen.choose (0, 9) |> Gen.map RestoreBackup; 1, Gen.choose (0, 9) |> Gen.map RestoreLost ]

let private commandsArb: Arbitrary<Command list> =
    Arb.fromGenShrink (
        Gen.sized (fun size -> Gen.choose (1, max 1 (min 16 size)) |> Gen.bind (fun n -> Gen.listOfLength n commandGen)),
        fun commands -> seq { for i in 0 .. List.length commands - 1 -> List.removeAt i commands }
    )

/// Runs the commands against a log and its model, comparing after each, and gives the log's file and the model's rows at the end.
let private agrees (commands: Command list) : bool =
    use folder = new TempFolder()
    let path, recordPath = created folder
    // The open log and the backups taken, replaced as the commands run. Test code whose shape the fold fixes.
    let log = ref (openAt path)
    let backups: string list ref = ref []

    let start = { Rows = []; Epoch = 1L; Recorded = 1L; Epochs = [ 1L, 1L ]; Backups = [] }

    let step (model: Model) (command: Command) : Model =
        match command with
        | Append count ->
            appendMany log.Value count
            let last = model.Rows |> List.tryLast |> Option.map snd |> Option.defaultValue 0L
            { model with Rows = model.Rows @ [ for s in last + 1L .. last + int64 count -> model.Epoch, s ] }
        | Backup ->
            let destination = folder.File(sprintf "backup-%d.db" (List.length backups.Value))
            let captured = Restore.backup log.Value destination |> ok "the backup"
            Expect.equal captured.Epoch.Value model.Epoch "The backup holds the log's epoch."
            Expect.equal (captured.Head |> Option.map (fun p -> p.Epoch.Value, p.Sequence.Value)) (List.tryLast model.Rows) "The backup holds the log's head."
            backups.Value <- backups.Value @ [ destination ]
            { model with Backups = model.Backups @ [ model.Rows, model.Epoch, model.Epochs ] }
        | RestoreBackup _
        | RestoreLost _ when List.isEmpty backups.Value -> model
        | RestoreBackup index
        | RestoreLost index ->
            let chosen = index % List.length backups.Value
            let rows, _, epochs = model.Backups[chosen]
            log.Value.Dispose()

            match command with
            | RestoreLost _ -> File.Delete path
            | _ -> ()

            let restored = restoreAt path recordPath backups.Value[chosen] |> ok "the restore"
            let next = model.Recorded + 1L
            let began = (rows |> List.tryLast |> Option.map snd |> Option.defaultValue 0L) + 1L
            Expect.equal restored.Epoch.Value next "The restore begins the epoch after the record's."
            Expect.equal restored.BeganAt.Value began "The sequence continues after the backup's head."
            Expect.equal (epochTable path) (epochs @ [ next, began ] |> List.map (fun (e, b) -> sprintf "%d:%d" e b) |> String.concat ",") "The log records each epoch of its history and the new one at the sequence it began."
            log.Value <- openAt path
            { model with Rows = rows; Epoch = next; Recorded = next; Epochs = epochs @ [ next, began ] }

    let final =
        commands
        |> List.fold
            (fun model command ->
                let after = step model command
                Expect.equal (positions log.Value) after.Rows (sprintf "The log's rows after %A." command)
                Expect.equal (epochOf log.Value) after.Epoch (sprintf "The log's epoch after %A." command)
                Expect.equal (recordAt recordPath) (recordOf after.Recorded Begun) (sprintf "The epoch record after %A." command)
                after)
            start

    // The next append takes the current epoch at the next sequence, so the sequence continues across every restore.
    appendMany log.Value 1
    let last = final.Rows |> List.tryLast |> Option.map snd |> Option.defaultValue 0L
    Expect.equal (positions log.Value |> List.last) (final.Epoch, last + 1L) "An append after the commands is in the current epoch at the next sequence."
    log.Value.Dispose()
    true

// ---------------------------------------------------------------------------------------------- the tests

[<Tests>]
let tests =
    testList
        "Create, backup and restore"
        [ testPropertyWithConfig { propertyConfig with maxTest = 40 * scale; endSize = 16 } "the log, its epochs and its epoch record agree with a model of appends, backups and restores"
          <| Prop.forAll commandsArb agrees

          testCase "a second restore of one backup gets a further epoch, and each restore's record names the backup"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              let backupPath = folder.File "backup.db"

              (use log = openAt path
               appendMany log 4
               Restore.backup log backupPath |> ok "the backup" |> ignore
               appendMany log 2)

              let first = restoreAt path recordPath backupPath |> ok "the first restore"
              let second = restoreAt path recordPath backupPath |> ok "the second restore"
              Expect.equal (first.Epoch.Value, second.Epoch.Value) (2L, 3L) "Each restore of the one backup allocates an epoch of its own."
              Expect.equal (first.BeganAt.Value, second.BeganAt.Value) (5L, 5L) "Each begins after the backup's head."
              Expect.equal (epochTable path) "1:1,3:5" "The log holds the backup's epochs and the last restore's, and never epoch 2 beside 3."

              Expect.equal
                  (scalar path "SELECT record FROM log_epoch WHERE epoch = 3")
                  "{\"backup\":{\"epoch\":1,\"head\":4},\"kind\":\"restore\",\"restoredAt\":\"2026-12-07T09:00:00.0000000Z\"}"
                  "The record of the epoch names the backup's position and the time supplied."

              Expect.isFalse (File.Exists(path + ".restoring")) "No staging file is left."

              File.Delete path
              let third = restoreAt path recordPath backupPath |> ok "the third restore, with the log lost"
              Expect.equal third.Epoch.Value 4L "With the log lost, the record alone keeps the epoch from being allocated again."

          testCase "a restore is refused while a second process holds the log, and changes nothing"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              let backupPath = folder.File "backup.db"

              (use log = openAt path
               appendMany log 3
               Restore.backup log backupPath |> ok "the backup" |> ignore
               appendMany log 1)

              let before = File.ReadAllBytes recordPath

              (use holder = new Helper([ "hold"; path ])
               Expect.equal (holder.Greeting helperWait) "opened" "The second process holds the log."
               Expect.equal (restoreAt path recordPath backupPath |> Result.map ignore) (Error LogInUse) "The restore is refused while the log is held.")

              Expect.equal (File.ReadAllBytes recordPath) before "The record is unchanged."
              Expect.isFalse (File.Exists(path + ".restoring")) "No staging file is left."

              (use log = openAt path
               Expect.equal (positions log |> List.length, epochOf log) (4, 1L) "The log is as it was.")

              Expect.isOk (restoreAt path recordPath backupPath) "The restore runs once the other process has gone."

          testCase "a restore is refused while this process holds the log"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              let backupPath = folder.File "backup.db"
              use log = openAt path
              Restore.backup log backupPath |> ok "the backup" |> ignore
              Expect.equal (restoreAt path recordPath backupPath |> Result.map ignore) (Error LogInUse) "The restore is refused."

          testCase "each failure of the epoch record is refused with a reason, and changes neither the log nor the record"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              let backupPath = folder.File "backup.db"

              (use log = openAt path
               appendMany log 2
               Restore.backup log backupPath |> ok "the backup" |> ignore
               appendMany log 1)

              // Epoch 2, begun.
              restoreAt path recordPath backupPath |> ok "a restore to epoch 2" |> ignore
              let logBytes () = File.ReadAllBytes path

              let refusedWith (record: string option) (expected: CommandFailure -> bool) (what: string) =
                  match record with
                  | Some text -> File.WriteAllText(recordPath, text)
                  | None -> File.Delete recordPath

                  let before = logBytes ()
                  let recordBefore = if File.Exists recordPath then Some(File.ReadAllBytes recordPath) else None

                  match restoreAt path recordPath backupPath with
                  | Error failure when expected failure -> ()
                  | other -> failtestf "%s: the restore gave %A." what other

                  Expect.equal (logBytes ()) before (sprintf "%s: the log is unchanged." what)
                  Expect.equal (if File.Exists recordPath then Some(File.ReadAllBytes recordPath) else None) recordBefore (sprintf "%s: the record is unchanged." what)

              refusedWith None (fun f -> f = RecordMissing recordPath) "a missing record"

              for text in
                  [ ""
                    "garbage"
                    "obrys-epoch-record 1\nepoch 2\nstate begun"
                    "obrys-epoch-record 1\nepoch 2\nstate begun\n\n"
                    "obrys-epoch-record 2\nepoch 2\nstate begun\n"
                    "obrys-epoch-record 1\nepoch 02\nstate begun\n"
                    "obrys-epoch-record 1\nepoch 0\nstate begun\n"
                    "obrys-epoch-record 1\nepoch -2\nstate begun\n"
                    "obrys-epoch-record 1\nepoch 2\nstate done\n"
                    "obrys-epoch-record 1\r\nepoch 2\r\nstate begun\r\n"
                    "obrys-epoch-record 1\nepoch 2\nstate begün\n"
                    "obrys-epoch-record 1\nepoch 2\nstate begun\n" + String(' ', 200) ] do
                  refusedWith (Some text) (function RecordMalformed _ -> true | _ -> false) (sprintf "the malformed record %A" text)

              refusedWith (Some(format (recordOf 1L Begun))) (fun f -> f = RecordBehind(1L, 2L)) "a record behind the log"
              refusedWith (Some(format (recordOf 1L Allocated))) (fun f -> f = RecordBehind(1L, 2L)) "an allocated record behind the log"
              refusedWith (Some(format (recordOf 5L Begun))) (fun f -> f = RecordAhead(5L, 2L)) "a begun record ahead of the log"

          testCase "a log put back by a copy of its file is refused, since the record is ahead of it, and restored once it is moved aside"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              let backupPath = folder.File "backup.db"
              let copyPath = folder.File "copy.db"

              (use log = openAt path
               appendMany log 2
               Restore.backup log backupPath |> ok "the backup" |> ignore)

              // A copy of the stopped log's file, taken in epoch 1, as answer 53 allows.
              File.Copy(path, copyPath)
              restoreAt path recordPath backupPath |> ok "a restore to epoch 2" |> ignore
              File.Copy(copyPath, path, true)
              Expect.equal (restoreAt path recordPath backupPath |> Result.map ignore) (Error(RecordAhead(2L, 1L))) "The record is ahead of the log put back by a copy."

              File.Move(path, folder.File "aside.db")
              let restored = restoreAt path recordPath backupPath |> ok "the restore with the log moved aside"
              Expect.equal restored.Epoch.Value 3L "The restore makes the log from the backup in the epoch after the record's."

          testCase "a restore that stopped after allocating its epoch is followed by one that allocates the next, and says which it skipped"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              let backupPath = folder.File "backup.db"

              (use log = openAt path
               appendMany log 2
               Restore.backup log backupPath |> ok "the backup" |> ignore)

              // As a restore that stopped between writing the record and copying over the log leaves it.
              EpochFile.write recordPath true (recordOf 2L Allocated) |> ok "the record"
              let restored = restoreAt path recordPath backupPath |> ok "the restore"
              Expect.equal (restored.Epoch.Value, restored.Skipped |> Option.map (fun e -> e.Value)) (3L, Some 2L) "Epoch 2 is skipped and 3 begun."
              Expect.equal (recordAt recordPath) (recordOf 3L Begun) "The record holds epoch 3, begun."

          testCase "a restore makes a lost log from the backup"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              let backupPath = folder.File "backup.db"

              (use log = openAt path
               appendMany log 3
               Restore.backup log backupPath |> ok "the backup" |> ignore)

              File.Delete path
              let restored = restoreAt path recordPath backupPath |> ok "the restore"
              Expect.equal (restored.Epoch.Value, restored.BeganAt.Value) (2L, 4L) "The log is the backup in epoch 2."
              use log = openAt path
              Expect.equal (positions log) [ 1L, 1L; 1L, 2L; 1L, 3L ] "The log holds the backup's rows."

          testCase "a backup that is missing, not a log, beside a write-ahead file or behind the record is refused, and the log is unchanged"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              let before = File.ReadAllBytes path
              let refused (backupPath: string) (what: string) =
                  match restoreAt path recordPath backupPath with
                  | Error(BackupRefused _) -> ()
                  | other -> failtestf "%s: the restore gave %A." what other

                  Expect.equal (File.ReadAllBytes path) before (sprintf "%s: the log is unchanged." what)
                  Expect.equal (recordAt recordPath) (recordOf 1L Begun) (sprintf "%s: the record is unchanged." what)

              refused (folder.File "missing.db") "a missing backup"
              File.WriteAllText(folder.File "text.db", "not a database")
              refused (folder.File "text.db") "a file that is not a database"
              let other = folder.File "other.db"
              SqliteLog.create (options other smallCaps) record |> ok "create"
              tamper other [ "PRAGMA application_id = 7" ]
              refused other "a database that is not Obrys's log"
              let wal = folder.File "wal.db"
              SqliteLog.create (options wal smallCaps) record |> ok "create"
              File.WriteAllText(wal + "-wal", "")
              refused wal "a backup beside a write-ahead file"

              // A backup taken in epoch 2, restored where the record says epoch 1.
              let later = folder.File "later.db"
              match restoreAt path recordPath path with
              | Error(InvalidPath _) -> ()
              | other -> failtestf "The log as its own backup should be refused, and gave %A." other

              (use log = openAt path
               Restore.backup log later |> ok "a backup" |> ignore)

              restoreAt path recordPath later |> ok "a restore to epoch 2" |> ignore
              (use log = openAt path
               Restore.backup log (folder.File "epoch2.db") |> ok "a backup in epoch 2" |> ignore)

              File.Delete path
              EpochFile.write recordPath true (recordOf 1L Begun) |> ok "a record put back"
              Expect.equal (restoreAt path recordPath (folder.File "epoch2.db") |> Result.map ignore) (Error(RecordBehind(1L, 2L))) "A record behind the backup is refused."
              Expect.isFalse (File.Exists path) "A log the restore made is removed when it refuses."

          testCase "a copy of the stopped log's file is restored as a backup"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              let copyPath = folder.File "copy.db"

              (use log = openAt path
               appendMany log 2)

              File.Copy(path, copyPath)
              let restored = restoreAt path recordPath copyPath |> ok "the restore of a copy"
              Expect.equal (restored.Epoch.Value, restored.BeganAt.Value) (2L, 3L) "The copy is restored in epoch 2."

          testCase "a backup is one file in rollback journal mode at the log's position, and refuses a file already there"
          <| fun () ->
              use folder = new TempFolder()
              let path, _ = created folder
              let backupPath = folder.File "backup.db"
              use log = openAt path
              appendMany log 3
              let captured = Restore.backup log backupPath |> ok "the backup"
              Expect.equal (captured.Epoch.Value, captured.Head |> Option.map (fun p -> p.Sequence.Value)) (1L, Some 3L) "The backup holds the head."
              Expect.equal (scalar backupPath "PRAGMA journal_mode") "delete" "The backup is in rollback journal mode."
              Expect.isFalse (File.Exists(backupPath + "-wal")) "No write-ahead file is beside it."
              Expect.equal (Restore.backup log backupPath |> Result.map ignore) (Error(BackupExists backupPath)) "A file at the destination is refused."

              match Restore.backup log path with
              | Error(InvalidPath _) -> ()
              | other -> failtestf "The log's own path should be refused, and gave %A." other

              match Restore.backup log (path + "-wal") with
              | Error(InvalidPath _) -> ()
              | other -> failtestf "The log's write-ahead file should be refused, and gave %A." other

              Expect.equal (Restore.backup log "relative.db" |> Result.map ignore) (Error(InvalidPath("the backup", "it is not fully qualified: relative.db"))) "A relative path is refused."
              appendMany log 1
              Expect.equal (positions log |> List.length) 4 "The log appends after a backup."

          testCase "a backup the check of a replay refuses is refused before the record is read or the log touched, and leaves the log, the record and the folder as they were"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              let backupPath = folder.File "backup.db"

              (use log = openAt path
               appendMany log 3
               Restore.backup log backupPath |> ok "the backup" |> ignore
               appendMany log 1)

              let seen = ref None

              let refusing (log: ILog) =
                  seen.Value <- Some(epochOf log, log.Head() |> ok "the head" |> Option.map (fun p -> p.Sequence.Value), log.Caps)
                  Error "the entry at sequence 2 fails a check"

              let before = File.ReadAllBytes path, File.ReadAllText recordPath, filesIn path

              match restoreWith refusing path recordPath backupPath with
              | Error(BackupRefused reason) -> Expect.stringContains reason "does not replay, the entry at sequence 2" "The refusal carries the check's reason."
              | other -> failtestf "The restore gave %A." other

              Expect.equal seen.Value (Some(1L, Some 3L, smallCaps)) "The check was not given the staged backup, in its own epoch, with the log's caps."
              Expect.equal (File.ReadAllBytes path, File.ReadAllText recordPath, filesIn path) before "The refused restore changed the log, the record or the folder."

              // With the record missing, the refusal is still the backup's, so the check runs before the record is read and no epoch is allocated.
              File.Move(recordPath, folder.File "aside.epochs")
              Expect.equal (restoreWith (fun _ -> Error "no") path recordPath backupPath |> Result.map ignore) (Error(BackupRefused "it does not replay, no")) "The check did not run before the record was read."
              File.Move(folder.File "aside.epochs", recordPath)

              // With the log lost, a refused restore makes no log.
              File.Delete path
              Expect.equal (restoreWith (fun _ -> Error "no") path recordPath backupPath |> Result.map ignore) (Error(BackupRefused "it does not replay, no")) "The restore of a lost log."
              Expect.isFalse (File.Exists path) "A refused restore left a log it made."
              Expect.equal (recordAt recordPath) (recordOf 1L Begun) "The record moved."

              // A check is not reached by a backup SQLite or the log's identity refuses.
              let called = ref false
              File.WriteAllText(folder.File "text.db", "not a database")

              match restoreWith (fun _ -> called.Value <- true; Ok()) path recordPath (folder.File "text.db") with
              | Error(BackupRefused _) -> Expect.isFalse called.Value "The check ran over a file that is not a log."
              | other -> failtestf "A file that is not a database gave %A." other

              // The check that accepts lets the restore run.
              restoreAt path recordPath backupPath |> ok "the restore once the check accepts" |> ignore
              use log = openAt path
              Expect.equal (positions log) [ 1L, 1L; 1L, 2L; 1L, 3L ] "The log is the backup."

          testCase "no path names a file the commands manage, the staging file and the record's pending file among them"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              let backupPath = folder.File "backup.db"
              let pendingPath = recordPath + ".pending"

              let invalid (what: string) (result: Result<'a, CommandFailure>) =
                  match result with
                  | Error(InvalidPath _) -> ()
                  | other -> failtestf "%s gave %A." what other

              (use log = openAt path
               appendMany log 2
               invalid "A backup to the staging file" (Restore.backup log (path + ".restoring"))
               invalid "A backup to the staging file's write-ahead file" (Restore.backup log (path + ".restoring-wal"))
               Restore.backup log backupPath |> ok "the backup" |> ignore)

              let before = File.ReadAllBytes path, File.ReadAllText recordPath, filesIn path
              invalid "A restore of a backup at the record's pending file" (restoreAt path recordPath pendingPath)
              invalid "A restore of a log at the record's pending file" (Restore.restore (options pendingPath smallCaps) recordPath backupPath anyLog time)
              invalid "A restore with the record at the staging file" (restoreAt path (path + ".restoring") backupPath)
              invalid "A restore with the record at the backup's write-ahead file" (restoreAt path (backupPath + "-wal") backupPath)
              invalid "A create of a log at the record's pending file" (Restore.create (options (folder.File "y.epochs.pending") smallCaps) (folder.File "y.epochs") time)
              invalid "A create of a record at the staging file" (Restore.create (options (folder.File "z.db") smallCaps) (folder.File "z.db.restoring") time)
              Expect.equal (File.ReadAllBytes path, File.ReadAllText recordPath) (let a, b, _ = before in a, b) "A refused command changed the log or the record."
              Expect.isFalse (File.Exists(folder.File "y.epochs.pending") || File.Exists(folder.File "z.db")) "A refused create made a file."

          testCase "the record's write refuses a file or a link already at its pending file, and follows no link"
          <| fun () ->
              use folder = new TempFolder()
              use outside = new TempFolder()
              let path, recordPath = created folder
              let backupPath = folder.File "backup.db"
              let pendingPath = recordPath + ".pending"

              (use log = openAt path
               appendMany log 2
               Restore.backup log backupPath |> ok "the backup" |> ignore)

              let target = outside.File "target.txt"
              File.WriteAllText(target, "not the record's")
              File.CreateSymbolicLink(pendingPath, target) |> ignore
              let before = File.ReadAllBytes path, File.ReadAllText recordPath

              match restoreAt path recordPath backupPath with
              | Error(CommandFault reason) -> Expect.stringContains reason "pending" "The refusal names the pending file."
              | other -> failtestf "A restore with a link at the pending file gave %A." other

              Expect.equal (File.ReadAllText target) "not the record's" "The write followed the link."
              Expect.equal (File.ReadAllBytes path, File.ReadAllText recordPath) before "The refused restore changed the log or the record."
              Expect.isFalse (File.Exists(path + ".restoring")) "The staging file was left."

              let fresh = folder.File "fresh.db"
              let freshRecord = folder.File "fresh.epochs"
              File.CreateSymbolicLink(freshRecord + ".pending", target) |> ignore
              Expect.isError (Restore.create (options fresh smallCaps) freshRecord time) "A create with a link at the pending file."
              Expect.equal (File.ReadAllText target) "not the record's" "The create's write followed the link."
              Expect.isFalse (File.Exists fresh || File.Exists freshRecord) "A refused create left a file."

              // A plain file left at the pending file, as a write that stopped leaves one, is refused and kept, and the restore runs once it is removed.
              File.Delete pendingPath
              File.WriteAllText(pendingPath, "left by a write that stopped")
              Expect.isError (restoreAt path recordPath backupPath) "A restore with a file at the pending file."
              Expect.equal (File.ReadAllText pendingPath) "left by a write that stopped" "The file at the pending path was overwritten."
              File.Delete pendingPath
              restoreAt path recordPath backupPath |> ok "the restore once the pending file is removed" |> ignore

          testCase "create refuses an existing log or record, and makes neither"
          <| fun () ->
              use folder = new TempFolder()
              let path, recordPath = created folder
              Expect.equal (recordAt recordPath) (recordOf 1L Begun) "Create records epoch 1, begun."
              Expect.equal (epochTable path) "1:1" "The log records epoch 1 from sequence 1."
              Expect.equal (Restore.create (options path smallCaps) recordPath time) (Error(RecordExists recordPath)) "An existing record is refused."

              let fresh = folder.File "fresh.db"
              Expect.equal (Restore.create (options fresh smallCaps) recordPath time) (Error(RecordExists recordPath)) "An existing record is refused for a new log."
              Expect.isFalse (File.Exists fresh) "No log is made."

              let freshRecord = folder.File "fresh.epochs"
              Expect.equal (Restore.create (options path smallCaps) freshRecord time) (Error(LogRefused(SqliteLog.FileExists path))) "An existing log is refused."
              Expect.isFalse (File.Exists freshRecord) "No record is made."

              match Restore.create (options fresh smallCaps) fresh time with
              | Error(InvalidPath _) -> ()
              | other -> failtestf "A record at the log's path should be refused, and gave %A." other

          testProperty "a record's text reads back as the record, and every other text near it is refused"
          <| fun (epoch: PositiveInt) (begun: bool) (cut: NonNegativeInt) (extra: char) ->
              let record = recordOf (int64 epoch.Get) (if begun then Begun else Allocated)
              let text = format record
              let index = cut.Get % text.Length
              let changed = [ text.Remove(index, 1); text.Insert(index, string extra) ] |> List.filter (fun t -> t <> text)
              parse text = Ok record && changed |> List.forall (fun t -> Result.isError (parse t) || parse t |> Result.map format = Ok t) ]
