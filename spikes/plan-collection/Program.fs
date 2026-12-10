// SPDX-License-Identifier: MPL-2.0
/// A plan's build, its decisions and the memory it holds, over a scheme of members in a tree six wide, as map-candidates' `plan` measures them, with an orchestrator that interleaves builds of this program over two versions of `Obrys.Eligibility`, so a drift of the machine falls on each alike. A wrong result fails a run, and a time never does.
module internal PlanCollection.Program

open System
open System.Diagnostics
open System.Globalization
open System.IO
open System.Runtime
open Obrys.Store

type STerm = Obrys.Store.Terms.Term

let check (holds: bool) (what: string) : unit =
    if not holds then failwithf "check failed: %s" what

let ok (what: string) (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error failure -> failwithf "check failed: %s: %A" what failure

// ---------------------------------------------------------------------------------------------- the machine

let mib (bytes: int64) : float = float bytes / 1048576.0

/// The memory free to this process, the smaller of the runtime's limit and what the system reports available.
let memoryFree () : int64 =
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

/// Two full, blocking, compacting collections, so what is left is what is held.
let collect () : unit =
    GCSettings.LargeObjectHeapCompactionMode <- GCLargeObjectHeapCompactionMode.CompactOnce
    GC.Collect(2, GCCollectionMode.Forced, true, true)
    GC.WaitForPendingFinalizers()
    GCSettings.LargeObjectHeapCompactionMode <- GCLargeObjectHeapCompactionMode.CompactOnce
    GC.Collect(2, GCCollectionMode.Forced, true, true)

let heldHeap () : int64 =
    collect ()
    GC.GetTotalMemory false

/// What the one object in the holder keeps alive, measured by letting it go.
let heldBy (holder: (obj | null) array) : int64 =
    let held = heldHeap ()
    holder[0] <- null
    held - heldHeap ()

let peakWorkingSet () : int64 =
    use self = Process.GetCurrentProcess()
    self.Refresh()
    self.PeakWorkingSet64

let text (value: float) = value.ToString("0.###", CultureInfo.InvariantCulture)

let result (name: string) (pairs: (string * string) list) : unit =
    printfn "RESULT %s %s" name (pairs |> List.map (fun (key, value) -> key + "=" + value) |> String.concat " ")

let percentile (p: float) (values: float list) : float =
    match values |> List.sort |> Array.ofList with
    | [||] -> nan
    | sorted -> sorted[min (sorted.Length - 1) (int (ceil (p * float sorted.Length)) - 1 |> max 0)]

// ---------------------------------------------------------------------------------------------- the plan over a scheme

/// `plan-copy`'s data: a scheme of members in a tree six wide under c/0, three triples a member, and a hierarchical condition that requires c/0 and so reads the whole scheme.
let planNs = "https://example.org/obrys/plan-copy/"
let skos = "http://www.w3.org/2004/02/skos/core#"
let elg = "https://www.nebularis.org/neuro-semantic/lattice/eligibility#"
let voc = "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#"
let str (n: int) = n.ToString(CultureInfo.InvariantCulture)
let planIri (local: string) : STerm = STerm.Iri(planNs + local)
let conceptName (index: int) : string = "c/" + str index
let planTriple (subject: STerm) (predicate: string) (object: STerm) : Terms.Triple = { Subject = subject; Predicate = STerm.Iri predicate; Object = object }

let loadScheme (dataset: SparqlEngine.Dataset) (members: int) : unit =
    let scheme = planIri "scheme"
    let batch = 10_000

    for start in 0..batch .. members - 1 do
        let triples =
            [ for index in start .. min (members - 1) (start + batch - 1) do
                  yield planTriple (planIri (conceptName index)) (skos + "inScheme") scheme
                  yield planTriple (planIri (conceptName index)) (skos + "prefLabel") (STerm.Literal(conceptName index, None, None))

                  if index > 0 then
                      yield planTriple (planIri (conceptName index)) (skos + "broader") (planIri (conceptName ((index - 1) / 6))) ]

        SparqlEngine.addTriples dataset (Some(planNs + "graph/vocabulary")) triples |> ok "the scheme"

    SparqlEngine.addTriples
        dataset
        None
        [ planTriple (planIri "contract") (voc + "boundScheme") scheme
          planTriple (planIri "walked") (elg + "matchStrategy") (STerm.Iri(elg + "HierarchicalMatch"))
          planTriple (planIri "walked") (elg + "constrainedByContract") (planIri "contract")
          planTriple (planIri "walked") (elg + "requiredConcept") (planIri (conceptName 0)) ]
    |> ok "the condition"

let planContext: Obrys.Eligibility.ResolutionContext = { At = DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero); Scopes = Set.empty }

let decidedAs (plan: Obrys.Eligibility.Plan) (index: int) : string =
    let offered: Obrys.Eligibility.Fact =
        { Subject = SparqlEngine.toEligibility (planIri "question"); Property = SparqlEngine.toEligibility (planIri "offers"); Value = SparqlEngine.toEligibility (planIri (conceptName index)) }

    match Obrys.Eligibility.Evaluation.decide plan [ offered ] with
    | Obrys.Eligibility.Permitted _ -> "Permitted"
    | Obrys.Eligibility.Denied _ -> "Denied"
    | Obrys.Eligibility.Undetermined(reason, _) -> "Undetermined " + string reason

/// A plan of the walked condition, checked: the last member is Permitted, and a concept outside the scheme is outside it.
let checkedPlan (dataset: SparqlEngine.Dataset) (members: int) : Obrys.Eligibility.Plan =
    match SparqlEngine.eligibilityPlan dataset planContext (SparqlEngine.toEligibility (planIri "walked")) with
    | Ok plan ->
        match decidedAs plan (members - 1), decidedAs plan members with
        | "Permitted", "Undetermined OutsideScheme" -> plan
        | last, outside -> failwithf "check failed: the last member decided %s and a concept outside %s" last outside
    | Error failure -> failwithf "check failed: no plan, %A" failure

/// Builds the plan over a scheme of `members` several times, checks that two plans built apart are equal with equal hashes, then decides many members from one, each figure with the collector's pauses beside it.
let planRun (members: int) (builds: int) (decisions: int) : unit =
    let dataset = SparqlEngine.Dataset.Create()
    loadScheme dataset members
    collect ()
    // Two builds to warm, which must give equal plans, since a plan is compared by content.
    let first = checkedPlan dataset members
    let second = checkedPlan dataset members
    check (first = second && hash first = hash second) "two plans built apart are equal with equal hashes"

    let times =
        [ for _ in 1..builds do
              collect ()
              let paused = GC.GetTotalPauseDuration()
              let watch = Stopwatch.StartNew()
              checkedPlan dataset members |> ignore
              let took = watch.Elapsed.TotalMilliseconds
              yield took, (GC.GetTotalPauseDuration() - paused).TotalMilliseconds ]

    // The plan is built in a frame of its own and held only by the holder, so its heap is what letting it go frees.
    let holder = Array.zeroCreate<obj | null> 1
    (fun () -> holder[0] <- box (checkedPlan dataset members)) ()
    let random = Random(7)
    let chosen = Array.init decisions (fun _ -> random.Next members)

    // Each decision walks from the member up to c/0, reading the scheme's members and links once a step.
    let deciding, decidePaused, allocated =
        (fun () ->
            let plan =
                match holder[0] with
                | :? Obrys.Eligibility.Plan as held -> held
                | _ -> failwith "check failed: the holder lost the plan"

            for index in chosen |> Array.truncate 1000 do
                check (decidedAs plan index = "Permitted") "a member is Permitted"

            let paused = GC.GetTotalPauseDuration()
            let before = GC.GetAllocatedBytesForCurrentThread()
            let watch = Stopwatch.StartNew()

            for index in chosen do
                if decidedAs plan index <> "Permitted" then
                    failwith "check failed: a member is not Permitted"

            watch.Elapsed.TotalMilliseconds, (GC.GetTotalPauseDuration() - paused).TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before)
            ()

    let planBytes = heldBy holder
    let build = times |> List.map fst

    result
        "plan"
        [ "members", string members
          "builds", string builds
          "buildMedianMs", text (percentile 0.5 build)
          "buildMinMs", text (List.min build)
          "buildMaxMs", text (List.max build)
          "buildPausedMedianMs", text (percentile 0.5 (times |> List.map snd))
          "decideUs", text (deciding * 1000.0 / float decisions)
          "decidePausedMs", text decidePaused
          "decideAllocBytes", text (float allocated / float decisions)
          "planBytesPerMember", text (float planBytes / float members)
          "peakWorkingSetMiB", text (mib (peakWorkingSet ())) ]

// ---------------------------------------------------------------------------------------------- running children

/// Runs a build of this program as a child, echoes its output, and gives its RESULT lines as maps. A build is named by its program file, or by its dll, which runs under the dotnet that runs this one.
let child (program: string) (args: string list) : Map<string, string> list =
    let host, prefix =
        if program.EndsWith(".dll", StringComparison.Ordinal) then
            (Environment.ProcessPath |> Option.ofObj |> Option.defaultValue "dotnet"), [ program ]
        else
            program, []

    let start = ProcessStartInfo(host, UseShellExecute = false, RedirectStandardOutput = true)

    for part in prefix @ args do
        start.ArgumentList.Add part

    use running = Process.Start start |> Option.ofObj |> Option.defaultWith (fun () -> failwith "a child did not start")
    let found = ResizeArray<Map<string, string>>()

    let rec read () =
        match running.StandardOutput.ReadLine() |> Option.ofObj with
        | None -> ()
        | Some line ->
            printfn "  %s" line

            if line.StartsWith "RESULT " then
                line.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                |> Array.skip 2
                |> Array.choose (fun pair ->
                    match pair.Split('=', 2) with
                    | [| key; value |] -> Some(key, value)
                    | _ -> None)
                |> Map.ofArray
                |> found.Add

            read ()

    read ()
    running.WaitForExit()
    check (running.ExitCode = 0) (sprintf "a child exited %d: %s" running.ExitCode (String.concat " " args))
    List.ofSeq found

/// The median of a figure over runs, with its lowest and highest.
let spread (runs: Map<string, string> list) (key: string) : string =
    let values = runs |> List.choose (Map.tryFind key) |> List.map (fun value -> Double.Parse(value, CultureInfo.InvariantCulture))

    match values with
    | [] -> "-"
    | [ one ] -> text one
    | _ -> sprintf "%s (%s to %s)" (text (percentile 0.5 values)) (text (List.min values)) (text (List.max values))

/// Each size, for each run, every variant in turn, the order reversed on every other run, each in a process of its own. A size whose estimate is over the share of the memory free is skipped and says so.
let allPlan (variants: (string * string) list) (sizes: int list) (runs: int) (share: float) : unit =
    for members in sizes do
        // plan-copy's measure of a load, 2,600 bytes a triple, three triples a member, and a plan of up to 1,000 bytes a member.
        let needed = int64 members * (3L * 2600L + 1000L) + (300L <<< 20)
        let free = memoryFree ()

        if float needed > float free * share then
            printfn "SKIP plan at %d: needs about %.0f MiB, %.0f MiB free, share %.2f" members (mib needed) (mib free) share
        else
            let builds = if members >= 1_000_000 then 3 else 7

            let found =
                [ for run in 1..runs do
                      for name, program in (if run % 2 = 1 then variants else List.rev variants) do
                          printfn "RUN plan %s %d, run %d" name members run
                          yield name, child program [ "plan"; "--size"; string members; "--builds"; string builds ] ]

            for name, _ in variants do
                let mine = found |> List.filter (fun (variant, _) -> variant = name) |> List.collect snd

                for key in [ "buildMedianMs"; "buildPausedMedianMs"; "decideUs"; "decideAllocBytes"; "planBytesPerMember"; "peakWorkingSetMiB" ] do
                    printfn "TABLE plan %d %s %s %s" members name key (spread mine key)

let value (name: string) (args: string list) : string option =
    args |> List.pairwise |> List.tryPick (fun (key, found) -> if key = name then Some found else None)

let intList (value: string) : int list = value.Split ',' |> Array.map int |> List.ofArray

/// Variants as name=program pairs, separated by commas.
let variantList (value: string) : (string * string) list =
    value.Split ','
    |> Array.map (fun pair ->
        match pair.Split('=', 2) with
        | [| name; program |] -> name, program
        | _ -> failwithf "a variant is name=program: %s" pair)
    |> List.ofArray

[<EntryPoint>]
let main (argv: string array) : int =
    let args = List.ofArray argv
    let runs = value "--runs" args |> Option.map int |> Option.defaultValue 5
    let share = value "--share" args |> Option.map (fun found -> Double.Parse(found, CultureInfo.InvariantCulture)) |> Option.defaultValue 0.6

    match args with
    | "plan" :: _ ->
        planRun
            (value "--size" args |> Option.map int |> Option.defaultValue 100_000)
            (value "--builds" args |> Option.map int |> Option.defaultValue 7)
            (value "--decisions" args |> Option.map int |> Option.defaultValue 100_000)
    | "all-plan" :: _ ->
        let self = Reflection.Assembly.GetEntryAssembly() |> Option.ofObj |> Option.map (fun found -> found.Location) |> Option.defaultValue ""
        let variants = value "--variants" args |> Option.map variantList |> Option.defaultValue [ "this", self ]
        allPlan variants (value "--sizes" args |> Option.map intList |> Option.defaultValue [ 10_000; 100_000; 1_000_000 ]) runs share
    | _ ->
        eprintfn "usage: PlanCollection plan --size <n> [--builds 7] [--decisions 100000] | all-plan [--variants name=program,...] [--sizes n,m] [--runs 5] [--share 0.6]"
        exit 2

    0
