// SPDX-License-Identifier: MPL-2.0
/// The one entry point to the SPARQL engine (OB-KDR-006, decisions 1, 5 and 6). Every query and update runs here and nowhere else. Each one is replaced, parsed, checked and then evaluated, or refused with a value.
///
/// The store's surface is named operations, each taking the opaque `Dataset` and taking its lock inside (OB-KDR-006, addendum of 2026-12-06). No engine object, lock or reader leaves this module, and no operation runs a caller's function under the lock. A dataset is held in memory. Persistence is a later decision.
module Obrys.Store.SparqlEngine

open System
open VDS.RDF
open VDS.RDF.Parsing
open VDS.RDF.Query
open VDS.RDF.Query.Datasets
open VDS.RDF.Update
open Obrys.Store.Check
open Obrys.Eligibility

/// An RDF term. A literal's datatype is absent for a simple literal, an xsd:string literal and a language-tagged one.
type internal Term =
    | Iri of string
    | Literal of lexical: string * language: string option * datatype: string option
    | Blank of string

type internal Triple = { Subject: Term; Predicate: Term; Object: Term }

/// A triple and the graph it is in, which is absent for the default graph.
type internal Quad = { Graph: string option; Triple: Triple }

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

/// The dataset the engine evaluates over, held in memory. It is opaque outside this module, so the engine's objects and the lock it holds are reached only through the operations below. Several threads may call them on one dataset at once. A write excludes every reader and every other write, and readers run together (OB-KDR-006, addendum of 2026-12-06, accepted for the time being).
[<NoEquality; NoComparison>]
type Dataset =
    private
        { Store: TripleStore
          Engine: InMemoryDataset
          // The engine's own lock covers its query and update processors and nothing else, so a merge, a flush and a read of the graphs take none (OB-3b). It refuses recursion, and no operation takes it twice. A lock of the boundary with an imperative library, so mutation is contained here.
          Gate: System.Threading.ReaderWriterLockSlim }

    /// A new, empty dataset.
    static member Create() : Dataset =
        let store = new TripleStore()

        { Store = store
          Engine = new InMemoryDataset(store, false)
          Gate = new System.Threading.ReaderWriterLockSlim(System.Threading.LockRecursionPolicy.NoRecursion) }

/// Runs a read with every write held off until it ends. Readers run together.
let private read (dataset: Dataset) (body: unit -> 'a) : 'a =
    dataset.Gate.EnterReadLock()

    try
        body ()
    finally
        dataset.Gate.ExitReadLock()

/// Runs a write alone, with no reader and no other write beside it.
let private write (dataset: Dataset) (body: unit -> 'a) : 'a =
    dataset.Gate.EnterWriteLock()

    try
        body ()
    finally
        dataset.Gate.ExitWriteLock()

/// The dataset's graphs, the default graph and each named one, listed under a lock the caller holds.
let private graphs (dataset: Dataset) : IGraph list = dataset.Store.Graphs |> Seq.toList

/// Adds a graph's triples to the graph of the same name, or adds the graph where there is none.
let private merge (dataset: Dataset) (graph: IGraph) : unit =
    write dataset (fun () ->
        dataset.Store.Add(graph, true) |> ignore
        dataset.Engine.Flush())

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

/// Runs a query. The text is replaced, parsed and checked first, and a query the check refuses does not run.
let internal runQuery (dataset: Dataset) (text: string) : Result<QueryResult, Failure> =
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
            | hits -> Error(Refused hits)))

/// Runs an update. The text is replaced, parsed and checked first, and an update the check refuses does not run. Named writes, one for each kind of change and each with one entry in the log, arrive with OB-3c, where LATTICE's generated operations would later sit, and then replace this for every caller but the tests.
let internal runUpdate (dataset: Dataset) (text: string) : Result<unit, Failure> =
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
            | hits -> Error(Refused hits)))

/// Every quad in the dataset, in no stated order, read whole with no write beside it.
let internal quads (dataset: Dataset) : Result<Quad list, string> =
    read dataset (fun () ->
        graphs dataset
        |> List.collect (fun graph ->
            let name =
                match Option.ofObj graph.Name with
                | None -> None
                | Some(:? IUriNode as iri) -> Some iri.Uri.OriginalString
                | Some other -> Some(string other)

            graph.Triples |> Seq.toList |> List.map (fun triple -> toTriple triple |> Result.map (fun found -> { Graph = name; Triple = found }))))
    |> all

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
        match Uri.TryCreate(datatype, UriKind.Absolute) with
        | true, made -> Some(LiteralNode(lexical, made, false) :> INode)
        | _ -> None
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

/// The plan for a condition, read from the union of every graph of the dataset, or why there is none (OB-KDR-007, OB-KDR-008 answer 32). Every fact the plan reads is copied under one hold of the read lock, so the plan reads one position of the dataset and never part of a write, and the plan is built from the copy with no lock held, so a write waiting behind it waits for the copy alone (TD-14). The plan holds values of our own, and deciding from it reads the dataset no more.
///
/// The copy is taken by running the plan under the hold until it asks for its scheme's members. Each answer it is given on the way is kept. The scheme is then known, and the hold keeps the engine's triples of its membership, every link in the dataset of the relation the plan may walk, and every fact of the condition, which the plan reads again after the scheme. The engine's triples are kept as found, by reference, and converted once the lock is released, so each answer is the one the reader over the engine's indexes gives under the hold, a fault included, and the plan built from the copy is the plan built under the hold. A plan that asks for no scheme ends inside the hold, as before. A plan that asks its copy for something it does not hold is built again under the lock.
let eligibilityPlan (dataset: Dataset) (context: ResolutionContext) (condition: Obrys.Eligibility.Term) : Result<Plan, PlanFailure> =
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
        try
            Evaluation.plan (IndexReader(graphs dataset)) context condition |> Result.mapError EligibilityRefused
        with Unrepresentable reason ->
            Error(StoreFault reason)

    // Under the hold. Some result where the plan ended there, none where its copy is taken.
    let taken: Result<Plan, PlanFailure> option =
        read dataset (fun () ->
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

                None)

    match taken with
    | Some result ->
        count (fun found -> System.Threading.Interlocked.Increment(&found.WithinHold) |> ignore)
        result
    | None ->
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
            read dataset underLock

let private emptyGraph (name: string option) : Result<IGraph, string> =
    try
        match name with
        | None -> Ok(new Graph() :> IGraph)
        | Some found -> Ok(new Graph(UriNode(Uri found)) :> IGraph)
    with :? UriFormatException as error ->
        Error error.Message

/// Parses Turtle into a graph of the dataset, the default graph where no name is given, merged with what that graph holds. The text is parsed whole first, so a text the parser refuses adds nothing. Named writes arrive with OB-3c, as for `runUpdate`.
let internal loadTurtle (dataset: Dataset) (graph: string option) (text: string) : Result<unit, Failure> =
    emptyGraph graph
    |> Result.mapError ParseFailed
    |> Result.bind (fun parsed ->
        parsing (fun () ->
            use reader = new IO.StringReader(text)
            TurtleParser().Load(parsed, reader)
            parsed))
    |> Result.map (merge dataset)

/// Adds triples to a graph of the dataset, the default graph where no name is given. Nothing is added if a term cannot be made into a node. Named writes arrive with OB-3c, as for `runUpdate`.
let internal addTriples (dataset: Dataset) (graph: string option) (triples: Triple list) : Result<unit, string> =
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

            merge dataset made
            Ok()
        with
        | :? UriFormatException as error -> Error error.Message
        | :? RdfException as error -> Error error.Message)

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
