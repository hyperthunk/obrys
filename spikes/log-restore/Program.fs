// SPDX-License-Identifier: MPL-2.0
/// What the backup and the restore of OB-3c5 cost on the log over SQLite, on logs of 10,000 to 160,000 entries of 1,330 bytes, the mean entry the log-schema spike found at five million triples. Run with no argument, or with a folder for the files. A size is skipped when its estimate passes 60 percent of the free disk.
module LogRestore.Program

open System
open System.Diagnostics
open System.IO
open Obrys.Store.Log
open Obrys.Store.Sqlite

let ok (what: string) (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error failure -> failwithf "%s failed: %A" what failure

let mib = 1024 * 1024
let typical = 1_330
let time = DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero)
let metadata = LogText.create "metadata" "{\"cause\":\"measure\",\"principal\":\"spike\",\"time\":\"2026-12-07T00:00:00Z\"}" |> ok "the metadata"
let digest = PatchDigest.create (String('a', 64)) |> ok "the digest"
let options (path: string) : SqliteLog.Options = { Path = path; Caps = Caps.Default; BusyTimeout = TimeSpan.FromSeconds 5.0 }

let entryOf (data: byte array) : Entry =
    { Metadata = metadata; Patch = CompressedPatch.Create(ReadOnlySpan data) |> ok "the patch"; Digest = digest }

let ms (watch: Stopwatch) = watch.Elapsed.TotalMilliseconds

/// The check of a replay that accepts every log. The spike's entries are random bytes and not patches, so the store's replay would refuse them, and the spike measures the copy without it.
let anyLog (_: Obrys.Store.Log.ILog) : Result<unit, string> = Ok()

[<EntryPoint>]
let main args =
    let root =
        match args with
        | [| folder |] -> Directory.CreateDirectory(folder).FullName
        | _ -> (Directory.CreateTempSubdirectory "obrys-log-restore-").FullName

    let started = Stopwatch.StartNew()
    printfn "log-restore, %s, %d cores, runtime %s, folder on %s" (Runtime.InteropServices.RuntimeInformation.OSDescription) Environment.ProcessorCount (Environment.Version.ToString()) (DriveInfo(root).DriveFormat)
    printfn ""
    printfn "| Entries | File MiB | Backup while held ms | Restore ms | Second restore ms | Reopen and read whole ms |"
    printfn "|---|---|---|---|---|---|"

    try
        for entries in [ 10_000; 40_000; 160_000 ] do
            // The log, its backup, the staging file and the log again, with room to spare.
            let estimate = int64 entries * int64 (typical + 200) * 5L

            if float estimate > 0.6 * float (DriveInfo(root).AvailableFreeSpace) then
                printfn "SKIP %d entries: needs %d MiB of disk" entries (estimate / int64 mib)
            else
                let folder = Directory.CreateDirectory(Path.Combine(root, string entries)).FullName
                let path = Path.Combine(folder, "log.db")
                let record = Path.Combine(folder, "log.epochs")
                let backup = Path.Combine(folder, "backup.db")
                Restore.create (options path) record time |> ok "create"
                let log = SqliteLog.openFile (options path) |> ok "open"
                let data = Array.zeroCreate<byte> typical
                Random(7).NextBytes data

                for _ in 1..entries do
                    let expected = { Epoch = log.Epoch() |> ok "epoch"; Head = log.Head() |> ok "head" |> Option.map (fun p -> p.Sequence) }
                    log.Append(expected, entryOf data) |> ok "append" |> ignore

                let watch = Stopwatch.StartNew()
                let captured = Restore.backup log backup |> ok "the backup"
                let backupMs = ms watch
                log.Dispose()
                let size = (FileInfo backup).Length / int64 mib
                let watch = Stopwatch.StartNew()
                let first = Restore.restore (options path) record backup anyLog time |> ok "the restore"
                let restoreMs = ms watch
                let watch = Stopwatch.StartNew()
                let second = Restore.restore (options path) record backup anyLog time |> ok "the second restore"
                let secondMs = ms watch
                let watch = Stopwatch.StartNew()
                let reopened = SqliteLog.openFile (options path) |> ok "reopen"
                let cursor = reopened.ReadFrom Sequence.first |> ok "cursor"
                let rec count (n: int) = match cursor.Next() |> ok "a row" with Some _ -> count (n + 1) | None -> n
                let rows = count 0
                cursor.Dispose()
                let readMs = ms watch
                reopened.Dispose()

                if rows <> entries || captured.Head |> Option.map (fun p -> p.Sequence.Value) <> Some(int64 entries) || first.Epoch.Value <> 2L || second.Epoch.Value <> 3L then
                    failwithf "wrong result: rows %d, backup %A, epochs %d and %d" rows captured first.Epoch.Value second.Epoch.Value

                printfn "| %d | %d | %.1f | %.1f | %.1f | %.1f |" entries size backupMs restoreMs secondMs readMs
                Directory.Delete(folder, true)
    finally
        if args.Length = 0 then
            Directory.Delete(root, true)

    printfn ""
    printfn "DONE in %.0f s" started.Elapsed.TotalSeconds
    0
