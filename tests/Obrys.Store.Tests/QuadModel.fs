// SPDX-License-Identifier: MPL-2.0
/// The store's model, a set of quads, and the commands run on the store and on it (OB-KDR-005, decision 2).
///
/// A command is one call of an operation the store has: `addTriples`, `loadTurtle`, `runUpdate` with a generated update, `runQuery` with a generated query, and `eligibilityPlan`. After each command the store's `quads` are compared with the model, up to the names of blank nodes. The model is written from RDF 1.1 and SPARQL 1.1 Update and shares no code with the store. A query is built from the dataset's own terms, and the model answers it from its set. A plan is compared with the plan eligibility builds over a reader of the model's quads.
///
/// A command carries every term it uses, so removing commands from a sequence leaves every other command valid, which the shrinker relies on.
module internal Obrys.Store.Tests.QuadModel

open System
open FsCheck
open FsCheck.FSharp
open Obrys.Eligibility
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Datasets

// ---------------------------------------------------------------------------------------------- commands

/// Where a pattern is matched: the default graph, one named graph, or every named graph with the graph bound to ?g.
type Scope =
    | DefaultGraph
    | Graph of string
    | AnyNamed

/// A triple pattern. An absent position is a variable, ?s, ?p or ?o.
type Pattern = { S: Term option; P: Term option; O: Term option }

type ClearTarget =
    | ClearGraph of string
    | ClearDefault
    | ClearNamed
    | ClearAll

/// A condition of eligibility over the dataset's own IRIs, its triples placed in graphs, and the condition to plan.
type EligibilityCase = { Placed: Quad list; Condition: Term }

type Command =
    | AddTriples of graph: string option * triples: Triple list
    | LoadTurtle of graph: string option * triples: Triple list
    /// Turtle the parser refuses after valid triples, which adds nothing.
    | RefusedTurtle of graph: string option * triples: Triple list
    | InsertData of Quad list
    | DeleteData of Quad list
    | DeleteWhere of Scope * Pattern
    /// INSERT into a graph every triple of a scope.
    | CopyInto of from: Scope * into: string option
    /// DELETE every triple of a scope and INSERT it into a graph, in one operation.
    | MoveInto of from: Scope * into: string option
    | Clear of ClearTarget
    | Select of Scope * Pattern
    | Ask of Scope * Pattern
    /// ?s first ?x . ?x second ?o, in one graph.
    | Join of Scope * first: Term * second: Term
    | CountByGraph
    | Construct of Scope * predicate: Term
    | Plan of EligibilityCase

/// The name of a command's kind, for labels and the distribution.
let kindOf (command: Command) : string =
    match command with
    | AddTriples _ -> "addTriples"
    | LoadTurtle _ -> "loadTurtle"
    | RefusedTurtle _ -> "loadTurtle refused"
    | InsertData _ -> "INSERT DATA"
    | DeleteData _ -> "DELETE DATA"
    | DeleteWhere _ -> "DELETE WHERE"
    | CopyInto _ -> "INSERT WHERE into a graph"
    | MoveInto _ -> "DELETE INSERT WHERE into a graph"
    | Clear _ -> "CLEAR"
    | Select _ -> "SELECT"
    | Ask _ -> "ASK"
    | Join _ -> "SELECT of a join"
    | CountByGraph -> "SELECT COUNT GROUP BY"
    | Construct _ -> "CONSTRUCT"
    | Plan _ -> "eligibilityPlan"

let commandKinds =
    [ "addTriples"; "loadTurtle"; "loadTurtle refused"; "INSERT DATA"; "DELETE DATA"; "DELETE WHERE"; "INSERT WHERE into a graph"; "DELETE INSERT WHERE into a graph"; "CLEAR"; "SELECT"; "ASK"; "SELECT of a join"; "SELECT COUNT GROUP BY"; "CONSTRUCT"; "eligibilityPlan" ]

// ---------------------------------------------------------------------------------------------- the text of a command

let private scoped (scope: Scope) (body: string) : string =
    match scope with
    | DefaultGraph -> body
    | Graph graph -> "GRAPH <" + graph + "> { " + body + " }"
    | AnyNamed -> "GRAPH ?g { " + body + " }"

let private into (graph: string option) (body: string) : string =
    match graph with
    | None -> body
    | Some name -> "GRAPH <" + name + "> { " + body + " }"

let private at (variable: string) (term: Term option) : string =
    term |> Option.map written |> Option.defaultValue ("?" + variable)

let private patternText (pattern: Pattern) : string =
    at "s" pattern.S + " " + at "p" pattern.P + " " + at "o" pattern.O

let private quadData (quads: Quad list) : string =
    quads
    |> List.groupBy (fun quad -> quad.Graph)
    |> List.map (fun (graph, found) -> into graph (found |> List.map (fun quad -> writtenTriple quad.Triple) |> String.concat " "))
    |> String.concat " "

let turtle (triples: Triple list) : string =
    triples |> List.map writtenTriple |> String.concat "\n"

/// The text of a command that runs SPARQL, or none for a command that calls another operation.
let textOf (command: Command) : string option =
    match command with
    | InsertData quads -> Some("INSERT DATA { " + quadData quads + " }")
    | DeleteData quads -> Some("DELETE DATA { " + quadData quads + " }")
    | DeleteWhere(scope, pattern) -> Some("DELETE WHERE { " + scoped scope (patternText pattern) + " }")
    | CopyInto(from, target) -> Some("INSERT { " + into target "?s ?p ?o" + " } WHERE { " + scoped from "?s ?p ?o" + " }")
    | MoveInto(from, target) -> Some("DELETE { " + scoped from "?s ?p ?o" + " } INSERT { " + into target "?s ?p ?o" + " } WHERE { " + scoped from "?s ?p ?o" + " }")
    | Clear(ClearGraph graph) -> Some("CLEAR SILENT GRAPH <" + graph + ">")
    | Clear ClearDefault -> Some "CLEAR DEFAULT"
    | Clear ClearNamed -> Some "CLEAR NAMED"
    | Clear ClearAll -> Some "CLEAR ALL"
    | Select(scope, pattern) -> Some("SELECT * WHERE { " + scoped scope (patternText pattern) + " }")
    | Ask(scope, pattern) -> Some("ASK { " + scoped scope (patternText pattern) + " }")
    | Join(scope, first, second) -> Some("SELECT * WHERE { " + scoped scope ("?s " + written first + " ?x . ?x " + written second + " ?o") + " }")
    | CountByGraph -> Some "SELECT ?g (COUNT(*) AS ?n) WHERE { GRAPH ?g { ?s ?p ?o } } GROUP BY ?g"
    | Construct(scope, predicate) -> Some("CONSTRUCT { ?s " + written predicate + " ?o } WHERE { " + scoped scope ("?s " + written predicate + " ?o") + " }")
    | AddTriples _
    | LoadTurtle _
    | RefusedTurtle _
    | Plan _ -> None

// ---------------------------------------------------------------------------------------------- the model

/// The quads the store should hold, each canonical. A blank node is named as the command that wrote it named it.
type Model = Set<Quad>

let private inScope (scope: Scope) (quad: Quad) : bool =
    match scope with
    | DefaultGraph -> quad.Graph.IsNone
    | Graph graph -> quad.Graph = Some graph
    | AnyNamed -> quad.Graph.IsSome

let private fits (pattern: Pattern) (triple: Triple) : bool =
    let at (wanted: Term option) (found: Term) = wanted |> Option.forall (fun term -> canonical term = found)
    at pattern.S triple.Subject && at pattern.P triple.Predicate && at pattern.O triple.Object

let private matching (model: Model) (scope: Scope) (pattern: Pattern) : Quad list =
    model |> Seq.filter (fun quad -> inScope scope quad && fits pattern quad.Triple) |> List.ofSeq

let private placedIn (graph: string option) (triples: Triple list) : Quad list =
    triples |> List.map (fun triple -> canonicalQuad { Graph = graph; Triple = triple })

/// The model after a command.
let step (model: Model) (command: Command) : Model =
    let moved (from: Scope) (target: string option) = matching model from { S = None; P = None; O = None } |> List.map (fun quad -> { quad with Graph = target })

    match command with
    | AddTriples(graph, triples)
    | LoadTurtle(graph, triples) -> Set.union model (Set.ofList (placedIn graph triples))
    | RefusedTurtle _ -> model
    | InsertData quads -> Set.union model (quads |> List.map canonicalQuad |> Set.ofList)
    | DeleteData quads -> Set.difference model (quads |> List.map canonicalQuad |> Set.ofList)
    | DeleteWhere(scope, pattern) -> Set.difference model (Set.ofList (matching model scope pattern))
    | CopyInto(from, target) -> Set.union model (Set.ofList (moved from target))
    | MoveInto(from, target) -> Set.union (Set.difference model (Set.ofList (matching model from { S = None; P = None; O = None }))) (Set.ofList (moved from target))
    | Clear target ->
        model
        |> Set.filter (fun quad ->
            match target with
            | ClearGraph graph -> quad.Graph <> Some graph
            | ClearDefault -> quad.Graph.IsSome
            | ClearNamed -> quad.Graph.IsNone
            | ClearAll -> false)
    | Plan case -> Set.union model (case.Placed |> List.map canonicalQuad |> Set.ofList)
    | Select _
    | Ask _
    | Join _
    | CountByGraph
    | Construct _ -> model

let private integer (count: int) : Term = Literal(string count, None, Some(xsd + "integer"))

/// A solution of the variables a pattern leaves open, with ?g where the scope binds it.
let private solution (scope: Scope) (pattern: Pattern) (quad: Quad) : Map<string, Term> =
    [ if pattern.S.IsNone then "s", quad.Triple.Subject
      if pattern.P.IsNone then "p", quad.Triple.Predicate
      if pattern.O.IsNone then "o", quad.Triple.Object
      if scope = AnyNamed then "g", Iri(defaultArg quad.Graph "") ]
    |> Map.ofList

/// What a query should give, in the store's own result type.
let answer (model: Model) (command: Command) : QueryResult option =
    match command with
    | Select(scope, pattern) ->
        let rows = matching model scope pattern |> List.map (solution scope pattern)
        Some(Solutions([], rows))
    | Ask(scope, pattern) -> Some(Answer(not (List.isEmpty (matching model scope pattern))))
    | Join(scope, first, second) ->
        let firsts = matching model scope { S = None; P = Some first; O = None }
        let seconds = matching model scope { S = None; P = Some second; O = None }

        let rows =
            [ for one in firsts do
                  for other in seconds do
                      if one.Graph = other.Graph && one.Triple.Object = other.Triple.Subject then
                          yield
                              [ "s", one.Triple.Subject
                                "x", one.Triple.Object
                                "o", other.Triple.Object
                                if scope = AnyNamed then "g", Iri(defaultArg one.Graph "") ]
                              |> Map.ofList ]

        Some(Solutions([], rows))
    | CountByGraph ->
        model
        |> Seq.choose (fun quad -> quad.Graph)
        |> Seq.countBy id
        |> Seq.map (fun (graph, count) -> Map.ofList [ "g", Iri graph; "n", integer count ])
        |> List.ofSeq
        |> fun rows -> Some(Solutions([], rows))
    | Construct(scope, predicate) ->
        matching model scope { S = None; P = Some predicate; O = None }
        |> List.map (fun quad -> quad.Triple)
        |> List.distinct
        |> fun triples -> Some(Triples triples)
    | _ -> None

/// A result as a list of keys in no stated order, with each blank node written alike.
let resultKeys (result: QueryResult) : string list =
    let key = termKey (fun _ -> "_")

    match result with
    | Answer value -> [ string value ]
    | Solutions(_, rows) -> rows |> List.map (fun row -> row |> Map.toList |> List.map (fun (name, term) -> name + "=" + key term) |> String.concat ", ")
    | Triples triples -> triples |> List.map (fun triple -> key triple.Subject + " " + key triple.Predicate + " " + key triple.Object)
    |> List.sortWith (fun a b -> String.CompareOrdinal(a, b))

/// A reader of eligibility over the union of the model's graphs, each fact once, each answer sorted, as the store's reader gives them.
type private ModelReader(model: Model) =
    let facts = model |> Seq.map (fun quad -> quad.Triple) |> Seq.distinct |> List.ofSeq

    let index (key: Triple -> Term * Term) (value: Triple -> Term) =
        facts |> List.groupBy key |> List.map (fun (found, group) -> found, group |> List.map (value >> toEligibility) |> List.distinct |> List.sort) |> Map.ofList

    let bySubject = index (fun triple -> triple.Subject, triple.Predicate) (fun triple -> triple.Object)
    let byObject = index (fun triple -> triple.Predicate, triple.Object) (fun triple -> triple.Subject)

    interface IGraphReader with
        member _.Objects(subject, property) = Map.tryFind (canonical (toStore subject), canonical (toStore property)) bySubject |> Option.defaultValue []
        member _.Subjects(property, value) = Map.tryFind (canonical (toStore property), canonical (toStore value)) byObject |> Option.defaultValue []

let context: ResolutionContext = { At = DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero); Scopes = Set.empty }

/// The plan eligibility builds over the model.
let modelPlan (model: Model) (condition: Term) : Result<Obrys.Eligibility.Plan, Refusal> =
    Evaluation.plan (ModelReader model) context (toEligibility condition)

// ---------------------------------------------------------------------------------------------- running a sequence

/// A dataset and the commands run on it.
type Scenario = { Initial: Quad list; Commands: Command list }

let private loadInto (dataset: Dataset) (quads: Quad list) : Result<unit, string> =
    quads
    |> List.groupBy (fun quad -> quad.Graph)
    |> List.fold (fun loaded (graph, found) -> loaded |> Result.bind (fun () -> addTriples dataset graph (found |> List.map (fun quad -> quad.Triple)))) (Ok())

/// A dataset holding quads, one write for each graph.
let datasetHolding (quads: Quad list) : Dataset =
    let dataset = Dataset.Create()

    match loadInto dataset quads with
    | Ok() -> dataset
    | Error reason -> failwithf "The generated quads were refused: %s" reason

/// Where the store's quads and the model's differ, or none.
let compareState (dataset: Dataset) (model: Model) : string option =
    match quads dataset with
    | Error reason -> Some("quads failed: " + reason)
    | Ok found ->
        let held, heldBlanks = snapshot found
        let expected, expectedBlanks = snapshot (List.ofSeq model)

        if held = expected && heldBlanks = expectedBlanks then
            None
        else
            let only (one: string list) (other: string list) = Set.difference (Set.ofList one) (Set.ofList other) |> Set.toList |> List.truncate 4

            Some(
                sprintf
                    "the store holds %d quads and the model %d. Only in the store: %A. Only in the model: %A.%s"
                    (List.length held)
                    (List.length expected)
                    (only held expected)
                    (only expected held)
                    (if held = expected then " The quads agree and the blank nodes do not." else "")
            )

/// Runs a command on the store, and gives where it disagrees with the model, or none.
let private runOn (dataset: Dataset) (model: Model) (command: Command) : string option =
    let unexpected (what: string) (found: obj) = Some(sprintf "%s gave %A" what found)

    match command with
    | AddTriples(graph, triples) ->
        match addTriples dataset graph triples with
        | Ok() -> None
        | Error reason -> unexpected "addTriples" reason
    | LoadTurtle(graph, triples) ->
        match loadTurtle dataset graph (turtle triples) with
        | Ok() -> None
        | Error failure -> unexpected "loadTurtle" failure
    | RefusedTurtle(graph, triples) ->
        match loadTurtle dataset graph (turtle triples + "\n<" + ns + "unfinished> <" + ns + "p") with
        | Error(ParseFailed _) -> None
        | other -> unexpected "loadTurtle of text the parser refuses" other
    | Plan case ->
        let loaded = loadInto dataset case.Placed
        let seam = EligibilityFixtures.countingSeam dataset
        let rebuilt = seam.Rebuilt

        let built =
            match eligibilityPlan dataset context (toEligibility case.Condition) with
            | Ok plan -> Ok plan
            | Error(EligibilityRefused refusal) -> Error refusal
            | Error(StoreFault reason) -> failwithf "The store met a node with no term: %s" reason
            | Error(StoreRefused reason) -> failwithf "The store refused to plan: %s" reason
            | Error(ImportInPlaceOpen graph) -> failwithf "The store refused to plan while an import in place is open on %s" graph

        let expected = modelPlan (step model command) case.Condition

        match loaded with
        | Error reason -> unexpected "addTriples of the condition" reason
        | Ok() when built = expected && seam.Rebuilt = rebuilt -> None
        | Ok() when built = expected -> Some "eligibilityPlan asked its copy for a fact it does not hold, and was built again under the lock"
        | Ok() -> Some(sprintf "eligibilityPlan gave %A where the model's reader gives %A" built expected)
    | _ ->
        let text = textOf command |> Option.defaultValue ""

        match answer model command with
        | Some wanted ->
            match runQuery dataset text with
            | Ok found when resultKeys found = resultKeys wanted -> None
            | Ok found -> Some(sprintf "%s gave %A where the model gives %A" text (resultKeys found |> List.truncate 6) (resultKeys wanted |> List.truncate 6))
            | Error failure -> unexpected text failure
        | None ->
            match runUpdate dataset text with
            | Ok() -> None
            | Error failure -> unexpected text failure

/// Runs a scenario on a new dataset and on the model, comparing after the load and after each command. Gives the first disagreement, with the step it came at.
let run (scenario: Scenario) : string option =
    let dataset = datasetHolding scenario.Initial
    let initial = scenario.Initial |> List.map canonicalQuad |> Set.ofList

    match compareState dataset initial with
    | Some problem -> Some("after the load, " + problem)
    | None ->
        scenario.Commands
        |> List.indexed
        |> List.fold
            (fun (found, model) (index, command) ->
                match found with
                | Some _ -> found, model
                | None ->
                    let next = step model command

                    let problem =
                        runOn dataset model command
                        |> Option.orElse (compareState dataset next)
                        |> Option.map (fun problem -> sprintf "at command %d of %d, %s %A: %s" (index + 1) (List.length scenario.Commands) (kindOf command) (textOf command) problem)

                    problem, next)
            (None, initial)
        |> fst

// ---------------------------------------------------------------------------------------------- generating a sequence

let private skos = "http://www.w3.org/2004/02/skos/core#"
let private elg = "https://www.nebularis.org/neuro-semantic/lattice/eligibility#"
let private voc = "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#"

let private placeAll (graphs: string list) (triples: Triple list) : Gen<Quad list> =
    let graph = if List.isEmpty graphs then Gen.constant None else Gen.frequency [ 2, Gen.constant None; 3, Gen.elements graphs |> Gen.map Some ]

    triples
    |> List.map (fun triple ->
        gen {
            let! first = graph
            let! again = Gen.frequency [ 4, Gen.constant None; 1, graph |> Gen.map Some ]

            return
                [ yield { Graph = first; Triple = triple }
                  match again with
                  | Some other when other <> first -> yield { Graph = other; Triple = triple }
                  | _ -> () ]
        })
    |> Gen.sequenceToList
    |> Gen.map List.concat

/// A condition over the vocabulary's IRIs: a scheme, members linked by skos:broader as a tree with now and then a link back, a contract bound to the scheme, and a condition of one strategy with required and excluded members and perhaps a negation.
let private eligibilityCase (vocabulary: Vocabulary) : Gen<EligibilityCase> =
    gen {
        let! shuffled = Gen.shuffle (List.toArray vocabulary.Iris)
        let names = List.ofArray shuffled

        match names with
        | scheme :: contract :: condition :: rest when not (List.isEmpty rest) ->
            let! count = Gen.choose (1, min 30 (List.length rest))
            let members = List.truncate count rest
            let triple subject predicate object = { Subject = subject; Predicate = Iri predicate; Object = object }

            let! links =
                members
                |> List.indexed
                |> List.map (fun (index, lower) ->
                    gen {
                        let! roll = Gen.choose (1, 10)

                        if index = 0 || roll > 8 then
                            return []
                        else
                            let! upper = Gen.elements (List.truncate index members)
                            return [ triple lower (skos + "broader") upper ]
                    })
                |> Gen.sequenceToList

            let! back = Gen.frequency [ 6, Gen.constant []; 1, Gen.zip (Gen.elements members) (Gen.elements members) |> Gen.map (fun (lower, upper) -> [ triple upper (skos + "broader") lower ]) ]
            let! strategy = Gen.elements [ "HierarchicalMatch"; "ExactMatch"; "SetMembership" ]
            let! required = Gen.frequency [ 1, Gen.constant []; 6, Gen.choose (1, 2) |> Gen.map (fun n -> List.truncate n members) ]
            let! excluded = Gen.frequency [ 3, Gen.constant []; 1, Gen.elements members |> Gen.map List.singleton ]
            let! negated = Gen.frequency [ 3, Gen.constant []; 1, Gen.elements [ "true"; "false" ] |> Gen.map (fun value -> [ Literal(value, None, Some(xsd + "boolean")) ]) ]

            let triples =
                [ yield! members |> List.map (fun member' -> triple member' (skos + "inScheme") scheme)
                  yield! List.concat links
                  yield! back
                  triple contract (voc + "boundScheme") scheme
                  triple condition (elg + "matchStrategy") (Iri(elg + strategy))
                  triple condition (elg + "constrainedByContract") contract
                  yield! required |> List.map (triple condition (elg + "requiredConcept"))
                  yield! excluded |> List.map (triple condition (elg + "excludedConcept"))
                  yield! negated |> List.map (triple condition (elg + "negated")) ]

            let! placed = placeAll vocabulary.Graphs triples
            return { Placed = placed; Condition = condition }
        | _ -> return { Placed = []; Condition = Iri(ns + "no-condition") }
    }

let private scopeGen (graphs: string list) : Gen<Scope> =
    if List.isEmpty graphs then
        Gen.frequency [ 3, Gen.constant DefaultGraph; 1, Gen.constant AnyNamed ]
    else
        Gen.frequency [ 3, Gen.constant DefaultGraph; 3, Gen.elements graphs |> Gen.map Graph; 2, Gen.constant AnyNamed ]

let private targetGen (graphs: string list) : Gen<string option> =
    if List.isEmpty graphs then Gen.constant None else Gen.frequency [ 1, Gen.constant None; 3, Gen.elements graphs |> Gen.map Some ]

/// A term of a quad the model holds, or of the vocabulary, so a pattern sometimes matches and sometimes does not.
let private patternFrom (vocabulary: Vocabulary) (held: Quad list) : Gen<Scope * Pattern> =
    let keep (term: Term) = Gen.frequency [ 1, Gen.constant None; 2, Gen.constant (Some term) ]

    let blankFree (term: Term option) =
        match term with
        | Some(Blank _) -> None
        | other -> other

    gen {
        let! fromHeld = if List.isEmpty held then Gen.constant false else Gen.frequency [ 4, Gen.constant true; 1, Gen.constant false ]

        if fromHeld then
            let! quad = Gen.elements held
            let! s = keep quad.Triple.Subject
            let! p = keep quad.Triple.Predicate
            let! o = keep quad.Triple.Object

            let! scope =
                Gen.frequency
                    [ 3, Gen.constant (match quad.Graph with
                                       | None -> DefaultGraph
                                       | Some graph -> Graph graph)
                      1, scopeGen vocabulary.Graphs ]

            return scope, { S = blankFree s; P = p; O = blankFree o }
        else
            let! scope = scopeGen vocabulary.Graphs
            let! s = Gen.frequency [ 1, Gen.constant None; 1, Gen.elements vocabulary.Iris |> Gen.map Some ]
            let! p = Gen.frequency [ 1, Gen.constant None; 2, Gen.elements vocabulary.Predicates |> Gen.map Some ]
            let! o = Gen.frequency [ 1, Gen.constant None; 1, Gen.elements (vocabulary.Iris @ vocabulary.Literals) |> Gen.map Some ]
            return scope, { S = s; P = p; O = o }
    }

/// Quads to delete: some the model holds, some held in another graph than the one named, and some held nowhere. DELETE DATA may not name a blank node.
let private deletions (vocabulary: Vocabulary) (held: Quad list) (tag: string) : Gen<Quad list> =
    let ground = held |> List.filter (fun quad -> List.isEmpty (blanksOf quad.Triple))

    gen {
        let! count = logUniform 1 (max 1 (List.length ground / 8))
        let! present = if List.isEmpty ground then Gen.constant [] else Gen.listOfLength count (Gen.elements ground)
        let! elsewhere = if List.isEmpty ground then Gen.constant [] else Gen.listOfLength (count / 2 + 1) (Gen.zip (Gen.elements ground) (targetGen vocabulary.Graphs) |> Gen.map (fun (quad, graph) -> { quad with Graph = graph }))
        let! absent = Gen.listOfLength (count / 4 + 1) (Gen.zip (targetGen vocabulary.Graphs) (tripleOf vocabulary tag 0) |> Gen.map (fun (graph, triple) -> { Graph = graph; Triple = triple }))
        let! share = Gen.elements [ 0; 1; 2 ]
        return present @ (List.truncate (share * List.length elsewhere / 2) elsewhere) @ absent
    }

/// The number of triples a write carries, growing with the dataset.
let private writeSize (vocabulary: Vocabulary) : Gen<int> =
    logUniform 1 (max 1 (List.length vocabulary.Literals / 3))

/// One command, given what the model holds before it. `tag` names the command's blank nodes, so no two commands share one.
let private commandGen (vocabulary: Vocabulary) (model: Model) (tag: string) : Gen<Command> =
    let held = List.ofSeq model

    let triples =
        gen {
            let! count = writeSize vocabulary
            let! blanks = Gen.frequency [ 2, Gen.constant 0; 1, Gen.constant (max 1 (count / 5)) ]
            return! Gen.listOfLength count (tripleOf vocabulary tag blanks)
        }

    /// Triples for a write that parses its text.
    let parsedTriples =
        gen {
            let! count = writeSize vocabulary
            let! blanks = Gen.frequency [ 2, Gen.constant 0; 1, Gen.constant (max 1 (count / 5)) ]
            return! Gen.listOfLength count (tripleOf (parsed vocabulary) tag blanks)
        }

    let quadsGen =
        gen {
            let! found = parsedTriples
            return! found |> List.map (fun triple -> targetGen vocabulary.Graphs |> Gen.map (fun graph -> { Graph = graph; Triple = triple })) |> Gen.sequenceToList
        }

    let predicate = Gen.elements vocabulary.Predicates

    // A DELETE INSERT WHERE that deletes from a named graph a triple the default graph also holds deletes it from the default graph too on dotNetRDF 3.5.2, a defect pinned in `DatasetModelTests`. A move from a named graph is made only where the default graph holds none of the triples it deletes, and otherwise moves out of the default graph.
    let inDefault = held |> List.filter (fun quad -> quad.Graph.IsNone) |> List.map (fun quad -> quad.Triple) |> Set.ofList

    let movable (scope: Scope) =
        scope = DefaultGraph || not (held |> List.exists (fun quad -> inScope scope quad && inDefault.Contains quad.Triple))

    let move =
        Gen.zip (scopeGen vocabulary.Graphs) (targetGen vocabulary.Graphs)
        |> Gen.map (fun (scope, target) -> MoveInto((if movable scope then scope else DefaultGraph), target))

    Gen.frequency
        [ 3, Gen.zip (targetGen vocabulary.Graphs) triples |> Gen.map AddTriples
          2, Gen.zip (targetGen vocabulary.Graphs) parsedTriples |> Gen.map LoadTurtle
          1, Gen.zip (targetGen vocabulary.Graphs) parsedTriples |> Gen.map (fun (graph, found) -> RefusedTurtle(graph, List.truncate 3 found))
          3, quadsGen |> Gen.map InsertData
          3, deletions vocabulary held tag |> Gen.map DeleteData
          3, patternFrom vocabulary held |> Gen.map DeleteWhere
          1, Gen.zip (scopeGen vocabulary.Graphs) (targetGen vocabulary.Graphs) |> Gen.map CopyInto
          1, move
          1,
          Gen.frequency
              [ 3, (if List.isEmpty vocabulary.Graphs then Gen.constant ClearDefault else Gen.elements vocabulary.Graphs |> Gen.map ClearGraph)
                1, Gen.elements [ ClearDefault; ClearNamed; ClearAll ] ]
          |> Gen.map Clear
          4, patternFrom vocabulary held |> Gen.map Select
          2,
          patternFrom vocabulary held
          |> Gen.map (fun (scope, pattern) -> Ask(scope, pattern))
          2, Gen.zip3 (scopeGen vocabulary.Graphs) predicate predicate |> Gen.map Join
          1, Gen.constant CountByGraph
          1, Gen.zip (scopeGen vocabulary.Graphs) (Gen.elements (parsed vocabulary).Predicates) |> Gen.map Construct
          2, eligibilityCase vocabulary |> Gen.map Plan ]

/// The number of commands, from FsCheck's size: up to half the size, at least one at most sizes, and 20 to 40 at the large size.
let private commandCount: Gen<int> =
    Gen.sized (fun size -> if size >= Generators.largeSize then Gen.choose (20, 40) else Gen.frequency [ 1, Gen.constant 0; 9, Gen.choose (1, max 1 (size / 2 + 2)) ])

let rec private commandsFrom (vocabulary: Vocabulary) (model: Model) (index: int) (remaining: int) : Gen<Command list> =
    if remaining <= 0 then
        Gen.constant []
    else
        gen {
            let! command = commandGen vocabulary model (sprintf "c%d" index)
            let! rest = commandsFrom vocabulary (step model command) (index + 1) (remaining - 1)
            return command :: rest
        }

/// A sized dataset and a sequence of commands over its vocabulary.
let scenarioGen: Gen<Scenario> =
    gen {
        let! vocabulary, initial = sizedDataset
        let! count = commandCount
        let! commands = commandsFrom vocabulary (initial |> List.map canonicalQuad |> Set.ofList) 0 count
        return { Initial = initial; Commands = commands }
    }

// ---------------------------------------------------------------------------------------------- the shrinker

let private shrinkList (items: 'a list) : 'a list seq =
    seq {
        yield! dropRuns items

        if List.length items <= 64 then
            for index in List.length items - 1 .. -1 .. 0 do
                yield without index items
    }

/// The smaller forms of a command that writes, each with fewer triples or quads. A command that reads is left as it is.
let private shrinkCommand (command: Command) : Command seq =
    match command with
    | AddTriples(graph, triples) -> shrinkList triples |> Seq.map (fun found -> AddTriples(graph, found))
    | LoadTurtle(graph, triples) -> shrinkList triples |> Seq.map (fun found -> LoadTurtle(graph, found))
    | RefusedTurtle(graph, triples) -> shrinkList triples |> Seq.map (fun found -> RefusedTurtle(graph, found))
    | InsertData quads -> shrinkList quads |> Seq.map InsertData
    | DeleteData quads -> shrinkList quads |> Seq.map DeleteData
    | Plan case -> shrinkList case.Placed |> Seq.map (fun found -> Plan { case with Placed = found })
    | _ -> Seq.empty

/// The shrinker removes commands first, then shrinks the dataset, then each command, so a failure is reported as a short sequence over a small dataset. It drops a half, a quarter, an eighth and a sixteenth of the commands, then single commands from the last, then everything the dataset shrinker would drop from the initial quads, and last the triples each write carries.
let shrinkScenario (scenario: Scenario) : Scenario seq =
    seq {
        if not (List.isEmpty scenario.Commands) then
            yield { scenario with Commands = [] }

        for commands in shrinkList scenario.Commands do
            yield { scenario with Commands = commands }

        for initial in shrinkDataset scenario.Initial do
            yield { scenario with Initial = initial }

        for index in 0 .. List.length scenario.Commands - 1 do
            for smaller in shrinkCommand scenario.Commands[index] do
                yield { scenario with Commands = List.updateAt index smaller scenario.Commands }
    }

/// A sized scenario, shrunk by our own shrinker.
let scenarioArb: Arbitrary<Scenario> = Arb.fromGenShrink (scenarioGen, shrinkScenario)
