// SPDX-License-Identifier: MPL-2.0
/// What the store promises when its entry points are called on one dataset from several threads (OB-3b, and OB-KDR-006's addendum of 2026-12-06, accepted for the time being). A result already given is not changed by a later write, readers with no writer agree with one reader alone, a write excludes readers, so no reader and no plan built through the eligibility reader sees part of a write, a write waits for a reader in progress, and a call that would take the lock again inside the eligibility reader's function fails at once.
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

let private byReader (dataset: Dataset) : string option =
    EligibilityReader.withReader dataset (fun reader ->
        let at (term: Term) = EligibilityReader.toEligibility term

        let seen =
            [ for s in 1..slots ->
                  match reader.Objects(at (iri (sprintf "slot/%d" s)), at (iri "generation")) with
                  | [ Obrys.Eligibility.Literal(lexical, None, Some _) ] ->
                      match Int32.TryParse lexical with
                      | true, value -> Some value
                      | _ -> None
                  | _ -> None ]

        // A batch the writer has not reached has no members, and one it has reached has all of them.
        let reached =
            [ for b in 1..batches ->
                  let n = reader.Objects(at (iri (sprintf "batch/%d" b)), at (iri "member")) |> List.length
                  sprintf "batch %d" b, (if n = 0 then members else n) ]

        checkGenerations seen |> Option.orElse (checkMembers reached))
    |> Result.defaultWith Some

/// The four readers, each by an entry point the store offers. Each gives what it found wrong.
let private readers: (string * (Dataset -> string option)) list =
    [ "runQuery for the generations", generationsByQuery
      "runQuery for the members", membersByQuery
      "quads", byQuads
      "the eligibility reader", byReader ]

let private seeded () : Dataset =
    let dataset = Dataset()
    ok "the seed" (addTriples dataset None [ for s in 1..slots -> { Subject = iri (sprintf "slot/%d" s); Predicate = iri "generation"; Object = integer 0 } ])
    dataset

/// Two writers, one by SPARQL update and one by the graph API, and the four readers, all on one dataset. Gives what went wrong.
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

let private placed: Arbitrary<(string option * Triple) list> =
    let term = Gen.elements [ "a"; "b"; "c" ] |> Gen.map iri
    let graph = Gen.elements [ None; Some(ns + "g1") ]

    gen {
        let! subject = term
        let! predicate = Gen.elements [ "p"; "q" ] |> Gen.map iri
        let! object = Gen.oneof [ term; Gen.elements [ "x"; "y" ] |> Gen.map (fun text -> Literal(text, None, None)) ]
        return { Subject = subject; Predicate = predicate; Object = object }
    }
    |> Gen.zip graph
    |> Gen.listOf
    |> Arb.fromGen

let private datasetOf (triples: (string option * Triple) list) : Dataset =
    let dataset = Dataset()

    for graph, group in triples |> List.groupBy fst do
        ok "the generated triples" (addTriples dataset graph (group |> List.map snd))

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
    let dataset = Dataset()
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
    let offered: Obrys.Eligibility.Fact = { Subject = EligibilityReader.toEligibility (iri "question"); Property = EligibilityReader.toEligibility (iri "offers"); Value = EligibilityReader.toEligibility (iri concept) }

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

/// Two writers, one toggling by SPARQL update and one adding by the graph API, and four threads building plans through the eligibility reader, all on one dataset. Gives what went wrong.
let private runPlansBesideWriters () : string list =
    let dataset = planned ()
    let wrong = ConcurrentQueue<string>()
    let writing = ref 2
    let condition = EligibilityReader.toEligibility (iri "condition")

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
                match EligibilityReader.withReader dataset (fun reader -> Obrys.Eligibility.Evaluation.plan reader march condition) with
                | Ok(Ok plan) ->
                    match checkPlan plan with
                    | Some problem -> wrong.Enqueue(sprintf "a plan saw part of a write: %s" problem)
                    | None -> ()
                | Ok(Error refusal) -> wrong.Enqueue(sprintf "a plan was refused: %A" refusal)
                | Error reason -> wrong.Enqueue(sprintf "the reader failed: %s" reason)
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
        match EligibilityReader.withReader dataset (fun reader -> Obrys.Eligibility.Evaluation.plan reader march condition) with
        | Ok(Ok plan) ->
            // An even number of toggles leaves the toggled concepts beneath the required one, and every batch is in.
            let kinds = [ for t in 1..toggled -> decisionKind plan (sprintf "toggled/%d" t) ] @ [ for b in 1..additions do for m in 1..added -> decisionKind plan (sprintf "added/%d/%d" b m) ]

            match List.distinct kinds with
            | [ "Permitted" ] -> []
            | other -> [ sprintf "the plan after every write decides %A, where Permitted alone holds" other ]
        | other -> [ sprintf "the plan after every write gave %A" other ]

    (raised |> List.map (fun error -> sprintf "a call raised %s: %s" (error.GetType().FullName) error.Message))
    @ List.ofSeq wrong
    @ final

[<Tests>]
let tests =
    testList
        "Entry points called together"
        [ testPropertyWithConfig enginePropertyConfig "a query's result is not changed by a later write"
          <| Prop.forAll placed (fun triples ->
              let dataset = datasetOf triples
              let given = runQuery dataset "SELECT ?s ?p ?o WHERE { ?s ?p ?o }" |> ok "the query"
              let before = formatResult given
              laterWrite dataset
              let again = runQuery dataset "SELECT ?s ?p ?o WHERE { ?s ?p ?o }" |> ok "the query"

              ((formatResult given = before) |> Prop.label "the result given is unchanged")
              .&. ((formatResult again = [ "o=<" + ns + "later>, p=<" + ns + "p>, s=<" + ns + "later>" ]) |> Prop.label "a new query sees the write"))

          testPropertyWithConfig enginePropertyConfig "what the eligibility reader gave is not changed by a later write"
          <| Prop.forAll placed (fun triples ->
              let dataset = datasetOf triples
              let copy = CopyingReader.copy dataset |> ok "the copy"
              let terms = triples |> List.collect (fun (_, t) -> [ t.Subject; t.Predicate; t.Object ]) |> List.distinct |> List.map EligibilityReader.toEligibility
              let ask (reader: Obrys.Eligibility.IGraphReader) = [ for a in terms do for b in terms -> reader.Objects(a, b), reader.Subjects(a, b) ]
              let given = EligibilityReader.withReader dataset ask |> ok "the reader"
              laterWrite dataset

              let later = EligibilityReader.toEligibility (iri "later")
              let p = EligibilityReader.toEligibility (iri "p")
              let fresh = EligibilityReader.withReader dataset (fun reader -> reader.Objects(later, p)) |> ok "a new reader"

              ((given = ask copy) |> Prop.label "the answers given are those of a copy made before the write")
              .&. ((fresh = [ later ]) |> Prop.label "a new reader sees the write"))

          testCase "a call of another entry point inside the reader's function fails at once, and leaves the dataset usable"
          <| fun () ->
              let dataset = seeded ()

              let calls: (string * (Dataset -> unit)) list =
                  [ "quads", (fun inner -> quads inner |> ignore)
                    "runQuery", (fun inner -> runQuery inner generations |> ignore)
                    "runUpdate", (fun inner -> runUpdate inner nextGeneration |> ignore)
                    "addTriples", (fun inner -> addTriples inner None (batch 1) |> ignore)
                    "loadTurtle", (fun inner -> loadTurtle inner None "<https://example.org/obrys/concurrency/s> <https://example.org/obrys/concurrency/p> 1 ." |> ignore)
                    "withReader", (fun inner -> EligibilityReader.withReader inner ignore |> ignore) ]

              for name, call in calls do
                  match together [ fun () -> EligibilityReader.withReader dataset (fun _ -> call dataset) |> ignore ] with
                  | [ :? LockRecursionException ] -> ()
                  | other -> failtestf "%s inside the reader's function gave %A, where LockRecursionException at once holds" name other

              let after =
                  together
                      [ fun () ->
                            ok "a write after" (runUpdate dataset nextGeneration)
                            ok "a read after" (EligibilityReader.withReader dataset ignore) ]

              Expect.isEmpty after "A write or a read after the failed calls raised."
              Expect.equal (generationsByQuery dataset) None "The slots do not share one generation after the write."

          testCase "a write waits for a reader in progress, which sees none of it"
          <| fun () ->
              let dataset = seeded ()
              let entered = new ManualResetEventSlim(false)
              let started = new ManualResetEventSlim(false)
              let release = new ManualResetEventSlim(false)
              let written = ref false
              let writtenWhileHeld = ref true
              let seen = ref ([], [])
              let first = EligibilityReader.toEligibility (iri "batch/1")
              let memberOf = EligibilityReader.toEligibility (iri "member")

              let raised =
                  together
                      [ fun () ->
                            seen.Value <-
                                EligibilityReader.withReader dataset (fun reader ->
                                    let before = reader.Objects(first, memberOf)
                                    entered.Set()
                                    release.Wait bound |> ignore
                                    before, reader.Objects(first, memberOf))
                                |> ok "the reader"
                        fun () ->
                            entered.Wait bound |> ignore
                            started.Set()
                            ok "the write" (addTriples dataset None (batch 1))
                            Volatile.Write(&written.contents, true)
                        fun () ->
                            // The writer is given a quarter of a second to finish while the reader holds the lock. It cannot finish, whatever the time, while the lock holds.
                            started.Wait bound |> ignore
                            Thread.Sleep 250
                            writtenWhileHeld.Value <- Volatile.Read(&written.contents)
                            release.Set() ]

              Expect.isEmpty raised "A thread raised."
              Expect.isFalse writtenWhileHeld.Value "The write finished while a reader held the dataset."
              Expect.equal seen.Value ([], []) "The reader saw part or all of the write while it held the dataset."
              Expect.isTrue written.Value "The write did not finish after the reader ended."
              Expect.equal (EligibilityReader.withReader dataset (fun reader -> reader.Objects(first, memberOf) |> List.length)) (Ok members) "A new reader does not see the whole write."

          testCase "plans built through the reader beside two writers never raise and never see part of a write"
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

          testCase "two writers and four readers on one dataset see no part of a write, and lose none"
          <| fun () ->
              match runWritersAndReaders () with
              | [] -> ()
              | wrong -> failtestf "%d things went wrong, the first of them:\n%s" (List.length wrong) (wrong |> List.distinct |> List.truncate 5 |> String.concat "\n") ]
