// SPDX-License-Identifier: MPL-2.0
/// What an append and a read cost on the log over SQLite as built in OB-3c2, at entry sizes up to the ceiling of the caps, and on a log of 40,000 entries, the size the log-schema spike measured for five million triples. Run with no argument, or with a folder for the files. Each step checks the free memory and disk first and is skipped when its estimate passes 60 percent of either.
module LogAppend.Program

open System
open System.Diagnostics
open System.IO
open Obrys.Store.Log
open Obrys.Store.Sqlite

let ok (what: string) (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error failure -> failwithf "%s failed: %A" what failure

let kib = 1024
let mib = 1024 * 1024
let share = 0.6

let caps = Caps.Create(Caps.PatchTextCeiling, Caps.MetadataCeiling) |> ok "the caps at their ceilings"
let record = LogText.create "record" "{\"by\":\"the log-append spike\"}" |> ok "the record"
let metadata = LogText.create "metadata" "{\"cause\":\"measure\",\"principal\":\"spike\",\"time\":\"2026-12-07T00:00:00Z\"}" |> ok "the metadata"
let digest = PatchDigest.create (String('a', 64)) |> ok "the digest"

/// Bytes from a seeded source, as incompressible as gzip's output.
let bytes (seed: int) (count: int) : byte array =
    let data = Array.zeroCreate<byte> count
    Random(seed).NextBytes data
    data

let entryOf (data: byte array) : Entry =
    { Metadata = metadata; Patch = CompressedPatch.Create(ReadOnlySpan data) |> ok "the patch"; Digest = digest }

let options (path: string) : SqliteLog.Options = { Path = path; Caps = caps; BusyTimeout = TimeSpan.FromSeconds 5.0 }

let fresh (folder: string) (name: string) : ILog * string =
    let path = Path.Combine(folder, name)
    SqliteLog.create (options path) record |> ok "create"
    SqliteLog.openFile (options path) |> ok "open", path

let expectation (log: ILog) : Expectation =
    { Epoch = log.Epoch() |> ok "epoch"; Head = log.Head() |> ok "head" |> Option.map (fun p -> p.Sequence) }

let append (log: ILog) (entry: Entry) : float =
    let expected = expectation log
    let watch = Stopwatch.StartNew()
    log.Append(expected, entry) |> ok "append" |> ignore
    watch.Elapsed.TotalMilliseconds

let percentile (p: float) (values: float list) : float =
    let sorted = List.sort values |> Array.ofList
    sorted[min (sorted.Length - 1) (int (Math.Ceiling(p * float sorted.Length)) - 1 |> max 0)]

let readAll (log: ILog) (first: int64) : int * int64 =
    use cursor = log.ReadFrom(Sequence.create first |> ok "the first") |> ok "the cursor"

    let rec go (rows: int) (total: int64) =
        match cursor.Next() |> ok "a read" with
        | Some row -> go (rows + 1) (total + int64 row.Entry.Patch.Length)
        | None -> rows, total

    go 0 0L

/// The memory and disk this machine has free, and whether a step's estimate fits within the share.
let fits (folder: string) (step: string) (disk: int64) (memory: int64) : bool =
    let freeDisk = DriveInfo(folder).AvailableFreeSpace
    let freeMemory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes - GC.GetTotalMemory false
    let allowed = float disk <= share * float freeDisk && float memory <= share * float freeMemory

    if not allowed then
        printfn "SKIP %s: needs %d MiB of disk of %d free and %d MiB of memory of %d free" step (disk / int64 mib) (freeDisk / int64 mib) (memory / int64 mib) (freeMemory / int64 mib)

    allowed

[<EntryPoint>]
let main args =
    let root =
        match args with
        | [| folder |] -> Directory.CreateDirectory(folder).FullName
        | _ -> (Directory.CreateTempSubdirectory "obrys-log-append-").FullName

    let started = Stopwatch.StartNew()
    printfn "log-append, %s, %d cores, runtime %s, folder on %s" (Runtime.InteropServices.RuntimeInformation.OSDescription) Environment.ProcessorCount (Environment.Version.ToString()) (DriveInfo(root).DriveFormat)
    printfn "caps: %O" caps

    try
        // 1. Append and read of one entry at each size, on a fresh log.
        printfn ""
        printfn "| Entry, compressed | Appends | Append median ms | p95 ms | Read per entry ms |"
        printfn "|---|---|---|---|---|"

        for size, count in [ 1 * kib, 200; 16 * kib, 200; 64 * kib, 200; 256 * kib, 100; 1 * mib, 50; 4 * mib, 20; caps.Patch, 10 ] do
            let name = sprintf "size-%d" size

            if fits root name (int64 size * int64 (count + 3) * 3L) (int64 size * 6L) then
                let log, path = fresh root (name + ".db")
                let data = bytes size size

                for _ in 1..3 do
                    append log (entryOf data) |> ignore

                let times = [ for _ in 1..count -> append log (entryOf data) ]
                let watch = Stopwatch.StartNew()
                let rows, _ = readAll log 1L
                let readEach = watch.Elapsed.TotalMilliseconds / float rows
                log.Dispose()
                printfn "| %d bytes | %d | %.3f | %.3f | %.3f |" size count (percentile 0.5 times) (percentile 0.95 times) readEach
                File.Delete path
                File.Delete(path + "-wal")

        // 2. A log of 40,000 entries of about 1.3 KiB, the shape of five million triples in the log-schema spike.
        let entries = 40_000
        let typical = 1_330
        printfn ""

        if fits root "populated" (int64 entries * int64 typical * 3L) (64L * int64 mib) then
            let log, path = fresh root "populated.db"
            let data = bytes 7 typical
            let watch = Stopwatch.StartNew()
            let fill = [ for _ in 1..entries -> append log (entryOf data) ]
            printfn "Filled %d entries of %d bytes in %.1f s, append median %.3f ms, p95 %.3f ms, p99 %.3f ms" entries typical watch.Elapsed.TotalSeconds (percentile 0.5 fill) (percentile 0.95 fill) (percentile 0.99 fill)

            for size in [ 1 * kib; 64 * kib; 1 * mib ] do
                let more = bytes size size
                let times = [ for _ in 1..50 -> append log (entryOf more) ]
                printfn "At %d entries, append of %d bytes, median %.3f ms, p95 %.3f ms" entries size (percentile 0.5 times) (percentile 0.95 times)

            log.Dispose()
            let watch = Stopwatch.StartNew()
            let log = SqliteLog.openFile (options path) |> ok "the reopen"
            printfn "Reopen %.1f ms, file %d MiB" watch.Elapsed.TotalMilliseconds ((FileInfo path).Length / int64 mib)

            for run in 1..3 do
                let watch = Stopwatch.StartNew()
                let rows, total = readAll log 1L
                printfn "Read all, run %d, %d rows, %d MiB of patches, %.2f s, %.1f us a row" run rows (total / int64 mib) watch.Elapsed.TotalSeconds (watch.Elapsed.TotalMilliseconds * 1000.0 / float rows)

            let head = log.Head() |> ok "head" |> Option.map (fun p -> p.Sequence.Value) |> Option.defaultValue 0L
            let watch = Stopwatch.StartNew()
            let rows, _ = readAll log (head - int64 (entries / 100) + 1L)
            printfn "Read the last %d rows in %.1f ms" rows watch.Elapsed.TotalMilliseconds
            log.Dispose()

        printfn ""
        printfn "DONE in %.0f s" started.Elapsed.TotalSeconds
        0
    finally
        Directory.Delete(root, true)
