// SPDX-License-Identifier: MPL-2.0
/// Measures how long `eligibilityPlan` holds the dataset's read lock, how long a writer and a short reader wait behind plans being built, and what a plan's copy costs in memory, as a scheme grows. The store's own sources are compiled in, so the same program measures the store before and after OB-3m. Times never fail a run, and a wrong plan does.
module PlanCopy.Program

open System
open System.Diagnostics
open System.IO
open System.Threading
open Obrys.Eligibility
open Obrys.Store.SparqlEngine

type internal StoreTerm = Obrys.Store.SparqlEngine.Term

let private ns = "https://example.org/obrys/plan-copy/"
let private skos = "http://www.w3.org/2004/02/skos/core#"
let private elg = "https://www.nebularis.org/neuro-semantic/lattice/eligibility#"
let private voc = "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#"
let private iri (local: string) : StoreTerm = StoreTerm.Iri(ns + local)
let private concept (index: int) : string = sprintf "c/%d" index
let private vocabulary = Some(ns + "graph/vocabulary")
let private edits = Some(ns + "graph/edits")

let private triple (subject: StoreTerm) (predicate: string) (object: StoreTerm) : Triple = { Subject = subject; Predicate = StoreTerm.Iri predicate; Object = object }

let private ok (what: string) (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error failure -> failwithf "%s failed: %A" what failure

// ---------------------------------------------------------------------------------------------- sizing

let private mib (bytes: int64) : float = float bytes / 1048576.0

/// The memory free to this process, the smaller of the runtime's limit and what the system reports available.
let private memoryFree () : int64 =
    let runtime = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes

    let system =
        try
            File.ReadAllLines "/proc/meminfo"
            |> Array.tryFind (fun line -> line.StartsWith "MemAvailable:")
            |> Option.map (fun line -> (line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1] |> int64) * 1024L)
        with _ ->
            None

    match system with
    | Some found -> min runtime found
    | None -> runtime

/// What a size needs: 2,600 bytes a triple, the heap measured here after a load, three triples a member, a copy and a plan of up to 1,000 bytes a member, and 300 MiB for the process.
let private needed (members: int) : int64 = int64 members * (3L * 2600L + 1000L) + 300L * 1048576L

// ---------------------------------------------------------------------------------------------- the data

/// A scheme of members in a tree six wide under c/0, three triples a member, and two conditions: a hierarchical one that requires c/0 and so reads the scheme, and an exact one that reads no scheme, the short read.
let private load (dataset: Dataset) (members: int) : unit =
    let scheme = iri "scheme"
    let batch = 30000 / 3

    for start in 0..batch .. members - 1 do
        let triples =
            [ for index in start .. min (members - 1) (start + batch - 1) do
                  yield triple (iri (concept index)) (skos + "inScheme") scheme
                  yield triple (iri (concept index)) (skos + "prefLabel") (StoreTerm.Literal(concept index, None, None))
                  if index > 0 then
                      yield triple (iri (concept index)) (skos + "broader") (iri (concept ((index - 1) / 6))) ]

        ok "the scheme" (addTriples dataset vocabulary triples)

    ok
        "the conditions"
        (addTriples
            dataset
            None
            [ triple (iri "contract") (voc + "boundScheme") scheme
              triple (iri "walked") (elg + "matchStrategy") (StoreTerm.Iri(elg + "HierarchicalMatch"))
              triple (iri "walked") (elg + "constrainedByContract") (iri "contract")
              triple (iri "walked") (elg + "requiredConcept") (iri (concept 0))
              triple (iri "short") (elg + "matchStrategy") (StoreTerm.Iri(elg + "ExactMatch"))
              triple (iri "short") (elg + "constrainedByContract") (iri "contract")
              triple (iri "short") (elg + "requiredConcept") (iri (concept 1)) ])

let private context: ResolutionContext = { At = DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero); Scopes = Set.empty }
let private walked = toEligibility (iri "walked")
let private short = toEligibility (iri "short")

/// The kind of decision a plan gives for a concept offered alone.
let private decided (plan: Plan) (index: int) : string =
    let offered = { Subject = toEligibility (iri "question"); Property = toEligibility (iri "offers"); Value = toEligibility (iri (concept index)) }

    match Evaluation.decide plan [ offered ] with
    | Permitted _ -> "Permitted"
    | Denied _ -> "Denied"
    | Undetermined(reason, _) -> "Undetermined " + string reason

/// A plan of the walked condition, checked: the last member is Permitted, and a concept outside the scheme is outside it.
let private checkedPlan (dataset: Dataset) (members: int) : Plan =
    match eligibilityPlan dataset context walked with
    | Ok plan ->
        match decided plan (members - 1), decided plan members with
        | "Permitted", "Undetermined OutsideScheme" -> plan
        | last, outside -> failwithf "check failed: the last member decided %s and a concept outside %s" last outside
    | Error failure -> failwithf "check failed: no plan, %A" failure

// ---------------------------------------------------------------------------------------------- figures

let private ms (ticks: int64) : float = float ticks * 1000.0 / float Stopwatch.Frequency

let private percentile (p: float) (values: float list) : float =
    match List.sort values with
    | [] -> nan
    | sorted -> sorted[min (List.length sorted - 1) (int (ceil (p * float (List.length sorted))) - 1 |> max 0)]

let private summary (values: float list) : string =
    sprintf "%.3f / %.3f / %.3f (n %d)" (percentile 0.5 values) (percentile 0.99 values) (List.max values) (List.length values)

let private timed (body: unit -> 'a) : 'a * float =
    let start = Stopwatch.GetTimestamp()
    let result = body ()
    result, ms (Stopwatch.GetTimestamp() - start)

/// A call's time, its time less the collector's pauses while it ran, which stop every thread whether or not it waits for the lock, and whether a full collection ran meanwhile.
let private timedLessCollector (body: unit -> 'a) : 'a * float * float * bool =
    let paused = GC.GetTotalPauseDuration()
    let full = GC.CollectionCount 2
    let result, took = timed body
    result, took, max 0.0 (took - (GC.GetTotalPauseDuration() - paused).TotalMilliseconds), GC.CollectionCount 2 <> full

/// How many calls took longer than a bound less the collector's pauses, and how many of those saw a full collection.
let private slow (bound: float) (calls: (float * float * bool) seq) : string =
    let over = calls |> Seq.filter (fun (_, less, _) -> less > bound) |> List.ofSeq
    sprintf "%d over %.0f ms less the collector's pauses, %d of them beside a full collection" (List.length over) bound (over |> List.filter (fun (_, _, full) -> full) |> List.length)

// ---------------------------------------------------------------------------------------------- one size

let private run (members: int) (share: float) (availableOverride: int64 option) (builds: int) : unit =
    let free = availableOverride |> Option.defaultWith memoryFree
    let disk = DriveInfo(Directory.GetCurrentDirectory()).AvailableFreeSpace
    let need = needed members
    printfn "size %d members: memory free %.0f MiB, needed about %.0f MiB, allowed %.0f MiB at a share of %.2f, disk free %.0f MiB" members (mib free) (mib need) (float free * share / 1048576.0) share (mib disk)

    if float need > float free * share then
        printfn "skip %d: needs %.0f MiB, more than %.0f MiB allowed" members (mib need) (float free * share / 1048576.0)
    elif disk < 100L * 1048576L then
        printfn "skip %d: under 100 MiB of disk free" members
    else
        let dataset = Dataset.Create()
        let (), loading = timed (fun () -> load dataset members)
        GC.Collect(2, GCCollectionMode.Forced, true, true)
        printfn "loaded %d triples in %.0f ms, heap %.0f MiB" (members * 3 - 1 + 7) loading (mib (GC.GetTotalMemory true))

        // Warm.
        let reference = checkedPlan dataset members
        checkedPlan dataset members |> ignore

        let alone = [ for _ in 1..builds -> timed (fun () -> checkedPlan dataset members) ]

        if alone |> List.exists (fun (plan, _) -> plan <> reference) then
            failwith "check failed: a plan differed from the first"

        printfn "build alone ms, median / p99 / max: %s" (summary (alone |> List.map snd))

#if SEAM
        // The hold and the copy's memory, through the seam: a plan pauses once its copy is taken and the lock released.
        let seam =
            { Copied = new ManualResetEventSlim(false)
              Resume = new ManualResetEventSlim(false)
              LockHeldAtPause = false
              FromCopy = 0
              WithinHold = 0
              Rebuilt = 0 }

        planSeams.Add(dataset, seam)

        let paused =
            [ for _ in 1..builds do
                  seam.Copied.Reset()
                  seam.Resume.Reset()
                  GC.Collect(2, GCCollectionMode.Forced, true, true)
                  let before = GC.GetTotalMemory true
                  let started = ref 0L
                  let built = ref None

                  let thread =
                      Thread(fun () ->
                          started.Value <- Stopwatch.GetTimestamp()
                          built.Value <- Some(eligibilityPlan dataset context walked))

                  thread.Start()
                  seam.Copied.Wait()
                  let copied = Stopwatch.GetTimestamp()
                  let held = seam.LockHeldAtPause
                  let atPause = GC.GetTotalMemory true
                  seam.Resume.Set()
                  thread.Join()
                  let afterBuild = GC.GetTotalMemory true
                  let plan = built.Value |> Option.map (ok "the paused plan")

                  if plan <> Some reference then
                      failwith "check failed: the paused plan differed"

                  if held then
                      failwith "check failed: the read lock was held at the pause"

                  // The plan is held until here, so the last figure counts it.
                  GC.KeepAlive plan
                  ms (copied - started.Value), atPause - before, afterBuild - before ]

        if seam.Rebuilt <> 0 then
            failwithf "check failed: %d plans were rebuilt under the lock" seam.Rebuilt

        printfn "hold to the copy's release ms, median / p99 / max: %s" (summary (paused |> List.map (fun (hold, _, _) -> hold)))
        printfn "retained at the pause, the copy, MiB median: %.1f, %.0f bytes a member" (percentile 0.5 (paused |> List.map (fun (_, copy, _) -> mib copy))) (percentile 0.5 (paused |> List.map (fun (_, copy, _) -> float copy / float members)))
        printfn "retained by the plan built, MiB median: %.1f, %.0f bytes a member" (percentile 0.5 (paused |> List.map (fun (_, _, plan) -> mib plan))) (percentile 0.5 (paused |> List.map (fun (_, _, plan) -> float plan / float members)))
        seam.Resume.Set()
#endif

        // Plans built without pause on one thread, a writer of one triple arriving every 1 to 10 ms and a reader of short plans, both behind them.
        let random = Random 20261207
        let building = ref 1
        let writes = Collections.Concurrent.ConcurrentQueue<float * float * bool>()
        let reads = Collections.Concurrent.ConcurrentQueue<float * float * bool>()
        let pausedBefore = GC.GetTotalPauseDuration()
        let fullBefore = GC.CollectionCount 2

        let builder =
            Thread(fun () ->
                try
                    for _ in 1..builds do
                        if checkedPlan dataset members <> reference then
                            failwith "check failed: a plan beside the writer differed"
                finally
                    building.Value <- 0)

        let writer =
            Thread(fun () ->
                let mutable index = 0

                while Volatile.Read(&building.contents) = 1 do
                    Thread.Sleep(random.Next(1, 11))
                    index <- index + 1
                    let (), took, less, full = timedLessCollector (fun () -> ok "a write" (addTriples dataset edits [ triple (iri (sprintf "edit/%d" index)) (ns + "p") (iri "o") ]))
                    writes.Enqueue(took, less, full))

        let reader =
            Thread(fun () ->
                while Volatile.Read(&building.contents) = 1 do
                    let found, took, less, full = timedLessCollector (fun () -> eligibilityPlan dataset context short)

                    match found with
                    | Ok _ -> reads.Enqueue(took, less, full)
                    | Error failure -> failwithf "check failed: the short plan gave %A" failure)

        let (), window =
            timed (fun () ->
                for thread in [ builder; writer; reader ] do
                    thread.Start()

                for thread in [ builder; writer; reader ] do
                    thread.Join())

        printfn "beside %d builds in %.0f ms, collector paused %.0f ms" builds window (GC.GetTotalPauseDuration() - pausedBefore).TotalMilliseconds
        // A bound above every hold of the copy measured here, 215 ms at a million members.
        let bound = 250.0
        printfn "writer wait and hold ms, median / p99 / max: %s" (summary (writes |> Seq.map (fun (took, _, _) -> took) |> List.ofSeq))
        printfn "  less the collector's pauses: %s" (summary (writes |> Seq.map (fun (_, less, _) -> less) |> List.ofSeq))
        printfn "  %s" (slow bound writes)
        printfn "short reader latency ms, median / p99 / max: %s" (summary (reads |> Seq.map (fun (took, _, _) -> took) |> List.ofSeq))
        printfn "  less the collector's pauses: %s" (summary (reads |> Seq.map (fun (_, less, _) -> less) |> List.ofSeq))
        printfn "  %s" (slow bound reads)
        printfn "full collections in the window: %d" (GC.CollectionCount 2 - fullBefore)
        printfn "check: pass"

// ---------------------------------------------------------------------------------------------- commands

let private value (name: string) (args: string list) : string option =
    args |> List.pairwise |> List.tryPick (fun (key, found) -> if key = name then Some found else None)

[<EntryPoint>]
let main (argv: string array) : int =
    let args = List.ofArray argv
    let share = value "--share" args |> Option.map float |> Option.defaultValue 0.6
    let available = value "--avail-mem-mb" args |> Option.map (fun found -> int64 found * 1048576L)
    let builds = value "--builds" args |> Option.map int

    match args with
    | "run" :: _ ->
        let members = value "--size" args |> Option.map int |> Option.defaultValue 10000
        run members share available (builds |> Option.defaultValue (if members >= 1000000 then 3 else 7))
        0
    | "all" :: _ ->
        // Each size in a process of its own, so one size's heap does not weigh on the next.
        let sizes = value "--sizes" args |> Option.map (fun found -> found.Split ',' |> Array.map int |> List.ofArray) |> Option.defaultValue [ 10000; 100000; 1000000 ]
        let self = Environment.ProcessPath |> Option.ofObj |> Option.defaultValue "dotnet"
        let entry = Reflection.Assembly.GetEntryAssembly() |> Option.ofObj |> Option.map (fun found -> found.Location) |> Option.defaultValue ""

        let failed =
            sizes
            |> List.filter (fun members ->
                let start = ProcessStartInfo(self, UseShellExecute = false)

                if Path.GetFileNameWithoutExtension self = "dotnet" then
                    start.ArgumentList.Add entry

                for part in [ "run"; "--size"; string members; "--share"; string share ] @ (available |> Option.map (fun found -> [ "--avail-mem-mb"; string (found / 1048576L) ]) |> Option.defaultValue []) @ (builds |> Option.map (fun found -> [ "--builds"; string found ]) |> Option.defaultValue []) do
                    start.ArgumentList.Add part

                match Process.Start start with
                | null -> true
                | child ->
                    use child = child
                    child.WaitForExit()
                    child.ExitCode <> 0)

        match failed with
        | [] ->
            printfn "DONE, every check passed"
            0
        | sizes ->
            printfn "FAILED at %A" sizes
            1
    | _ ->
        eprintfn "usage: run --size N [--builds N] [--share 0.6] [--avail-mem-mb N] | all [--sizes 10000,100000,1000000] [--builds N] [--share 0.6] [--avail-mem-mb N]"
        2
