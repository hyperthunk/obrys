// SPDX-License-Identifier: MPL-2.0
/// OB-3c6's measurements of the log as built: what holds a replayed dataset's memory, what start-up costs and the share of each check, the collector's modes beside readers, a writer and a plan, and the publish of an adoption with the pieces of its check timed apart. The store's sources are compiled in, so the program measures the store's own code and reaches its internal operations. A wrong result fails a run, and a time never does.
module internal LogCosts.Program

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Numerics
open System.Runtime
open System.Security.Cryptography
open System.Text
open System.Threading
open System.Threading.Tasks
open Obrys.Store
open Obrys.Store.Log
open Obrys.Store.Sqlite
open Obrys.Store.SparqlEngine
open Obrys.Store.Commit
open Obrys.Store.Terms

let ok (what: string) (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error failure -> failwithf "check failed: %s: %A" what failure

let check (holds: bool) (what: string) : unit =
    if not holds then failwithf "check failed: %s" what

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

let diskFree (folder: string) : int64 = DriveInfo(folder).AvailableFreeSpace

/// Two full, blocking, compacting collections with the large object heap compacted, so what is left is what is held.
let collect () : unit =
    GCSettings.LargeObjectHeapCompactionMode <- GCLargeObjectHeapCompactionMode.CompactOnce
    GC.Collect(2, GCCollectionMode.Forced, true, true)
    GC.WaitForPendingFinalizers()
    GCSettings.LargeObjectHeapCompactionMode <- GCLargeObjectHeapCompactionMode.CompactOnce
    GC.Collect(2, GCCollectionMode.Forced, true, true)

let heldHeap () : int64 =
    collect ()
    GC.GetTotalMemory false

let processFigures () : int64 * int64 =
    use self = Process.GetCurrentProcess()
    self.Refresh()
    self.WorkingSet64, self.PeakWorkingSet64

let ms (ticks: int64) : float = float ticks * 1000.0 / float Stopwatch.Frequency

let percentile (p: float) (values: float seq) : float =
    match values |> Seq.sort |> Array.ofSeq with
    | [||] -> nan
    | sorted -> sorted[min (sorted.Length - 1) (int (ceil (p * float sorted.Length)) - 1 |> max 0)]

let timed (body: unit -> 'a) : 'a * float =
    let start = Stopwatch.GetTimestamp()
    let result = body ()
    result, ms (Stopwatch.GetTimestamp() - start)

/// A call's time, and its time less the collector's pauses while it ran, which stop every thread whether or not it waits for the lock.
let timedLessCollector (body: unit -> 'a) : 'a * float * float =
    let paused = GC.GetTotalPauseDuration()
    let result, took = timed body
    result, took, max 0.0 (took - (GC.GetTotalPauseDuration() - paused).TotalMilliseconds)

/// One line a parent reads, `RESULT <name> key=value ...`.
let result (name: string) (pairs: (string * string) list) : unit =
    printfn "RESULT %s %s" name (pairs |> List.map (fun (key, value) -> key + "=" + value) |> String.concat " ")
    Console.Out.Flush()

let f1 (value: float) = value.ToString("0.0", Globalization.CultureInfo.InvariantCulture)
let f3 (value: float) = value.ToString("0.000", Globalization.CultureInfo.InvariantCulture)

// ---------------------------------------------------------------------------------------------- the data

let ns = "https://example.org/obrys/log-costs/"
let xsd = "http://www.w3.org/2001/XMLSchema#"
let skos = "http://www.w3.org/2004/02/skos/core#"
let elg = "https://www.nebularis.org/neuro-semantic/lattice/eligibility#"
let voc = "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#"

/// The two shapes of data. `unique` is log-change's, every subject and object new, so a quad shares only its predicate and graph. `shared` is near five-million-triples', assets of ten triples sharing a subject, with objects from small pools and three unique literals an asset.
type Shape =
    | Unique
    | Shared

let shapeOf (text: string) : Shape =
    match text with
    | "unique" -> Unique
    | "shared" -> Shared
    | other -> failwithf "no shape %s" other

let shapeName (shape: Shape) : string =
    match shape with
    | Unique -> "unique"
    | Shared -> "shared"

/// The quad numbered n of a shape. Every string is made anew for each quad, as a reader of the log makes it.
let quadOf (shape: Shape) (n: int) : Quad =
    match shape with
    | Unique ->
        { Graph = Some(sprintf "%sgraph/%d" ns (n % 16))
          Triple = { Subject = Iri(sprintf "%sthing/%d" ns n); Predicate = Iri(sprintf "%sp%d" ns (n % 40)); Object = Literal(string n, None, Some(xsd + "integer")) } }
    | Shared ->
        let asset, k = n / 10, n % 10

        let object =
            match k with
            | 0 -> Iri(sprintf "%sclass/%d" ns (asset % 12))
            | 1 -> Iri(sprintf "%sstatus/%d" ns (asset % 5))
            | 2 -> Iri(sprintf "%ssite/%d" ns (asset % 500))
            | 3 -> Iri(sprintf "%sowner/%d" ns (asset % 200))
            | 4 -> Iri(sprintf "%sconcept/%d" ns (asset % 3987))
            | 5 -> Literal(sprintf "asset %d" asset, None, None)
            | 6 -> Literal(sprintf "SN-%08d" asset, None, None)
            | 7 -> Literal(string (asset % 1000), None, Some(xsd + "integer"))
            | 8 -> Literal(sprintf "2026-%02d-%02d" (1 + asset % 12) (1 + asset % 28), None, Some(xsd + "date"))
            | _ -> Literal(sprintf "name %d" asset, Some "en", None)

        { Graph = Some(sprintf "%sgraph/assets/%d" ns (asset % 6))
          Triple = { Subject = Iri(sprintf "%sasset/%d" ns asset); Predicate = Iri(sprintf "%sp/%d" ns k); Object = object } }

let conditions = ns + "graph/conditions"
let vocabulary = ns + "graph/vocabulary"
let edits = ns + "graph/edits"
let concept (index: int) : string = sprintf "%sc/%d" ns index
let scheme = ns + "scheme"

/// The seven quads of the two conditions plan-copy uses: a hierarchical one that requires c/0 and so reads the scheme, and an exact one that reads no scheme, the short read.
let conditionQuads: Quad list =
    let q (s: string) (p: string) (o: Term) = { Graph = Some conditions; Triple = { Subject = Iri(ns + s); Predicate = Iri p; Object = o } }

    [ q "contract" (voc + "boundScheme") (Iri scheme)
      q "walked" (elg + "matchStrategy") (Iri(elg + "HierarchicalMatch"))
      q "walked" (elg + "constrainedByContract") (Iri(ns + "contract"))
      q "walked" (elg + "requiredConcept") (Iri(concept 0))
      q "short" (elg + "matchStrategy") (Iri(elg + "ExactMatch"))
      q "short" (elg + "constrainedByContract") (Iri(ns + "contract"))
      q "short" (elg + "requiredConcept") (Iri(concept 1)) ]

/// The quads of the work's log: the conditions, a scheme of members in a tree six wide, three triples a member, then shared assets to the size.
let workQuad (members: int) (n: int) : Quad =
    let schemeQuads = 3 * members - 1

    if n < 7 then
        conditionQuads[n]
    elif n < 7 + schemeQuads then
        let i = n - 7
        // Member 0 has no broader, so its two quads come first, then three for each member after it.
        let index, part = if i < 2 then 0, i else 1 + (i - 2) / 3, (i - 2) % 3
        let triple (p: string) (o: Term) = { Graph = Some vocabulary; Triple = { Subject = Iri(concept index); Predicate = Iri(skos + p); Object = o } }

        match part with
        | 0 -> triple "inScheme" (Iri scheme)
        | 1 -> triple "prefLabel" (Literal(sprintf "c/%d" index, None, None))
        | _ -> triple "broader" (Iri(concept ((index - 1) / 6)))
    else
        quadOf Shared (n - 7 - schemeQuads)

// ---------------------------------------------------------------------------------------------- the log

let record = LogText.create "record" "{\"by\":\"the log-costs spike\"}" |> ok "the record"
let options (path: string) : SqliteLog.Options = { Path = path; Caps = Caps.Default; BusyTimeout = TimeSpan.FromSeconds 5.0 }
let baseTime = DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero)
let metadataAt (millis: int64) = CommitMetadata.create "log-costs" "spike-principal" (baseTime.AddMilliseconds(float millis)) |> ok "the metadata"

/// Fills a new log at the path with the quads given, each entry adding up to `perEntry` of them, by appending sealed entries directly, as `change` writes them but with no dataset beside it, so a fill holds no graph. Replay checks every entry again. Gives the count of entries.
let fill (path: string) (count: int) (quadAt: int -> Quad) (perEntry: int) : int =
    SqliteLog.create (options path) record |> ok "create"
    use log = SqliteLog.openFile (options path) |> ok "open"
    let epoch = log.Epoch() |> ok "the epoch"
    let entries = (count + perEntry - 1) / perEntry

    let rec next (e: int) (head: Position option) (stamp: Stamp option) =
        if e < entries then
            let quads = [ for n in e * perEntry .. min count ((e + 1) * perEntry) - 1 -> quadAt n ]
            let patch = Patch.ofQuads quads [] |> ok "a patch"
            let metadata = metadataAt (int64 e)
            let stamped = Commit.nextStamp metadata.Time stamp |> ok "a stamp"
            let text = LogText.create "metadata" (Commit.seal (Commit.record Obrys.Domain.Namespaces.ChangeCause metadata stamped Commit.Authoritative) |> ok "the door") |> ok "the metadata"
            let compressed, digest = Patch.seal log.Caps patch |> ok "the seal"
            let position = log.Append({ Epoch = epoch; Head = head |> Option.map (fun p -> p.Sequence) }, { Metadata = text; Patch = compressed; Digest = digest }) |> ok "an append"
            next (e + 1) (Some position) (Some stamped)

    next 0 None None
    entries

let openAt (path: string) : Dataset = openDataset (SqliteLog.openFile (options path) |> ok "open") Development |> ok "open the dataset"

/// The quads readers see, counted by a query of constant text.
let countQuads (dataset: Dataset) : int64 =
    match runQuery dataset "SELECT (COUNT(*) AS ?n) WHERE { GRAPH ?g { ?s ?p ?o } }" with
    | Ok(Solutions(_, [ row ])) ->
        match Map.tryFind "n" row with
        | Some(Literal(lexical, _, _)) -> int64 lexical
        | other -> failwithf "check failed: the count gave %A" other
    | other -> failwithf "check failed: the count gave %A" other

// ---------------------------------------------------------------------------------------------- the engine's nodes, as the store makes them

/// A node of a term, made anew, as the store's `toNode` makes it.
let nodeOf (term: Term) : VDS.RDF.INode =
    match term with
    | Iri iri -> VDS.RDF.UriNode(Uri iri) :> VDS.RDF.INode
    | Literal(lexical, Some language, _) -> VDS.RDF.LiteralNode(lexical, language, false) :> VDS.RDF.INode
    | Literal(lexical, None, Some datatype) -> VDS.RDF.LiteralNode(lexical, Uri datatype, false) :> VDS.RDF.INode
    | Literal(lexical, None, None) -> VDS.RDF.LiteralNode(lexical, false) :> VDS.RDF.INode
    | Blank id -> VDS.RDF.BlankNode id :> VDS.RDF.INode

/// The store's private `engineTriple`, `holds` and `applyQuads`, copied so the replay's parts can be timed apart. Each is the store's code with a node maker passed in.
let engineTriple (node: Term -> VDS.RDF.INode) (quad: Canonical.LogQuad) : VDS.RDF.Triple =
    let triple = (Canonical.toQuad quad).Triple
    VDS.RDF.Triple(node triple.Subject, node triple.Predicate, node triple.Object)

let graphNode (quad: Canonical.LogQuad) : VDS.RDF.IRefNode = VDS.RDF.UriNode(Uri quad.Graph.Text) :> VDS.RDF.IRefNode

let holds (store: VDS.RDF.TripleStore) (quad: Canonical.LogQuad) : bool =
    let name = graphNode quad
    store.HasGraph name && store[name].ContainsTriple(engineTriple nodeOf quad)

let applyQuads (node: Term -> VDS.RDF.INode) (store: VDS.RDF.TripleStore) (removed: Canonical.LogQuad seq) (added: Canonical.LogQuad seq) : unit =
    for quad in removed do
        store[graphNode quad].Retract(engineTriple node quad) |> ignore

    for quad in added do
        let name = graphNode quad

        if not (store.HasGraph name) then
            store.Add(new VDS.RDF.Graph(name)) |> ignore

        store[name].Assert(engineTriple node quad) |> ignore

/// A node maker that gives one node for each distinct term, and the table it keeps.
let sharingNodes () : (Term -> VDS.RDF.INode) * Dictionary<Term, VDS.RDF.INode> =
    let table = Dictionary<Term, VDS.RDF.INode>()

    (fun term ->
        match table.TryGetValue term with
        | true, found -> found
        | _ ->
            let made = nodeOf term
            table[term] <- made
            made),
    table

// ---------------------------------------------------------------------------------------------- what holds the memory

/// Distinct objects the triples of some graphs reach, counted by reference: triples, nodes, URIs and strings.
let census (graphs: VDS.RDF.IGraph seq) : (string * string) list =
    let nodes = HashSet<obj>(ReferenceEqualityComparer.Instance)
    let uris = HashSet<obj>(ReferenceEqualityComparer.Instance)
    let strings = HashSet<obj>(ReferenceEqualityComparer.Instance)
    let distinctTerms = HashSet<VDS.RDF.INode>()
    let mutable triples = 0L

    for graph in graphs do
        for triple in graph.Triples do
            triples <- triples + 1L

            for node in [ triple.Subject; triple.Predicate; triple.Object ] do
                nodes.Add node |> ignore
                distinctTerms.Add node |> ignore

                match node with
                | :? VDS.RDF.IUriNode as iri ->
                    uris.Add iri.Uri |> ignore
                    strings.Add iri.Uri.OriginalString |> ignore
                | :? VDS.RDF.ILiteralNode as literal ->
                    strings.Add literal.Value |> ignore

                    match Option.ofObj literal.DataType with
                    | Some datatype ->
                        uris.Add datatype |> ignore
                        strings.Add datatype.OriginalString |> ignore
                    | None -> ()

                    match Option.ofObj literal.Language with
                    | Some language when language <> "" -> strings.Add language |> ignore
                    | _ -> ()
                | _ -> ()

    let per (count: int) = f3 (float count / float triples)

    [ "triples", string triples
      "distinctTerms", string distinctTerms.Count
      "nodeObjects", string nodes.Count
      "uriObjects", string uris.Count
      "stringObjects", string strings.Count
      "termsPerTriple", per distinctTerms.Count
      "nodesPerTriple", per nodes.Count
      "urisPerTriple", per uris.Count
      "stringsPerTriple", per strings.Count ]

/// How a graph-API load makes its nodes, one thing varied at a time.
type Load =
    /// One node for each distinct term, as five-million-triples' replay did.
    | GraphShared
    /// A new node, URI and string for each term of each quad, as the store's replay makes them.
    | GraphUnshared
    /// A new node for each term of each quad, over one URI object for each distinct IRI.
    | GraphSharedUris
    /// A new node and URI for each term of each quad, over one string for each distinct text.
    | GraphInternedStrings

let loadOf (text: string) : Load =
    match text with
    | "graph-shared" -> GraphShared
    | "graph-unshared" -> GraphUnshared
    | "graph-shared-uris" -> GraphSharedUris
    | "graph-interned-strings" -> GraphInternedStrings
    | other -> failwithf "no load %s" other

/// Loads quads into a new store by the graph API, as the store's apply does, with nodes made as the load says.
let loadGraph (load: Load) (count: int) (quadAt: int -> Quad) : VDS.RDF.TripleStore =
    let store = new VDS.RDF.TripleStore()
    let graphs = Dictionary<string, VDS.RDF.IGraph>()
    let shared, _ = sharingNodes ()
    let uris = Dictionary<string, Uri>()
    let strings = Dictionary<string, string>()

    let uri (text: string) =
        match uris.TryGetValue text with
        | true, found -> found
        | _ ->
            let made = Uri text
            uris[text] <- made
            made

    let intern (text: string) =
        match strings.TryGetValue text with
        | true, found -> found
        | _ ->
            strings[text] <- text
            text

    let node (term: Term) : VDS.RDF.INode =
        match load, term with
        | GraphShared, _ -> shared term
        | GraphUnshared, _ -> nodeOf term
        | GraphSharedUris, Iri iri -> VDS.RDF.UriNode(uri iri) :> VDS.RDF.INode
        | GraphSharedUris, Literal(lexical, None, Some datatype) -> VDS.RDF.LiteralNode(lexical, uri datatype, false) :> VDS.RDF.INode
        | GraphSharedUris, _ -> nodeOf term
        | GraphInternedStrings, Iri iri -> nodeOf (Iri(intern iri))
        | GraphInternedStrings, Literal(lexical, language, datatype) -> nodeOf (Literal(intern lexical, Option.map intern language, Option.map intern datatype))
        | GraphInternedStrings, _ -> nodeOf term

    for n in 0 .. count - 1 do
        let quad = quadAt n
        let name = Option.defaultValue "" quad.Graph

        let graph =
            match graphs.TryGetValue name with
            | true, found -> found
            | _ ->
                let made = new VDS.RDF.Graph(VDS.RDF.UriNode(Uri name)) :> VDS.RDF.IGraph
                store.Add made |> ignore
                graphs[name] <- made
                made

        graph.Assert(VDS.RDF.Triple(node quad.Triple.Subject, node quad.Triple.Predicate, node quad.Triple.Object)) |> ignore

    store

/// The heap held after a load, by forced full collections before and after, the heap before any collection, the working set and its peak.
let memoryOf (name: string) (shape: Shape) (count: int) (body: unit -> obj) (keep: obj -> (string * string) list) : unit =
    let before = heldHeap ()
    let held, took = timed body
    let uncollected = GC.GetTotalMemory false
    let after = heldHeap ()
    let workingSet, peakSet = processFigures ()
    let extra = keep held
    GC.KeepAlive held
    let bytes = after - before

    result
        "memory"
        ([ "load", name
           "shape", shapeName shape
           "size", string count
           "seconds", f3 (took / 1000.0)
           "heapMiB", f1 (mib bytes)
           "bytesPerQuad", f1 (float bytes / float count)
           "beforeCollectionMiB", f1 (mib (uncollected - before))
           "workingSetMiB", f1 (mib workingSet)
           "peakWorkingSetMiB", f1 (mib peakSet) ]
         @ extra)

/// Bytes held by one object of a kind, from an array of fresh ones less the array.
let unitCost (name: string) (count: int) (make: int -> obj) : unit =
    let before = heldHeap ()
    let made = Array.init count make
    let after = heldHeap ()
    GC.KeepAlive made
    let bytes = float (after - before - int64 count * 8L) / float count
    result "unit" [ "object", name; "bytes", f1 bytes ]

let units () : unit =
    let count = 200_000
    // Each IRI as long as the unique shape's subjects, about 45 characters.
    let text (i: int) = sprintf "%sthing/%d" ns (1_000_000 + i)
    unitCost "string of 45 characters" count (fun i -> (text i :> obj))

    unitCost "Uri over its own string, its absolute form read" count (fun i ->
        let made = Uri(text i)
        made.AbsoluteUri |> ignore
        made.GetHashCode() |> ignore
        (made :> obj))

    unitCost "Uri over its own string, nothing read" count (fun i -> (Uri(text i) :> obj))

    unitCost "UriNode over its own Uri and string, hashed and compared" count (fun i ->
        let made = VDS.RDF.UriNode(Uri(text i))
        made.GetHashCode() |> ignore
        made.Equals(VDS.RDF.UriNode(Uri(text i))) |> ignore
        (made :> obj))

    let integer = Uri(xsd + "integer")

    unitCost "typed LiteralNode over its own lexical form and a shared datatype, hashed" count (fun i ->
        let made = VDS.RDF.LiteralNode(string (1_000_000 + i), integer, false)
        made.GetHashCode() |> ignore
        (made :> obj))

    unitCost "typed LiteralNode over its own lexical form and its own datatype Uri, hashed" count (fun i ->
        let made = VDS.RDF.LiteralNode(string (1_000_000 + i), Uri(xsd + "integer"), false)
        made.GetHashCode() |> ignore
        (made :> obj))

    // A triple of nodes made before, asserted in a graph: the triple and the engine's indexes alone.
    let nodes = Array.init (count * 3) (fun i -> nodeOf (Iri(sprintf "%sn/%d" ns i)))
    let graph = new VDS.RDF.Graph(VDS.RDF.UriNode(Uri(ns + "graph/units")))
    let before = heldHeap ()

    for i in 0 .. count - 1 do
        graph.Assert(VDS.RDF.Triple(nodes[3 * i], nodes[3 * i + 1], nodes[3 * i + 2])) |> ignore

    let after = heldHeap ()
    GC.KeepAlive nodes
    GC.KeepAlive graph
    result "unit" [ "object", "a triple of nodes made before, asserted in a graph, with its index entries"; "bytes", f1 (float (after - before) / float count) ]

// ---------------------------------------------------------------------------------------------- replay

/// Opens a dataset from its log through the store's `openDataset`, and gives its figures, then disposes it and gives what is left.
let startup (path: string) (entries: int) (count: int) (counted: bool) : unit =
    let before = heldHeap ()
    let allocatedBefore = GC.GetTotalAllocatedBytes true
    let pausedBefore = GC.GetTotalPauseDuration()
    let gen2Before = GC.CollectionCount 2

    let figures =
        let dataset, took = timed (fun () -> openAt path)
        let paused = (GC.GetTotalPauseDuration() - pausedBefore).TotalMilliseconds
        let gen2 = GC.CollectionCount 2 - gen2Before
        let allocated = GC.GetTotalAllocatedBytes true - allocatedBefore
        let uncollected = GC.GetTotalMemory false
        let after = heldHeap ()
        let workingSet, peakSet = processFigures ()
        check (position dataset |> ok "the position" |> Option.map (fun p -> p.Sequence.Value) = Some(int64 entries)) "the head is the last entry"

        if counted then
            check (countQuads dataset = int64 count) "readers see every quad"

        (dataset :> IDisposable).Dispose()

        [ "size", string count
          "entries", string entries
          "seconds", f3 (took / 1000.0)
          "microsPerQuad", f1 (took * 1000.0 / float count)
          "heapMiB", f1 (mib (after - before))
          "bytesPerQuad", f1 (float (after - before) / float count)
          "beforeCollectionMiB", f1 (mib (uncollected - before))
          "allocatedMiB", f1 (mib allocated)
          "collectorPausedMs", f1 paused
          "gen2", string gen2
          "workingSetMiB", f1 (mib workingSet)
          "peakWorkingSetMiB", f1 (mib peakSet) ]

    let left = heldHeap ()
    result "startup" (figures @ [ "afterDisposeMiB", f1 (mib (left - before)) ])

/// Replays a log by the store's internal `rebuild`, which `openDataset` runs, and counts what its store holds.
let replayCensus (path: string) (count: int) : unit =
    use log = SqliteLog.openFile (options path) |> ok "open"
    let rebuilt = rebuild log |> ok "the replay"
    result "census" ([ "load", "replay"; "size", string count ] @ census rebuilt.RebuiltStore.Graphs)

/// The parts of a replay timed apart, by a copy of `rebuild`'s loop over the store's own functions: the cursor, the metadata, gzip, the digest, the canonical reader, the patch rules and the apply. Within the reader, the acceptance of each IRI and the line written again are measured by a second pass apart and not counted twice. With `sharing`, the apply makes one node for each distinct term, the candidate fix.
let breakdown (path: string) (count: int) (sharing: bool) : unit =
    let before = heldHeap ()
    use log = SqliteLog.openFile (options path) |> ok "open"
    let store = new VDS.RDF.TripleStore()
    let engine = new VDS.RDF.Query.Datasets.InMemoryDataset(store, false)
    let node, table = if sharing then sharingNodes () else nodeOf, Dictionary()
    let clocks = Array.zeroCreate<int64> 9
    let names = [| "cursor"; "metadata"; "gzip"; "digest"; "reader"; "rules"; "apply"; "ofReaderIriCheck"; "ofReaderLineAgain" |]

    let lap (index: int) (start: int64) =
        let now = Stopwatch.GetTimestamp()
        clocks[index] <- clocks[index] + (now - start)
        now

    let acceptIris (quad: Canonical.LogQuad) =
        let one (iri: string) = Canonical.acceptIri iri |> ok "an IRI" |> ignore
        one quad.Subject.Text
        one quad.Predicate.Text
        one quad.Graph.Text

        match (Canonical.toQuad quad).Triple.Object with
        | Iri iri -> one iri
        | Literal(_, _, Some datatype) -> one datatype
        | _ -> ()

    let cursor = log.ReadFrom Sequence.first |> ok "the cursor"
    use cursor = cursor
    let start = Stopwatch.GetTimestamp()

    let rec next (stamp: Stamp option) (quads: int64) (entries: int) =
        let t0 = Stopwatch.GetTimestamp()

        match cursor.Next() |> ok "a row" with
        | None -> quads, entries
        | Some row ->
            let t1 = lap 0 t0
            let recorded = Commit.read row.Entry.Metadata.Text |> ok "the metadata"
            check (stamp |> Option.forall (fun before -> recorded.Stamp > before)) "the stamps rise"
            let t2 = lap 1 t1
            let text = LogCompression.decompress log.Caps row.Entry.Patch |> ok "gzip"
            let t3 = lap 2 t2
            check ((Patch.digestOfBytes (Encoding.UTF8.GetBytes text)).Hex = row.Entry.Digest.Hex) "the digest"
            let t4 = lap 3 t3
            let patch = Patch.read text |> ok "the reader"
            let t5 = lap 4 t4
            Patch.checkAgainst (holds store) patch |> ok "the patch rules"
            let t6 = lap 5 t5
            applyQuads node store patch.Removed patch.Added
            engine.Flush()
            let t7 = lap 6 t6

            for quad in patch.Added do
                acceptIris quad

            for quad in patch.Removed do
                acceptIris quad

            let t8 = lap 7 t7

            for quad in patch.Added do
                Canonical.line quad |> ignore

            for quad in patch.Removed do
                Canonical.line quad |> ignore

            lap 8 t8 |> ignore
            next (Some recorded.Stamp) (quads + int64 (patch.Added.Length + patch.Removed.Length)) (entries + 1)

    let quads, entries = next None 0L 0
    let wall = ms (Stopwatch.GetTimestamp() - start) - ms clocks[7] - ms clocks[8]
    let tableSize = table.Count
    table.Clear()
    table.TrimExcess()
    let held = store.Graphs |> Seq.sumBy (fun graph -> int64 graph.Triples.Count)
    check (held = int64 count && quads = int64 count) "the replay holds every quad"
    let after = heldHeap ()
    let _, peakSet = processFigures ()
    GC.KeepAlive store
    let parts = clocks |> Array.mapi (fun index ticks -> names[index] + "Ms", f1 (ms ticks)) |> List.ofArray

    result
        "breakdown"
        ([ "size", string count
           "entries", string entries
           "sharing", string sharing
           "seconds", f3 (wall / 1000.0)
           "heapMiB", f1 (mib (after - before))
           "bytesPerQuad", f1 (float (after - before) / float count)
           "peakWorkingSetMiB", f1 (mib peakSet)
           "distinctTermsShared", string tableSize ]
         @ parts)

/// Fills a log by `change` on a dataset, and gives the heap the live dataset holds, against which a replay of the same log is compared.
let live (folder: string) (shape: Shape) (count: int) : unit =
    let path = Path.Combine(folder, sprintf "live-%s-%d.db" (shapeName shape) count)
    SqliteLog.create (options path) record |> ok "create"
    let perEntry = 500

    memoryOf "live" shape count (fun () ->
        let dataset = openAt path

        for e in 0 .. (count + perEntry - 1) / perEntry - 1 do
            change dataset (metadataAt (int64 e)) [ for n in e * perEntry .. min count ((e + 1) * perEntry) - 1 -> quadOf shape n ] [] |> ok "a change" |> ignore

        (dataset :> obj)) (fun held ->
        (held :?> IDisposable).Dispose()
        [])

// ---------------------------------------------------------------------------------------------- readers, a writer and a plan

module Plans =
    open Obrys.Eligibility

    let context: ResolutionContext = { At = DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero); Scopes = Set.empty }
    let walked = toEligibility (Obrys.Store.Terms.Iri(ns + "walked"))
    let short = toEligibility (Obrys.Store.Terms.Iri(ns + "short"))

    let decided (plan: Plan) (index: int) : string =
        let offered = { Subject = toEligibility (Obrys.Store.Terms.Iri(ns + "question")); Property = toEligibility (Obrys.Store.Terms.Iri(ns + "offers")); Value = toEligibility (Obrys.Store.Terms.Iri(concept index)) }

        match Evaluation.decide plan [ offered ] with
        | Permitted _ -> "Permitted"
        | Denied _ -> "Denied"
        | Undetermined(reason, _) -> "Undetermined " + string reason

    /// A plan of the walked condition, checked: the last member is Permitted, and a concept outside the scheme is outside it.
    let checkedPlan (dataset: Dataset) (members: int) : unit =
        match eligibilityPlan dataset context walked with
        | Ok plan ->
            match decided plan (members - 1), decided plan members with
            | "Permitted", "Undetermined OutsideScheme" -> ()
            | last, outside -> failwithf "check failed: the last member decided %s and a concept outside %s" last outside
        | Error failure -> failwithf "check failed: no plan, %A" failure

    let shortPlan (dataset: Dataset) : unit =
        match eligibilityPlan dataset context short with
        | Ok _ -> ()
        | Error failure -> failwithf "check failed: the short plan gave %A" failure

/// The collector's settings as the runtime took them.
let collectorSettings () : (string * string) list =
    let variables = GC.GetConfigurationVariables()

    let named (key: string) =
        match variables.TryGetValue key with
        | true, value -> string value
        | _ -> "-"

    [ "server", string GCSettings.IsServerGC
      "latency", string GCSettings.LatencyMode
      "dynamicAdaptation", named "GCDynamicAdaptationMode"
      "heaps", named "HeapCount"
      "cores", string Environment.ProcessorCount ]

/// Opens a dataset by replay, then runs readers of short plans on every core but one, a writer of one quad by `change` every 1 to 10 ms, and a builder of the walked plan without pause, for the seconds given.
let work (path: string) (entries: int) (count: int) (members: int) (seconds: int) (expected: string) : unit =
    let settings = collectorSettings ()
    let server = expected.StartsWith "server"
    let concurrent = not (expected.EndsWith "non-concurrent")
    check (GCSettings.IsServerGC = server) (sprintf "the collector is %s" expected)
    check ((GCSettings.LatencyMode <> GCLatencyMode.Batch) = concurrent) (sprintf "the collector is %s" expected)
    let before = heldHeap ()
    let pausedBefore = GC.GetTotalPauseDuration()
    let dataset, replay = timed (fun () -> openAt path)
    let replayPaused = (GC.GetTotalPauseDuration() - pausedBefore).TotalMilliseconds
    let _, peakAfterReplay = processFigures ()
    let heap = heldHeap () - before
    check (position dataset |> ok "the position" |> Option.map (fun p -> p.Sequence.Value) = Some(int64 entries)) "the head is the last entry"
    Plans.checkedPlan dataset members
    Plans.shortPlan dataset
    let stop = ref 0
    let readers = max 1 (Environment.ProcessorCount - 1)
    let reads = Array.init readers (fun _ -> ResizeArray<float * float>())
    let writes = ResizeArray<float * float>()
    let builds = ResizeArray<float>()
    let failures = Collections.Concurrent.ConcurrentQueue<exn>()

    let guarded (body: unit -> unit) =
        Thread(fun () ->
            try
                body ()
            with error ->
                failures.Enqueue error
                Volatile.Write(&stop.contents, 1))

    let readerThreads =
        [ for r in 0 .. readers - 1 ->
              guarded (fun () ->
                  while Volatile.Read(&stop.contents) = 0 do
                      let (), took, less = timedLessCollector (fun () -> Plans.shortPlan dataset)
                      reads[r].Add((took, less))) ]

    let writer =
        guarded (fun () ->
            let random = Random 20261207
            let mutable index = 0

            while Volatile.Read(&stop.contents) = 0 do
                Thread.Sleep(random.Next(1, 11))
                index <- index + 1
                let quad = { Graph = Some edits; Triple = { Subject = Iri(sprintf "%sedit/%d" ns index); Predicate = Iri(ns + "edited"); Object = Literal(string index, None, None) } }
                let (), took, less = timedLessCollector (fun () -> change dataset (metadataAt (1_000_000_000L + int64 index)) [ quad ] [] |> ok "a write" |> ignore)
                writes.Add((took, less)))

    let builder =
        guarded (fun () ->
            while Volatile.Read(&stop.contents) = 0 do
                let (), took = timed (fun () -> Plans.checkedPlan dataset members)
                builds.Add took)

    let pausedWindow = GC.GetTotalPauseDuration()
    let gen2Window = GC.CollectionCount 2
    let threads = writer :: builder :: readerThreads

    for thread in threads do
        thread.Start()

    // The window's length is a figure of the run, never a guard or an ordering key.
    Thread.Sleep(TimeSpan.FromSeconds(float seconds))
    Volatile.Write(&stop.contents, 1)

    for thread in threads do
        thread.Join()

    match failures.TryDequeue() with
    | true, error -> raise error
    | _ -> ()

    let paused = (GC.GetTotalPauseDuration() - pausedWindow).TotalMilliseconds
    let gen2 = GC.CollectionCount 2 - gen2Window
    let written = writes.Count
    check (position dataset |> ok "the position" |> Option.map (fun p -> p.Sequence.Value) = Some(int64 (entries + written))) "every write was applied"
    let allReads = reads |> Seq.collect id |> Array.ofSeq
    let workingSet, peakSet = processFigures ()
    (dataset :> IDisposable).Dispose()

    result
        "work"
        (settings
         @ [ "mode", expected
             "size", string count
             "members", string members
             "replaySeconds", f3 (replay / 1000.0)
             "replayCollectorMs", f1 replayPaused
             "heapMiB", f1 (mib heap)
             "peakAfterReplayMiB", f1 (mib peakAfterReplay)
             "peakWorkingSetMiB", f1 (mib peakSet)
             "workingSetMiB", f1 (mib workingSet)
             "readers", string readers
             "reads", string allReads.Length
             "readP50Ms", f3 (percentile 0.5 (allReads |> Seq.map fst))
             "readP99Ms", f3 (percentile 0.99 (allReads |> Seq.map fst))
             "readMaxMs", f1 (allReads |> Seq.map fst |> Seq.max)
             "readMaxLessCollectorMs", f1 (allReads |> Seq.map snd |> Seq.max)
             "readsOver100Ms", string (allReads |> Seq.filter (fun (took, _) -> took > 100.0) |> Seq.length)
             "writes", string written
             "writeP50Ms", f3 (percentile 0.5 (writes |> Seq.map fst))
             "writeMaxMs", f1 (writes |> Seq.map fst |> Seq.max)
             "writeMaxLessCollectorMs", f1 (writes |> Seq.map snd |> Seq.max)
             "builds", string builds.Count
             "buildP50Ms", f1 (percentile 0.5 builds)
             "windowCollectorMs", f1 paused
             "windowGen2", string gen2 ])

// ---------------------------------------------------------------------------------------------- adoption and publish

/// The store's private `toTerm` and `toTriple`, copied so the publish's check can be timed in parts.
let toTerm (node: VDS.RDF.INode) : Term =
    match node with
    | :? VDS.RDF.ILiteralNode as literal ->
        let language = Option.ofObj literal.Language |> Option.filter (fun found -> found <> "")

        let datatype =
            match language, Option.ofObj literal.DataType with
            | Some _, _ -> None
            | None, Some found when found.OriginalString <> xsd + "string" -> Some found.OriginalString
            | None, _ -> None

        Literal(literal.Value, language, datatype)
    | :? VDS.RDF.IUriNode as iri -> Iri iri.Uri.OriginalString
    | other -> failwithf "check failed: a node of kind %s" (other.GetType().Name)

let toTriple (triple: VDS.RDF.Triple) : Triple = { Subject = toTerm triple.Subject; Predicate = toTerm triple.Predicate; Object = toTerm triple.Object }

let modulus = BigInteger.Pow(BigInteger 2, 256)

/// A sum modulo 2^256 of 32-byte values as four 64-bit words with carries, in place of BigInteger.
[<Struct>]
type Sum256 =
    { A: uint64; B: uint64; C: uint64; D: uint64 }

    static member Zero = { A = 0UL; B = 0UL; C = 0UL; D = 0UL }

    /// Adds a 32-byte big-endian value, as `addToDigest` reads one.
    member this.Add(bytes: byte array) : Sum256 =
        let word (i: int) = Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(ReadOnlySpan<byte>(bytes, i * 8, 8))

        // One word's sum with the carry in, and the carry out.
        let addWithCarry (x: uint64) (y: uint64) (carry: uint64) : uint64 * uint64 =
            let partial = x + y
            let total = partial + carry
            total, (if partial < x || total < partial then 1UL else 0UL)

        let d, c0 = addWithCarry this.D (word 3) 0UL
        let c, c1 = addWithCarry this.C (word 2) c0
        let b, c2 = addWithCarry this.B (word 1) c1
        let a, _ = addWithCarry this.A (word 0) c2
        { A = a; B = b; C = c; D = d }

    member this.Hex = sprintf "%016x%016x%016x%016x" this.A this.B this.C this.D

    static member Combine(one: Sum256, two: Sum256) : Sum256 =
        let bytes = Array.zeroCreate<byte> 32
        Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(Span<byte>(bytes, 0, 8), two.A)
        Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(Span<byte>(bytes, 8, 8), two.B)
        Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(Span<byte>(bytes, 16, 8), two.C)
        Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(Span<byte>(bytes, 24, 8), two.D)
        one.Add bytes

/// The check of a publish in parts, over the triples of a graph built apart: enumerate, convert to terms, accept as the log's quads, write each line, SHA-256 each line, sum. Then the same digest three faster ways, each compared with the store's `addToDigest`.
let checkParts (staged: string) (graph: VDS.RDF.IGraph) (recorded: string) : (string * string) list =
    let triples, enumerate = timed (fun () -> graph.Triples |> Array.ofSeq)
    let terms, convert = timed (fun () -> triples |> Array.map toTriple)
    let quads, accept = timed (fun () -> terms |> Array.map (fun triple -> Canonical.acceptQuad { Graph = Some staged; Triple = triple } |> ok "a quad"))
    let lines, write = timed (fun () -> quads |> Array.map (fun quad -> Encoding.UTF8.GetBytes(Canonical.line quad)))
    let hashes, sha = timed (fun () -> lines |> Array.map SHA256.HashData)
    let sum, add = timed (fun () -> hashes |> Array.fold (fun (sum: BigInteger) hash -> (sum + BigInteger(ReadOnlySpan<byte>(hash), true, true)) % modulus) BigInteger.Zero)
    let hex = sum.ToString("x", Globalization.CultureInfo.InvariantCulture).TrimStart('0').PadLeft(64, '0')
    check (hex = recorded) "the digest in parts is the one the batches recorded"
    let store, asStore = timed (fun () -> Imports.addToDigest Imports.emptyDigest quads)
    check (store = recorded) "addToDigest is the one the batches recorded"

    // Faster ways, each checked against the recorded digest.
    let words, sum256 = timed (fun () -> (hashes |> Array.fold (fun (sum: Sum256) hash -> sum.Add hash) Sum256.Zero).Hex)
    check (words = recorded) "the sum in four words"

    let accepted = Dictionary<string, Canonical.LogIri>()

    let cachedIri (iri: string) =
        match accepted.TryGetValue iri with
        | true, found -> found
        | _ ->
            let made = Canonical.acceptIri iri |> ok "an IRI"
            accepted[iri] <- made
            made

    let cachedQuads, acceptCached =
        timed (fun () ->
            terms
            |> Array.map (fun triple ->
                let iriOf (term: Term) = match term with | Iri iri -> cachedIri iri | other -> failwithf "check failed: %A" other

                let object =
                    match triple.Object with
                    | Iri iri -> Canonical.ObjectIri(cachedIri iri)
                    | other -> Canonical.acceptObject other |> ok "an object"

                ({ Subject = iriOf triple.Subject; Predicate = iriOf triple.Predicate; Object = object; Graph = cachedIri staged }: Canonical.LogQuad)))

    check (Array.forall2 (fun (one: Canonical.LogQuad) two -> Canonical.line one = Canonical.line two) quads cachedQuads) "the cached acceptance gives the same quads"

    let together, inParallel =
        timed (fun () ->
            let chunks = Environment.ProcessorCount
            let size = (triples.Length + chunks - 1) / chunks

            let partial =
                Array.Parallel.init chunks (fun c ->
                    let mutable sum = Sum256.Zero

                    for i in c * size .. min triples.Length ((c + 1) * size) - 1 do
                        let quad = Canonical.acceptQuad { Graph = Some staged; Triple = toTriple triples[i] } |> ok "a quad"
                        sum <- sum.Add(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical.line quad)))

                    sum)

            (partial |> Array.fold (fun one two -> Sum256.Combine(one, two)) Sum256.Zero).Hex)

    check (together = recorded) "the parallel digest"

    [ "enumerateMs", f1 enumerate
      "convertMs", f1 convert
      "acceptMs", f1 accept
      "lineMs", f1 write
      "shaMs", f1 sha
      "sumMs", f1 add
      "partsMs", f1 (enumerate + convert + accept + write + sha + add)
      "addToDigestMs", f1 asStore
      "sumInWordsMs", f1 sum256
      "acceptCachedMs", f1 acceptCached
      "allInParallelMs", f1 inParallel
      "parallelWorkers", string Environment.ProcessorCount ]

/// An adoption of `count` new triples into a graph of their own, in batches, then its publish, timed, with the publish's hold of the write lock read through the store's seam. Then the check's parts over an equal graph built apart.
let publishRun (folder: string) (count: int) (batch: int) : unit =
    let path = Path.Combine(folder, sprintf "publish-%d.db" count)
    let entries = fill path 10_000 (quadOf Shared) 500
    let dataset = openAt path
    let seam = { DropNext = false; KeptReference = None; LastHold = TimeSpan.Zero; CheckedIris = None }
    importSeams.Add(dataset, seam)
    let graph = ns + "graph/adopted"
    let tripleAt (n: int) = { (quadOf Shared n).Triple with Subject = Iri(sprintf "%sadopted/%d" ns (n / 10)) }
    let request: Imports.ImportRequest = { Graph = graph; QuadCount = Some(int64 count); Unit = Some Imports.StageThenPublish }

    let batches, adopting =
        timed (fun () ->
            [ 0..batch .. count - 1 ]
            |> List.fold
                (fun (import: Imports.Import option, times: float list) start ->
                    let triples = [ for n in start .. min count (start + batch) - 1 -> tripleAt n ]
                    let which = match import with | Some found -> Imports.Next found | None -> Imports.Begin(Imports.ImportSettings.Default, request, memoryFree ())
                    let (found, _), took = timed (fun () -> adopt dataset (metadataAt (1_000_000L + int64 start)) which triples |> ok "a batch")
                    Some found, took :: times)
                (None, []))

    let import, times = batches
    let import = import |> Option.defaultWith (fun () -> failwith "check failed: no batch")
    let _, publishing = timed (fun () -> publish dataset (metadataAt 2_000_000L) import |> ok "the publish")
    check (seam.KeptReference = Some true) "the store holds the graph built apart"
    check (countQuads dataset = int64 (10_000 + count)) "readers see the adopted graph whole"
    let hold = seam.LastHold.TotalMilliseconds
    (dataset :> IDisposable).Dispose()
    collect ()

    // An equal graph built apart, as the adoption built it, for the parts of the check.
    let staged = Imports.stagedName (Imports.coined graph) (int64 entries + 1L)
    let apart = new VDS.RDF.Graph(VDS.RDF.UriNode(Uri staged.Text)) :> VDS.RDF.IGraph
    let accepted = [| for n in 0 .. count - 1 -> Canonical.acceptQuad { Graph = Some staged.Text; Triple = tripleAt n } |> ok "a quad" |]

    for quad in accepted do
        apart.Assert(engineTriple nodeOf quad) |> ignore

    let recorded = Imports.addToDigest Imports.emptyDigest accepted
    let parts = checkParts staged.Text apart recorded

    result
        "publish"
        ([ "size", string count
           "batchSize", string batch
           "batches", string times.Length
           "adoptSeconds", f3 (adopting / 1000.0)
           "batchMedianMs", f1 (percentile 0.5 times)
           "publishMs", f1 publishing
           "writeLockHoldMs", f3 hold ]
         @ parts)

/// An import of `count` triples of a shape into a graph of its own, by adoption or by stage, in batches, over a dataset of 10,000 quads, then its publish. Gives the heap the import added once its batches are applied and before its publish, and after its publish, each less the heap before it, and the time of the batches (TD-20).
let importRun (folder: string) (shape: Shape) (count: int) (batch: int) (unit: string) : unit =
    let path = Path.Combine(folder, sprintf "import-%s-%d.db" (shapeName shape) count)
    fill path 10_000 (quadOf Shared) 500 |> ignore
    let dataset = openAt path
    let graph = ns + "graph/imported"
    let send = if unit = "stage" then stage else adopt
    let request: Imports.ImportRequest = { Graph = graph; QuadCount = Some(int64 count); Unit = Some Imports.StageThenPublish }
    let before = heldHeap ()
    let pausedBefore = GC.GetTotalPauseDuration()

    let import, took =
        timed (fun () ->
            [ 0..batch .. count - 1 ]
            |> List.fold
                (fun (import: Imports.Import option) start ->
                    let triples = [ for n in start .. min count (start + batch) - 1 -> (quadOf shape n).Triple ]
                    let which = match import with | Some found -> Imports.Next found | None -> Imports.Begin(Imports.ImportSettings.Default, request, 1L <<< 40)
                    let found, _ = send dataset (metadataAt (1_000_000L + int64 start)) which triples |> ok "a batch"
                    Some found)
                None)

    let paused = (GC.GetTotalPauseDuration() - pausedBefore).TotalMilliseconds
    let staged = heldHeap ()
    let import = import |> Option.defaultWith (fun () -> failwith "check failed: no batch")
    publish dataset (metadataAt 2_000_000L) import |> ok "the publish" |> ignore
    let published = heldHeap ()
    let workingSet, peakSet = processFigures ()
    check (countQuads dataset = int64 (10_000 + count)) "readers see the imported graph whole"
    (dataset :> IDisposable).Dispose()

    result
        "import"
        [ "unit", unit
          "shape", shapeName shape
          "size", string count
          "batchSize", string batch
          "seconds", f3 (took / 1000.0)
          "collectorPausedMs", f1 paused
          "stagedMiB", f1 (mib (staged - before))
          "stagedBytesPerQuad", f1 (float (staged - before) / float count)
          "publishedBytesPerQuad", f1 (float (published - before) / float count)
          "workingSetMiB", f1 (mib workingSet)
          "peakWorkingSetMiB", f1 (mib peakSet) ]

// ---------------------------------------------------------------------------------------------- running children and the plans of a run

let self () : string * string list =
    let path = Environment.ProcessPath |> Option.ofObj |> Option.defaultValue "dotnet"
    let entry = Reflection.Assembly.GetEntryAssembly() |> Option.ofObj |> Option.map (fun found -> found.Location) |> Option.defaultValue ""
    if Path.GetFileNameWithoutExtension path = "dotnet" then path, [ entry ] else path, []

/// The collector's modes measured, by the environment variables that set them.
let modes: (string * (string * string) list) list =
    [ "workstation concurrent", [ "DOTNET_gcServer", "0"; "DOTNET_gcConcurrent", "1" ]
      "workstation non-concurrent", [ "DOTNET_gcServer", "0"; "DOTNET_gcConcurrent", "0" ]
      "server concurrent", [ "DOTNET_gcServer", "1"; "DOTNET_gcConcurrent", "1" ]
      "server concurrent no-adaptation", [ "DOTNET_gcServer", "1"; "DOTNET_gcConcurrent", "1"; "DOTNET_GCDynamicAdaptationMode", "0" ]
      "server non-concurrent", [ "DOTNET_gcServer", "1"; "DOTNET_gcConcurrent", "0" ]
      // The web host's mode as its project sets it (answer 38), each of the three stated rather than left to a default.
      "server concurrent adaptation", [ "DOTNET_gcServer", "1"; "DOTNET_gcConcurrent", "1"; "DOTNET_GCDynamicAdaptationMode", "1" ] ]

/// Runs this program again as a child with arguments, an environment and the cores given, echoes its output, and gives its RESULT lines as maps.
let child (environment: (string * string) list) (cores: int option) (args: string list) : Map<string, string> list =
    let program, prefix = self ()

    let start =
        match cores with
        | Some count ->
            let made = ProcessStartInfo("taskset", UseShellExecute = false, RedirectStandardOutput = true)
            made.ArgumentList.Add "-c"
            made.ArgumentList.Add(sprintf "0-%d" (count - 1))
            made.ArgumentList.Add program
            made
        | None -> ProcessStartInfo(program, UseShellExecute = false, RedirectStandardOutput = true)

    for part in prefix @ args do
        start.ArgumentList.Add part

    for key in [ "DOTNET_gcServer"; "DOTNET_gcConcurrent"; "DOTNET_GCDynamicAdaptationMode" ] do
        start.Environment.Remove key |> ignore

    for key, value in environment do
        start.Environment[key] <- value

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
                |> Map.add "kind" (line.Split(' ')[1])
                |> found.Add

            read ()

    read ()
    running.WaitForExit()
    check (running.ExitCode = 0) (sprintf "a child exited %d: %s" running.ExitCode (String.concat " " args))
    List.ofSeq found

/// The median of a figure over runs, with its lowest and highest.
let spread (runs: Map<string, string> list) (key: string) : string =
    let values = runs |> List.choose (Map.tryFind key) |> List.map (fun text -> Double.Parse(text, Globalization.CultureInfo.InvariantCulture))

    match values with
    | [] -> "-"
    | [ one ] -> f1 one
    | _ -> sprintf "%s (%s to %s)" (f1 (percentile 0.5 values)) (f1 (List.min values)) (f1 (List.max values))

let summary (title: string) (runs: Map<string, string> list) (keys: string list) : unit =
    printfn "SUMMARY %s, %d runs" title runs.Length

    for key in keys do
        printfn "  %s: %s" key (spread runs key)

/// Whether a step fits a share of the memory free, printed with its figures.
let fits (what: string) (needed: int64) (share: float) : bool =
    let free = memoryFree ()
    let allowed = int64 (float free * share)
    printfn "PLAN %s: needs about %.0f MiB, %.0f MiB free, %.0f MiB allowed at a share of %.2f" what (mib needed) (mib free) (mib allowed) share

    if needed > allowed then
        printfn "SKIP %s: needs more than the share allows" what
        false
    else
        true

let freshFolder () : string =
    Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), sprintf "obrys-log-costs-%s" (Guid.NewGuid().ToString "N"))).FullName

let value (name: string) (args: string list) : string option =
    args |> List.pairwise |> List.tryPick (fun (key, found) -> if key = name then Some found else None)

let intList (text: string) : int list = text.Split ',' |> Array.map int |> List.ofArray

/// The memory experiment: for each shape, each load in its own process, several times.
let allMemory (size: int) (runs: int) (share: float) : unit =
    let folder = freshFolder ()

    try
        for _ in 1..runs do
            child [] None [ "units" ] |> ignore

        for shape in [ Unique; Shared ] do
            let name = shapeName shape
            let path = Path.Combine(folder, sprintf "memory-%s-%d.db" name size)

            if fits (sprintf "memory %s %d" name size) (int64 size * 3500L + 600L * 1048576L) share then
                child [] None [ "fill"; "--shape"; name; "--size"; string size; "--path"; path ] |> ignore

                for load in [ "graph-shared"; "graph-unshared"; "graph-shared-uris"; "graph-interned-strings" ] do
                    let found = [ for _ in 1..runs do yield! child [] None [ "memory"; "--shape"; name; "--size"; string size; "--load"; load ] ]
                    summary (sprintf "memory %s %s %d" load name size) found [ "bytesPerQuad"; "heapMiB"; "beforeCollectionMiB"; "seconds"; "peakWorkingSetMiB" ]

                for load in [ "graph-shared"; "graph-unshared" ] do
                    child [] None [ "memory"; "--shape"; name; "--size"; string size; "--load"; load; "--census"; "yes" ] |> ignore

                let found = [ for _ in 1..runs do yield! child [] None [ "startup"; "--path"; path; "--size"; string size; "--entries"; string ((size + 499) / 500) ] ]
                summary (sprintf "replay %s %d" name size) found [ "bytesPerQuad"; "heapMiB"; "beforeCollectionMiB"; "afterDisposeMiB"; "seconds"; "peakWorkingSetMiB" ]
                child [] None [ "census"; "--path"; path; "--size"; string size ] |> ignore

                let found = [ for _ in 1..runs do yield! child [] None [ "breakdown"; "--path"; path; "--size"; string size; "--sharing"; "yes" ] ]
                summary (sprintf "replay sharing nodes %s %d" name size) found [ "bytesPerQuad"; "heapMiB"; "seconds"; "peakWorkingSetMiB" ]

                let found = [ for _ in 1..runs do yield! child [] None [ "live"; "--shape"; name; "--size"; string size ] ]
                summary (sprintf "live by change %s %d" name size) found [ "bytesPerQuad"; "heapMiB"; "beforeCollectionMiB"; "seconds" ]
                File.Delete path
    finally
        Directory.Delete(folder, true)

/// Start-up at each size: the store's replay timed with its memory, and its parts timed apart.
let allStartup (sizes: int list) (runs: int) (share: float) (bytesPerQuad: int64) : unit =
    let folder = freshFolder ()

    try
        for size in sizes do
            let path = Path.Combine(folder, sprintf "startup-%d.db" size)
            let needed = int64 size * bytesPerQuad * 13L / 10L + 600L * 1048576L

            if diskFree folder < int64 size * 40L + 1024L * 1048576L then
                printfn "SKIP startup %d: too little disk" size
            elif fits (sprintf "startup %d" size) needed share then
                let entries = child [] None [ "fill"; "--shape"; "shared"; "--size"; string size; "--path"; path ]
                printfn "filled %A" entries
                let times = if size >= 5_000_000 then 1 else runs
                let found = [ for _ in 1..times do yield! child [] None [ "startup"; "--path"; path; "--size"; string size; "--entries"; string ((size + 499) / 500); "--count"; (if size <= 1_000_000 then "yes" else "no") ] ]
                summary (sprintf "startup %d" size) found [ "seconds"; "microsPerQuad"; "bytesPerQuad"; "heapMiB"; "allocatedMiB"; "collectorPausedMs"; "gen2"; "peakWorkingSetMiB" ]
                let found = [ for _ in 1..times do yield! child [] None [ "breakdown"; "--path"; path; "--size"; string size ] ]
                summary (sprintf "breakdown %d" size) found [ "seconds"; "cursorMs"; "metadataMs"; "gzipMs"; "digestMs"; "readerMs"; "ofReaderIriCheckMs"; "ofReaderLineAgainMs"; "rulesMs"; "applyMs"; "bytesPerQuad"; "peakWorkingSetMiB" ]
                File.Delete path
    finally
        Directory.Delete(folder, true)

/// Replay and an import of several batches at each shape and size, several times each, each in a process of its own (TD-20).
let allSharing (sizes: int list) (shapes: Shape list) (runs: int) (batch: int) (share: float) (units: string list) : unit =
    let folder = freshFolder ()

    try
        for shape in shapes do
            for size in sizes do
                let path = Path.Combine(folder, sprintf "sharing-%s-%d.db" (shapeName shape) size)

                if fits (sprintf "sharing %s %d" (shapeName shape) size) (int64 size * 4_000L + 600L * 1048576L) share then
                    child [] None [ "fill"; "--shape"; shapeName shape; "--size"; string size; "--path"; path ] |> ignore
                    let found = [ for _ in 1..runs do yield! child [] None [ "startup"; "--path"; path; "--size"; string size; "--entries"; string ((size + 499) / 500) ] ]
                    summary (sprintf "startup %s %d" (shapeName shape) size) found [ "seconds"; "bytesPerQuad"; "heapMiB"; "collectorPausedMs"; "peakWorkingSetMiB" ]
                    File.Delete path

                    for unit in units do
                        let found = [ for _ in 1..runs do yield! child [] None [ "import"; "--shape"; shapeName shape; "--size"; string size; "--batch"; string batch; "--unit"; unit ] ]
                        summary (sprintf "import %s %s %d" unit (shapeName shape) size) found [ "seconds"; "stagedBytesPerQuad"; "publishedBytesPerQuad"; "collectorPausedMs"; "peakWorkingSetMiB" ]
    finally
        Directory.Delete(folder, true)

/// The collector's modes, at each size and core count, several times each.
let allGc (sizes: int list) (cores: int list) (runs: int) (seconds: int) (share: float) (only: string list) : unit =
    let folder = freshFolder ()

    try
        for size in sizes do
            let members = if size >= 1_000_000 then 100_000 else 10_000
            let path = Path.Combine(folder, sprintf "gc-%d.db" size)

            // Server collection holds more, so the estimate is generous.
            if fits (sprintf "gc %d" size) (int64 size * 4000L + 1024L * 1048576L) share then
                let entries = (size + 499) / 500
                child [] None [ "fill-work"; "--size"; string size; "--members"; string members; "--path"; path ] |> ignore

                for name, environment in modes |> List.filter (fun (name, _) -> List.isEmpty only || List.contains name only) do
                    for count in cores do
                        // Each run writes to its log, so each opens a fresh copy of the one filled.
                        let fresh () =
                            let copy = Path.Combine(folder, "gc-run.db")

                            for suffix in [ ""; "-wal" ] do
                                if File.Exists(path + suffix) then File.Copy(path + suffix, copy + suffix, true)

                            copy

                        let removeCopy (copy: string) =
                            for suffix in [ ""; "-wal"; "-shm" ] do
                                File.Delete(copy + suffix)

                        let found =
                            [ for _ in 1..runs do
                                  let copy = fresh ()
                                  yield! child environment (Some count) [ "work"; "--path"; copy; "--size"; string size; "--members"; string members; "--entries"; string entries; "--seconds"; string seconds; "--mode"; name ]
                                  removeCopy copy ]

                        summary
                            (sprintf "gc %s, %d cores, %d quads, scheme of %d" name count size members)
                            found
                            [ "replaySeconds"; "replayCollectorMs"; "heapMiB"; "peakWorkingSetMiB"; "readP99Ms"; "readMaxMs"; "readMaxLessCollectorMs"; "readsOver100Ms"; "writeP50Ms"; "writeMaxMs"; "buildP50Ms"; "builds"; "windowCollectorMs"; "windowGen2" ]

                File.Delete path
    finally
        Directory.Delete(folder, true)

let allPublish (sizes: int list) (runs: int) (batch: int) (share: float) : unit =
    for size in sizes do
        if fits (sprintf "publish %d" size) (int64 size * 6000L + 600L * 1048576L) share then
            let found = [ for _ in 1..runs do yield! child [] None [ "publish"; "--size"; string size; "--batch"; string batch ] ]

            summary
                (sprintf "publish %d" size)
                found
                [ "adoptSeconds"; "batchMedianMs"; "publishMs"; "writeLockHoldMs"; "enumerateMs"; "convertMs"; "acceptMs"; "lineMs"; "shaMs"; "sumMs"; "partsMs"; "addToDigestMs"; "sumInWordsMs"; "acceptCachedMs"; "allInParallelMs" ]

[<EntryPoint>]
let main (argv: string array) : int =
    let args = List.ofArray argv
    let size () = value "--size" args |> Option.map int |> Option.defaultValue 100_000
    let path () = value "--path" args |> Option.defaultWith (fun () -> failwith "--path is needed")
    let share = value "--share" args |> Option.map float |> Option.defaultValue 0.6
    let runs = value "--runs" args |> Option.map int |> Option.defaultValue 3
    let total = Stopwatch.StartNew()
    let free = memoryFree ()
    printfn "runtime %O, %d cores, %.0f MiB free to the process, collector server %b, latency %O" Environment.Version Environment.ProcessorCount (mib free) GCSettings.IsServerGC GCSettings.LatencyMode

    match args with
    | "units" :: _ -> units ()
    | "fill" :: _ ->
        let entries = fill (path ()) (size ()) (quadOf (shapeOf (value "--shape" args |> Option.defaultValue "shared"))) 500
        result "fill" [ "entries", string entries ]
    | "fill-work" :: _ ->
        let members = value "--members" args |> Option.map int |> Option.defaultValue 10_000
        check (7 + 3 * members - 1 < size ()) "the size holds the scheme"
        let entries = fill (path ()) (size ()) (workQuad members) 500
        result "fill" [ "entries", string entries ]
    | "memory" :: _ ->
        let shape = shapeOf (value "--shape" args |> Option.defaultValue "shared")
        let load = value "--load" args |> Option.defaultValue "graph-shared"
        let withCensus = value "--census" args = Some "yes"
        let count = size ()

        memoryOf load shape count (fun () -> (loadGraph (loadOf load) count (quadOf shape) :> obj)) (fun held ->
            let store = held :?> VDS.RDF.TripleStore
            if withCensus then census store.Graphs else [])
    | "startup" :: _ ->
        let entries = value "--entries" args |> Option.map int |> Option.defaultValue 0
        startup (path ()) entries (size ()) (value "--count" args <> Some "no")
    | "census" :: _ -> replayCensus (path ()) (size ())
    | "breakdown" :: _ -> breakdown (path ()) (size ()) (value "--sharing" args = Some "yes")
    | "live" :: _ ->
        let folder = freshFolder ()

        try
            live folder (shapeOf (value "--shape" args |> Option.defaultValue "shared")) (size ())
        finally
            Directory.Delete(folder, true)
    | "work" :: _ ->
        work
            (path ())
            (value "--entries" args |> Option.map int |> Option.defaultValue 0)
            (size ())
            (value "--members" args |> Option.map int |> Option.defaultValue 10_000)
            (value "--seconds" args |> Option.map int |> Option.defaultValue 10)
            (value "--mode" args |> Option.defaultValue "workstation concurrent")
    | "publish" :: _ ->
        let folder = freshFolder ()

        try
            publishRun folder (size ()) (value "--batch" args |> Option.map int |> Option.defaultValue 15_000)
        finally
            Directory.Delete(folder, true)
    | "import" :: _ ->
        let folder = freshFolder ()

        try
            importRun folder (shapeOf (value "--shape" args |> Option.defaultValue "shared")) (size ()) (value "--batch" args |> Option.map int |> Option.defaultValue 15_000) (value "--unit" args |> Option.defaultValue "adopt")
        finally
            Directory.Delete(folder, true)
    | "all-sharing" :: _ ->
        allSharing
            (value "--sizes" args |> Option.map intList |> Option.defaultValue [ 100_000; 1_000_000 ])
            (value "--shapes" args |> Option.map (fun text -> text.Split ',' |> Array.map shapeOf |> List.ofArray) |> Option.defaultValue [ Shared; Unique ])
            runs
            (value "--batch" args |> Option.map int |> Option.defaultValue 15_000)
            share
            (value "--units" args |> Option.map (fun text -> text.Split ',' |> List.ofArray) |> Option.defaultValue [ "adopt" ])
    | "all-memory" :: _ -> allMemory (size ()) runs share
    | "all-startup" :: _ ->
        allStartup
            (value "--sizes" args |> Option.map intList |> Option.defaultValue [ 100_000; 1_000_000; 5_000_000 ])
            runs
            share
            (value "--bytes-per-quad" args |> Option.map int64 |> Option.defaultValue 2_600L)
    | "all-gc" :: _ ->
        allGc
            (value "--sizes" args |> Option.map intList |> Option.defaultValue [ 100_000; 1_000_000 ])
            (value "--cores" args |> Option.map intList |> Option.defaultValue [ 4; 2 ])
            runs
            (value "--seconds" args |> Option.map int |> Option.defaultValue 10)
            share
            (value "--modes" args |> Option.map (fun text -> text.Split ';' |> List.ofArray) |> Option.defaultValue [])
    | "all-publish" :: _ ->
        allPublish
            (value "--sizes" args |> Option.map intList |> Option.defaultValue [ 100_000; 500_000; 1_000_000 ])
            runs
            (value "--batch" args |> Option.map int |> Option.defaultValue 15_000)
            share
    | _ -> failwith "usage: units | fill | fill-work | memory | startup | census | breakdown | live | work | publish | import | all-memory | all-startup | all-gc | all-publish | all-sharing, with --size, --path, --shape, --load, --runs, --share and the rest named in the README"

    printfn "DONE in %.0f s" total.Elapsed.TotalSeconds
    0
