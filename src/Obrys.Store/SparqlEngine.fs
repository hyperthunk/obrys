// SPDX-License-Identifier: MPL-2.0
/// The one entry point to the SPARQL engine (OB-KDR-006, decisions 1, 5 and 6). Every query and update runs here and nowhere else. Each one is replaced, parsed, checked and then evaluated, or refused with a value.
///
/// No engine type crosses this module's signatures. A dataset is held in memory. Persistence is a later decision.
module internal Obrys.Store.SparqlEngine

open System
open VDS.RDF
open VDS.RDF.Parsing
open VDS.RDF.Query
open VDS.RDF.Query.Datasets
open VDS.RDF.Update
open Obrys.Store.Check

/// An RDF term. A literal's datatype is absent for a simple literal, an xsd:string literal and a language-tagged one.
type Term =
    | Iri of string
    | Literal of lexical: string * language: string option * datatype: string option
    | Blank of string

type Triple = { Subject: Term; Predicate: Term; Object: Term }

/// A triple and the graph it is in, which is absent for the default graph.
type Quad = { Graph: string option; Triple: Triple }

/// What a query gives. A solution holds the variables that are bound. An unbound variable is absent.
type QueryResult =
    | Solutions of variables: string list * rows: Map<string, Term> list
    | Answer of bool
    | Triples of Triple list

/// Why a query or update did not run or did not finish.
type Failure =
    /// The engine's parser refused the text.
    | ParseFailed of message: string
    /// The tokeniser's position for a call did not hold the text expected there, so nothing was cut and nothing ran.
    | NotReplaced of message: string
    /// The check found something the engine would get wrong or must not be asked to do. Nothing ran.
    | Refused of reasons: Hit list
    /// The engine raised an RDF exception while evaluating.
    | EvaluationFailed of message: string

/// The dataset the engine evaluates over, held in memory. Several threads may call the entry points on one dataset at once. A write excludes every reader and every other write, and readers run together (OB-KDR-006, addendum of 2026-12-06, accepted for the time being).
[<Sealed>]
type Dataset() =
    let store = new TripleStore()
    let dataset = new InMemoryDataset(store, false)

    // The engine's own lock covers its query and update processors and nothing else, so a merge, a flush and a read of the graphs take none (OB-3b). It refuses recursion, so a caller cannot hold it around a processor, and our own is kept instead. A lock of the boundary with an imperative library, so mutation is contained here.
    let gate = new System.Threading.ReaderWriterLockSlim(System.Threading.LockRecursionPolicy.NoRecursion)

    member internal _.Engine: ISparqlDataset = dataset
    member internal _.Flush() : unit = dataset.Flush()

    member internal _.Graphs: IGraph list = store.Graphs |> Seq.toList

    /// Runs a read with every write held off until it ends. Readers run together.
    member internal _.Read<'a>(read: unit -> 'a) : 'a =
        gate.EnterReadLock()

        try
            read ()
        finally
            gate.ExitReadLock()

    /// Runs a write alone, with no reader and no other write beside it.
    member internal _.Write<'a>(write: unit -> 'a) : 'a =
        gate.EnterWriteLock()

        try
            write ()
        finally
            gate.ExitWriteLock()

    /// Adds a graph's triples to the graph of the same name, or adds the graph where there is none.
    member internal this.Merge(graph: IGraph) : unit =
        this.Write(fun () ->
            store.Add(graph, true) |> ignore
            dataset.Flush())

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
let inspectQuery (text: string) : Result<Hit list, Failure> =
    EncodeForUri.ensureRegistered ()
    parseQuery text |> Result.map checkQuery

/// Parses an update as it stands and gives the hits left in it. Nothing is replaced and nothing runs.
let inspectUpdate (text: string) : Result<Hit list, Failure> =
    EncodeForUri.ensureRegistered ()
    parseUpdate text |> Result.map checkUpdate

/// Replaces each call of the built-in in a text, in the syntax the engine parses it in. Nothing is parsed or run.
let replaceCalls (text: string) : Replacement.Outcome =
    EncodeForUri.ensureRegistered ()
    Replacement.apply syntax text

/// Replaces the calls of the built-in in a text, then parses it.
let private replaced (text: string) (parse: string -> Result<'parsed, Failure>) : Result<'parsed, Failure> =
    match replaceCalls text with
    | Replacement.NotTokenised message -> Error(ParseFailed message)
    | Replacement.SpanMismatch message -> Error(NotReplaced message)
    | Replacement.Replaced(changed, _) -> parse changed

/// Runs a query. The text is replaced, parsed and checked first, and a query the check refuses does not run.
let runQuery (dataset: Dataset) (text: string) : Result<QueryResult, Failure> =
    replaced text (fun changed ->
        parseQuery changed
        |> Result.bind (fun parsed ->
            match checkQuery parsed with
            | [] ->
                dataset.Read(fun () ->
                    try
                        use processor = new LeviathanQueryProcessor(dataset.Engine)

                        processor.ProcessQuery parsed
                        |> toQueryResult
                        |> Result.mapError EvaluationFailed
                    with
                    | :? RdfParseException as error -> Error(ParseFailed error.Message)
                    | :? RdfException as error -> Error(EvaluationFailed error.Message))
            | hits -> Error(Refused hits)))

/// Runs an update. The text is replaced, parsed and checked first, and an update the check refuses does not run.
let runUpdate (dataset: Dataset) (text: string) : Result<unit, Failure> =
    replaced text (fun changed ->
        parseUpdate changed
        |> Result.bind (fun parsed ->
            match checkUpdate parsed with
            | [] ->
                // The flush is inside the write, since the engine's processor releases its own lock before it.
                dataset.Write(fun () ->
                    try
                        LeviathanUpdateProcessor(dataset.Engine).ProcessCommandSet parsed
                        dataset.Flush()
                        Ok()
                    with
                    | :? RdfParseException as error -> Error(ParseFailed error.Message)
                    | :? RdfException as error -> Error(EvaluationFailed error.Message))
            | hits -> Error(Refused hits)))

/// Every quad in the dataset, in no stated order, read whole with no write beside it.
let quads (dataset: Dataset) : Result<Quad list, string> =
    dataset.Read(fun () ->
        dataset.Graphs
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

/// Raised inside `reading` when a stored node has no term, and turned into an error there. A node of that kind cannot enter through the store's entry points, so it is a fault and never a refusal.
exception Unrepresentable of string

/// What a reader asks of the dataset inside `reading`. Each answer is a list of our own terms, taken from the engine's indexes over the union of every graph, the default graph and each named one, in no stated order and with a term once for each triple that holds it. It is valid only while the function given to `reading` runs.
type Lookups =
    /// The objects of the triples with this subject and predicate.
    abstract Objects: subject: Term * predicate: Term -> Term list
    /// The subjects of the triples with this predicate and object.
    abstract Subjects: predicate: Term * object: Term -> Term list

/// Lookups over the engine's indexes, closed when the use that holds them ends.
[<Sealed>]
type private IndexLookups(graphs: IGraph list) =
    // Set once when the use ends, so a lookup kept past it fails clearly instead of reading an index beside a writer.
    let mutable closed = false

    let convert (node: INode) : Term =
        match toTerm node with
        | Ok term -> term
        | Error reason -> raise (Unrepresentable reason)

    // Each graph's lookup is copied into a list at once, since the engine returns the live set of its index. A triple is kept only where its terms equal the ones asked for, so the answer is the one our own terms give, whatever wider equality the engine's index uses, for example a language tag in another case.
    let find (first: Term) (second: Term) (lookup: IGraph -> INode -> INode -> seq<VDS.RDF.Triple>) (matches: Triple -> bool) (pick: Triple -> Term) : Term list =
        if System.Threading.Volatile.Read(&closed) then
            invalidOp "A reader was used after the function it was given to had returned, when it no longer holds the dataset's read lock."

        match toNode first, toNode second with
        | Some one, Some other ->
            graphs
            |> List.collect (fun graph -> lookup graph one other |> Seq.toList)
            |> List.choose (fun triple ->
                let found = { Subject = convert triple.Subject; Predicate = convert triple.Predicate; Object = convert triple.Object }
                if matches found then Some(pick found) else None)
        | _ -> []

    member _.Close() : unit = System.Threading.Volatile.Write(&closed, true)

    interface Lookups with
        member _.Objects(subject, predicate) =
            find subject predicate (fun graph s p -> graph.GetTriplesWithSubjectPredicate(s, p)) (fun t -> t.Subject = subject && t.Predicate = predicate) (fun t -> t.Object)

        member _.Subjects(predicate, object) =
            find predicate object (fun graph p o -> graph.GetTriplesWithPredicateObject(p, o)) (fun t -> t.Predicate = predicate && t.Object = object) (fun t -> t.Subject)

/// Runs a function over lookups of the engine's own indexes with the dataset's read lock held for the whole of it, and gives its result, or an error where a lookup met a stored node that has no term. No write runs while it does, and readers run beside it.
///
/// The function must not call the store's other entry points, nor `reading` again. The lock refuses recursion, so such a call on the same dataset raises `LockRecursionException` at once and never waits. Nothing the function returns may hold the lookups, which fail once it has returned. A lookup costs one index lookup in each graph and a copy of what it found, never a copy of the dataset.
let reading (dataset: Dataset) (use': Lookups -> 'a) : Result<'a, string> =
    dataset.Read(fun () ->
        // Nothing inside takes the lock again. The graphs are listed once, under the lock, and each lookup reads the indexes alone.
        let lookups = IndexLookups(dataset.Graphs)

        try
            try
                Ok(use' lookups)
            with Unrepresentable reason ->
                Error reason
        finally
            lookups.Close())

let private emptyGraph (name: string option) : Result<IGraph, string> =
    try
        match name with
        | None -> Ok(new Graph() :> IGraph)
        | Some found -> Ok(new Graph(UriNode(Uri found)) :> IGraph)
    with :? UriFormatException as error ->
        Error error.Message

/// Parses Turtle into a graph of the dataset, the default graph where no name is given, merged with what that graph holds. The text is parsed whole first, so a text the parser refuses adds nothing.
let loadTurtle (dataset: Dataset) (graph: string option) (text: string) : Result<unit, Failure> =
    emptyGraph graph
    |> Result.mapError ParseFailed
    |> Result.bind (fun parsed ->
        parsing (fun () ->
            use reader = new IO.StringReader(text)
            TurtleParser().Load(parsed, reader)
            parsed))
    |> Result.map dataset.Merge

/// Adds triples to a graph of the dataset, the default graph where no name is given. Nothing is added if a term cannot be made into a node.
let addTriples (dataset: Dataset) (graph: string option) (triples: Triple list) : Result<unit, string> =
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

            dataset.Merge made
            Ok()
        with
        | :? UriFormatException as error -> Error error.Message
        | :? RdfException as error -> Error error.Message)

/// The query the probe runs. A constant, never built from a value (PRI-55).
[<Literal>]
let private probeQuery = "SELECT ?e WHERE { BIND(ENCODE_FOR_URI(\"a b/c:d\") AS ?e) }"

/// The parts of a literal the engine gave, each absent where the engine gave null.
type UpstreamLiteral = { Lexical: string option; Language: string option }

/// What the engine's own ENCODE_FOR_URI gives for the text a b/c:d, run as the engine would run it with no replacement and no check. It is absent if the engine gave no literal. Nothing else in Obrys may do this.
///
/// It exists so that a test can say when the replacement can go. The engine returns a literal with no text and the partly encoded text as its language tag, and a corrected release makes the test that pins this fail (technical debt, OB-KDR-006).
let upstreamEncodeForUri () : Result<UpstreamLiteral option, Failure> =
    EncodeForUri.ensureRegistered ()

    parseQuery probeQuery
    |> Result.bind (fun parsed ->
        try
            use processor = new LeviathanQueryProcessor(Dataset().Engine)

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
