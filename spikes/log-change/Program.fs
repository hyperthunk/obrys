// SPDX-License-Identifier: MPL-2.0
/// What the named operation `change` costs as built in OB-3c3, from the door to the apply, for patches of 1, 100 and 500 quads, and what opening a dataset from its log costs, replay with every check, at logs of 10,000 to 1,000,000 quads. Run with no argument, or with a folder for the files. The time each change gives is fixed, so no clock is read for the metadata.
module LogChange.Program

open System
open System.Diagnostics
open System.IO
open Obrys.Store.Commit
open Obrys.Store.Log
open Obrys.Store.Sqlite
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms

let ok (what: string) (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error failure -> failwithf "%s failed: %A" what failure

let record = LogText.create "record" "{\"by\":\"the log-change spike\"}" |> ok "the record"
let options (path: string) : SqliteLog.Options = { Path = path; Caps = Caps.Default; BusyTimeout = TimeSpan.FromSeconds 5.0 }
let baseTime = DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero)
let metadataAt (n: int) = CommitMetadata.create "spike-change" "spike-principal" (baseTime.AddMilliseconds(float n)) |> ok "the metadata"

/// A quad of example.org, numbered, with the shape of a typical fact: an IRI subject and predicate and a typed literal.
let quad (n: int) : Quad =
    { Graph = Some(sprintf "https://example.org/spike/graph/%d" (n % 16))
      Triple =
        { Subject = Iri(sprintf "https://example.org/spike/thing/%d" n)
          Predicate = Iri(sprintf "https://example.org/spike/p%d" (n % 40))
          Object = Literal(string n, None, Some "http://www.w3.org/2001/XMLSchema#integer") } }

let fresh (folder: string) (name: string) : string =
    let path = Path.Combine(folder, name)
    SqliteLog.create (options path) record |> ok "create"
    path

let openAt (path: string) : Dataset = openDataset (SqliteLog.openFile (options path) |> ok "open") Development |> ok "open the dataset"

let percentile (p: float) (values: float list) : float =
    let sorted = List.sort values |> Array.ofList
    sorted[min (sorted.Length - 1) (int (Math.Ceiling(p * float sorted.Length)) - 1 |> max 0)]

let changeCost (folder: string) (size: int) (count: int) : unit =
    let path = fresh folder (sprintf "change-%d.db" size)
    let dataset = openAt path
    // A warm-up of ten changes, not counted.
    let mutable next = 0

    let one () =
        let added = [ for i in next .. next + size - 1 -> quad i ]
        next <- next + size
        let watch = Stopwatch.StartNew()
        change dataset (metadataAt next) added [] |> ok "a change" |> ignore
        watch.Elapsed.TotalMilliseconds

    for _ in 1..10 do
        one () |> ignore

    let times = [ for _ in 1..count -> one () ]
    printfn "change of %4d quads, %d runs: median %.3f ms, p95 %.3f ms, max %.3f ms, %.1f µs a quad at the median" size count (percentile 0.5 times) (percentile 0.95 times) (List.max times) (1000.0 * percentile 0.5 times / float size)
    (dataset :> IDisposable).Dispose()

let replayCost (folder: string) (entries: int) (perEntry: int) : unit =
    let path = fresh folder (sprintf "replay-%d.db" entries)
    let dataset = openAt path
    let fill = Stopwatch.StartNew()

    for e in 0 .. entries - 1 do
        change dataset (metadataAt e) [ for i in e * perEntry .. (e + 1) * perEntry - 1 -> quad i ] [] |> ok "a change" |> ignore

    fill.Stop()
    (dataset :> IDisposable).Dispose()
    GC.Collect()
    let before = GC.GetTotalMemory true
    let watch = Stopwatch.StartNew()
    let reopened = openAt path
    watch.Stop()
    let after = GC.GetTotalMemory true
    let size = FileInfo(path).Length

    printfn
        "replay of %d entries of %d quads, %d quads, a file of %.1f MiB: filled in %.1f s, opened in %.2f s, %.1f µs a quad, %.0f MiB held after"
        entries
        perEntry
        (entries * perEntry)
        (float size / 1048576.0)
        fill.Elapsed.TotalSeconds
        watch.Elapsed.TotalSeconds
        (1e6 * watch.Elapsed.TotalSeconds / float (entries * perEntry))
        (float (after - before) / 1048576.0)

    (reopened :> IDisposable).Dispose()

[<EntryPoint>]
let main (args: string array) : int =
    // The spike's files go in a folder of its own, under the one given or the system's temporary folder, and are removed after.
    let parent = match args with [| given |] -> Directory.CreateDirectory(given).FullName | _ -> Path.GetTempPath()
    let folder = Directory.CreateDirectory(Path.Combine(parent, sprintf "obrys-log-change-%s" (Guid.NewGuid().ToString "N"))).FullName

    let total = Stopwatch.StartNew()
    printfn "runtime %O, %d cores" Environment.Version Environment.ProcessorCount

    try
        changeCost folder 1 500
        changeCost folder 100 300
        changeCost folder 500 100
        replayCost folder 100 100
        replayCost folder 1000 100
        replayCost folder 2000 500
    finally
        Directory.Delete(folder, true)

    printfn "DONE in %.0f s" total.Elapsed.TotalSeconds
    0
