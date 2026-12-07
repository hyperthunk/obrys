// SPDX-License-Identifier: MPL-2.0
/// What the store promises when its operations are called on one dataset from several threads (OB-3b, OB-3m, and OB-KDR-006's addenda of 2026-12-06). A result already given is not changed by a later write, readers with no writer agree with one reader alone, a write excludes readers, so no query and no plan sees part of a write, and a write waits for a plan's copy of the facts it reads and not for the plan's build (OB-KDR-008 answer 32).
///
/// A test here fails on a wrong result or an exception. Its threads are bounded, and one still running at the bound, which is far above their running time, fails the test as a hang.
module Obrys.Store.Tests.ConcurrencyTests

open System
open System.Collections.Concurrent
open System.Threading
open System.Threading.Tasks
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Generators
open Obrys.Store.Tests.EngineHarness

let private ns = "https://example.org/obrys/concurrency/"
let private iri (local: string) : Term = Iri(ns + local)
let private integer (n: int) : Term = Literal(string n, None, Some "http://www.w3.org/2001/XMLSchema#integer")

/// The bound on a test's threads. They finish in seconds, so a thread still running at it has hung or deadlocked.
let private bound = TimeSpan.FromMinutes 2.0

/// Runs each body on a thread of its own, all released at once, and gives the exception each raised, if any. Fails the test with a clear message if a thread has not finished by the bound.
let private together (bodies: (unit -> unit) list) : exn list =
    let start = new ManualResetEventSlim(false)

    let tasks =
        bodies
        |> List.map (fun body ->
            Task.Factory.StartNew(
                (fun () ->
                    start.Wait()

                    try
                        body ()
                        None
                    with error ->
                        Some error),
                TaskCreationOptions.LongRunning
            ))

    start.Set()

    if not (Task.WaitAll(tasks |> List.map (fun task -> task :> Task) |> Array.ofList, bound)) then
        failtestf "The threads had not finished after %.0f minutes, so a call hung or deadlocked." bound.TotalMinutes

    tasks |> List.choose (fun task -> task.Result)

let private ok (what: string) (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error failure -> failwithf "%s failed: %A" what failure

// ---------------------------------------------------------------------------------------------- a write excludes readers

let private slots = 40
let private members = 25
let private updates = 150
let private batches = 150

/// Moves every slot to the next generation. It deletes all of them, then inserts all of them, so a reader that sees between the two sees fewer slots.
[<Literal>]
let private nextGeneration =
    "DELETE { ?s <https://example.org/obrys/concurrency/generation> ?g } INSERT { ?s <https://example.org/obrys/concurrency/generation> ?h } WHERE { ?s <https://example.org/obrys/concurrency/generation> ?g . BIND(?g + 1 AS ?h) }"

[<Literal>]
let private generations =
    "SELECT (COUNT(?s) AS ?n) (MIN(?g) AS ?lo) (MAX(?g) AS ?hi) WHERE { ?s <https://example.org/obrys/concurrency/generation> ?g }"

[<Literal>]
let private memberCounts =
    "SELECT ?b (COUNT(?m) AS ?n) WHERE { ?b <https://example.org/obrys/concurrency/member> ?m } GROUP BY ?b"

let private number (term: Term) : int option =
    match term with
    | Literal(lexical, None, Some _) ->
        match Int32.TryParse lexical with
        | true, value -> Some value
        | _ -> None
    | _ -> None

/// One batch the graph API writer adds, a subject with every one of its members. A reader that sees some members and not all has seen part of the write.
let private batch (b: int) : Triple list =
    [ for m in 1..members -> { Subject = iri (sprintf "batch/%d" b); Predicate = iri "member"; Object = iri (sprintf "item/%d/%d" b m) } ]

/// What a reader found wrong, or nothing. Each reader states the same two invariants in its own terms.
let private checkGenerations (seen: int option list) : string option =
    match List.distinct seen with
    | [ Some _ ] when List.length seen = slots -> None
    | _ -> Some(sprintf "%d slots with generations %A, where %d slots of one generation hold" (List.length seen) (List.distinct seen) slots)

let private checkMembers (counts: (string * int) list) : string option =
    counts |> List.tryFind (fun (_, n) -> n <> members) |> Option.map (fun (b, n) -> sprintf "%s has %d members, where %d hold" b n members)

let private generationsByQuery (dataset: Dataset) : string option =
    match runQuery dataset generations with
    | Ok(Solutions(_, [ row ])) ->
        match Map.tryFind "n" row |> Option.bind number, Map.tryFind "lo" row |> Option.bind number, Map.tryFind "hi" row |> Option.bind number with
        | Some n, Some lo, Some hi when n = slots && lo = hi -> None
        | n, lo, hi -> Some(sprintf "count %A, lowest %A, highest %A" n lo hi)
    | other -> Some(sprintf "gave %A" other)

let private membersByQuery (dataset: Dataset) : string option =
    match runQuery dataset memberCounts with
    | Ok(Solutions(_, rows)) ->
        rows
        |> List.map (fun row -> sprintf "%A" (Map.tryFind "b" row), Map.tryFind "n" row |> Option.bind number |> Option.defaultValue -1)
        |> checkMembers
    | other -> Some(sprintf "gave %A" other)

let private byQuads (dataset: Dataset) : string option =
    match quads dataset with
    | Ok found ->
        let triples = found |> List.map (fun quad -> quad.Triple)

        checkGenerations (triples |> List.filter (fun t -> t.Predicate = iri "generation") |> List.map (fun t -> number t.Object))
        |> Option.orElse (triples |> List.filter (fun t -> t.Predicate = iri "member") |> List.countBy (fun t -> sprintf "%A" t.Subject) |> checkMembers)
    | Error reason -> Some reason

/// The three readers, each by an operation the store offers. Each gives what it found wrong. Plans are built beside writers below.
let private readers: (string * (Dataset -> string option)) list =
    [ "runQuery for the generations", generationsByQuery
      "runQuery for the members", membersByQuery
      "quads", byQuads ]

let private seeded () : Dataset =
    let dataset = Dataset.Create()
    ok "the seed" (addTriples dataset None [ for s in 1..slots -> { Subject = iri (sprintf "slot/%d" s); Predicate = iri "generation"; Object = integer 0 } ])
    dataset

/// Two writers, one by SPARQL update and one by the graph API, and the three readers, all on one dataset. Gives what went wrong.
let private runWritersAndReaders () : string list =
    let dataset = seeded ()
    let wrong = ConcurrentQueue<string>()
    let writing = ref 2

    let writer (name: string) (step: int -> Result<unit, string>) (count: int) () =
        try
            for i in 1..count do
                match step i with
                | Ok() -> ()
                | Error reason -> wrong.Enqueue(sprintf "%s %d: %s" name i reason)
        finally
            Interlocked.Decrement(&writing.contents) |> ignore

    let reader (name: string, read: Dataset -> string option) () =
        let mutable reads = 0

        while Volatile.Read(&writing.contents) > 0 || reads = 0 do
            try
                match read dataset with
                | Some problem -> wrong.Enqueue(sprintf "%s saw part of a write: %s" name problem)
                | None -> ()
            with error ->
                wrong.Enqueue(sprintf "%s raised %s: %s" name (error.GetType().FullName) error.Message)

            reads <- reads + 1

    let raised =
        together (
            [ writer "runUpdate" (fun _ -> runUpdate dataset nextGeneration |> Result.mapError (sprintf "%A")) updates
              writer "addTriples" (fun b -> addTriples dataset None (batch b)) batches ]
            @ (readers |> List.map reader)
        )

    let final =
        match quads dataset with
        | Ok found ->
            let expected =
                [ for s in 1..slots -> { Subject = iri (sprintf "slot/%d" s); Predicate = iri "generation"; Object = integer updates } ]
                @ [ for b in 1..batches do
                        yield! batch b ]

            let have = found |> List.map (fun quad -> quad.Triple) |> List.sort

            if have = List.sort expected then
                []
            else
                [ sprintf "the final state holds %d triples, %d of them not expected, where the %d expected after every write hold" (List.length have) (List.length (List.except expected have)) (List.length expected) ]
        | Error reason -> [ "the final state could not be read: " + reason ]

    (raised |> List.map (fun error -> sprintf "a call raised %s: %s" (error.GetType().FullName) error.Message))
    @ List.ofSeq wrong
    @ final

// ---------------------------------------------------------------------------------------------- readers with no writer

let private seedQueries =
    [ "SELECT ?s ?l WHERE { ?s <urn:seed:label> ?l } ORDER BY ?s ?l"
      "SELECT ?g (COUNT(*) AS ?n) WHERE { GRAPH ?g { ?s ?p ?o } } GROUP BY ?g ORDER BY ?g"
      "ASK { <urn:s1> <urn:seed:next> <urn:s2> }"
      "SELECT ?x WHERE { <urn:s1> <urn:seed:next>+ ?x } ORDER BY ?x"
      "SELECT ?e WHERE { <urn:s1> <urn:seed:label> ?l . BIND(ENCODE_FOR_URI(?l) AS ?e) }"
      "CONSTRUCT { ?o <urn:seed:previous> ?s } WHERE { ?s <urn:seed:next> ?o }" ]

/// A query's answer as text, with the triples of a CONSTRUCT in a stated order.
let private answer (dataset: Dataset) (text: string) : Result<string list, Failure> =
    runQuery dataset text
    |> Result.map (fun result ->
        match result with
        | Triples _ -> formatResult result |> List.sort
        | _ -> formatResult result)

// ---------------------------------------------------------------------------------------------- a result already given

let private datasetOf (quads: Quad list) : Dataset =
    let dataset = Dataset.Create()

    for graph, group in quads |> List.groupBy (fun quad -> quad.Graph) do
        ok "the generated triples" (addTriples dataset graph (group |> List.map (fun quad -> quad.Triple)))

    dataset

/// A later write that changes every graph: everything cleared, then one triple no generated case holds.
let private laterWrite (dataset: Dataset) : unit =
    ok "CLEAR ALL" (runUpdate dataset "CLEAR ALL")
    ok "the new triple" (addTriples dataset None [ { Subject = iri "later"; Predicate = iri "p"; Object = iri "later" } ])

// ---------------------------------------------------------------------------------------------- plans beside writers

let private skos = "http://www.w3.org/2004/02/skos/core#"
let private elg = "https://www.nebularis.org/neuro-semantic/lattice/eligibility#"
let private voc = "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#"
let private toggled = 40
let private toggles = 150
let private additions = 150
let private added = 25
let private vocabulary = ns + "graph/vocabulary"
let private additionsGraph = ns + "graph/additions"

/// Moves every toggled concept from beneath the required concept to beneath the other root, or back, in one update. A plan that sees part of it decides some toggled concepts one way and some the other.
[<Literal>]
let private toggle =
    "DELETE { ?c <http://www.w3.org/2004/02/skos/core#broader> ?old } INSERT { ?c <http://www.w3.org/2004/02/skos/core#broader> ?new } WHERE { ?c <https://example.org/obrys/concurrency/toggled> true ; <http://www.w3.org/2004/02/skos/core#broader> ?old . BIND(IF(?old = <https://example.org/obrys/concurrency/required>, <https://example.org/obrys/concurrency/other>, <https://example.org/obrys/concurrency/required>) AS ?new) }"

/// A scheme of the required concept, another root and the toggled concepts beneath the required one, a contract bound to it, and a hierarchical condition that requires the required concept. The scheme's membership is in a named graph and the links in the default graph, so a plan reads their union.
let private planned () : Dataset =
    let dataset = Dataset.Create()
    let scheme = iri "scheme"
    let inScheme = Iri(skos + "inScheme")
    let concept (local: string) = { Subject = iri local; Predicate = inScheme; Object = scheme }

    ok "the scheme" (addTriples dataset (Some vocabulary) ([ concept "required"; concept "other" ] @ [ for t in 1..toggled -> concept (sprintf "toggled/%d" t) ]))

    ok
        "the links"
        (addTriples
            dataset
            None
            [ for t in 1..toggled do
                  yield { Subject = iri (sprintf "toggled/%d" t); Predicate = Iri(skos + "broader"); Object = iri "required" }
                  yield { Subject = iri (sprintf "toggled/%d" t); Predicate = iri "toggled"; Object = Literal("true", None, Some "http://www.w3.org/2001/XMLSchema#boolean") } ])

    ok
        "the condition"
        (addTriples
            dataset
            None
            [ { Subject = iri "contract"; Predicate = Iri(voc + "boundScheme"); Object = scheme }
              { Subject = iri "condition"; Predicate = Iri(elg + "matchStrategy"); Object = Iri(elg + "HierarchicalMatch") }
              { Subject = iri "condition"; Predicate = Iri(elg + "constrainedByContract"); Object = iri "contract" }
              { Subject = iri "condition"; Predicate = Iri(elg + "requiredConcept"); Object = iri "required" } ])

    dataset

/// One batch the graph API writer adds, concepts of the scheme beneath the required concept, each a member and a link. A plan that sees part of it decides some of them Permitted and others not.
let private addition (b: int) : Triple list =
    [ for m in 1..added do
          yield { Subject = iri (sprintf "added/%d/%d" b m); Predicate = Iri(skos + "inScheme"); Object = iri "scheme" }
          yield { Subject = iri (sprintf "added/%d/%d" b m); Predicate = Iri(skos + "broader"); Object = iri "required" } ]

let private decisionKind (plan: Obrys.Eligibility.Plan) (concept: string) : string =
    let offered: Obrys.Eligibility.Fact = { Subject = toEligibility (iri "question"); Property = toEligibility (iri "offers"); Value = toEligibility (iri concept) }

    match Obrys.Eligibility.Evaluation.decide plan [ offered ] with
    | Obrys.Eligibility.Permitted _ -> "Permitted"
    | Obrys.Eligibility.Denied _ -> "Denied"
    | Obrys.Eligibility.Undetermined(reason, _) -> "Undetermined " + string reason

/// What a plan built beside the writers decides wrongly. The toggled concepts are all Permitted or all Denied, and each batch's concepts are all Permitted or all outside the scheme.
let private checkPlan (plan: Obrys.Eligibility.Plan) : string option =
    let toggledKinds = [ for t in 1..toggled -> decisionKind plan (sprintf "toggled/%d" t) ] |> List.distinct

    match toggledKinds with
    | [ "Permitted" ]
    | [ "Denied" ] ->
        [ 1..additions ]
        |> List.tryPick (fun b ->
            match [ for m in 1..added -> decisionKind plan (sprintf "added/%d/%d" b m) ] |> List.distinct with
            | [ "Permitted" ]
            | [ "Undetermined OutsideScheme" ] -> None
            | kinds -> Some(sprintf "batch %d decides %A" b kinds))
    | kinds -> Some(sprintf "the toggled concepts decide %A" kinds)

let private march: Obrys.Eligibility.ResolutionContext = { At = DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero); Scopes = Set.empty }

/// Two writers, one toggling by SPARQL update and one adding by the graph API, and four threads building plans, all on one dataset. Gives what went wrong.
let private runPlansBesideWriters () : string list =
    let dataset = planned ()
    let wrong = ConcurrentQueue<string>()
    let writing = ref 2
    let condition = toEligibility (iri "condition")

    let writer (name: string) (step: int -> Result<unit, string>) (count: int) () =
        try
            for i in 1..count do
                match step i with
                | Ok() -> ()
                | Error reason -> wrong.Enqueue(sprintf "%s %d: %s" name i reason)
        finally
            Interlocked.Decrement(&writing.contents) |> ignore

    let planner () =
        let mutable plans = 0

        while Volatile.Read(&writing.contents) > 0 || plans = 0 do
            try
                match eligibilityPlan dataset march condition with
                | Ok plan ->
                    match checkPlan plan with
                    | Some problem -> wrong.Enqueue(sprintf "a plan saw part of a write: %s" problem)
                    | None -> ()
                | Error failure -> wrong.Enqueue(sprintf "no plan was built: %A" failure)
            with error ->
                wrong.Enqueue(sprintf "a plan raised %s: %s" (error.GetType().FullName) error.Message)

            plans <- plans + 1

    let raised =
        together (
            [ writer "runUpdate" (fun _ -> runUpdate dataset toggle |> Result.mapError (sprintf "%A")) toggles
              writer "addTriples" (fun b -> addTriples dataset (Some additionsGraph) (addition b)) additions ]
            @ [ for _ in 1..4 -> planner ]
        )

    let final =
        match eligibilityPlan dataset march condition with
        | Ok plan ->
            // An even number of toggles leaves the toggled concepts beneath the required one, and every batch is in.
            let kinds = [ for t in 1..toggled -> decisionKind plan (sprintf "toggled/%d" t) ] @ [ for b in 1..additions do for m in 1..added -> decisionKind plan (sprintf "added/%d/%d" b m) ]

            match List.distinct kinds with
            | [ "Permitted" ] -> []
            | other -> [ sprintf "the plan after every write decides %A, where Permitted alone holds" other ]
        | other -> [ sprintf "the plan after every write gave %A" other ]

    (raised |> List.map (fun error -> sprintf "a call raised %s: %s" (error.GetType().FullName) error.Message))
    @ List.ofSeq wrong
    @ final

// ---------------------------------------------------------------------------------------------- a write does not wait for a plan's build

/// A seam that pauses the dataset's plans once their copy is taken and the read lock released, until the test resumes them.
let private pausing (dataset: Dataset) : PlanSeam =
    let seam =
        { Copied = new ManualResetEventSlim(false)
          Resume = new ManualResetEventSlim(false)
          LockHeldAtPause = false
          FromCopy = 0
          WithinHold = 0
          Rebuilt = 0 }

    planSeams.Add(dataset, seam)
    seam

/// A plan paused between its copy and its build lets a write run to its end, on the test's own thread, and the plan is then built from the facts as they stood before the write. A new plan sees the write. Nothing waits on a time, and a plan that kept the lock through its build is seen before the write is tried, so the test fails and does not hang.
let private writeBesidePausedPlan () : string list =
    let dataset = planned ()
    let seam = pausing dataset
    let condition = toEligibility (iri "condition")
    let plan = Task.Factory.StartNew((fun () -> eligibilityPlan dataset march condition), TaskCreationOptions.LongRunning)

    if not (seam.Copied.Wait bound) then
        failtestf "The plan had not taken its copy after %.0f minutes." bound.TotalMinutes

    if seam.LockHeldAtPause then
        seam.Resume.Set()
        [ "the plan still held the read lock after its copy was taken, so a write would wait for its build" ]
    else
        // The write runs to its end here, while the plan waits to be built.
        let wrote = runUpdate dataset toggle
        seam.Resume.Set()

        if not (plan.Wait bound) then
            failtestf "The plan had not finished after %.0f minutes." bound.TotalMinutes

        let after = eligibilityPlan dataset march condition

        let kinds (built: Result<Obrys.Eligibility.Plan, PlanFailure>) =
            built |> Result.map (fun found -> [ for t in 1..toggled -> decisionKind found (sprintf "toggled/%d" t) ] |> List.distinct)

        [ if Result.isError wrote then
              sprintf "the write was refused: %A" wrote
          if kinds plan.Result <> Ok [ "Permitted" ] then
              sprintf "the paused plan decides the toggled concepts %A, where the facts before the write make them Permitted" (kinds plan.Result)
          if kinds after <> Ok [ "Denied" ] then
              sprintf "the plan after the write decides the toggled concepts %A, where the write makes them Denied" (kinds after)
          if seam.FromCopy <> 2 || seam.Rebuilt <> 0 || seam.WithinHold <> 0 then
              sprintf "the seam counted %d plans from a copy, %d rebuilt and %d within the hold, where both plans are from a copy" seam.FromCopy seam.Rebuilt seam.WithinHold ]

// ---------------------------------------------------------------------------------------------- a plan beside flips

let private filler = 2000
let private plansWanted = 60
let private flipsWanted = 40

/// A hierarchical condition over a scheme of two roots, a beneath A and b beneath B, and enough members beneath A that a plan takes a while to read the scheme. The condition requires A and is not negated, or requires B and is negated, and both decide a Permitted and b Denied. A plan that reads the required concept before a write and the negation after it decides them the other way.
let private flipping () : Dataset =
    let dataset = Dataset.Create()
    let scheme = iri "flip/scheme"
    let member' (local: string) = { Subject = iri local; Predicate = Iri(skos + "inScheme"); Object = scheme }
    let beneath (lower: string) (upper: string) = { Subject = iri lower; Predicate = Iri(skos + "broader"); Object = iri upper }
    let fillers = [ for f in 1..filler -> sprintf "flip/filler/%d" f ]

    ok "the scheme" (addTriples dataset (Some vocabulary) ([ "flip/A"; "flip/B"; "flip/a"; "flip/b" ] @ fillers |> List.map member'))
    ok "the links" (addTriples dataset None ([ beneath "flip/a" "flip/A"; beneath "flip/b" "flip/B" ] @ (fillers |> List.map (fun f -> beneath f "flip/A"))))

    ok
        "the condition"
        (addTriples
            dataset
            None
            [ { Subject = iri "flip/contract"; Predicate = Iri(voc + "boundScheme"); Object = scheme }
              { Subject = iri "flip/condition"; Predicate = Iri(elg + "matchStrategy"); Object = Iri(elg + "HierarchicalMatch") }
              { Subject = iri "flip/condition"; Predicate = Iri(elg + "constrainedByContract"); Object = iri "flip/contract" }
              { Subject = iri "flip/condition"; Predicate = Iri(elg + "requiredConcept"); Object = iri "flip/A" }
              { Subject = iri "flip/condition"; Predicate = Iri(elg + "negated"); Object = Literal("false", None, Some "http://www.w3.org/2001/XMLSchema#boolean") } ])

    dataset

/// Moves the condition from one of its two forms to the other in one update.
let private flip (toB: bool) : string =
    let required (root: string) = sprintf "<%sflip/condition> <%srequiredConcept> <%sflip/%s>" ns elg ns root
    let negated (value: string) = sprintf "<%sflip/condition> <%snegated> \"%s\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ns elg value
    let before, after = if toB then (required "A", negated "false"), (required "B", negated "true") else (required "B", negated "true"), (required "A", negated "false")
    sprintf "DELETE DATA { %s . %s } ; INSERT DATA { %s . %s }" (fst before) (snd before) (fst after) (snd after)

/// A writer flipping the condition and four threads building plans of it, until there are enough flips and enough plans. Gives what went wrong, how many plans were built and how many flips were written.
let private runPlansBesideFlips () : string list * int * int =
    let dataset = flipping ()
    let wrong = ConcurrentQueue<string>()
    let built = ref 0
    let flipped = ref 0
    let condition = toEligibility (iri "flip/condition")

    let going () = Volatile.Read(&built.contents) < plansWanted || Volatile.Read(&flipped.contents) < flipsWanted

    let writer () =
        while going () do
            let next = Volatile.Read(&flipped.contents) + 1

            match runUpdate dataset (flip (next % 2 = 1)) with
            | Ok() -> ()
            | Error failure -> wrong.Enqueue(sprintf "flip %d: %A" next failure)

            Volatile.Write(&flipped.contents, next)

    let planner () =
        while going () do
            try
                match eligibilityPlan dataset march condition with
                | Ok plan ->
                    Interlocked.Increment(&built.contents) |> ignore

                    match decisionKind plan "flip/a", decisionKind plan "flip/b" with
                    | "Permitted", "Denied" -> ()
                    | a, b -> wrong.Enqueue(sprintf "a plan decided a %s and b %s, so it read part of a flip" a b)
                | Error failure -> wrong.Enqueue(sprintf "no plan was built: %A" failure)
            with error ->
                wrong.Enqueue(sprintf "a plan raised %s: %s" (error.GetType().FullName) error.Message)

    let raised = together (writer :: [ for _ in 1..4 -> planner ])
    (raised |> List.map (fun error -> sprintf "a call raised %s: %s" (error.GetType().FullName) error.Message)) @ List.ofSeq wrong, built.Value, flipped.Value

// ---------------------------------------------------------------------------------------------- a plan beside a rebinding

let private rebindsWanted = 40

/// A contract bound to one of two schemes, s1 or s2, each holding the required concept R and enough members beneath it that a plan takes a while to copy one, and the concept a beneath R in the scheme the contract is bound to. Every fact is in the default graph.
let private rebinding () : Dataset =
    let dataset = Dataset.Create()
    let member' (local: string) (scheme: string) = { Subject = iri local; Predicate = Iri(skos + "inScheme"); Object = iri scheme }
    let beneath (lower: string) = { Subject = iri lower; Predicate = Iri(skos + "broader"); Object = iri "rebind/R" }
    let fillers = [ for f in 1..filler -> sprintf "rebind/filler/%d" f ]

    ok
        "the schemes"
        (addTriples
            dataset
            None
            ([ member' "rebind/R" "rebind/s1"; member' "rebind/R" "rebind/s2"; member' "rebind/a" "rebind/s1" ]
             @ (fillers |> List.collect (fun f -> [ member' f "rebind/s1"; member' f "rebind/s2" ]))
             @ (beneath "rebind/a" :: (fillers |> List.map beneath))))

    ok
        "the condition"
        (addTriples
            dataset
            None
            [ { Subject = iri "rebind/contract"; Predicate = Iri(voc + "boundScheme"); Object = iri "rebind/s1" }
              { Subject = iri "rebind/condition"; Predicate = Iri(elg + "matchStrategy"); Object = Iri(elg + "HierarchicalMatch") }
              { Subject = iri "rebind/condition"; Predicate = Iri(elg + "constrainedByContract"); Object = iri "rebind/contract" }
              { Subject = iri "rebind/condition"; Predicate = Iri(elg + "requiredConcept"); Object = iri "rebind/R" } ])

    dataset

/// Binds the contract to the other scheme and moves a into it, in one update.
let private rebind (toS2: bool) : string =
    let facts (scheme: string) = sprintf "<%srebind/contract> <%sboundScheme> <%srebind/%s> . <%srebind/a> <%sinScheme> <%srebind/%s>" ns voc ns scheme ns skos ns scheme
    let before, after = if toS2 then "s1", "s2" else "s2", "s1"
    sprintf "DELETE DATA { %s } ; INSERT DATA { %s }" (facts before) (facts after)

/// A writer rebinding the contract and four threads building plans of the condition, until there are enough of each. Every plan that reads one position finds a in the scheme it resolved, and decides it Permitted. A plan that resolved the scheme at one position and read its members at another decides it outside the scheme.
let private runPlansBesideRebinds () : string list * int * int =
    let dataset = rebinding ()
    let wrong = ConcurrentQueue<string>()
    let built = ref 0
    let rebound = ref 0
    let condition = toEligibility (iri "rebind/condition")

    let going () = Volatile.Read(&built.contents) < plansWanted || Volatile.Read(&rebound.contents) < rebindsWanted

    let writer () =
        while going () do
            let next = Volatile.Read(&rebound.contents) + 1

            match runUpdate dataset (rebind (next % 2 = 1)) with
            | Ok() -> ()
            | Error failure -> wrong.Enqueue(sprintf "rebind %d: %A" next failure)

            Volatile.Write(&rebound.contents, next)

    let planner () =
        while going () do
            try
                match eligibilityPlan dataset march condition with
                | Ok plan ->
                    Interlocked.Increment(&built.contents) |> ignore

                    match decisionKind plan "rebind/a" with
                    | "Permitted" -> ()
                    | other -> wrong.Enqueue(sprintf "a plan decided a %s, so it read its scheme at another position than it resolved it at" other)
                | Error failure -> wrong.Enqueue(sprintf "no plan was built: %A" failure)
            with error ->
                wrong.Enqueue(sprintf "a plan raised %s: %s" (error.GetType().FullName) error.Message)

    let raised = together (writer :: [ for _ in 1..4 -> planner ])
    (raised |> List.map (fun error -> sprintf "a call raised %s: %s" (error.GetType().FullName) error.Message)) @ List.ofSeq wrong, built.Value, rebound.Value

[<Tests>]
let tests =
    testList
        "Entry points called together"
        [ testTiers "a query's result is not changed by a later write" Datasets.datasetArb (fun quads ->
              let dataset = datasetOf quads
              let given = runQuery dataset "SELECT ?s ?p ?o WHERE { ?s ?p ?o }" |> ok "the query"
              let before = formatResult given
              laterWrite dataset
              let again = runQuery dataset "SELECT ?s ?p ?o WHERE { ?s ?p ?o }" |> ok "the query"

              ((formatResult given = before) |> Prop.label "the result given is unchanged")
              .&. ((formatResult again = [ "o=<" + ns + "later>, p=<" + ns + "p>, s=<" + ns + "later>" ]) |> Prop.label "a new query sees the write")
              |> Prop.classify true (Datasets.Classes.sizeBand quads))

          testCase "a plan built beside a writer that flips its condition reads all of a flip or none of it"
          <| fun () ->
              let wrong, built, flipped = runPlansBesideFlips ()
              Expect.isGreaterThanOrEqual flipped flipsWanted "The writer flipped the condition too few times for the test to show anything."

              match wrong with
              | [] -> ()
              | _ -> failtestf "%d things went wrong in %d plans beside %d flips, the first of them:\n%s" (List.length wrong) built flipped (wrong |> List.distinct |> List.truncate 5 |> String.concat "\n")

          testCase "a write runs to its end while a plan waits between its copy and its build, and the plan reads the facts from before the write"
          <| fun () ->
              match writeBesidePausedPlan () with
              | [] -> ()
              | wrong -> failtestf "%s" (String.concat "\n" wrong)

          testCase "a plan beside a writer that rebinds its contract reads its scheme at the position it resolved it at"
          <| fun () ->
              let wrong, built, rebound = runPlansBesideRebinds ()
              Expect.isGreaterThanOrEqual rebound rebindsWanted "The writer rebound the contract too few times for the test to show anything."

              match wrong with
              | [] -> ()
              | _ -> failtestf "%d things went wrong in %d plans beside %d rebinds, the first of them:\n%s" (List.length wrong) built rebound (wrong |> List.distinct |> List.truncate 5 |> String.concat "\n")

          testCase "plans built beside two writers never raise and never see part of a write"
          <| fun () ->
              match runPlansBesideWriters () with
              | [] -> ()
              | wrong -> failtestf "%d things went wrong, the first of them:\n%s" (List.length wrong) (wrong |> List.distinct |> List.truncate 5 |> String.concat "\n")

          testCase "readers with no writer agree with one reader alone"
          <| fun () ->
              let dataset = seededDataset ()
              let alone = seedQueries |> List.map (answer dataset)
              Expect.isTrue (alone |> List.forall Result.isOk) (sprintf "A query failed alone: %A" alone)
              let differ = ConcurrentQueue<string>()

              let raised =
                  together
                      [ for _ in 1..8 ->
                            fun () ->
                                for _ in 1..40 do
                                    for text, expected in List.zip seedQueries alone do
                                        let got = answer dataset text

                                        if got <> expected then
                                            differ.Enqueue(sprintf "%s gave %A where alone it gave %A" text got expected) ]

              Expect.isEmpty (raised |> List.map (fun error -> error.Message)) "A query raised an exception beside the others."
              Expect.isEmpty (List.ofSeq differ |> List.truncate 3) "A query beside the others gave another answer than alone."

          testCase "two writers and three readers on one dataset see no part of a write, and lose none"
          <| fun () ->
              match runWritersAndReaders () with
              | [] -> ()
              | wrong -> failtestf "%d things went wrong, the first of them:\n%s" (List.length wrong) (wrong |> List.distinct |> List.truncate 5 |> String.concat "\n") ]
