// SPDX-License-Identifier: MPL-2.0
/// The one entry point to the SPARQL engine (OB-KDR-006, decisions 1, 5 and 6). Every query and update runs here and nowhere else. Each one is replaced, parsed, checked and then evaluated, or refused with a value.
///
/// The store's surface is named operations, each taking the opaque `Dataset` and taking its lock inside (OB-KDR-006, addendum of 2026-12-06). No engine object, lock or reader leaves this module, and no operation runs a caller's function under the lock. A dataset is held in memory. Persistence is a later decision.
module Obrys.Store.SparqlEngine

open System
open System.Threading
open VDS.RDF
open VDS.RDF.Parsing
open VDS.RDF.Query
open VDS.RDF.Query.Datasets
open VDS.RDF.Update
open Obrys.Store.Check
open Obrys.Eligibility
open Obrys.Store.Terms
open Obrys.Store.Log
open Obrys.Store.Commit
open Obrys.Store.Imports

/// What a query gives. A solution holds the variables that are bound. An unbound variable is absent.
type internal QueryResult =
    | Solutions of variables: string list * rows: Map<string, Term> list
    | Answer of bool
    | Triples of Triple list

/// Why a query or update did not run or did not finish.
type internal Failure =
    /// The engine's parser refused the text.
    | ParseFailed of message: string
    /// The tokeniser's position for a call did not hold the text expected there, so nothing was cut and nothing ran.
    | NotReplaced of message: string
    /// The check found something the engine would get wrong or must not be asked to do. Nothing ran.
    | Refused of reasons: Hit list
    /// The engine raised an RDF exception while evaluating.
    | EvaluationFailed of message: string
    /// A query to a dataset with a log names an IRI the engine would hold in another form, so it would match that form in silence (OB-KDR-008, answer 40). Nothing ran.
    | QueryIriRefused of iri: string * reason: string
    /// A dataset with a log takes only the named operations, and this door is for a dataset with no log (answer 56). Nothing changed.
    | BackedByLog
    /// The dataset has been disposed.
    | DatasetClosed

/// Where a dataset with a log stands against its log.
type internal Health =
    /// Every append it made was applied.
    | Healthy
    /// An append lost a race or met a moved epoch, so the log holds an entry the dataset does not. Every later write is refused until the log is opened again.
    | Behind of LogFailure
    /// An apply failed after its append committed, so the log holds an entry the graph does not show. Every later write is refused until the log is opened again, which rebuilds the graph by replay.
    | Faulted of reason: string

/// The graphs readers of a dataset with a log see, each under its logical name, and none that is not live (OB-KDR-008, answer 50). The engine evaluates over a store of this collection, so a query, the plan's reader and `quads` see the same graphs. A graph object is the one the dataset's store holds, so nothing is copied. Its entries are replaced whole under the write lock and read under the read lock. It takes no graph from the engine, since a write goes to the dataset's own store.
[<Sealed>]
type internal LiveView() =
    inherit BaseGraphCollection()
    // Replaced whole under the write lock, so a reader under the read lock sees one state. The key is the logical name, empty for the default graph.
    let mutable entries: Collections.Generic.Dictionary<string, IGraph> = Collections.Generic.Dictionary()

    // The engine names the default graph by a null node or URI, so this boundary meets one. It is contained here.
    let keyOf (name: IRefNode) : string =
        match box name with
        | null -> ""
        | :? IUriNode as iri -> iri.Uri.OriginalString
        | other -> string other

    let keyOfUri (uri: Uri) : string =
        match box uri with
        | null -> ""
        | _ -> uri.OriginalString

    let nameOf (key: string) : IRefNode = if key = "" then Unchecked.defaultof<IRefNode> else UriNode(Uri key) :> IRefNode

    /// The graphs readers see, each with its logical name, none for the default graph.
    member _.Named: (string option * IGraph) list =
        entries |> Seq.map (fun pair -> (if pair.Key = "" then None else Some pair.Key), pair.Value) |> Seq.toList

    member internal _.Replace(next: (string option * IGraph) seq) =
        let made = Collections.Generic.Dictionary<string, IGraph>()

        for name, graph in next do
            made[Option.defaultValue "" name] <- graph

        entries <- made

    override _.Contains(name: IRefNode) = entries.ContainsKey(keyOf name)
    override _.Contains(uri: Uri) = entries.ContainsKey(keyOfUri uri)
    override _.Add(_: IGraph, _: bool) = false
    override _.Remove(_: IRefNode) = false
    override _.Remove(_: Uri) = false
    override _.Count = entries.Count
    override _.GraphNames = entries.Keys |> Seq.map nameOf |> Seq.toList :> seq<IRefNode>
    override _.GraphUris = entries.Keys |> Seq.map (fun key -> if key = "" then Unchecked.defaultof<Uri> else Uri key) |> Seq.toList :> seq<Uri>
    override _.Item with get (name: IRefNode) = entries[keyOf name]
    override _.Item with get (uri: Uri) = entries[keyOfUri uri]
    override _.Dispose() = ()
    override _.GetEnumerator() = (entries.Values |> Seq.toList :> seq<IGraph>).GetEnumerator()

/// Whether a dataset with a log makes one node of the engine for each distinct term it writes, or a node for each term of each quad. Every dataset the store opens shares them. A test opens one that does not, to show that sharing changes nothing a reader or the log sees (TD-20).
type internal Sharing =
    | Shared
    | Unshared

/// One node of the engine for each distinct term made through it (TD-20), so the quads of one replay, one import or one change that name a term hold one node and not one each. The engine's nodes hold no graph and nothing but their value, and compare and hash by value, so a triple over a shared node is held, found and removed as one over a node of its own (the tests named `ENGINE ASSUMPTION (TD-20)`). A term is its own key, compared as written, so a literal's lexical form, language and datatype are all in it and no two terms the store tells apart share a node. A table is used only by the thread holding the dataset's writer mutex, or by replay before anyone else holds the store, and never by a reader. It is dropped with the replay, the entry or the import that made it, so it never outlives the work it serves. Mutable, as a table at the boundary with the engine.
[<Sealed>]
type internal NodeTable(sharing: Sharing, make: Term -> INode) =
    let nodes = Collections.Generic.Dictionary<Term, INode>()
    let names = Collections.Generic.Dictionary<string, IRefNode>(StringComparer.Ordinal)

    /// The node of a term, the one made before for an equal term, or a new one kept for the next.
    member _.Node(term: Term) : INode =
        match sharing with
        | Unshared -> make term
        | Shared ->
            match nodes.TryGetValue term with
            | true, found -> found
            | _ ->
                let made = make term
                nodes[term] <- made
                made

    /// The node of a term for a lookup or a removal, the one made before where there is one, or a new one not kept, so a removal never grows the table.
    member _.Find(term: Term) : INode =
        match sharing, nodes.TryGetValue term with
        | Shared, (true, found) -> found
        | _ -> make term

    /// The node naming a graph, one for each name.
    member _.Graph(name: string) : IRefNode =
        match sharing with
        | Unshared -> UriNode(Uri name) :> IRefNode
        | Shared ->
            match names.TryGetValue name with
            | true, found -> found
            | _ ->
                let made = UriNode(Uri name) :> IRefNode
                names[name] <- made
                made

/// The log behind a dataset, and the state of its writes. Each mutable member is written only with the dataset's writer mutex held, and `Head`, `Control` and the view's entries only with the write lock held as well, so a reader reads them under the read lock.
[<Sealed>]
type internal Backing(log: ILog, epoch: Epoch, head: Position option, stamp: Stamp option, sharing: Sharing) =
    /// Whether the dataset shares its nodes.
    member _.Sharing = sharing
    /// The table of nodes of each import of stage then publish open since the dataset was opened, under its staged name, held across its batches and dropped at its publish (TD-20). Touched only with the writer mutex held.
    member val Tables = Collections.Generic.Dictionary<string, NodeTable>(StringComparer.Ordinal)
    /// What the control graph says, read again after every apply.
    member val Control = Imports.emptyControl with get, set
    /// The graphs readers see.
    member val View = new LiveView()
    /// The graphs of adoptions being built apart from the dataset, each under its staged name, touched only with the writer mutex held and read by no reader (answer 59).
    member val Apart = Collections.Generic.Dictionary<string, IGraph>()

    member _.Log = log
    /// The epoch the dataset was opened in. Every append guards on it (answer 54).
    member _.Epoch = epoch
    /// The position of the last entry applied, which readers see.
    member val Head = head with get, set
    /// The stamp of the last entry applied.
    member val Stamp = stamp with get, set
    member val Health = Health.Healthy with get, set

/// The dataset the engine evaluates over, held in memory, with or without a log behind it. It is opaque outside this module, so the engine's objects and the lock it holds are reached only through the operations below. Several threads may call them on one dataset at once. A write excludes every reader and every other write, and readers run together (OB-KDR-006, addendum of 2026-12-06, accepted for the time being). A dataset with a log is changed by the named operations alone, which append to the log first and apply after (OB-KDR-008, answer 49). Disposing a dataset closes its log and refuses every later operation (answer 12).
[<NoEquality; NoComparison>]
type Dataset =
    private
        { Store: TripleStore
          Engine: InMemoryDataset
          // The engine's own lock covers its query and update processors and nothing else, so a merge, a flush and a read of the graphs take none (OB-3b). It refuses recursion, and no operation takes it twice. A lock of the boundary with an imperative library, so mutation is contained here.
          Gate: ReaderWriterLockSlim
          // The writer mutex, which serialises every write of the dataset with its log append and its disposal. Readers never take it (answer 49).
          Writer: obj
          Backing: Backing option
          // Set once, by disposal, with the writer mutex and the write lock held.
          mutable Closed: bool }

    static member private Over(store: TripleStore, backing: Backing option) : Dataset =
        { Store = store
          // A dataset with a log is read through the view of its live graphs, and one with no log through its store.
          Engine =
            match backing with
            | Some found -> new InMemoryDataset(new TripleStore(found.View), false)
            | None -> new InMemoryDataset(store, false)
          Gate = new ReaderWriterLockSlim(LockRecursionPolicy.NoRecursion)
          Writer = obj ()
          Backing = backing
          Closed = false }

    /// A new, empty dataset with no log, for the tests and the oracle.
    static member Create() : Dataset = Dataset.Over(new TripleStore(), None)

    static member internal WithLog(store: TripleStore, backing: Backing) : Dataset = Dataset.Over(store, Some backing)

    /// Closes the log and refuses every later operation with a value. It waits only for an operation already running, which holds a lock it takes, and is idempotent.
    interface IDisposable with
        member this.Dispose() =
            let closedNow =
                lock this.Writer (fun () ->
                    if this.Closed then
                        false
                    else
                        this.Gate.EnterWriteLock()

                        try
                            this.Closed <- true
                        finally
                            this.Gate.ExitWriteLock()

                        this.Backing |> Option.iter (fun backing -> backing.Log.Dispose())
                        true)

            // A thread that read the dataset as open may still be waiting for the lock, and then the lock is left to the collector.
            if closedNow then
                try
                    this.Gate.Dispose()
                with :? SynchronizationLockException ->
                    ()

/// Enters one side of the lock, or gives false when the dataset was disposed and its lock with it.
let private enter (take: unit -> unit) : bool =
    try
        take ()
        true
    with :? ObjectDisposedException ->
        false

/// Runs a read with every write held off until it ends. Readers run together. None when the dataset is disposed.
let private read (dataset: Dataset) (body: unit -> 'a) : 'a option =
    if not (enter dataset.Gate.EnterReadLock) then
        None
    else
        try
            if dataset.Closed then None else Some(body ())
        finally
            dataset.Gate.ExitReadLock()

/// Runs a write alone, with no reader and no other write beside it. None when the dataset is disposed.
let private write (dataset: Dataset) (body: unit -> 'a) : 'a option =
    if not (enter dataset.Gate.EnterWriteLock) then
        None
    else
        try
            if dataset.Closed then None else Some(body ())
        finally
            dataset.Gate.ExitWriteLock()

/// The graphs readers see, each with the name they see it by, none for the default graph, listed under a lock the caller holds. For a dataset with no log, every graph of its store under its own name. For one with a log, the live graphs under their logical names, and no staged, retired or control graph (OB-KDR-008, answer 50).
let private named (dataset: Dataset) : (string option * IGraph) list =
    match dataset.Backing with
    | Some backing -> backing.View.Named
    | None ->
        dataset.Store.Graphs
        |> Seq.toList
        |> List.map (fun graph ->
            let name =
                match Option.ofObj graph.Name with
                | None -> None
                | Some(:? IUriNode as iri) -> Some iri.Uri.OriginalString
                | Some other -> Some(string other)

            name, graph)

/// The graphs readers see, the default graph and each named one, listed under a lock the caller holds.
let private graphs (dataset: Dataset) : IGraph list = named dataset |> List.map snd

/// Adds a graph's triples to the graph of the same name, or adds the graph where there is none.
let private merge (dataset: Dataset) (graph: IGraph) : bool =
    write dataset (fun () ->
        dataset.Store.Add(graph, true) |> ignore
        dataset.Engine.Flush())
    |> Option.isSome

let private xsdString = "http://www.w3.org/2001/XMLSchema#string"

let private toTerm (node: INode) : Result<Term, string> =
    match node with
    | :? ILiteralNode as literal ->
        let language = Option.ofObj literal.Language |> Option.filter (fun found -> found <> "")

        let datatype =
            match language, Option.ofObj literal.DataType with
            | Some _, _ -> None
            | None, Some found when found.OriginalString <> xsdString -> Some found.OriginalString
            | None, _ -> None

        // The engine's own ENCODE_FOR_URI gives a literal with no text, and that must never pass for a value.
        match Option.ofObj literal.Value with
        | Some lexical -> Ok(Literal(lexical, language, datatype))
        | None -> Error "The engine gave a literal with no text."
    | :? IUriNode as iri -> Ok(Iri iri.Uri.OriginalString)
    | :? IBlankNode as blank -> Ok(Blank blank.InternalID)
    | other -> Error(sprintf "A node of kind %s has no term." (other.GetType().Name))

let private all (results: Result<'a, string> list) : Result<'a list, string> =
    List.foldBack
        (fun next collected ->
            match next, collected with
            | Ok value, Ok values -> Ok(value :: values)
            | Error reason, _
            | _, Error reason -> Error reason)
        results
        (Ok [])

let private toTriple (triple: VDS.RDF.Triple) : Result<Triple, string> =
    match toTerm triple.Subject, toTerm triple.Predicate, toTerm triple.Object with
    | Ok subject, Ok predicate, Ok object -> Ok { Subject = subject; Predicate = predicate; Object = object }
    | Error reason, _, _
    | _, Error reason, _
    | _, _, Error reason -> Error reason

let private toRow (result: ISparqlResult) : Result<Map<string, Term>, string> =
    result.Variables
    |> Seq.filter result.HasBoundValue
    |> Seq.toList
    |> List.map (fun name -> toTerm result[name] |> Result.map (fun term -> name, term))
    |> all
    |> Result.map Map.ofList

let private toQueryResult (result: obj) : Result<QueryResult, string> =
    match result with
    | :? SparqlResultSet as set when set.ResultsType = SparqlResultsType.Boolean -> Ok(Answer set.Result)
    | :? SparqlResultSet as set ->
        Seq.toList set
        |> List.map toRow
        |> all
        |> Result.map (fun rows -> Solutions(Seq.toList set.Variables, rows))
    | :? IGraph as graph -> graph.Triples |> Seq.toList |> List.map toTriple |> all |> Result.map Triples
    | other -> Error(sprintf "The engine gave a result of kind %s." (other.GetType().Name))

/// The parser reads SPARQL 1.1. The engine's Extended syntax is refused, so CALL and LET are a ParseFailed.
let private syntax = SparqlQuerySyntax.Sparql_1_1

/// Turns any exception the engine's parser raises into ParseFailed. The parser raises more than its own parse exception, for example a NullReferenceException for a prefixed name inside an EXISTS inside a BIND (TSD-122). Only the parse step is covered, and evaluation keeps its own two catches.
let private parsing (parse: unit -> 'parsed) : Result<'parsed, Failure> =
    try
        Ok(parse ())
    with
    | :? RdfParseException as error -> Error(ParseFailed error.Message)
    | error -> Error(ParseFailed(sprintf "The parser raised %s: %s" (error.GetType().FullName) error.Message))

let private parseQuery (text: string) : Result<SparqlQuery, Failure> =
    parsing (fun () -> SparqlQueryParser(syntax).ParseFromString text)

let private parseUpdate (text: string) : Result<SparqlUpdateCommandSet, Failure> =
    parsing (fun () -> SparqlUpdateParser(syntax).ParseFromString text)

/// Parses text as it stands and gives the hits left in it. Nothing is replaced and nothing runs.
let internal inspectQuery (text: string) : Result<Hit list, Failure> =
    EncodeForUri.ensureRegistered ()
    parseQuery text |> Result.map checkQuery

/// Parses an update as it stands and gives the hits left in it. Nothing is replaced and nothing runs.
let internal inspectUpdate (text: string) : Result<Hit list, Failure> =
    EncodeForUri.ensureRegistered ()
    parseUpdate text |> Result.map checkUpdate

/// Replaces each call of the built-in in a text, in the syntax the engine parses it in. Nothing is parsed or run.
let internal replaceCalls (text: string) : Replacement.Outcome =
    EncodeForUri.ensureRegistered ()
    Replacement.apply syntax text

/// Replaces the calls of the built-in in a text, then parses it.
let private replaced (text: string) (parse: string -> Result<'parsed, Failure>) : Result<'parsed, Failure> =
    match replaceCalls text with
    | Replacement.NotTokenised message -> Error(ParseFailed message)
    | Replacement.SpanMismatch message -> Error(NotReplaced message)
    | Replacement.Replaced(changed, _) -> parse changed

/// The first IRI a query names that a dataset with a log would refuse, by the IRI tokens of the text as written, before the parser makes any into another form (OB-KDR-008, answer 40, the sketch's section 4). A dataset with no log takes every IRI, as before.
let private queryIriRefusal (dataset: Dataset) (text: string) : Failure option =
    match dataset.Backing with
    | None -> None
    | Some _ ->
        match Replacement.iris syntax text with
        | Error reason -> Some(QueryIriRefused("", reason))
        | Ok found ->
            found
            |> List.tryPick (fun iri ->
                match Canonical.acceptIri iri with
                | Ok _ -> None
                | Error refusal -> Some(QueryIriRefused(iri, Patch.describeTerm refusal)))

/// Runs a query. The text is replaced, parsed and checked first, and a query the check refuses does not run. On a dataset with a log, a query that names an IRI the engine would rewrite is refused before it is parsed.
let internal runQuery (dataset: Dataset) (text: string) : Result<QueryResult, Failure> =
    match queryIriRefusal dataset text with
    | Some refusal -> Error refusal
    | None ->
        replaced text (fun changed ->
            parseQuery changed
            |> Result.bind (fun parsed ->
                match checkQuery parsed with
                | [] ->
                    read dataset (fun () ->
                        try
                            use processor = new LeviathanQueryProcessor(dataset.Engine)

                            processor.ProcessQuery parsed
                            |> toQueryResult
                            |> Result.mapError EvaluationFailed
                        with
                        | :? RdfParseException as error -> Error(ParseFailed error.Message)
                        | :? RdfException as error -> Error(EvaluationFailed error.Message))
                    |> Option.defaultValue (Error DatasetClosed)
                | hits -> Error(Refused hits)))

/// Runs an update on a dataset with no log, which the tests and the oracle use. The text is replaced, parsed and checked first, and an update the check refuses does not run. A dataset with a log refuses it, and is changed by the named operations alone (OB-KDR-008, answer 56).
let internal runUpdate (dataset: Dataset) (text: string) : Result<unit, Failure> =
    if dataset.Backing.IsSome then
        Error BackedByLog
    else
        replaced text (fun changed ->
            parseUpdate changed
            |> Result.bind (fun parsed ->
                match checkUpdate parsed with
                | [] ->
                    // The flush is inside the write, since the engine's processor releases its own lock before it.
                    write dataset (fun () ->
                        try
                            LeviathanUpdateProcessor(dataset.Engine).ProcessCommandSet parsed
                            dataset.Engine.Flush()
                            Ok()
                        with
                        | :? RdfParseException as error -> Error(ParseFailed error.Message)
                        | :? RdfException as error -> Error(EvaluationFailed error.Message))
                    |> Option.defaultValue (Error DatasetClosed)
                | hits -> Error(Refused hits)))

/// The quads of the graphs given, each under the name given with it, under a lock the caller holds.
let private quadsOf (graphs: (string option * IGraph) list) : Result<Quad list, string> =
    graphs
    |> List.collect (fun (name, graph) ->
        graph.Triples |> Seq.toList |> List.map (fun triple -> toTriple triple |> Result.map (fun found -> { Graph = name; Triple = found })))
    |> all

/// Every quad readers see in the dataset, in no stated order, read whole with no write beside it.
let internal quads (dataset: Dataset) : Result<Quad list, string> =
    read dataset (fun () -> quadsOf (named dataset)) |> Option.defaultValue (Error "the dataset is disposed")

/// One URI object for each of the XML Schema datatypes, made once and shared by every literal of that datatype. A URI is immutable and compares by value, so a literal over a shared one equals and hashes as one over its own, and each saves the object, about 400 bytes once its absolute form has been read (OB-3c6). The table is fixed, so it never grows with what a caller writes.
let private sharedDatatypes : Map<string, Uri> =
    [ "string"; "boolean"; "decimal"; "integer"; "double"; "float"; "date"; "time"; "dateTime"; "dateTimeStamp"; "duration"; "dayTimeDuration"; "yearMonthDuration"
      "gYear"; "gYearMonth"; "gMonth"; "gMonthDay"; "gDay"; "long"; "int"; "short"; "byte"; "nonNegativeInteger"; "positiveInteger"; "nonPositiveInteger"; "negativeInteger"
      "unsignedLong"; "unsignedInt"; "unsignedShort"; "unsignedByte"; "anyURI"; "hexBinary"; "base64Binary"; "language"; "normalizedString"; "token"; "Name"; "NCName"; "NMTOKEN" ]
    |> List.map (fun name -> let text = "http://www.w3.org/2001/XMLSchema#" + name in text, Uri text)
    |> Map.ofList

/// The URI of a literal's datatype, the shared one for an XML Schema datatype, or none where the text is no absolute URI.
let internal datatypeUri (datatype: string) : Uri option =
    match Map.tryFind datatype sharedDatatypes with
    | Some shared -> Some shared
    | None ->
        match Uri.TryCreate(datatype, UriKind.Absolute) with
        | true, NonNull made -> Some made
        | _ -> None

/// The node a term names, for a lookup, or none where no node of the engine can be made from it, so no stored triple holds it.
let private toNode (term: Term) : INode option =
    match term with
    | Iri iri ->
        match Uri.TryCreate(iri, UriKind.Absolute) with
        | true, made -> Some(UriNode made :> INode)
        | _ -> None
    | Blank id -> Some(BlankNode id :> INode)
    | Literal(lexical, Some language, _) -> Some(LiteralNode(lexical, language, false) :> INode)
    | Literal(lexical, None, Some datatype) ->
        match datatypeUri datatype with
        | Some made -> Some(LiteralNode(lexical, made, false) :> INode)
        | None -> None
    | Literal(lexical, None, None) -> Some(LiteralNode(lexical, false) :> INode)

/// Raised by a lookup that meets a stored node with no term, and turned into a fault by `eligibilityPlan`. A node of that kind cannot enter through the store's operations, so it is a fault and never a refusal.
exception private Unrepresentable of string

/// A term of the store as a term of eligibility. The two are kept apart, and this is the one place they meet.
let internal toEligibility (term: Term) : Obrys.Eligibility.Term =
    match term with
    | Iri iri -> Obrys.Eligibility.Iri iri
    | Literal(lexical, language, datatype) -> Obrys.Eligibility.Literal(lexical, language, datatype)
    | Blank id -> Obrys.Eligibility.Blank id

/// A term of eligibility as a term of the store.
let internal toStore (term: Obrys.Eligibility.Term) : Term =
    match term with
    | Obrys.Eligibility.Iri iri -> Iri iri
    | Obrys.Eligibility.Literal(lexical, language, datatype) -> Literal(lexical, language, datatype)
    | Obrys.Eligibility.Blank id -> Blank id

/// The graph reader eligibility reads through (OB-KDR-007, decisions 2 and 3), over the engine's own indexes of the union of every graph, the default graph and each named one. It is made, used and dropped inside `eligibilityPlan`, under the read lock, and never leaves this module.
[<Sealed>]
type private IndexReader(graphs: IGraph list) =
    let convert (node: INode) : Term =
        match toTerm node with
        | Ok term -> term
        | Error reason -> raise (Unrepresentable reason)

    // Each graph's lookup is copied into a list at once, since the engine returns the live set of its index. A triple is kept only where its terms equal the ones asked for, so the answer is the one our own terms give, whatever wider equality the engine's index uses, for example a language tag in another case. Each term is then given once and sorted, so an answer depends on the graph and never on the order of the engine's sets. Giving each term once is not tested on its own, since no caller can observe a duplicate and a test of it would need a door to the reader that the surface forbids.
    let find (first: Term) (second: Term) (lookup: IGraph -> INode -> INode -> seq<VDS.RDF.Triple>) (matches: Triple -> bool) (pick: Triple -> Term) : Obrys.Eligibility.Term list =
        match toNode first, toNode second with
        | Some one, Some other ->
            graphs
            |> List.collect (fun graph -> lookup graph one other |> Seq.toList)
            |> List.choose (fun triple ->
                let found = { Subject = convert triple.Subject; Predicate = convert triple.Predicate; Object = convert triple.Object }
                if matches found then Some(pick found) else None)
            |> List.map toEligibility
            |> List.distinct
            |> List.sort
        | _ -> []

    interface IGraphReader with
        member _.Objects(subject, property) =
            let subject, predicate = toStore subject, toStore property
            find subject predicate (fun graph s p -> graph.GetTriplesWithSubjectPredicate(s, p)) (fun t -> t.Subject = subject && t.Predicate = predicate) (fun t -> t.Object)

        member _.Subjects(property, value) =
            let predicate, object = toStore property, toStore value
            find predicate object (fun graph p o -> graph.GetTriplesWithPredicateObject(p, o)) (fun t -> t.Predicate = predicate && t.Object = object) (fun t -> t.Subject)

/// Why `eligibilityPlan` gave no plan. A refusal is eligibility's own answer about the condition, and a fault is the store's, kept apart so a caller never reads one as the other.
type PlanFailure =
    /// Eligibility refused the condition, for this reason.
    | EligibilityRefused of Refusal
    /// The store met a stored node that has no term, which its operations never write.
    | StoreFault of reason: string
    /// The store refused to plan, since the dataset is disposed, or it has a log and the condition is an IRI the engine would hold in another form (OB-KDR-008, answer 40).
    | StoreRefused of reason: string
    /// An import in place is open on this graph, so no plan is built until every import in place is closed or rolled back (OB-KDR-008, answers 34 and 52). The first such graph is named.
    | ImportInPlaceOpen of graph: string

/// A lookup the plan makes through its reader, the key of a plan's copy.
type private Lookup =
    | ObjectsOf of subject: Obrys.Eligibility.Term * property: Obrys.Eligibility.Term
    | SubjectsOf of property: Obrys.Eligibility.Term * value: Obrys.Eligibility.Term

/// Raised by the reader that takes a plan's copy when the plan first asks for a scheme's members. The copy of that scheme is then taken under the same hold.
exception private SchemeReached of Obrys.Eligibility.Term

/// Raised by the reader over a plan's copy when the plan asks for something the copy does not hold. The plan is then built again under the read lock, so its result is the one it would have been, and a test counts it.
exception private NotCopied of string

/// A test's view into `eligibilityPlan` on one dataset, registered in `planSeams` by a test and by no other code. A plan on a dataset with no seam pays one lookup of the table and nothing else.
type internal PlanSeam =
    { /// Set by a plan once its copy is taken and the read lock released.
      Copied: System.Threading.ManualResetEventSlim
      /// Waited on by a plan between the release of the read lock and its build from the copy. A test that does not pause plans gives it set.
      Resume: System.Threading.ManualResetEventSlim
      /// Whether the plan's thread still held the read lock when it set `Copied`.
      mutable LockHeldAtPause: bool
      /// Plans built from a copy outside the read lock.
      mutable FromCopy: int
      /// Plans that ended inside the hold, since they read no scheme, or were refused or faulted before it.
      mutable WithinHold: int
      /// Plans that asked their copy for something it did not hold, and were built again under the read lock.
      mutable Rebuilt: int }

/// The seams tests register, by dataset. Weak, so a seam goes with its dataset.
let internal planSeams = System.Runtime.CompilerServices.ConditionalWeakTable<Dataset, PlanSeam>()

/// The three IRIs the copy is taken by. The plan reads a scheme's members by `skos:inScheme`, and walks `skos:broader` or the relation its condition names by `hierarchyRelation` (OB-KDR-007). A test that compares every plan with the plan over a copy of every quad, and counts the plans rebuilt, fails if one of these is wrong.
let private inScheme = Obrys.Eligibility.Iri "http://www.w3.org/2004/02/skos/core#inScheme"

let private broader = Obrys.Eligibility.Iri "http://www.w3.org/2004/02/skos/core#broader"

let private hierarchyRelation = Obrys.Eligibility.Iri "https://www.nebularis.org/neuro-semantic/lattice/eligibility#hierarchyRelation"

/// Answer 52's refusal, read under a lock the caller holds: every plan while any import in place is open, naming the first graph in the order of its IRI.
let private inPlaceRefusal (dataset: Dataset) : PlanFailure option =
    dataset.Backing |> Option.bind (fun backing -> backing.Control.InPlace |> Map.toList |> List.tryHead |> Option.map (fst >> ImportInPlaceOpen))

/// A body run under a hold the caller takes, or answer 52's refusal in its place.
let private refusedOr (dataset: Dataset) (body: unit -> Result<Plan, PlanFailure> option) : Result<Plan, PlanFailure> option =
    match inPlaceRefusal dataset with
    | Some refused -> Some(Error refused)
    | None -> body ()

/// The plan for a condition, read from the union of every graph of the dataset, or why there is none (OB-KDR-007, OB-KDR-008 answer 32). Every fact the plan reads is copied under one hold of the read lock, so the plan reads one position of the dataset and never part of a write, and the plan is built from the copy with no lock held, so a write waiting behind it waits for the copy alone (TD-14). The plan holds values of our own, and deciding from it reads the dataset no more.
///
/// The copy is taken by running the plan under the hold until it asks for its scheme's members. Each answer it is given on the way is kept. The scheme is then known, and the hold keeps the engine's triples of its membership, every link in the dataset of the relation the plan may walk, and every fact of the condition, which the plan reads again after the scheme. The engine's triples are kept as found, by reference, and converted once the lock is released, so each answer is the one the reader over the engine's indexes gives under the hold, a fault included, and the plan built from the copy is the plan built under the hold. A plan that asks for no scheme ends inside the hold, as before. A plan that asks its copy for something it does not hold is built again under the lock.
let rec eligibilityPlan (dataset: Dataset) (context: ResolutionContext) (condition: Obrys.Eligibility.Term) : Result<Plan, PlanFailure> =
    let refusal =
        match dataset.Backing, condition with
        | Some _, Obrys.Eligibility.Iri iri ->
            Canonical.acceptIri iri |> Result.mapError (Patch.describeTerm >> StoreRefused) |> Result.map ignore
        | _ -> Ok()

    match refusal with
    | Error refused -> Error refused
    | Ok() -> planOf dataset context condition

/// The plan of `eligibilityPlan`, once the condition is accepted.
and private planOf (dataset: Dataset) (context: ResolutionContext) (condition: Obrys.Eligibility.Term) : Result<Plan, PlanFailure> =
    let seam =
        match planSeams.TryGetValue dataset with
        | true, found -> Some found
        | _ -> None

    let count (field: PlanSeam -> unit) = Option.iter field seam

    // The copy, written only while the read lock is held and read only after it is released, on this thread alone. Mutable, since it is filled lookup by lookup as the plan asks, and local to this call.
    let copy = System.Collections.Generic.Dictionary<Lookup, Result<Obrys.Eligibility.Term list, string>>()

    // The scheme's part of the copy, the engine's triples as found, so the hold costs the passes of the engine's indexes alone: the scheme read, its membership, and every link of each relation the plan may walk. Local to this call, and never handed out.
    let schemeRead: Obrys.Eligibility.Term option ref = ref None
    let membership: VDS.RDF.Triple array ref = ref [||]
    let links = System.Collections.Generic.Dictionary<Obrys.Eligibility.Term, VDS.RDF.Triple array>()

    let underLock () : Result<Plan, PlanFailure> =
        match inPlaceRefusal dataset with
        | Some refused -> Error refused
        | None ->
            try
                Evaluation.plan (IndexReader(graphs dataset)) context condition |> Result.mapError EligibilityRefused
            with Unrepresentable reason ->
                Error(StoreFault reason)

    // Under the hold. Some result where the plan ended there, none where its copy is taken. None outside when the dataset is disposed.
    let held: Result<Plan, PlanFailure> option option =
        read dataset (fun () ->
          refusedOr dataset (fun () ->
            let live = IndexReader(graphs dataset) :> IGraphReader

            let keep (lookup: Lookup) (answer: unit -> Obrys.Eligibility.Term list) : Result<Obrys.Eligibility.Term list, string> =
                let found =
                    try
                        Ok(answer ())
                    with Unrepresentable reason ->
                        Error reason

                copy[lookup] <- found
                found

            let given (found: Result<Obrys.Eligibility.Term list, string>) =
                match found with
                | Ok terms -> terms
                | Error reason -> raise (Unrepresentable reason)

            let taking =
                { new IGraphReader with
                    member _.Objects(subject, property) = keep (ObjectsOf(subject, property)) (fun () -> live.Objects(subject, property)) |> given

                    member _.Subjects(property, value) =
                        if property = inScheme then
                            raise (SchemeReached value)
                        else
                            keep (SubjectsOf(property, value)) (fun () -> live.Subjects(property, value)) |> given }

            try
                Some(Evaluation.plan taking context condition |> Result.mapError EligibilityRefused)
            with
            | Unrepresentable reason -> Some(Error(StoreFault reason))
            | SchemeReached scheme ->
                let sources = graphs dataset
                let nodeOf (term: Obrys.Eligibility.Term) = toNode (toStore term)

                // The scheme's members, as the engine's triples of each graph in the order of the graphs, kept as they are. They are converted and filtered once the lock is released, as the reader over the indexes does under it. A write adds and removes the engine's triples and changes none, so a triple kept here stays as it was read.
                membership.Value <-
                    match nodeOf inScheme, nodeOf scheme with
                    | Some property, Some value -> sources |> List.collect (fun graph -> graph.GetTriplesWithPredicateObject(property, value) |> Seq.toList) |> Array.ofList
                    | _ -> [||]

                schemeRead.Value <- Some scheme

                // The relation the plan walks is skos:broader or the one its condition names, which the plan has read by now if it walks one. Every link of each in the dataset is kept, by one pass of the engine's index of the predicate. The pass held the lock about 30 ns a link, and a lookup for each member about 5 µs a member (OB-3m's Validation Pack).
                let named =
                    match copy.TryGetValue(ObjectsOf(condition, hierarchyRelation)) with
                    | true, Ok found -> found
                    | _ -> []

                for relation in broader :: named |> List.distinct do
                    links[relation] <-
                        match nodeOf relation with
                        | Some node -> sources |> List.collect (fun graph -> graph.GetTriplesWithPredicate node |> Seq.toList) |> Array.ofList
                        | None -> [||]

                // Every property the condition holds, so any fact of it the plan reads after the scheme is in the copy, and a property it does not hold is known to be empty.
                match toNode (toStore condition) with
                | Some node ->
                    graphs dataset
                    |> List.collect (fun graph -> graph.GetTriplesWithSubject node |> Seq.map (fun triple -> triple.Predicate) |> Seq.toList)
                    |> List.choose (fun predicate -> toTerm predicate |> Result.toOption)
                    |> List.distinct
                    |> List.iter (fun property ->
                        let property = toEligibility property
                        keep (ObjectsOf(condition, property)) (fun () -> live.Objects(condition, property)) |> ignore)
                | None -> ()

                None))

    match held with
    | None -> Error(StoreRefused "the dataset is disposed")
    | Some(Some result) ->
        count (fun found -> System.Threading.Interlocked.Increment(&found.WithinHold) |> ignore)
        result
    | Some None ->
        count (fun found ->
            found.LockHeldAtPause <- dataset.Gate.IsReadLockHeld
            found.Copied.Set()
            found.Resume.Wait())

        // A triple kept raw, converted as the reader converts it, raising at the first node with no term.
        let convert (triple: VDS.RDF.Triple) : Triple =
            match toTriple triple with
            | Ok found -> found
            | Error reason -> raise (Unrepresentable reason)

        // What the reader over the indexes gives for the triples a lookup found: those whose terms equal the ones asked for, the term picked from each, once each and sorted.
        let answered (triples: VDS.RDF.Triple array) (matches: Triple -> bool) (pick: Triple -> Term) : Obrys.Eligibility.Term list =
            triples
            |> Array.toList
            |> List.choose (fun triple ->
                let found = convert triple
                if matches found then Some(pick found) else None)
            |> List.map toEligibility
            |> List.distinct
            |> List.sort

        // The nodes of the members found, by the engine's equality, which is the equality its indexes look a node up by.
        let members = System.Collections.Generic.HashSet<INode>(membership.Value |> Seq.map (fun triple -> triple.Subject))

        // Each relation's links that touch a member, by the member's node at each end, in the order they were found. Built on first use, after the lock is released.
        let indexed = System.Collections.Generic.Dictionary<Obrys.Eligibility.Term, System.Collections.Generic.Dictionary<INode, ResizeArray<VDS.RDF.Triple>> * System.Collections.Generic.Dictionary<INode, ResizeArray<VDS.RDF.Triple>>>()

        let byEnd (relation: Obrys.Eligibility.Term) =
            match indexed.TryGetValue relation with
            | true, found -> found
            | _ ->
                let bySubject = System.Collections.Generic.Dictionary<INode, ResizeArray<VDS.RDF.Triple>>()
                let byObject = System.Collections.Generic.Dictionary<INode, ResizeArray<VDS.RDF.Triple>>()

                let add (index: System.Collections.Generic.Dictionary<INode, ResizeArray<VDS.RDF.Triple>>) (node: INode) (triple: VDS.RDF.Triple) =
                    if members.Contains node then
                        match index.TryGetValue node with
                        | true, held -> held.Add triple
                        | _ -> index[node] <- ResizeArray [ triple ]

                for triple in links[relation] do
                    add bySubject triple.Subject triple
                    add byObject triple.Object triple

                indexed[relation] <- (bySubject, byObject)
                bySubject, byObject

        // The links of a relation with a member at one end, as the engine's index of that end and the predicate would find them, or a lookup outside the copy.
        let linksOf (relation: Obrys.Eligibility.Term) (term: Obrys.Eligibility.Term) (pick: System.Collections.Generic.Dictionary<INode, ResizeArray<VDS.RDF.Triple>> * System.Collections.Generic.Dictionary<INode, ResizeArray<VDS.RDF.Triple>> -> System.Collections.Generic.Dictionary<INode, ResizeArray<VDS.RDF.Triple>>) (lookup: Lookup) : VDS.RDF.Triple array =
            match toNode (toStore term) with
            | None -> [||]
            | Some node when members.Contains node ->
                match (pick (byEnd relation)).TryGetValue node with
                | true, found -> found.ToArray()
                | _ -> [||]
            | Some _ -> raise (NotCopied(sprintf "%A" lookup))

        let answer (lookup: Lookup) : Obrys.Eligibility.Term list =
            match copy.TryGetValue lookup, lookup with
            | (true, Ok found), _ -> found
            | (true, Error reason), _ -> raise (Unrepresentable reason)
            | _, SubjectsOf(property, value) when property = inScheme && Some value = schemeRead.Value ->
                let predicate, object = toStore property, toStore value
                answered membership.Value (fun t -> t.Predicate = predicate && t.Object = object) (fun t -> t.Subject)
            | _, ObjectsOf(subject, property) when links.ContainsKey property ->
                let subject', predicate = toStore subject, toStore property
                answered (linksOf property subject fst lookup) (fun t -> t.Subject = subject' && t.Predicate = predicate) (fun t -> t.Object)
            | _, SubjectsOf(property, value) when links.ContainsKey property ->
                let predicate, object = toStore property, toStore value
                answered (linksOf property value snd lookup) (fun t -> t.Predicate = predicate && t.Object = object) (fun t -> t.Subject)
            | _ ->
                match lookup with
                // Every property the condition holds was copied, so one not in the copy holds nothing.
                | ObjectsOf(subject, _) when subject = condition -> []
                | _ -> raise (NotCopied(sprintf "%A" lookup))

        let fromCopy =
            { new IGraphReader with
                member _.Objects(subject, property) = answer (ObjectsOf(subject, property))
                member _.Subjects(property, value) = answer (SubjectsOf(property, value)) }

        try
            let built = Evaluation.plan fromCopy context condition |> Result.mapError EligibilityRefused
            count (fun found -> System.Threading.Interlocked.Increment(&found.FromCopy) |> ignore)
            built
        with
        | Unrepresentable reason ->
            count (fun found -> System.Threading.Interlocked.Increment(&found.FromCopy) |> ignore)
            Error(StoreFault reason)
        | NotCopied _ ->
            count (fun found -> System.Threading.Interlocked.Increment(&found.Rebuilt) |> ignore)
            read dataset underLock |> Option.defaultValue (Error(StoreRefused "the dataset is disposed"))

let private emptyGraph (name: string option) : Result<IGraph, string> =
    try
        match name with
        | None -> Ok(new Graph() :> IGraph)
        | Some found -> Ok(new Graph(UriNode(Uri found)) :> IGraph)
    with :? UriFormatException as error ->
        Error error.Message

/// Parses Turtle into a graph of a dataset with no log, the default graph where no name is given, merged with what that graph holds. The text is parsed whole first, so a text the parser refuses adds nothing. A dataset with a log refuses it (OB-KDR-008, answer 56).
let internal loadTurtle (dataset: Dataset) (graph: string option) (text: string) : Result<unit, Failure> =
    if dataset.Backing.IsSome then
        Error BackedByLog
    else
        emptyGraph graph
        |> Result.mapError ParseFailed
        |> Result.bind (fun parsed ->
            parsing (fun () ->
                use reader = new IO.StringReader(text)
                TurtleParser().Load(parsed, reader)
                parsed))
        |> Result.bind (fun parsed -> if merge dataset parsed then Ok() else Error DatasetClosed)

/// The message `addTriples` gives a dataset with a log.
let internal backedByLog = "a dataset with a log takes only the named operations"

/// Adds triples to a graph of a dataset with no log, the default graph where no name is given. Nothing is added if a term cannot be made into a node. A dataset with a log refuses it (OB-KDR-008, answer 56).
let internal addTriples (dataset: Dataset) (graph: string option) (triples: Triple list) : Result<unit, string> =
    if dataset.Backing.IsSome then
        Error backedByLog
    else
        emptyGraph graph
        |> Result.bind (fun made ->
            let node (term: Term) : INode =
                match term with
                | Iri iri -> made.CreateUriNode(Uri iri)
                | Blank id -> made.CreateBlankNode id
                | Literal(lexical, Some language, _) -> made.CreateLiteralNode(lexical, language)
                | Literal(lexical, None, Some datatype) -> made.CreateLiteralNode(lexical, Uri datatype)
                | Literal(lexical, None, None) -> made.CreateLiteralNode lexical

            try
                for triple in triples do
                    made.Assert(VDS.RDF.Triple(node triple.Subject, node triple.Predicate, node triple.Object)) |> ignore

                if merge dataset made then Ok() else Error "the dataset is disposed"
            with
            | :? UriFormatException as error -> Error error.Message
            | :? RdfException as error -> Error error.Message)

// ---------------------------------------------------------------------------------------------- a dataset with a log

/// Why a named operation, or a read of the position, gave no result. A refusal says what the caller sent, or the state of the dataset, did not allow it, and nothing changed. A fault says the database or the engine failed.
type DatasetFailure =
    /// The dataset has no log, so it takes no named operation.
    | NotBackedByLog
    /// The dataset has been disposed.
    | Closed
    /// The patch is refused at the door, by a term the store takes no part of, by a rule of a patch, or against the dataset as it stands. The reason names the part and the quad.
    | PatchRefused of reason: string
    /// The metadata cannot be written for this entry, for example since the clock is exhausted.
    | MetadataRefused of reason: string
    /// The log refused the entry, for example as over a cap. Nothing changed.
    | LogRefused of LogFailure
    /// Another writer appended first, or the log's epoch moved. Nothing changed, and the dataset refuses every later write until it is opened again from its log.
    | LostRace of LogFailure
    /// An earlier write lost a race, so the dataset is behind its log and refuses writes until it is opened again.
    | Stale of LogFailure
    /// An apply failed after its append committed, so the graph does not show an entry the log holds. Every later write is refused until the dataset is opened again from its log.
    | Faulted of reason: string
    /// The database failed during the append, and its transaction rolled back. Nothing changed.
    | LogFault of reason: string
    /// An import's operation was refused, for this reason. Nothing changed.
    | ImportRefused of ImportRefusal
    /// A backup gave no copy, for this reason, and nothing it made is left at the destination.
    | BackupFailed of BackupFailure

/// Why a dataset could not be opened from its log.
type OpenFailure =
    /// No LATTICE release is pinned, so the pack digest holds the value that says so, and the log is opened in development alone (OB-KDR-008, answer 47).
    | PackNotPinned
    /// The log failed to give its head, its epoch or a row.
    | LogUnreadable of LogFailure
    /// An entry fails a check, at this sequence, for this reason. Nothing is opened (answer 55).
    | Damaged of sequence: int64 * reason: string

/// A test's view into `change`, registered by a test and by no other code, so an apply that fails after a commit can be shown (the sketch's section 4).
type internal ApplySeam = { mutable FailNext: bool }

/// The seams tests register, by dataset. Weak, so a seam goes with its dataset.
let internal applySeams = System.Runtime.CompilerServices.ConditionalWeakTable<Dataset, ApplySeam>()

/// The engine's node of a log's term. Every term of a log has passed the acceptance checks, so each makes a node and each IRI is held as written.
let private logNode (term: Term) : INode =
    match toNode term with
    | Some node -> node
    | None -> invalidOp (sprintf "An accepted term made no node of the engine: %A" term)

let private graphNode (quad: Canonical.LogQuad) : IRefNode = UriNode(Uri quad.Graph.Text) :> IRefNode

/// The engine's triple of a log's quad, each node made by the function given.
let private tripleOf (node: Term -> INode) (quad: Canonical.LogQuad) : VDS.RDF.Triple =
    let triple = (Canonical.toQuad quad).Triple
    VDS.RDF.Triple(node triple.Subject, node triple.Predicate, node triple.Object)

/// The engine's triple of a log's quad over nodes of its own, for a lookup.
let private engineTriple (quad: Canonical.LogQuad) : VDS.RDF.Triple = tripleOf logNode quad

/// A table of nodes for a dataset sharing as given.
let private tableFor (sharing: Sharing) : NodeTable = NodeTable(sharing, logNode)

/// Whether a store holds a quad of a log, its nodes found through a table, under a lock the caller holds or before anyone else holds the store.
let private holdsThrough (table: NodeTable) (store: TripleStore) (quad: Canonical.LogQuad) : bool =
    let name = table.Graph quad.Graph.Text
    store.HasGraph name && store[name].ContainsTriple(tripleOf table.Find quad)

/// Whether a store holds a quad of a log, under a lock the caller holds or before anyone else holds the store.
let private holds (store: TripleStore) (quad: Canonical.LogQuad) : bool =
    let name = graphNode quad
    store.HasGraph name && store[name].ContainsTriple(engineTriple quad)

/// Takes quads that obey the rules out of the store and puts others in, the nodes of what is put in made through the table, under a lock the caller holds or before anyone else holds the store.
let private applyQuads (store: TripleStore) (table: NodeTable) (removed: Canonical.LogQuad seq) (added: Canonical.LogQuad seq) : unit =
    for quad in removed do
        store[table.Graph quad.Graph.Text].Retract(tripleOf table.Find quad) |> ignore

    for quad in added do
        let name = table.Graph quad.Graph.Text

        if not (store.HasGraph name) then
            store.Add(new Graph(name)) |> ignore

        store[name].Assert(tripleOf table.Node quad) |> ignore

/// Applies a patch that obeys the rules against the store, its removed quads taken out and its added ones put in, under a lock the caller holds or before anyone else holds the store.
let private applyTo (store: TripleStore) (engine: InMemoryDataset) (table: NodeTable) (patch: Patch.Patch) : unit =
    applyQuads store table patch.Removed patch.Added
    engine.Flush()

/// The quads of a graph of the engine as the log's quads, under the name given, or why one is not.
let private logQuadsOf (name: string) (graph: IGraph) : Result<Canonical.LogQuad list, string> =
    graph.Triples
    |> Seq.toList
    |> List.map (fun triple ->
        toTriple triple
        |> Result.bind (fun found -> Canonical.acceptQuad { Graph = Some name; Triple = found } |> Result.mapError Patch.describeTerm))
    |> all

/// The quads of a staged graph as the log's quads, for the publish's check, with the acceptance given, which the caller makes for this check alone (answer 59).
let private stagedQuadsOf (accept: Canonical.OnceAcceptance) (name: string) (graph: IGraph) : Result<Canonical.LogQuad list, string> =
    graph.Triples
    |> Seq.toList
    |> List.map (fun triple ->
        toTriple triple
        |> Result.bind (fun found -> Canonical.acceptQuadWith accept.Accept { Graph = Some name; Triple = found } |> Result.mapError Patch.describeTerm))
    |> all

/// The graph of a store by its name, none where the store holds none, under a lock the caller holds.
let private graphIn (store: TripleStore) (name: string) : IGraph option =
    let node = UriNode(Uri name) :> IRefNode
    if store.HasGraph node then Some store[node] else None

/// What the control graph of a store says, under a lock the caller holds or before anyone else holds the store.
let private controlFrom (store: TripleStore) : Result<ControlState, string> =
    match graphIn store Obrys.Domain.Namespaces.ControlGraph with
    | Some graph -> logQuadsOf Obrys.Domain.Namespaces.ControlGraph graph |> Result.bind Imports.controlOf
    | None -> Ok Imports.emptyControl

/// The graphs of a store readers see under the control state, each under its logical name, with the default graph.
let private visibleIn (store: TripleStore) (control: ControlState) : (string option * IGraph) list =
    let found =
        store.Graphs
        |> Seq.toList
        |> List.choose (fun graph ->
            match Option.ofObj graph.Name with
            | None -> Some(None, graph)
            | Some(:? IUriNode as iri) -> Imports.readAs control iri.Uri.OriginalString |> Option.map (fun logical -> Some logical, graph)
            | Some _ -> None)

    if found |> List.exists (fst >> Option.isNone) then found else (None, new Graph() :> IGraph) :: found

/// Reads the control graph again and replaces the view's entries, under the write lock or before anyone else holds the store. Replay needs no rule of its own for it, since the control graph is written by entries' patches alone (answer 50).
let private refresh (store: TripleStore) (backing: Backing) : Result<unit, string> =
    controlFrom store
    |> Result.map (fun control ->
        backing.Control <- control
        backing.View.Replace(visibleIn store control))

/// What replay rebuilt from a log.
type internal Rebuilt =
    { RebuiltStore: TripleStore
      RebuiltEngine: InMemoryDataset
      RebuiltHead: Position option
      RebuiltStamp: Stamp option
      RebuiltEpoch: Epoch }

/// Replays a log into a new store, every entry from the first, through the log's cursor so the log is never held whole (PRI-57). Each entry is checked again before it is applied, as input like any other (PRI-75): its sequence the next with no gap, its epoch not after the log's, its metadata canonical in format 1 or 2 with every field in its form and its pack digest and profile well formed and not compared with the ones in force (answer 65), its stamp after the one before, its format not below the one before, its compressed size and its text within their caps, its digest, its text canonical with every term accepted, the authority it records the one its patch gives, and its patch obeying the rules against the state so far. The first entry that fails stops the replay, named by its sequence (answer 55). The log is not disposed. One table of nodes serves the whole replay and is dropped with it (TD-20).
let internal rebuildWith (sharing: Sharing) (log: ILog) : Result<Rebuilt, OpenFailure> =
    let store = new TripleStore()
    let engine = new InMemoryDataset(store, false)
    let table = tableFor sharing

    let damaged (sequence: int64) (reason: string) = Error(Damaged(sequence, reason))

    log.Epoch()
    |> Result.mapError LogUnreadable
    |> Result.bind (fun epoch ->
        log.ReadFrom Sequence.first
        |> Result.mapError LogUnreadable
        |> Result.bind (fun cursor ->
            use cursor = cursor

            // The format of the entry before, since a format 1 entry never follows a format 2 entry.
            let rec fold (head: Position option) (stamp: Stamp option) (format: int) =
                let expected = head |> Option.map (fun p -> p.Sequence.Value + 1L) |> Option.defaultValue 1L

                match cursor.Next() with
                | Error(RowMalformed(sequence, reason)) -> damaged sequence reason
                | Error(TooLarge(field, size, cap)) -> damaged expected (sprintf "its %A is %d bytes, over its cap of %d" field size cap)
                | Error failure -> Error(LogUnreadable failure)
                | Ok None -> Ok(head, stamp)
                | Ok(Some row) ->
                    let sequence = row.Position.Sequence.Value

                    if sequence <> expected then
                        damaged sequence (sprintf "the entry at %d follows %d, so an entry is missing" sequence (expected - 1L))
                    elif row.Position.Epoch.Value > epoch.Value then
                        damaged sequence (sprintf "its epoch %d is after the log's %d" row.Position.Epoch.Value epoch.Value)
                    else
                        match Commit.read row.Entry.Metadata.Text with
                        | Error reason -> damaged sequence (sprintf "its metadata is refused, %s" reason)
                        | Ok recorded when stamp |> Option.exists (fun before -> recorded.Stamp <= before) ->
                            damaged sequence (sprintf "its stamp %s does not rise above the one before it" (Commit.formatStamp recorded.Stamp))
                        | Ok recorded when Commit.formatNumber recorded.Form < format ->
                            damaged sequence (sprintf "its metadata is of format %d and follows an entry of format %d" (Commit.formatNumber recorded.Form) format)
                        | Ok recorded ->
                            match Patch.unseal log.Caps row.Entry.Patch row.Entry.Digest with
                            | Error refusal -> damaged sequence (Patch.describeUnseal refusal)
                            | Ok patch ->
                                match Commit.agrees recorded patch |> Result.bind (fun () -> Patch.checkAgainst (holdsThrough table store) patch |> Result.mapError Patch.describe) with
                                | Error reason -> damaged sequence reason
                                | Ok() ->
                                    applyTo store engine table patch
                                    fold (Some row.Position) (Some recorded.Stamp) (Commit.formatNumber recorded.Form)

            fold None None 1
            |> Result.bind (fun (head, stamp) ->
                // The cursor ends at the head it met when it was opened, and nothing else writes the log while it is held, so the two agree unless the log is damaged.
                log.Head()
                |> Result.mapError LogUnreadable
                |> Result.bind (fun last ->
                    if last <> head then
                        damaged (last |> Option.map (fun p -> p.Sequence.Value) |> Option.defaultValue 0L) "the log's head is not the last entry read"
                    else
                        Ok { RebuiltStore = store; RebuiltEngine = engine; RebuiltHead = head; RebuiltStamp = stamp; RebuiltEpoch = epoch }))))

/// Replays a log, sharing nodes as every dataset the store opens does.
let internal rebuild (log: ILog) : Result<Rebuilt, OpenFailure> = rebuildWith Shared log

/// A dataset with no log holding what a replay rebuilt, for the tests that compare a live dataset with a replay of its log.
let internal ofRebuilt (rebuilt: Rebuilt) : Dataset =
    let dataset = Dataset.Create()
    let target = dataset.Store

    for graph in rebuilt.RebuiltStore.Graphs do
        target.Add(graph, true) |> ignore

    dataset.Engine.Flush()
    dataset

/// `openDataset` sharing nodes as given, for the test that shows sharing changes nothing (TD-20).
let internal openDatasetWith (sharing: Sharing) (log: ILog) (environment: HostEnvironment) : Result<Dataset, OpenFailure> =
    let opened =
        match environment with
        | OutsideDevelopment -> Error PackNotPinned
        | Development ->
            rebuildWith sharing log
            |> Result.bind (fun rebuilt ->
                let backing = Backing(log, rebuilt.RebuiltEpoch, rebuilt.RebuiltHead, rebuilt.RebuiltStamp, sharing)

                match refresh rebuilt.RebuiltStore backing with
                | Ok() -> Ok(Dataset.WithLog(rebuilt.RebuiltStore, backing))
                | Error reason ->
                    let last = rebuilt.RebuiltHead |> Option.map (fun p -> p.Sequence.Value) |> Option.defaultValue 0L
                    Error(Damaged(last, sprintf "its control graph is refused, %s" reason)))

    if Result.isError opened then
        log.Dispose()

    opened

/// Opens a dataset from its log, replaying every entry with every check, and gives it, or why it was not opened. The dataset owns the log from here, and disposing it closes the log. A log that is refused is disposed. Outside development the log is refused while no LATTICE release is pinned (OB-KDR-008, answer 47). The dataset makes one node for each distinct term of its replay, of each import of stage then publish and of each other entry (TD-20).
let openDataset (log: ILog) (environment: HostEnvironment) : Result<Dataset, OpenFailure> = openDatasetWith Shared log environment

/// The position of the last entry readers see, read under the read lock, none for a dataset with no log or an empty one (answer 26).
let position (dataset: Dataset) : Result<Position option, DatasetFailure> =
    read dataset (fun () -> dataset.Backing |> Option.bind (fun backing -> backing.Head))
    |> Option.map Ok
    |> Option.defaultValue (Error Closed)

/// Backs up the dataset's log to a new file at the destination while the dataset runs, and gives the position the copy holds (OB-KDR-008, answer 53, item T14 of the review of 2026-12-08). The dataset takes none of its own locks for the copy, only the read lock for a moment to see it is open, so readers and writers go on beside it. The log copies itself under its own lock (`ILogBackup`), so an append waits for the copy as it waits for any other call of the log, and the copy holds one position of the log. That position may be one entry past what readers see, where an append has committed and its apply has not. Refused as a value for a dataset with no log, a disposed one, one disposed during the copy, and one whose log cannot copy itself.
let backup (dataset: Dataset) (destination: string) : Result<Captured, DatasetFailure> =
    let isOpen () = read dataset ignore |> Option.isSome

    match dataset.Backing with
    | None -> Error NotBackedByLog
    | Some _ when not (isOpen ()) -> Error Closed
    | Some backing ->
        match backing.Log with
        | :? ILogBackup as copier ->
            match copier.Backup destination with
            | Ok captured -> Ok captured
            // The log refuses once the dataset disposed it, which the dataset reports as its own refusal.
            | Error(BackupLogFailed LogFailure.Closed) when not (isOpen ()) -> Error Closed
            | Error failure -> Error(BackupFailed failure)
        | _ -> Error(BackupFailed BackupUnsupported)

// ---------------------------------------------------------------------------------------------- the write path

/// Which table of nodes an entry's added quads are made through (TD-20).
type private NodeScope =
    /// A table of the entry's own, dropped after it.
    | ForEntry
    /// The table of the import of stage then publish with this staged name, held across its batches.
    | ForImport of staged: string
    /// The publish of the import with this staged name, after which its table is dropped.
    | EndsImport of staged: string

/// Where an entry's quads go in memory, and the table their nodes are made through. Every quad goes to the dataset's store but those of a graph being built apart, and an adoption's publish adds that graph to the store by reference before its patch is applied.
type private Placement = { Apart: string option; Adopting: string option; Nodes: NodeScope }

let private inStore: Placement = { Apart = None; Adopting = None; Nodes = ForEntry }

/// A test's view into imports on one dataset, registered by a test and by no other code (answer 59 and 60).
type internal ImportSeam =
    { /// The next batch applied to a graph built apart drops its first quad, a fault the publish's check must catch.
      mutable DropNext: bool
      /// Set by an adoption's publish to whether the store holds, under the staged name, the very graph object built apart.
      mutable KeptReference: bool option
      /// The time the last entry held the write lock, measured only where a seam is registered and never compared with anything.
      mutable LastHold: TimeSpan
      /// The IRIs the last publish's check remembered while it ran, so a test can see the table lived for that check alone.
      mutable CheckedIris: int option }

/// The seams tests register, by dataset. Weak, so a seam goes with its dataset.
let internal importSeams = System.Runtime.CompilerServices.ConditionalWeakTable<Dataset, ImportSeam>()

let private seamOf (dataset: Dataset) : ImportSeam option =
    match importSeams.TryGetValue dataset with
    | true, found -> Some found
    | _ -> None

/// Whether the dataset holds a quad, in its store or in a graph being built apart, under the read lock with the writer mutex held.
let private holdsAny (dataset: Dataset) (backing: Backing) (quad: Canonical.LogQuad) : bool =
    holds dataset.Store quad
    || (match backing.Apart.TryGetValue quad.Graph.Text with
        | true, graph -> graph.ContainsTriple(engineTriple quad)
        | _ -> false)

/// Applies an entry after its append committed. Quads of a graph built apart go to it first, with no lock of the dataset, since no reader reads it and only a writer holding the mutex touches it. Then under the write lock a graph being adopted is added to the store by reference, the rest of the patch is applied, the control graph is read again and the position readers see moves.
let private applyEntry (dataset: Dataset) (backing: Backing) (patch: Patch.Patch) (placement: Placement) (position: Position) (failNext: bool) : Result<unit, string> =
    let apart (quad: Canonical.LogQuad) = placement.Apart = Some quad.Graph.Text
    let seam = seamOf dataset

    // The writer mutex is held, so the import's table is touched by this thread alone.
    let table =
        match placement.Nodes with
        | ForImport staged ->
            match backing.Tables.TryGetValue staged with
            | true, found -> found
            | _ ->
                let made = tableFor backing.Sharing
                backing.Tables[staged] <- made
                made
        | ForEntry
        | EndsImport _ -> tableFor backing.Sharing

    try
        if failNext then
            invalidOp "a fault seeded by a test"

        match placement.Apart with
        | Some name ->
            let graph =
                match backing.Apart.TryGetValue name with
                | true, found -> found
                | _ ->
                    // Built under its staged name from the start, since a graph's name is fixed when it is built.
                    let made = new Graph(table.Graph name) :> IGraph
                    backing.Apart[name] <- made
                    made

            for quad in patch.Removed |> List.filter apart do
                graph.Retract(tripleOf table.Find quad) |> ignore

            let added = patch.Added |> List.filter apart

            let added =
                match seam with
                | Some found when found.DropNext && not (List.isEmpty added) ->
                    found.DropNext <- false
                    List.tail added
                | _ -> added

            for quad in added do
                graph.Assert(tripleOf table.Node quad) |> ignore
        | None -> ()

        write dataset (fun () ->
            // A measurement for a test alone, never compared with anything, taken only where a test registered a seam.
            let started = if seam.IsSome then Diagnostics.Stopwatch.GetTimestamp() else 0L

            match placement.Adopting with
            | Some name ->
                match backing.Apart.TryGetValue name with
                | true, graph ->
                    // Added by reference. The engine keeps the graph object it is given under the name it was built with (answer 60), so this costs no copy.
                    if not (dataset.Store.Add(graph, false)) then
                        invalidOp (sprintf "the store already holds a graph named %s" name)

                    seam |> Option.iter (fun found -> found.KeptReference <- Some(Object.ReferenceEquals(dataset.Store[UriNode(Uri name) :> IRefNode], graph)))
                    backing.Apart.Remove name |> ignore
                | _ -> ()
            | None -> ()

            applyQuads dataset.Store table (patch.Removed |> List.filter (apart >> not)) (patch.Added |> List.filter (apart >> not))
            dataset.Engine.Flush()

            match refresh dataset.Store backing with
            | Ok() -> ()
            | Error reason -> invalidOp reason

            match placement.Nodes with
            | EndsImport staged -> backing.Tables.Remove staged |> ignore
            | ForEntry
            | ForImport _ -> ()

            backing.Head <- Some position
            seam |> Option.iter (fun found -> found.LastHold <- Diagnostics.Stopwatch.GetElapsedTime started))
        |> function
            | Some() -> Ok()
            | None -> Error(sprintf "the dataset was disposed between the append at %d and its apply" position.Sequence.Value)
    with error ->
        Error(sprintf "the apply of the entry at %d failed after its append committed: %s" position.Sequence.Value error.Message)

/// The one write path of a dataset with a log, which every named operation takes (OB-KDR-008, answer 49, the sketch's section 4).
///
/// With the writer mutex held, the dataset's health is checked, the stamp computed and `prepare` run, which reads what it needs and gives the patch, where its quads go and a value. The patch rules are checked against every graph the dataset holds, its store and the graphs built apart, under the read lock. The entry is appended with no lock of the dataset held, and only on a committed append applied. A lost race or a moved epoch changes nothing and leaves the dataset refusing writes until it is opened again. An apply that fails after the commit marks the dataset faulted. The mutex is re-entrant, so an operation that writes several entries holds it across them.
let private commit (dataset: Dataset) (kind: string) (metadata: CommitMetadata) (prepare: Backing -> Result<Patch.Patch * Placement * 'a, DatasetFailure>) : Result<Position * 'a, DatasetFailure> =
    match dataset.Backing with
    | None -> Error NotBackedByLog
    | Some backing ->
        lock dataset.Writer (fun () ->
            match dataset.Closed, backing.Health with
            | true, _ -> Error Closed
            | false, Health.Behind failure -> Error(Stale failure)
            | false, Health.Faulted reason -> Error(Faulted reason)
            | false, Health.Healthy ->
                match Commit.nextStamp metadata.Time backing.Stamp with
                | Error reason -> Error(MetadataRefused reason)
                | Ok stamp ->
                    match prepare backing with
                    | Error failure -> Error failure
                    | Ok(patch, placement, value) ->
                        match read dataset (fun () -> Patch.checkAgainst (holdsAny dataset backing) patch) with
                        | None -> Error Closed
                        | Some(Error refusal) -> Error(PatchRefused(Patch.describe refusal))
                        | Some(Ok()) ->
                            let entry =
                                Commit.seal (Commit.record kind metadata stamp (Commit.authorityOf patch))
                                |> Result.mapError MetadataRefused
                                |> Result.bind (LogText.create "metadata" >> Result.mapError LogRefused)
                                |> Result.bind (fun text ->
                                    Patch.seal backing.Log.Caps patch
                                    |> Result.mapError LogRefused
                                    |> Result.map (fun (compressed, digest) -> { Metadata = text; Patch = compressed; Digest = digest }))

                            match entry with
                            | Error failure -> Error failure
                            | Ok entry ->
                                let expected = { Epoch = backing.Epoch; Head = backing.Head |> Option.map (fun p -> p.Sequence) }

                                match backing.Log.Append(expected, entry) with
                                | Error(HeadMoved _ as failure)
                                | Error(EpochMoved _ as failure) ->
                                    backing.Health <- Health.Behind failure
                                    Error(LostRace failure)
                                | Error LogFailure.Closed -> Error Closed
                                | Error(Fault reason) -> Error(LogFault reason)
                                | Error failure -> Error(LogRefused failure)
                                | Ok position ->
                                    let failNext =
                                        match applySeams.TryGetValue dataset with
                                        | true, seam when seam.FailNext ->
                                            seam.FailNext <- false
                                            true
                                        | _ -> false

                                    match applyEntry dataset backing patch placement position failNext with
                                    | Ok() ->
                                        backing.Stamp <- Some stamp
                                        Ok(position, value)
                                    | Error reason ->
                                        backing.Health <- Health.Faulted reason
                                        Error(Faulted reason))

/// A patch of two parts, or the rule it breaks.
let private patchOf (added: Canonical.LogQuad list) (removed: Canonical.LogQuad list) : Result<Patch.Patch, DatasetFailure> =
    Patch.create added removed |> Result.mapError (Patch.describe >> PatchRefused)

/// A quad of a graph of the store's own namespace, which no caller writes (answer 50).
let private ownGraphRefusal (quads: Canonical.LogQuad list) : DatasetFailure option =
    quads
    |> List.tryFind (fun quad -> Imports.ownIri quad.Graph.Text)
    |> Option.map (fun quad -> PatchRefused(sprintf "the graph <%s> is the store's own, which no caller writes" quad.Graph.Text))

/// The named operation `change`. Adds and removes quads of live graphs, as a patch the caller computed against the state it read, under the commit metadata it gives, and gives the position of the entry it wrote, or a refusal as a value (OB-KDR-008, answer 49, the sketch's section 4).
///
/// The patch is checked at the door first, every term accepted, every quad in a named graph outside the store's own namespace, and the parts disjoint and not both empty. Each quad names a logical graph and is written to the graph that name is read from. Then the entry takes the write path every named operation takes (`commit`).
let rec change (dataset: Dataset) (metadata: CommitMetadata) (added: Quad list) (removed: Quad list) : Result<Position, DatasetFailure> =
    changeOfKind Obrys.Domain.Namespaces.ChangeCause dataset metadata added removed

/// `change` writing an entry whose cause is of the kind given, one of `Commit.causeKinds`, for the operations built over it (`Initialise`).
and internal changeOfKind (kind: string) (dataset: Dataset) (metadata: CommitMetadata) (added: Quad list) (removed: Quad list) : Result<Position, DatasetFailure> =
    match dataset.Backing with
    | None -> Error NotBackedByLog
    | Some _ ->
        match Patch.ofQuads added removed with
        | Error refusal -> Error(PatchRefused(Patch.describe refusal))
        | Ok patch ->
            match ownGraphRefusal (patch.Added @ patch.Removed) with
            | Some refused -> Error refused
            | None ->
                commit dataset kind metadata (fun backing ->
                    if backing.Control.LiveAs.IsEmpty then
                        Ok(patch, inStore, ())
                    else
                        let physical (quad: Canonical.LogQuad) = { quad with Graph = Imports.coined (Imports.physicalOf backing.Control quad.Graph.Text) }
                        patchOf (List.map physical patch.Added) (List.map physical patch.Removed) |> Result.map (fun mapped -> mapped, inStore, ()))
                |> Result.map fst

// ---------------------------------------------------------------------------------------------- imports (OB-3c4)

let private refuse (refusal: ImportRefusal) : Result<'a, DatasetFailure> = Error(ImportRefused refusal)

/// The triples of a batch as quads of a graph, each passed through the acceptance checks, or the first refused, named with its part.
let private batchIn (part: Patch.Part) (graph: string) (triples: Triple list) : Result<Canonical.LogQuad list, DatasetFailure> =
    triples
    |> List.map (fun triple -> Canonical.acceptQuad { Graph = Some graph; Triple = triple } |> Result.mapError (fun refusal -> Patch.describe (Patch.TermRefused(part, refusal))))
    |> all
    |> Result.mapError PatchRefused

/// The count of a store's graph's quads, under a lock the caller holds.
let private countIn (store: TripleStore) (name: string) : int64 =
    graphIn store name |> Option.map (fun graph -> int64 graph.Triples.Count) |> Option.defaultValue 0L

/// The sequence the next entry takes.
let private nextSequence (backing: Backing) : int64 = backing.Head |> Option.map (fun p -> p.Sequence.Value + 1L) |> Option.defaultValue 1L

/// A batch of stage then publish, beginning an import or continuing one, staged in the store or built apart.
let private staging (adopting: bool) (kind: string) (dataset: Dataset) (metadata: CommitMetadata) (batch: ImportBatch) (triples: Triple list) : Result<Import * Position, DatasetFailure> =
    match batch with
    | Begin(settings, request, available) ->
        match Imports.acceptRequest request, Imports.unitOf settings request, request.QuadCount with
        | Error refusal, _, _ -> refuse refusal
        | Ok _, BatchesInPlace, _ -> refuse (UnitDiffers BatchesInPlace)
        | Ok _, StageThenPublish, None -> refuse CountNotStated
        | Ok _, StageThenPublish, Some _ when available < 0L -> refuse (RequestRefused(sprintf "the memory available, %d bytes, is negative" available))
        | Ok _, StageThenPublish, Some count when int64 (List.length triples) > count -> refuse (MoreThanStated(count, int64 (List.length triples)))
        | Ok logical, StageThenPublish, Some count ->
            commit dataset kind metadata (fun backing ->
                let control = backing.Control

                if Imports.importOpenOn control logical.Text then
                    refuse (ImportOpen logical.Text)
                else
                    match read dataset (fun () -> countIn dataset.Store (Imports.physicalOf control logical.Text)) with
                    | None -> Error Closed
                    | Some old ->
                        let fits =
                            if adopting then (if old > 0L then refuse (GraphShowsQuads logical.Text) else Ok())
                            elif old > 0L then Imports.estimate settings old count available |> Result.mapError ImportRefused
                            else Ok()

                        fits
                        |> Result.bind (fun () ->
                            let staged = Imports.stagedName logical (nextSequence backing)

                            batchIn Patch.Added staged.Text triples
                            |> Result.bind (fun quads ->
                                let recorded =
                                    [ Imports.stagedForQuad staged logical
                                      Imports.statedQuad staged count
                                      Imports.countQuad staged (int64 quads.Length)
                                      Imports.digestQuad staged (Imports.addToDigest Imports.emptyDigest quads) ]

                                patchOf (quads @ recorded) []
                                |> Result.map (fun patch ->
                                    patch, { inStore with Apart = (if adopting then Some staged.Text else None); Nodes = ForImport staged.Text }, Import(Staged(logical, staged))))))
            |> Result.map (fun (position, import) -> import, position)
    | Next import ->
        match import.Held with
        | InPlace _ -> refuse (UnitDiffers BatchesInPlace)
        | Staged _ when List.isEmpty triples -> Error(PatchRefused(Patch.describe Patch.EmptyPatch))
        | Staged(logical, staged) ->
            commit dataset kind metadata (fun backing ->
                let control = backing.Control

                match Map.tryFind staged.Text control.StagedFor, Map.tryFind staged.Text control.Counts, Map.tryFind staged.Text control.Digests with
                | Some named, Some count, Some digest when named = logical.Text ->
                    batchIn Patch.Added staged.Text triples
                    |> Result.bind (fun quads -> Imports.withinStated (Map.tryFind staged.Text control.Stated) count (int64 quads.Length) |> Result.mapError ImportRefused |> Result.map (fun () -> quads))
                    |> Result.bind (fun quads ->
                        let added = quads @ [ Imports.countQuad staged (count + int64 quads.Length); Imports.digestQuad staged (Imports.addToDigest digest quads) ]

                        patchOf added [ Imports.countQuad staged count; Imports.digestQuad staged digest ]
                        // A batch goes where the staged graph is, built apart for an adoption until a reopen, whose replay puts it in the store.
                        |> Result.map (fun patch -> patch, { inStore with Apart = (if backing.Apart.ContainsKey staged.Text then Some staged.Text else None); Nodes = ForImport staged.Text }, import))
                | _ -> refuse (NotOpen logical.Text))
            |> Result.map (fun (position, import) -> import, position)

/// The named operation `stage`. A batch of quads into a graph no reader reads, for stage then publish (answer 31). The first batch begins the import: its unit must be stage then publish, it must state its quad count (answer 56), which the store records and no batch may take the staged quads over, no other import may be open on its graph, and where it replaces a graph readers see, the old graph and the new must fit the memory estimate, or it is refused and names batches in place as the unit that fits. The graph is staged in the dataset's store under a name derived from the logical name and the sequence of the first batch, and each batch applies under the write lock. Readers see nothing of it until `publish`.
let stage (dataset: Dataset) (metadata: CommitMetadata) (batch: ImportBatch) (triples: Triple list) : Result<Import * Position, DatasetFailure> =
    staging false Obrys.Domain.Namespaces.StageCause dataset metadata batch triples

/// `adopt` writing entries whose cause is of the kind given, one of `Commit.causeKinds`, for the operations built over it (`Initialise`).
let internal adoptOfKind (kind: string) (dataset: Dataset) (metadata: CommitMetadata) (batch: ImportBatch) (triples: Triple list) : Result<Import * Position, DatasetFailure> =
    staging true kind dataset metadata batch triples

/// The named operation `adopt`. A batch of a whole new named graph built apart from the dataset under its staged name, for stage then publish (answer 31). It is `stage` but for two things: its graph is refused where readers see quads of it, and its batches are applied to the graph built apart with no lock of the dataset, so readers never wait for one. The writer mutex is released between batches, so an edit can run between two. Its `publish` adds the graph to the store by reference in one step.
let adopt (dataset: Dataset) (metadata: CommitMetadata) (batch: ImportBatch) (triples: Triple list) : Result<Import * Position, DatasetFailure> =
    adoptOfKind Obrys.Domain.Namespaces.AdoptCause dataset metadata batch triples

/// `publish` writing an entry whose cause is of the kind given, one of `Commit.causeKinds`, for the operations built over it (`Initialise`).
let internal publishOfKind (kind: string) (dataset: Dataset) (metadata: CommitMetadata) (import: Import) : Result<Position, DatasetFailure> =
    match import.Held with
    | InPlace _ -> refuse (UnitDiffers BatchesInPlace)
    | Staged(logical, staged) ->
        commit dataset kind metadata (fun backing ->
            let control = backing.Control

            match Map.tryFind staged.Text control.StagedFor, Map.tryFind staged.Text control.Counts, Map.tryFind staged.Text control.Digests with
            | Some named, Some count, Some digest when named = logical.Text ->
                let isApart, built = backing.Apart.TryGetValue staged.Text

                // Each distinct IRI is accepted once for this check alone, and the table is dropped with it.
                let accept = Canonical.OnceAcceptance Canonical.onceLimit

                // A graph built apart is read with the writer mutex alone, since no reader reads it. A staged graph in the store is read under the read lock.
                let found =
                    if isApart then Some(stagedQuadsOf accept staged.Text built)
                    else read dataset (fun () -> graphIn dataset.Store staged.Text |> Option.map (stagedQuadsOf accept staged.Text) |> Option.defaultValue (Ok []))

                seamOf dataset |> Option.iter (fun seam -> seam.CheckedIris <- Some accept.Held)

                match found with
                | None -> Error Closed
                | Some(Error reason) -> refuse (StagedDiffers(sprintf "a quad of the staged graph is not one the log takes, %s" reason))
                | Some(Ok quads) ->
                    let foundCount, foundDigest = int64 quads.Length, Imports.addToDigest Imports.emptyDigest quads

                    if foundCount <> count || foundDigest <> digest then
                        refuse (StagedDiffers(sprintf "its batches recorded %d quads of digest %s, and the graph about to be made live holds %d of digest %s" count digest foundCount foundDigest))
                    else
                        let old = Map.tryFind logical.Text control.LiveAs
                        let replaced = old |> Option.defaultValue logical.Text

                        match read dataset (fun () -> countIn dataset.Store replaced) with
                        | None -> Error Closed
                        | Some held ->
                            let retiring = if held > 0L then [ Imports.retiredQuad (Imports.coined replaced) logical ] else []
                            let unmapped = old |> Option.map (fun was -> Imports.liveAsQuad logical (Imports.coined was)) |> Option.toList
                            let stated = Map.tryFind staged.Text control.Stated |> Option.map (Imports.statedQuad staged) |> Option.toList
                            let removed = [ Imports.stagedForQuad staged logical; Imports.countQuad staged count; Imports.digestQuad staged digest ] @ stated @ unmapped

                            patchOf (Imports.liveAsQuad logical staged :: retiring) removed
                            |> Result.map (fun patch -> patch, { inStore with Adopting = (if isApart then Some staged.Text else None); Nodes = EndsImport staged.Text }, ())
            | _ -> refuse (NotOpen logical.Text))
        |> Result.map fst

/// The named operation `publish`. One small entry of control triples that makes a staged graph live under its logical name and retires the graph it replaces, if that holds any quads (answer 50). Before it, the count and the order-independent digest its batches recorded are compared with the graph about to be made live, and a difference refuses it (answer 59). An adoption's graph is added to the store by reference under the write lock.
let publish (dataset: Dataset) (metadata: CommitMetadata) (import: Import) : Result<Position, DatasetFailure> =
    publishOfKind Obrys.Domain.Namespaces.PublishCause dataset metadata import

/// The named operation `retire`. Removes up to a limit of the quads of the graphs a publish retired from a logical name, which no reader sees, and the retired marker of each graph it empties. Gives the position and the count of retired quads left.
let retire (dataset: Dataset) (metadata: CommitMetadata) (graph: string) (limit: int) : Result<Position * int64, DatasetFailure> =
    match Canonical.acceptIri graph with
    | Error refusal -> refuse (RequestRefused(Patch.describeTerm refusal))
    | Ok _ when limit < 1 -> refuse (RequestRefused(sprintf "the limit %d is under 1" limit))
    | Ok logical ->
        commit dataset Obrys.Domain.Namespaces.RetireCause metadata (fun backing ->
            let retired = backing.Control.RetiredFrom |> Map.toList |> List.filter (fun (_, named) -> named = logical.Text) |> List.map fst

            if List.isEmpty retired then
                refuse (NothingRetired logical.Text)
            else
                let taken =
                    read dataset (fun () ->
                        retired
                        |> List.fold
                            (fun (state: Result<int * Canonical.LogQuad list * Canonical.LogQuad list * int64, string>) name ->
                                state
                                |> Result.bind (fun (budget, quads, markers, left) ->
                                    let held = graphIn dataset.Store name
                                    let total = held |> Option.map (fun found -> found.Triples.Count) |> Option.defaultValue 0
                                    let take = min budget total

                                    // The first quads the graph gives, converted alone, so a batch costs what it removes.
                                    let some =
                                        match held with
                                        | Some found when take > 0 ->
                                            found.Triples
                                            |> Seq.truncate take
                                            |> Seq.toList
                                            |> List.map (fun triple ->
                                                toTriple triple
                                                |> Result.bind (fun one -> Canonical.acceptQuad { Graph = Some name; Triple = one } |> Result.mapError Patch.describeTerm))
                                            |> all
                                        | _ -> Ok []

                                    some
                                    |> Result.map (fun removed ->
                                        let emptied = if take = total then [ Imports.retiredQuad (Imports.coined name) logical ] else []
                                        budget - take, quads @ removed, markers @ emptied, left + int64 (total - take))))
                            (Ok(limit, [], [], 0L)))

                match taken with
                | None -> Error Closed
                | Some(Error reason) -> Error(Faulted reason)
                | Some(Ok(_, quads, markers, left)) -> patchOf [] (quads @ markers) |> Result.map (fun patch -> patch, inStore, left))

/// The named operation `openInPlace`. The marker that opens an import in place, a control triple naming its graph and the sequence of the marker (answer 31). The import's unit, named or the configured default, must be batches in place, and no other import may be open on its graph. While any import in place is open, every plan is refused (answer 52).
let openInPlace (dataset: Dataset) (metadata: CommitMetadata) (settings: ImportSettings) (request: ImportRequest) : Result<Import * Position, DatasetFailure> =
    match Imports.acceptRequest request, Imports.unitOf settings request with
    | Error refusal, _ -> refuse refusal
    | Ok _, StageThenPublish -> refuse (UnitDiffers StageThenPublish)
    | Ok logical, BatchesInPlace ->
        commit dataset Obrys.Domain.Namespaces.OpenInPlaceCause metadata (fun backing ->
            if Imports.importOpenOn backing.Control logical.Text then
                refuse (ImportOpen logical.Text)
            else
                let since = nextSequence backing
                patchOf [ Imports.inPlaceQuad logical since ] [] |> Result.map (fun patch -> patch, inStore, Import(InPlace(logical, since))))
        |> Result.map (fun (position, import) -> import, position)

/// The open marker of an import in place, checked against the control graph, or the refusal.
let private stillOpen (backing: Backing) (logical: Canonical.LogIri) (since: int64) : Result<unit, DatasetFailure> =
    if Map.tryFind logical.Text backing.Control.InPlace = Some since then Ok() else refuse (NotOpen logical.Text)

/// The named operation `batchInPlace`. A batch of an open import in place, its quads added to and removed from the graph its logical name is read from, which readers see as soon as it is applied.
let batchInPlace (dataset: Dataset) (metadata: CommitMetadata) (import: Import) (added: Triple list) (removed: Triple list) : Result<Position, DatasetFailure> =
    match import.Held with
    | Staged _ -> refuse (UnitDiffers StageThenPublish)
    | InPlace(logical, since) ->
        commit dataset Obrys.Domain.Namespaces.BatchInPlaceCause metadata (fun backing ->
            stillOpen backing logical since
            |> Result.bind (fun () ->
                let physical = Imports.physicalOf backing.Control logical.Text

                batchIn Patch.Added physical added
                |> Result.bind (fun adding -> batchIn Patch.Removed physical removed |> Result.bind (fun removing -> patchOf adding removing))
                |> Result.map (fun patch -> patch, inStore, ())))
        |> Result.map fst

/// The named operation `closeInPlace`. The marker that closes an import in place, removing its open marker.
let closeInPlace (dataset: Dataset) (metadata: CommitMetadata) (import: Import) : Result<Position, DatasetFailure> =
    match import.Held with
    | Staged _ -> refuse (UnitDiffers StageThenPublish)
    | InPlace(logical, since) ->
        commit dataset Obrys.Domain.Namespaces.CloseInPlaceCause metadata (fun backing ->
            stillOpen backing logical since
            |> Result.bind (fun () -> patchOf [] [ Imports.inPlaceQuad logical since ] |> Result.map (fun patch -> patch, inStore, ())))
        |> Result.map fst

/// The patches of an import in place's batches, read back from the log after its opening marker, in order: every entry of the batch kind whose quads are all in the graph the import writes. One import in place is open on a graph at a time, so these are its own.
let private batchesSince (backing: Backing) (since: int64) (physical: string) : Result<Patch.Patch list, DatasetFailure> =
    match Sequence.create (since + 1L) |> Result.bind backing.Log.ReadFrom with
    | Error failure -> Error(LogFault(sprintf "the log could not be read from %d: %A" (since + 1L) failure))
    | Ok cursor ->
        use cursor = cursor

        let rec next (found: Patch.Patch list) =
            match cursor.Next() with
            | Error failure -> Error(LogFault(sprintf "the log could not be read back: %A" failure))
            | Ok None -> Ok(List.rev found)
            | Ok(Some row) ->
                match Commit.read row.Entry.Metadata.Text, Patch.unseal backing.Log.Caps row.Entry.Patch row.Entry.Digest with
                | Ok recorded, Ok patch when recorded.Kind = Obrys.Domain.Namespaces.BatchInPlaceCause && (patch.Added @ patch.Removed) |> List.forall (fun quad -> quad.Graph.Text = physical) ->
                    next (patch :: found)
                | Ok _, Ok _ -> next found
                | Error reason, _ -> Error(LogFault(sprintf "the entry at %d has metadata the store refuses, %s" row.Position.Sequence.Value reason))
                | _, Error refusal -> Error(LogFault(sprintf "the entry at %d has a patch the store refuses, %s" row.Position.Sequence.Value (Patch.describeUnseal refusal)))

        next []

/// An operator's roll back of an open import in place (answer 51). Appends the inverse of each of its batches, the last first, then its closing marker, with the writer mutex held throughout, and gives the closing marker's position. Every inverse is checked against the graph as it stands before any is written, so an edit since a batch that the inverse cannot undo refuses the roll back and changes nothing. Resuming an import waits for the file store (OB-3e).
let rollBackInPlace (dataset: Dataset) (metadata: CommitMetadata) (import: Import) : Result<Position, DatasetFailure> =
    match import.Held, dataset.Backing with
    | Staged _, _ -> refuse (UnitDiffers StageThenPublish)
    | _, None -> Error NotBackedByLog
    | InPlace(logical, since), Some backing ->
        lock dataset.Writer (fun () ->
            stillOpen backing logical since
            |> Result.bind (fun () ->
                let physical = Imports.physicalOf backing.Control logical.Text

                batchesSince backing since physical
                |> Result.bind (fun batches ->
                    let inverses = batches |> List.rev |> List.map Patch.inverse

                    match read dataset (fun () -> graphIn dataset.Store physical |> Option.map (logQuadsOf physical) |> Option.defaultValue (Ok [])) with
                    | None -> Error Closed
                    | Some(Error reason) -> Error(Faulted reason)
                    | Some(Ok quads) ->
                        match inverses |> List.fold (fun state inverse -> state |> Result.bind (fun held -> Patch.apply held inverse)) (Ok(Set.ofList quads)) with
                        | Error refusal -> Error(PatchRefused(sprintf "the roll back cannot undo the import's batches, since %s" (Patch.describe refusal)))
                        | Ok _ ->
                            let rec undo (pending: Patch.Patch list) =
                                match pending with
                                | [] ->
                                    commit dataset Obrys.Domain.Namespaces.CloseInPlaceCause metadata (fun _ ->
                                        patchOf [] [ Imports.inPlaceQuad logical since ] |> Result.map (fun patch -> patch, inStore, ()))
                                    |> Result.map fst
                                | inverse :: rest ->
                                    commit dataset Obrys.Domain.Namespaces.RollBackInPlaceCause metadata (fun _ -> Ok(inverse, inStore, ()))
                                    |> Result.bind (fun _ -> undo rest)

                            undo inverses)))

/// The imports open on a dataset with a log, as its control graph holds them, so an operator can find one after a restart.
let openImports (dataset: Dataset) : Result<Import list, DatasetFailure> =
    match dataset.Backing with
    | None -> Error NotBackedByLog
    | Some backing -> read dataset (fun () -> Imports.openOf backing.Control) |> Option.map Ok |> Option.defaultValue (Error Closed)

// ---------------------------------------------------------------------------------------------- what tests compare

/// A store's graphs, each under the name it is held by, none for the default graph, under a lock the caller holds.
let private heldIn (store: TripleStore) : (string option * IGraph) list =
    store.Graphs
    |> Seq.toList
    |> List.map (fun graph ->
        match Option.ofObj graph.Name with
        | Some(:? IUriNode as iri) -> Some iri.Uri.OriginalString, graph
        | Some other -> Some(string other), graph
        | None -> None, graph)

/// Every quad the dataset holds, in its store and in the graphs built apart, each under the name it is held by, read with the writer mutex and the read lock held, for the law of answer 59.
let internal heldQuads (dataset: Dataset) : Result<Quad list, string> =
    let apart =
        match dataset.Backing with
        | Some backing -> backing.Apart |> Seq.map (fun pair -> Some pair.Key, pair.Value) |> Seq.toList
        | None -> []

    lock dataset.Writer (fun () -> read dataset (fun () -> quadsOf (heldIn dataset.Store @ apart)) |> Option.defaultValue (Error "the dataset is disposed"))

/// Every quad a replay rebuilt, each under the name it is held by.
let internal rebuiltQuads (rebuilt: Rebuilt) : Result<Quad list, string> = quadsOf (heldIn rebuilt.RebuiltStore)

/// The quads readers of a replay would see, under their logical names.
let internal rebuiltReadable (rebuilt: Rebuilt) : Result<Quad list, string> =
    controlFrom rebuilt.RebuiltStore |> Result.bind (fun control -> quadsOf (visibleIn rebuilt.RebuiltStore control))

/// Whether the engine keeps the graph object it is given, as adoption rests on (OB-KDR-008, answer 60): the object a store gives back under the name is the one added, and a triple asserted on it afterwards is seen through the store and through a query.
let internal engineKeepsGraph () : bool * bool * bool =
    let name = UriNode(Uri "https://example.org/obrys/answer-60") :> IRefNode
    let graph = new Graph(name) :> IGraph
    let store = new TripleStore()
    store.Add(graph, false) |> ignore
    let same = Object.ReferenceEquals(store[name], graph)
    let triple = VDS.RDF.Triple(UriNode(Uri "https://example.org/obrys/s"), UriNode(Uri "https://example.org/obrys/p"), LiteralNode("after"))
    graph.Assert triple |> ignore
    let seen = store[name].ContainsTriple triple
    use processor = new LeviathanQueryProcessor(new InMemoryDataset(store, false))

    let queried =
        match processor.ProcessQuery(SparqlQueryParser(syntax).ParseFromString "ASK { GRAPH ?g { ?s ?p \"after\" } }") with
        | :? SparqlResultSet as set -> set.Result
        | _ -> false

    same, seen, queried

/// What sharing one node among many triples and graphs rests on, each named with whether the engine gives it (TD-20). Nothing in the engine states these, so a test of ours pins them: a node shared by triples of two graphs equals and hashes as a node of its own, the engine keeps the node object it is given, an equal node finds each triple, a query and an update see each graph's triple, removing a triple from one graph leaves the others, nothing the engine does changes a node, and a node's fields hold its value alone and no graph.
let internal engineSharesNodes () : (string * bool) list =
    let ns = "https://example.org/obrys/td-20/"
    let iri (text: string) = UriNode(Uri(ns + text)) :> INode
    let subject, predicate, other = iri "s", iri "p", iri "o"
    let tagged = LiteralNode("chat", "en", false) :> INode
    let typed = LiteralNode("1", Uri "http://www.w3.org/2001/XMLSchema#integer", false) :> INode
    let shared = [ subject; predicate; other; tagged; typed ]

    // A node equal to one given, made anew.
    let fresh (node: INode) : INode =
        match node with
        | :? IUriNode as found -> UriNode(Uri found.Uri.OriginalString) :> INode
        | :? ILiteralNode as found when found.Language <> "" -> LiteralNode(found.Value, found.Language, false) :> INode
        | :? ILiteralNode as found -> LiteralNode(found.Value, found.DataType, false) :> INode
        | found -> found

    let freshTriple (triple: VDS.RDF.Triple) = VDS.RDF.Triple(fresh triple.Subject, fresh triple.Predicate, fresh triple.Object)
    let state () = shared |> List.map (fun node -> node.GetHashCode(), node.ToString(), node.NodeType)
    let before = state ()
    let store = new TripleStore()
    let a, b = new Graph(UriNode(Uri(ns + "a"))) :> IGraph, new Graph(UriNode(Uri(ns + "b"))) :> IGraph
    store.Add(a, false) |> ignore
    store.Add(b, false) |> ignore
    let first = VDS.RDF.Triple(subject, predicate, tagged)
    let second = VDS.RDF.Triple(subject, predicate, typed)
    let third = VDS.RDF.Triple(subject, predicate, other)
    a.Assert [ first; second; third ] |> ignore
    b.Assert [ first; second ] |> ignore

    let rows (text: string) : int =
        use processor = new LeviathanQueryProcessor(new InMemoryDataset(store, false))

        match processor.ProcessQuery(SparqlQueryParser(syntax).ParseFromString text) with
        | :? SparqlResultSet as set -> set.Count
        | _ -> -1

    let every = "SELECT ?g ?s ?p ?o WHERE { GRAPH ?g { ?s ?p ?o } }"

    let equalAsOwn =
        shared |> List.forall (fun node -> node.Equals(fresh node) && node.GetHashCode() = (fresh node).GetHashCode())
        && [ first; second; third ] |> List.forall (fun triple -> triple.Equals(freshTriple triple) && triple.GetHashCode() = (freshTriple triple).GetHashCode())

    let kept =
        [ a; b ]
        |> List.forall (fun graph ->
            let found = graph.GetTriplesWithSubject(fresh subject) |> Seq.toList
            not (List.isEmpty found) && found |> List.forall (fun triple -> Object.ReferenceEquals(triple.Subject, subject) && Object.ReferenceEquals(triple.Predicate, predicate)))

    let found = [ first; second ] |> List.forall (fun triple -> a.ContainsTriple(freshTriple triple) && b.ContainsTriple(freshTriple triple)) && a.ContainsTriple(freshTriple third)
    let queried = rows every = 5 && rows "SELECT ?g WHERE { GRAPH ?g { ?s ?p \"chat\"@en } }" = 2
    a.Retract(freshTriple first) |> ignore
    let removedOne = not (a.ContainsTriple first) && a.ContainsTriple second && a.ContainsTriple third && b.ContainsTriple first && b.ContainsTriple second && rows every = 4

    let updated =
        let text = sprintf "DELETE DATA { GRAPH <%sb> { <%ss> <%sp> \"1\"^^<http://www.w3.org/2001/XMLSchema#integer> } }" ns ns ns
        let engine = new InMemoryDataset(store, false)
        LeviathanUpdateProcessor(engine).ProcessCommandSet(SparqlUpdateParser().ParseFromString text)
        engine.Flush()
        not (b.ContainsTriple second) && a.ContainsTriple second && b.ContainsTriple first && rows every = 3

    let unchanged =
        state () = before
        && (subject :?> IUriNode).Uri.OriginalString = ns + "s"
        && (tagged :?> ILiteralNode).Language = "en"
        && (typed :?> ILiteralNode).DataType.AbsoluteUri = "http://www.w3.org/2001/XMLSchema#integer"

    // Every field of the node types, theirs and their bases', holds a value and nothing that could reach a graph.
    let valueOnly =
        let allowed = set [ typeof<NodeType>.FullName; typeof<Uri>.FullName; typeof<string>.FullName; typeof<int>.FullName; typeof<bool>.FullName ]

        let rec fields (kind: Type | null) : Reflection.FieldInfo list =
            match kind with
            | null -> []
            | found ->
                List.ofArray (found.GetFields(Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic ||| Reflection.BindingFlags.DeclaredOnly))
                @ fields found.BaseType

        [ typeof<UriNode>; typeof<LiteralNode> ] |> List.forall (fun kind -> fields kind |> List.forall (fun field -> allowed.Contains field.FieldType.FullName))

    [ "a shared node and a triple over it equal and hash as ones made anew", equalAsOwn
      "the engine keeps the node object it is given", kept
      "an equal node finds the triple in each graph", found
      "a query sees the triple in each graph", queried
      "removing a triple from one graph leaves it in the other and leaves the graph's other triples", removedOne
      "an update removing a triple from one graph leaves it in the other", updated
      "nothing the engine did changed a node", unchanged
      "a node's fields hold its value and no graph", valueOnly ]

/// The node objects the triples of a dataset with a log hold, in its store and its graphs built apart, under the read lock with the writer mutex held.
let private heldNodes (dataset: Dataset) : INode list =
    lock dataset.Writer (fun () ->
        read dataset (fun () ->
            let apart = dataset.Backing |> Option.map (fun backing -> List.ofSeq backing.Apart.Values) |> Option.defaultValue []
            (List.ofSeq dataset.Store.Graphs @ apart) |> Seq.collect (fun graph -> graph.Triples) |> Seq.collect (fun triple -> triple.Nodes) |> Seq.toList)
        |> Option.defaultValue [])

/// Nodes compared as objects and not by value. A function and not a value, so no static field outside this module names a node.
let private byReference () =
    { new Collections.Generic.IEqualityComparer<INode> with
        member _.Equals(first, second) = Object.ReferenceEquals(first, second)
        member _.GetHashCode(node) = Runtime.CompilerServices.RuntimeHelpers.GetHashCode node }

/// The node objects a dataset's triples hold, counted by reference, and the distinct terms they name, counted by value (TD-20). The two are equal where each term has one node. For the tests.
let internal nodeCounts (dataset: Dataset) : int * int =
    let nodes = heldNodes dataset
    Collections.Generic.HashSet<INode>(nodes, byReference ()).Count, Collections.Generic.HashSet<INode>(nodes).Count

/// The node objects the triples of two datasets both hold, counted by reference, which is none unless a table of nodes is shared between them. For the tests.
let internal nodesInCommon (first: Dataset) (second: Dataset) : int =
    let held = Collections.Generic.HashSet<INode>(heldNodes first, byReference ())
    let both = Collections.Generic.HashSet<INode>(byReference ())

    for node in heldNodes second do
        if held.Contains node then
            both.Add node |> ignore

    both.Count

/// The tables of nodes a dataset holds for its open imports, for the tests (TD-20).
let internal importTables (dataset: Dataset) : int =
    match dataset.Backing with
    | Some backing -> lock dataset.Writer (fun () -> backing.Tables.Count)
    | None -> 0

/// The caps of the dataset's log, none for a dataset with no log.
let internal logCaps (dataset: Dataset) : Caps option = dataset.Backing |> Option.map (fun backing -> backing.Log.Caps)

/// Runs a body with the dataset's writer mutex held, so no other write of this process comes between the named writes it makes (`Initialise`). The mutex is reentrant, and the body never holds the reader-writer lock.
let internal holdingWriter (dataset: Dataset) (body: unit -> 'a) : 'a = lock dataset.Writer body

/// The query the probe runs. A constant, never built from a value (PRI-55).
[<Literal>]
let private probeQuery = "SELECT ?e WHERE { BIND(ENCODE_FOR_URI(\"a b/c:d\") AS ?e) }"

/// The parts of a literal the engine gave, each absent where the engine gave null.
type internal UpstreamLiteral = { Lexical: string option; Language: string option }

/// What the engine's own ENCODE_FOR_URI gives for the text a b/c:d, run as the engine would run it with no replacement and no check. It is absent if the engine gave no literal. Nothing else in Obrys may do this.
///
/// It exists so that a test can say when the replacement can go. The engine returns a literal with no text and the partly encoded text as its language tag, and a corrected release makes the test that pins this fail (technical debt, OB-KDR-006).
let internal upstreamEncodeForUri () : Result<UpstreamLiteral option, Failure> =
    EncodeForUri.ensureRegistered ()

    parseQuery probeQuery
    |> Result.bind (fun parsed ->
        try
            use processor = new LeviathanQueryProcessor((Dataset.Create()).Engine)

            match processor.ProcessQuery parsed with
            | :? SparqlResultSet as set ->
                Ok(
                    Seq.tryHead set
                    |> Option.bind (fun row -> if row.HasBoundValue "e" then Some row["e"] else None)
                    |> Option.bind (fun node ->
                        match node with
                        | :? ILiteralNode as literal -> Some { Lexical = Option.ofObj literal.Value; Language = Option.ofObj literal.Language }
                        | _ -> None)
                )
            | other -> Error(EvaluationFailed(sprintf "The engine gave a result of kind %s." (other.GetType().Name)))
        with
        | :? RdfParseException as error -> Error(ParseFailed error.Message)
        | :? RdfException as error -> Error(EvaluationFailed error.Message))
