// SPDX-License-Identifier: MPL-2.0
/// Each map, set and dictionary on a hot path of the store and the plan, measured in isolation against FSharp.HashCollections' persistent map and set behind our own module, the framework's `Dictionary` and `HashSet`, F#'s `Map` and `Set`, and the frozen collections where a site builds once and reads many times. Each figure comes from a process of its own. A wrong result fails a run, and a time never does.
module internal MapCandidates.Program

open System
open System.Collections.Frozen
open System.Collections.Generic
open System.Diagnostics
open System.Globalization
open System.IO
open System.Runtime
open System.Threading
open Obrys.Store

type STerm = Obrys.Store.Terms.Term
type ETerm = Obrys.Eligibility.Term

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

// ---------------------------------------------------------------------------------------------- the data

let ns = "https://example.org/obrys/log-costs/"
let xsd = "http://www.w3.org/2001/XMLSchema#"
let str (n: int) = n.ToString(CultureInfo.InvariantCulture)

/// A string made anew from another, so a probe never shares an instance with the key it should find, as a term read from the log never does.
let fresh (value: string) : string = String(value.AsSpan())

type Shape =
    | Unique
    | Shared

/// The quad numbered n of a shape, the data of `log-costs`, each string made anew. `unique` is `log-change`'s data, two new terms a quad. `shared` is an asset of ten triples over small pools, 0.41 distinct terms a quad.
let quadOf (shape: Shape) (n: int) : Terms.Quad =
    match shape with
    | Unique ->
        { Graph = Some(ns + "graph/" + str (n % 16))
          Triple = { Subject = STerm.Iri(ns + "thing/" + str n); Predicate = STerm.Iri(ns + "p" + str (n % 40)); Object = STerm.Literal(str n, None, Some(xsd + "integer")) } }
    | Shared ->
        let asset, k = n / 10, n % 10

        let object =
            match k with
            | 0 -> STerm.Iri(ns + "class/" + str (asset % 12))
            | 1 -> STerm.Iri(ns + "status/" + str (asset % 5))
            | 2 -> STerm.Iri(ns + "site/" + str (asset % 500))
            | 3 -> STerm.Iri(ns + "owner/" + str (asset % 200))
            | 4 -> STerm.Iri(ns + "concept/" + str (asset % 3987))
            | 5 -> STerm.Literal("asset " + str asset, None, None)
            | 6 -> STerm.Literal("SN-" + asset.ToString("D8", CultureInfo.InvariantCulture), None, None)
            | 7 -> STerm.Literal(str (asset % 1000), None, Some(xsd + "integer"))
            | 8 -> STerm.Literal("2026-" + (1 + asset % 12).ToString("D2", CultureInfo.InvariantCulture) + "-" + (1 + asset % 28).ToString("D2", CultureInfo.InvariantCulture), None, Some(xsd + "date"))
            | _ -> STerm.Literal("name " + str asset, Some "en", None)

        { Graph = Some(ns + "graph/assets/" + str (asset % 6))
          Triple = { Subject = STerm.Iri(ns + "asset/" + str asset); Predicate = STerm.Iri(ns + "p/" + str k); Object = object } }

let termsOf (quad: Terms.Quad) : STerm list = [ quad.Triple.Subject; quad.Triple.Predicate; quad.Triple.Object ]

let copyTerm (term: STerm) : STerm =
    match term with
    | STerm.Iri value -> STerm.Iri(fresh value)
    | STerm.Literal(lexical, language, datatype) -> STerm.Literal(fresh lexical, Option.map fresh language, Option.map fresh datatype)
    | STerm.Blank value -> STerm.Blank(fresh value)

/// A seeded shuffle, so every run and every candidate looks keys up in the same order.
let shuffled (seed: int) (items: 'a array) : 'a array =
    let copy = Array.copy items
    let random = Random(seed)

    for i in copy.Length - 1 .. -1 .. 1 do
        let j = random.Next(i + 1)
        let held = copy[i]
        copy[i] <- copy[j]
        copy[j] <- held

    copy

/// `count` distinct items in the order the quads first give them, from quad `start` on, none of them in `except`, and the quad after the last read.
let distinctFrom (items: int -> 'a list) (start: int) (count: int) (except: HashSet<'a>) : 'a array * int =
    let seen = HashSet<'a>()
    let found = ResizeArray<'a>(count)
    let mutable n = start

    while found.Count < count do
        for item in items n do
            if found.Count < count && not (except.Contains item) && seen.Add item then
                found.Add item

        n <- n + 1

    found.ToArray(), n

/// Keys, probes equal to each key but no instance of it, in a seeded order, and misses equal to no key. Probes and misses are made in the order they are looked up, so each lies in memory next to the one before, as the terms a reader of the log has just made do, while the keys they meet are spread over the heap.
type Keys<'k> = { Keys: 'k array; Probes: 'k array; Misses: 'k array }

let keysOf (items: int -> 'a list) (copy: 'a -> 'a) (size: int) : Keys<'a> =
    let keys, next = distinctFrom items 0 size (HashSet())
    let misses, _ = distinctFrom items next size (HashSet(keys))
    { Keys = keys; Probes = keys |> shuffled 1 |> Array.map copy; Misses = misses |> shuffled 2 |> Array.map copy }

/// The IRIs a publish's check accepts from an adopted quad of `shared`, in the order it meets them, graph, subject, predicate and object.
let checkedIris (n: int) : string list =
    let quad = quadOf Shared n
    let subject = ns + "adopted/" + str (n / 10)
    let graph = ns + "graph/adopted"

    let others =
        [ quad.Triple.Predicate; quad.Triple.Object ]
        |> List.choose (fun term ->
            match term with
            | STerm.Iri value -> Some value
            | _ -> None)

    graph :: subject :: others

/// A member of a scheme in a tree six wide, as `plan-copy` builds it.
let memberOf (n: int) : ETerm = ETerm.Iri(ns + "c/" + str n)

let copyEligibility (term: ETerm) : ETerm =
    match term with
    | ETerm.Iri value -> ETerm.Iri(fresh value)
    | ETerm.Literal(lexical, language, datatype) -> ETerm.Literal(fresh lexical, Option.map fresh language, Option.map fresh datatype)
    | ETerm.Blank value -> ETerm.Blank(fresh value)

let planKeys (size: int) : Keys<ETerm> =
    let keys = Array.init size memberOf
    { Keys = keys; Probes = keys |> shuffled 1 |> Array.map copyEligibility; Misses = Array.init size (fun n -> size + n) |> shuffled 2 |> Array.map memberOf }

/// The members a member links to by skos:broader, its parent in the tree, none for the root.
let parentsOf (term: ETerm) : ETerm list =
    match term with
    | ETerm.Iri value ->
        let n = Int32.Parse(value.AsSpan(value.LastIndexOf '/' + 1), CultureInfo.InvariantCulture)
        if n = 0 then [] else [ memberOf ((n - 1) / 6) ]
    | _ -> []

/// The XML Schema datatypes the store shares one URI for, as `SparqlEngine.sharedDatatypes` lists them.
let datatypeNames =
    [ "string"; "boolean"; "decimal"; "integer"; "double"; "float"; "date"; "time"; "dateTime"; "dateTimeStamp"; "duration"; "dayTimeDuration"; "yearMonthDuration"
      "gYear"; "gYearMonth"; "gMonth"; "gMonthDay"; "gDay"; "long"; "int"; "short"; "byte"; "nonNegativeInteger"; "positiveInteger"; "nonPositiveInteger"; "negativeInteger"
      "unsignedLong"; "unsignedInt"; "unsignedShort"; "unsignedByte"; "anyURI"; "hexBinary"; "base64Binary"; "language"; "normalizedString"; "token"; "Name"; "NCName"; "NMTOKEN" ]

let datatypeKeys () : Keys<string> =
    let keys = datatypeNames |> List.map (fun name -> xsd + name) |> Array.ofList
    // Literals of the data are mostly integers and dates, so the hits are those two in turn, and the misses are datatypes of our own.
    let probes = Array.init 10_000 (fun n -> fresh (if n % 2 = 0 then xsd + "integer" else xsd + "date"))
    { Keys = keys; Probes = probes; Misses = Array.init 10_000 (fun n -> ns + "datatype/" + str (n % 50)) }

/// The quads of a graph imported in place, as the roll back reads them before it undoes its batches.
let logQuadOf (n: int) : Canonical.LogQuad =
    let quad = quadOf Shared n
    Canonical.acceptQuad { quad with Graph = Some(ns + "graph/in-place") } |> ok "a quad"

let rollbackKeys (size: int) : Keys<Canonical.LogQuad> =
    let keys = Array.init size logQuadOf
    { Keys = keys; Probes = Array.init size id |> shuffled 1 |> Array.map logQuadOf; Misses = Array.init size (fun n -> size + n) |> shuffled 2 |> Array.map logQuadOf }

// ---------------------------------------------------------------------------------------------- cheaper keys

/// Equality of the store's term with no generic F# machinery, each string by ordinal equality and its own hash. It tells apart exactly the terms the generated equality tells apart.
[<Sealed; AllowNullLiteral>]
type TermComparer() =
    static let hashOf (value: string option) =
        match value with
        | Some found -> found.GetHashCode()
        | None -> 0

    static let same (one: string option) (two: string option) =
        match one, two with
        | Some a, Some b -> String.Equals(a, b)
        | None, None -> true
        | _ -> false

    interface IEqualityComparer<STerm> with
        member _.Equals(one: STerm, two: STerm) =
            match one, two with
            | STerm.Iri a, STerm.Iri b -> String.Equals(a, b)
            | STerm.Literal(l1, g1, d1), STerm.Literal(l2, g2, d2) -> String.Equals(l1, l2) && same g1 g2 && same d1 d2
            | STerm.Blank a, STerm.Blank b -> String.Equals(a, b)
            | _ -> false

        member _.GetHashCode(term: STerm) =
            match term with
            | STerm.Iri value -> value.GetHashCode()
            | STerm.Literal(lexical, language, datatype) -> HashCode.Combine(lexical.GetHashCode(), hashOf language, hashOf datatype)
            | STerm.Blank value -> ~~~(value.GetHashCode())

// ---------------------------------------------------------------------------------------------- one cell

let shared = obj ()

/// A pass over probes from one index to another, counting the hits. The pass is a closure called many times, so the runtime compiles it fully before the timed passes, as a long-running store's code is.
let inline passOf (built: 't) (probes: 'k array) ([<InlineIfLambda>] contains: 't -> 'k -> bool) : int -> int -> int =
    fun from until ->
        let mutable found = 0

        for i in from .. until - 1 do
            if contains built probes[i] then
                found <- found + 1

        found

/// The time, allocation and pauses of looking every probe up `passes` times, in chunks of 10,000, after warming.
let timeLookups (probes: int) (pass: int -> int -> int) (expected: int -> int) (label: string) : (string * string) list =
    let chunk = 10_000
    let chunks = (probes + chunk - 1) / chunk
    let passes = max 1 (2_000_000 / probes)

    let run () =
        let mutable found = 0

        for c in 0 .. chunks - 1 do
            found <- found + pass (c * chunk) (min probes ((c + 1) * chunk))

        found

    // Warm: 60 chunk calls at least, then a pause for the runtime's optimising compiler.
    for _ in 1 .. max 1 (60 / chunks) do
        run () |> ignore

    Thread.Sleep 200
    let allocated = GC.GetAllocatedBytesForCurrentThread()
    let paused = GC.GetTotalPauseDuration()
    let watch = Stopwatch.StartNew()
    let mutable found = 0

    for _ in 1 .. passes do
        found <- found + run ()

    let elapsed = watch.Elapsed.TotalMilliseconds
    let operations = float passes * float probes
    check (found = passes * expected probes) (sprintf "%s found %d of %d" label found (passes * expected probes))

    [ label + "Ns", text (elapsed * 1e6 / operations)
      label + "AllocPerOp", text (float (GC.GetAllocatedBytesForCurrentThread() - allocated) / operations)
      label + "PausedMs", text (GC.GetTotalPauseDuration() - paused).TotalMilliseconds ]

/// The heap a value holds, by full collections with it held and then let go. The value is reached only through the holder, so no stale slot of a caller's frame keeps it or a value before it alive.
let heldBy (holder: obj array) : int64 =
    let held = heldHeap ()
    holder[0] <- null
    held - heldHeap ()

/// Builds a collection from the keys, measures what it holds, and looks up every probe and every miss.
let inline cell (keys: Keys<'k>) ([<InlineIfLambda>] build: 'k array -> 't) ([<InlineIfLambda>] contains: 't -> 'k -> bool) : (string * string) list =
    // A build is a closure, so it runs in a frame of its own and leaves nothing it made on this one.
    let built (from: 'k array) (holder: obj array) : unit = holder[0] <- box (build from)

    // Warm the build on a small set first, so the timed build runs compiled code as a store that has run a while does.
    let small = keys.Keys |> Array.truncate 20_000

    for _ in 1 .. 3 do
        built small (Array.zeroCreate 1)

    Thread.Sleep 200
    let holder = Array.zeroCreate<obj> 1
    let before = heldHeap ()
    let allocated = GC.GetAllocatedBytesForCurrentThread()
    let paused = GC.GetTotalPauseDuration()
    let gen0, gen1, gen2 = GC.CollectionCount 0, GC.CollectionCount 1, GC.CollectionCount 2
    let watch = Stopwatch.StartNew()
    built keys.Keys holder
    let buildMs = watch.Elapsed.TotalMilliseconds
    let buildAllocated = GC.GetAllocatedBytesForCurrentThread() - allocated
    let buildPaused = (GC.GetTotalPauseDuration() - paused).TotalMilliseconds
    let collections = sprintf "%d/%d/%d" (GC.CollectionCount 0 - gen0) (GC.CollectionCount 1 - gen1) (GC.CollectionCount 2 - gen2)
    // Measured before the collection is read into this frame, since a copy of a struct collection here would hold it past any release.
    let held = heldHeap () - before
    let size = keys.Keys.Length
    let table = holder[0] :?> 't
    let hits = timeLookups keys.Probes.Length (passOf table keys.Probes contains) id "hit"
    let misses = timeLookups keys.Misses.Length (passOf table keys.Misses contains) (fun _ -> 0) "miss"
    GC.KeepAlive keys

    [ "buildMs", text buildMs
      "buildNsPerEntry", text (buildMs * 1e6 / float size)
      "buildAllocPerEntry", text (float buildAllocated / float size)
      "buildPausedMs", text buildPaused
      "buildCollections", collections
      "bytesPerEntry", text (float held / float size) ]
    @ hits
    @ misses

/// A table filled as replay or a publish's check fills one, a lookup for each occurrence and an add for each first one, over the occurrences of `quads` quads. The lookup and add is called as a function for each occurrence, as `NodeTable.Node` and `OnceAcceptance.Accept` are, so the runtime compiles it fully as it would in a store that has run a while.
let mixCell (alive: obj) (occurrences: 'k array) (distinct: int) (empty: unit -> 't) (getOrAdd: 't -> 'k -> 't) (count: 't -> int) : (string * string) list =
    let fill (holder: obj array) : float =
        let watch = Stopwatch.StartNew()
        let mutable table = empty ()

        for key in occurrences do
            table <- getOrAdd table key

        let elapsed = watch.Elapsed.TotalMilliseconds
        check (count table = distinct) (sprintf "the table holds %d of %d distinct keys" (count table) distinct)
        holder[0] <- box table
        elapsed

    // Two whole fills first, so the timed one runs compiled code and the runtime has sized its heap.
    for _ in 1 .. 2 do
        fill (Array.zeroCreate 1) |> ignore

    Thread.Sleep 200
    collect ()
    let holder = Array.zeroCreate<obj> 1
    let allocated = GC.GetAllocatedBytesForCurrentThread()
    let paused = GC.GetTotalPauseDuration()
    let elapsed = fill holder
    let allocatedNow = GC.GetAllocatedBytesForCurrentThread() - allocated
    let pausedNow = (GC.GetTotalPauseDuration() - paused).TotalMilliseconds
    let held = heldBy holder
    GC.KeepAlive occurrences
    GC.KeepAlive alive

    [ "mixOccurrences", string occurrences.Length
      "mixDistinct", string distinct
      "mixMs", text elapsed
      "mixNs", text (elapsed * 1e6 / float occurrences.Length)
      "mixAllocPerOp", text (float allocatedNow / float occurrences.Length)
      "mixPausedMs", text pausedNow
      "mixBytesPerDistinct", text (float held / float distinct) ]

// ---------------------------------------------------------------------------------------------- the sites and their candidates

/// The sites measured, each with the collection it uses today first.
let sites: (string * string list) list =
    [ "node-shared", [ "dictionary"; "dictionary-termcomparer"; "hashmap"; "hashmap-raw"; "fsmap" ]
      "node-unique", [ "dictionary"; "dictionary-termcomparer"; "hashmap"; "hashmap-raw"; "fsmap" ]
      "plan-members", [ "fsset"; "fastset"; "hashset"; "frozenset" ]
      "plan-links", [ "fsmap"; "fastmap"; "dictionary"; "frozendict" ]
      "publish-iris", [ "dictionary-ordinal"; "dictionary-default"; "hashmap"; "fsmap" ]
      "datatypes", [ "fsmap"; "frozendict"; "dictionary"; "hashmap" ]
      "rollback-quads", [ "fsset"; "fastset"; "hashset" ] ]

let nodeKeys (shape: Shape) (size: int) : Keys<STerm> = keysOf (quadOf shape >> termsOf) copyTerm size

/// The term occurrences of `quads` quads of a shape, as replay meets them, each made anew.
let nodeOccurrences (shape: Shape) (quads: int) : STerm array * int =
    let occurrences = [| for n in 0 .. quads - 1 do yield! termsOf (quadOf shape n) |]
    occurrences, HashSet(occurrences).Count

let irisOccurrences (quads: int) : string array * int =
    let occurrences = [| for n in 0 .. quads - 1 do yield! checkedIris n |]
    occurrences, HashSet(occurrences, StringComparer.Ordinal).Count

let mixLimit = 1_000_000

/// Which part a child measures, `lookup` (a build, then hits and misses) or `mix` (a table filled as the store fills one). Each runs in a process of its own, so neither's garbage or code falls on the other's figures.
type Part =
    | Lookup
    | Mix

let nodeCell (part: Part) (shape: Shape) (candidate: string) (size: int) : (string * string) list =
    let mix = part = Mix && size <= mixLimit
    let keys = if part = Lookup then nodeKeys shape size else { Keys = [||]; Probes = [||]; Misses = [||] }
    let occurrences, distinct = if mix then nodeOccurrences shape size else [||], 0
    let lookup = part = Lookup

    match candidate with
    | "dictionary" ->
        // As `NodeTable.Node`: a lookup, then an add where it misses.
        let getOrAdd (table: Dictionary<STerm, obj>) (key: STerm) =
            match table.TryGetValue key with
            | true, _ -> table
            | _ ->
                table[key] <- shared
                table

        (if lookup then cell keys (fun keys -> keys |> Array.fold getOrAdd (Dictionary<STerm, obj>())) (fun table key -> table.ContainsKey key) else [])
        @ (if mix then mixCell keys occurrences distinct (fun () -> Dictionary<STerm, obj>()) getOrAdd (fun table -> table.Count) else [])
    | "dictionary-termcomparer" ->
        let comparer = TermComparer()

        let getOrAdd (table: Dictionary<STerm, obj>) (key: STerm) =
            match table.TryGetValue key with
            | true, _ -> table
            | _ ->
                table[key] <- shared
                table

        (if lookup then cell keys (fun keys -> keys |> Array.fold getOrAdd (Dictionary<STerm, obj>(comparer))) (fun table key -> table.ContainsKey key) else [])
        @ (if mix then mixCell keys occurrences distinct (fun () -> Dictionary<STerm, obj>(comparer)) getOrAdd (fun table -> table.Count) else [])
    | "hashmap" ->
        let getOrAdd (table: FastMap<STerm, obj>) (key: STerm) =
            match FastMap.tryFind key table with
            | ValueSome _ -> table
            | ValueNone -> FastMap.add key shared table

        (if lookup then cell keys (fun keys -> keys |> Array.fold getOrAdd FastMap.empty) (fun table key -> FastMap.containsKey key table) else [])
        @ (if mix then mixCell keys occurrences distinct (fun () -> FastMap.empty) getOrAdd FastMap.count else [])
    | "hashmap-raw" ->
        // The library called directly, its inlined functions expanded here, to show what our module costs.
        let getOrAdd (table: FSharp.HashCollections.HashMap<STerm, obj>) (key: STerm) =
            match FSharp.HashCollections.HashMap.tryFind key table with
            | ValueSome _ -> table
            | ValueNone -> FSharp.HashCollections.HashMap.add key shared table

        (if lookup then cell keys (fun keys -> keys |> Array.fold getOrAdd FSharp.HashCollections.HashMap.empty) (fun table key -> FSharp.HashCollections.HashMap.containsKey key table) else [])
        @ (if mix then mixCell keys occurrences distinct (fun () -> FSharp.HashCollections.HashMap.empty) getOrAdd FSharp.HashCollections.HashMap.count else [])
    | "fsmap" ->
        let getOrAdd (table: Map<STerm, obj>) (key: STerm) = if table.ContainsKey key then table else Map.add key shared table
        (if lookup then cell keys (fun keys -> keys |> Array.fold getOrAdd Map.empty) (fun table key -> table.ContainsKey key) else [])
        @ (if mix then mixCell keys occurrences distinct (fun () -> Map.empty) getOrAdd (fun table -> table.Count) else [])
    | other -> failwithf "no candidate %s" other

let planMembersCell (candidate: string) (size: int) : (string * string) list =
    let keys = planKeys size

    match candidate with
    | "fsset" -> cell keys Set.ofArray (fun set key -> set.Contains key)
    | "fastset" -> cell keys FastSet.ofSeq (fun set key -> FastSet.contains key set)
    | "hashset" -> cell keys (fun keys -> HashSet<ETerm>(keys)) (fun set key -> set.Contains key)
    | "frozenset" -> cell keys (fun keys -> keys.ToFrozenSet()) (fun set key -> set.Contains key)
    | other -> failwithf "no candidate %s" other

let planLinksCell (candidate: string) (size: int) : (string * string) list =
    let keys = planKeys size
    let pairs (keys: ETerm array) = keys |> Array.map (fun key -> key, parentsOf key)

    match candidate with
    // As the evaluator's step reads it today, `Map.tryFind`, which allocates an option for a hit.
    | "fsmap" -> cell keys (pairs >> Map.ofArray) (fun links key -> (Map.tryFind key links).IsSome)
    | "fastmap" -> cell keys (pairs >> FastMap.ofSeq) (fun links key -> (FastMap.tryFind key links).IsSome)
    | "dictionary" ->
        cell
            keys
            (fun keys ->
                let made = Dictionary<ETerm, ETerm list>(keys.Length)

                for key, parents in pairs keys do
                    made[key] <- parents

                made)
            (fun links key -> links.ContainsKey key)
    | "frozendict" -> cell keys (fun keys -> (pairs keys).ToFrozenDictionary(fst, snd)) (fun links key -> links.ContainsKey key)
    | other -> failwithf "no candidate %s" other

let publishCell (part: Part) (candidate: string) (size: int) : (string * string) list =
    let mix = part = Mix && size <= mixLimit
    let lookup = part = Lookup
    let keys = if lookup then keysOf checkedIris fresh size else { Keys = [||]; Probes = [||]; Misses = [||] }
    let occurrences, distinct = if mix then irisOccurrences size else [||], 0
    let accepted = obj ()

    let inline dictionaryWith (comparer: IEqualityComparer<string> option) =
        let made () =
            match comparer with
            | Some given -> Dictionary<string, obj>(given)
            | None -> Dictionary<string, obj>()

        // As `OnceAcceptance.Accept`: a lookup, then an add where it misses.
        let getOrAdd (table: Dictionary<string, obj>) (key: string) =
            match table.TryGetValue key with
            | true, _ -> table
            | _ ->
                table[key] <- accepted
                table

        (if lookup then cell keys (fun keys -> keys |> Array.fold getOrAdd (made ())) (fun table key -> table.ContainsKey key) else [])
        @ (if mix then mixCell keys occurrences distinct made getOrAdd (fun table -> table.Count) else [])

    match candidate with
    | "dictionary-ordinal" -> dictionaryWith (Some StringComparer.Ordinal)
    | "dictionary-default" -> dictionaryWith None
    | "hashmap" ->
        let getOrAdd (table: FastMap<string, obj>) (key: string) =
            match FastMap.tryFind key table with
            | ValueSome _ -> table
            | ValueNone -> FastMap.add key accepted table

        (if lookup then cell keys (fun keys -> keys |> Array.fold getOrAdd FastMap.empty) (fun table key -> FastMap.containsKey key table) else [])
        @ (if mix then mixCell keys occurrences distinct (fun () -> FastMap.empty) getOrAdd FastMap.count else [])
    | "fsmap" ->
        let getOrAdd (table: Map<string, obj>) (key: string) = if table.ContainsKey key then table else Map.add key accepted table
        (if lookup then cell keys (fun keys -> keys |> Array.fold getOrAdd Map.empty) (fun table key -> table.ContainsKey key) else [])
        @ (if mix then mixCell keys occurrences distinct (fun () -> Map.empty) getOrAdd (fun table -> table.Count) else [])
    | other -> failwithf "no candidate %s" other

let datatypesCell (candidate: string) : (string * string) list =
    let keys = datatypeKeys ()
    let pairs (keys: string array) = keys |> Array.map (fun key -> key, Uri key)

    match candidate with
    // As `datatypeUri` reads it today, `Map.tryFind`.
    | "fsmap" -> cell keys (pairs >> Map.ofArray) (fun table key -> (Map.tryFind key table).IsSome)
    | "frozendict" -> cell keys (fun keys -> (pairs keys).ToFrozenDictionary(fst, snd, StringComparer.Ordinal)) (fun table key -> table.ContainsKey key)
    | "dictionary" ->
        cell
            keys
            (fun keys ->
                let made = Dictionary<string, Uri>(StringComparer.Ordinal)

                for key, uri in pairs keys do
                    made[key] <- uri

                made)
            (fun table key -> table.ContainsKey key)
    | "hashmap" -> cell keys (pairs >> FastMap.ofSeq) (fun table key -> FastMap.containsKey key table)
    | other -> failwithf "no candidate %s" other

let rollbackCell (candidate: string) (size: int) : (string * string) list =
    let keys = rollbackKeys size

    match candidate with
    | "fsset" -> cell keys Set.ofArray (fun set key -> set.Contains key)
    | "fastset" -> cell keys FastSet.ofSeq (fun set key -> FastSet.contains key set)
    | "hashset" -> cell keys (fun keys -> HashSet<Canonical.LogQuad>(keys)) (fun set key -> set.Contains key)
    | other -> failwithf "no candidate %s" other

let runCell (part: Part) (site: string) (candidate: string) (size: int) : unit =
    let figures =
        match site with
        | "node-shared" -> nodeCell part Shared candidate size
        | "node-unique" -> nodeCell part Unique candidate size
        | "plan-members" -> planMembersCell candidate size
        | "plan-links" -> planLinksCell candidate size
        | "publish-iris" -> publishCell part candidate size
        | "datatypes" -> datatypesCell candidate
        | "rollback-quads" -> rollbackCell candidate size
        | other -> failwithf "no site %s" other

    result "cell" ([ "site", site; "candidate", candidate; "size", string size; "part", (if part = Mix then "mix" else "lookup") ] @ figures @ [ "peakWorkingSetMiB", text (mib (peakWorkingSet ())) ])

// ---------------------------------------------------------------------------------------------- the key's own cost

/// The time to hash a key and to compare it with an equal key of another instance, by each comparer a candidate uses, and to order it against an equal key and against its neighbour, as `Map` and `Set` do.
let inline keyCostOf (label: string) (keys: 'k array) (probes: 'k array) (comparers: (string * IEqualityComparer<'k>) list) : unit =
    let size = keys.Length
    // In the probes' own order, so each probe is in memory next to the one before, as a term just read is.
    let order = [| 0 .. size - 1 |]
    let byKey = Dictionary<'k, int>(HashIdentity.Structural)

    for i in 0 .. size - 1 do
        byKey[keys[i]] <- i

    // Each probe paired with its own key, and with the key made just after its own, which shares the longest prefix with it.
    let equalTo = probes |> Array.map (fun probe -> keys[byKey[probe]])
    let neighbour = probes |> Array.map (fun probe -> keys[(byKey[probe] + 1) % size])
    let passes = max 1 (4_000_000 / size)

    let time (label: string) (body: int -> int) =
        for _ in 1 .. 3 do
            let mutable sink = 0

            for i in order do
                sink <- sink + body i

            GC.KeepAlive sink

        Thread.Sleep 100
        let watch = Stopwatch.StartNew()
        let mutable sink = 0

        for _ in 1 .. passes do
            for i in order do
                sink <- sink + body i

        GC.KeepAlive sink
        label, text (watch.Elapsed.TotalMilliseconds * 1e6 / float (passes * size))

    for name, comparer in comparers do
        result
            "keycost"
            [ "keys", label
              "size", string size
              "comparer", name
              time "hashNs" (fun i -> comparer.GetHashCode probes[i])
              time "equalsNs" (fun i -> if comparer.Equals(probes[i], equalTo[i]) then 1 else 0) ]

    let comparison = LanguagePrimitives.FastGenericComparer<'k>

    result
        "keycost"
        [ "keys", label
          "size", string size
          "comparer", "fsharp-comparison"
          time "compareEqualNs" (fun i -> comparison.Compare(probes[i], equalTo[i]))
          time "compareNeighbourNs" (fun i -> comparison.Compare(probes[i], neighbour[i])) ]

let keyCost (size: int) : unit =
    let shared = nodeKeys Shared size
    let unique = nodeKeys Unique size

    let termComparers: (string * IEqualityComparer<STerm>) list =
        [ "default", EqualityComparer<STerm>.Default; "fsharp-structural", HashIdentity.Structural<STerm>; "termcomparer", TermComparer() :> IEqualityComparer<STerm> ]

    keyCostOf "node-shared" shared.Keys shared.Probes termComparers
    keyCostOf "node-unique" unique.Keys unique.Probes termComparers
    let plan = planKeys size
    keyCostOf "plan-member" plan.Keys plan.Probes [ "default", EqualityComparer<ETerm>.Default; "fsharp-structural", HashIdentity.Structural<ETerm> ]
    let iris = keysOf checkedIris fresh size

    keyCostOf
        "publish-iri"
        iris.Keys
        iris.Probes
        [ "ordinal", StringComparer.Ordinal; "default", EqualityComparer<string>.Default; "fsharp-structural", HashIdentity.Structural<string> ]

    let quads = rollbackKeys (min size 1_000_000)
    keyCostOf "rollback-quad" quads.Keys quads.Probes [ "default", EqualityComparer<Canonical.LogQuad>.Default; "fsharp-structural", HashIdentity.Structural<Canonical.LogQuad> ]

// ---------------------------------------------------------------------------------------------- end to end, a plan over a scheme

/// `plan-copy`'s data: a scheme of members in a tree six wide under c/0, three triples a member, and a hierarchical condition that requires c/0 and so reads the whole scheme.
let planNs = "https://example.org/obrys/plan-copy/"
let skos = "http://www.w3.org/2004/02/skos/core#"
let elg = "https://www.nebularis.org/neuro-semantic/lattice/eligibility#"
let voc = "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#"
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

/// Builds the plan over a scheme of `members` several times, then decides many members from it, each figure with the collector's pauses beside it.
let planRun (members: int) (builds: int) (decisions: int) : unit =
    let dataset = SparqlEngine.Dataset.Create()
    loadScheme dataset members
    collect ()
    // Two builds to warm.
    checkedPlan dataset members |> ignore
    checkedPlan dataset members |> ignore

    let times =
        [ for _ in 1 .. builds do
              collect ()
              let paused = GC.GetTotalPauseDuration()
              let watch = Stopwatch.StartNew()
              checkedPlan dataset members |> ignore
              let took = watch.Elapsed.TotalMilliseconds
              yield took, (GC.GetTotalPauseDuration() - paused).TotalMilliseconds ]

    // The plan is built in a frame of its own and held only by the holder, so its heap is what letting it go frees.
    let holder = Array.zeroCreate<obj> 1
    (fun () -> holder[0] <- box (checkedPlan dataset members)) ()
    let random = Random(7)
    let chosen = Array.init decisions (fun _ -> random.Next members)

    // Each decision walks from the member up to c/0, reading the scheme's members and links once a step.
    let deciding, decidePaused =
        (fun () ->
            let plan = holder[0] :?> Obrys.Eligibility.Plan

            for index in chosen |> Array.truncate 1000 do
                check (decidedAs plan index = "Permitted") "a member is Permitted"

            let paused = GC.GetTotalPauseDuration()
            let watch = Stopwatch.StartNew()

            for index in chosen do
                if decidedAs plan index <> "Permitted" then
                    failwith "check failed: a member is not Permitted"

            watch.Elapsed.TotalMilliseconds, (GC.GetTotalPauseDuration() - paused).TotalMilliseconds)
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
          "planBytesPerMember", text (float planBytes / float members)
          "peakWorkingSetMiB", text (mib (peakWorkingSet ())) ]

// ---------------------------------------------------------------------------------------------- running children

let self () : string * string list =
    let path = Environment.ProcessPath |> Option.ofObj |> Option.defaultValue "dotnet"
    let entry = Reflection.Assembly.GetEntryAssembly() |> Option.ofObj |> Option.map (fun found -> found.Location) |> Option.defaultValue ""
    if Path.GetFileNameWithoutExtension path = "dotnet" then path, [ entry ] else path, []

/// Runs this program again as a child, echoes its output, and gives its RESULT lines as maps.
let child (args: string list) : Map<string, string> list =
    let program, prefix = self ()
    let start = ProcessStartInfo(program, UseShellExecute = false, RedirectStandardOutput = true)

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
                |> Array.choose (fun pair -> match pair.Split('=', 2) with | [| key; value |] -> Some(key, value) | _ -> None)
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

/// What one cell needs, keys and probes and misses with their strings, the collection, and room for the collector.
let estimate (site: string) (size: int) : int64 =
    let perKey =
        match site with
        | "rollback-quads" -> 900L
        | "node-shared"
        | "node-unique" -> 700L
        | _ -> 500L

    int64 size * perKey * 3L + (512L <<< 20)

let summaryKeys =
    [ "buildMs"; "buildNsPerEntry"; "buildAllocPerEntry"; "buildPausedMs"; "bytesPerEntry"; "hitNs"; "hitAllocPerOp"; "missNs"; "missAllocPerOp"; "hitPausedMs"; "mixNs"; "mixAllocPerOp"; "mixPausedMs"; "mixBytesPerDistinct"; "peakWorkingSetMiB" ]

/// The parts measured at a site, the mix only where the store fills a table as it goes.
let parts (site: string) (size: int) : string list =
    match site with
    | "node-shared"
    | "node-unique"
    | "publish-iris" when size <= mixLimit -> [ "lookup"; "mix" ]
    | _ -> [ "lookup" ]

let all (only: string list) (sizes: int list) (runs: int) (share: float) : unit =
    for site, candidates in sites do
        if List.isEmpty only || List.contains site only then
            let sizes = if site = "datatypes" then [ datatypeNames.Length ] else sizes

            for size in sizes do
                let needed = estimate site size
                let free = memoryFree ()

                if float needed > float free * share then
                    printfn "SKIP %s at %d: needs about %.0f MiB, %.0f MiB free, share %.2f" site size (mib needed) (mib free) share
                else
                    // Runs outermost, so a drift of the machine falls on every candidate alike.
                    let found =
                        [ for run in 1 .. runs do
                              for candidate in candidates do
                                  for part in parts site size do
                                      printfn "RUN %s %s %d %s, run %d" site candidate size part run
                                      yield! child [ "cell"; "--part"; part; "--site"; site; "--candidate"; candidate; "--size"; string size ] ]

                    for candidate in candidates do
                        let mine = found |> List.filter (fun row -> row.TryFind "candidate" = Some candidate)

                        for key in summaryKeys do
                            if mine |> List.exists (fun row -> row.ContainsKey key) then
                                printfn "TABLE %s %d %s %s %s" site size candidate key (spread mine key)

let allKeyCost (sizes: int list) (runs: int) : unit =
    for size in sizes do
        let found = [ for _ in 1 .. runs -> child [ "keycost"; "--size"; string size ] ] |> List.concat

        for (keys, comparer), rows in found |> List.groupBy (fun row -> row["keys"], row["comparer"]) do
            for key in [ "hashNs"; "equalsNs"; "compareEqualNs"; "compareNeighbourNs" ] do
                if rows |> List.exists (fun row -> row.ContainsKey key) then
                    printfn "TABLE keycost %d %s %s %s %s" size keys comparer key (spread rows key)

let allPlan (sizes: int list) (runs: int) (share: float) : unit =
    for members in sizes do
        // plan-copy's measure of a load, 2,600 bytes a triple, three triples a member, and a plan of up to 1,000 bytes a member.
        let needed = int64 members * (3L * 2600L + 1000L) + (300L <<< 20)
        let free = memoryFree ()

        if float needed > float free * share then
            printfn "SKIP plan at %d: needs about %.0f MiB, %.0f MiB free, share %.2f" members (mib needed) (mib free) share
        else
            let builds = if members >= 1_000_000 then 3 else 7
            let found = [ for _ in 1 .. runs -> child [ "plan"; "--size"; string members; "--builds"; string builds ] ] |> List.concat

            for key in [ "buildMedianMs"; "buildPausedMedianMs"; "decideUs"; "planBytesPerMember"; "peakWorkingSetMiB" ] do
                printfn "TABLE plan %d %s %s" members key (spread found key)

let value (name: string) (args: string list) : string option =
    args |> List.pairwise |> List.tryPick (fun (key, found) -> if key = name then Some found else None)

let intList (value: string) : int list = value.Split ',' |> Array.map int |> List.ofArray

[<EntryPoint>]
let main (argv: string array) : int =
    let args = List.ofArray argv
    let size () = value "--size" args |> Option.map int |> Option.defaultValue 100_000
    let sizes () = value "--sizes" args |> Option.map intList |> Option.defaultValue [ 10_000; 100_000; 1_000_000; 5_000_000 ]
    let runs = value "--runs" args |> Option.map int |> Option.defaultValue 3
    let share = value "--share" args |> Option.map (fun found -> Double.Parse(found, CultureInfo.InvariantCulture)) |> Option.defaultValue 0.6

    match args with
    | "cell" :: _ -> runCell (if value "--part" args = Some "mix" then Mix else Lookup) (value "--site" args |> Option.defaultValue "") (value "--candidate" args |> Option.defaultValue "") (size ())
    | "keycost" :: _ -> keyCost (size ())
    | "all" :: _ -> all (value "--sites" args |> Option.map (fun found -> found.Split ',' |> List.ofArray) |> Option.defaultValue []) (sizes ()) runs share
    | "all-keycost" :: _ -> allKeyCost (sizes ()) runs
    | "plan" :: _ -> planRun (size ()) (value "--builds" args |> Option.map int |> Option.defaultValue 7) (value "--decisions" args |> Option.map int |> Option.defaultValue 100_000)
    | "all-plan" :: _ -> allPlan (value "--sizes" args |> Option.map intList |> Option.defaultValue [ 10_000; 100_000; 1_000_000 ]) runs share
    | _ ->
        eprintfn "usage: MapCandidates cell --site <site> --candidate <candidate> --size <n> [--part lookup|mix] | keycost --size <n> | all [--sites a,b] [--sizes n,m] [--runs 3] [--share 0.6] | all-keycost [--sizes n,m] | plan --size <n> [--builds 7] [--decisions 100000] | all-plan [--sizes n,m] [--runs 3] [--share 0.6]"
        exit 2

    0
