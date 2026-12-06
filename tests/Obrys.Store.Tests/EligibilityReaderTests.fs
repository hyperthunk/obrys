// SPDX-License-Identifier: MPL-2.0
/// The store's graph reader for eligibility (OB-KDR-007, decisions 2 and 3), and decisions over the hand-written fixtures read through it.
module Obrys.Store.Tests.EligibilityReaderTests

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Eligibility
open Obrys.Store
open Obrys.Store.SparqlEngine
open Obrys.Store.Tests.Generators

let private fixture = "https://example.org/obrys/fixture/"
let private tech = "https://example.org/obrys/technology/"
let private ex (local: string) : Obrys.Eligibility.Term = Obrys.Eligibility.Iri(fixture + local)
let private technology (local: string) : Obrys.Eligibility.Term = Obrys.Eligibility.Iri(tech + local)

/// What a function gives over a reader of the dataset, with the read lock held while it runs.
let private reading (dataset: Dataset) (use': IGraphReader -> 'a) : 'a =
    match EligibilityReader.withReader dataset use' with
    | Ok value -> value
    | Error reason -> failtestf "The dataset could not be read: %s" reason

/// One dataset of the fixtures, shared by the examples. No test writes to it.
let private fixtures: Lazy<Dataset> = lazy (EligibilityFixtures.load ())

/// What a function gives over a reader of the fixtures.
let private onFixtures (use': IGraphReader -> 'a) : 'a = reading fixtures.Value use'

let private march: ResolutionContext = { At = DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero); Scopes = Set.empty }

/// The kind of a decision and its reason, with its evidence left out.
let private kind (decision: Decision) : string =
    match decision with
    | Permitted _ -> "Permitted"
    | Denied _ -> "Denied"
    | Undetermined(reason, _) -> "Undetermined " + string reason

/// The decision for an asset, whose candidates are the values of one property on it.
let private decideAsset (reader: IGraphReader) (context: ResolutionContext) (condition: string) (property: string) (asset: string) : Result<Decision, Refusal> =
    let candidates = reader.Objects(ex asset, ex property) |> List.map (fun value -> { Subject = ex asset; Property = ex property; Value = value })
    Evaluation.evaluate reader context (ex condition) candidates

let private expectKind (condition: string) (property: string) (expected: (string * string) list) =
    for asset, wanted in expected do
        match onFixtures (fun reader -> decideAsset reader march condition property asset) with
        | Ok decision -> Expect.equal (kind decision) wanted (sprintf "%s for %s" condition asset)
        | Error refusal -> failtestf "%s was refused: %A" condition refusal

/// The scheme a decision for tech:shared rests on, read from its evidence.
let private schemeFor (scopes: string list) (at: DateTimeOffset) (condition: string) : Result<string, Refusal> =
    let offered = [ { Subject = ex "question"; Property = ex "offers"; Value = technology "shared" } ]

    onFixtures (fun reader -> Evaluation.evaluate reader { At = at; Scopes = scopes |> List.map ex |> Set.ofList } (ex condition) offered)
    |> Result.map (fun decision ->
        match decision with
        | Undetermined(reason, _) -> string reason
        | _ ->
            decision.Evidence
            |> List.tryPick (fun found ->
                match found.Property, found.Value with
                | Obrys.Eligibility.Iri "http://www.w3.org/2004/02/skos/core#inScheme", Obrys.Eligibility.Iri scheme -> Some(scheme.Substring tech.Length)
                | _ -> None)
            |> Option.defaultValue "no scheme")

let private on (month: int) (day: int) : DateTimeOffset = DateTimeOffset(2026, month, day, 0, 0, 0, TimeSpan.Zero)

// ---------------------------------------------------------------------------------------------- generated triples

let private termGen: Gen<SparqlEngine.Term> =
    Gen.frequency
        [ 6, Gen.elements [ "a"; "b"; "c"; "d" ] |> Gen.map (fun local -> SparqlEngine.Iri("https://example.org/obrys/generated/" + local))
          1, Gen.elements [ "x"; "y" ] |> Gen.map (fun text -> SparqlEngine.Literal(text, None, None))
          1, Gen.elements [ "x"; "y" ] |> Gen.map (fun text -> SparqlEngine.Literal(text, Some "en", None)) ]

let private predicateGen: Gen<SparqlEngine.Term> =
    Gen.elements [ "p"; "q" ] |> Gen.map (fun local -> SparqlEngine.Iri("https://example.org/obrys/generated/" + local))

let private subjectGen: Gen<SparqlEngine.Term> =
    Gen.elements [ "a"; "b"; "c"; "d" ] |> Gen.map (fun local -> SparqlEngine.Iri("https://example.org/obrys/generated/" + local))

/// Triples, each put in the default graph or one of two named ones, so one triple may sit in several.
let private placedTriples: Arbitrary<(string option * SparqlEngine.Triple) list> =
    let graph = Gen.elements [ None; Some "https://example.org/obrys/generated/g1"; Some "https://example.org/obrys/generated/g2" ]

    let triple =
        gen {
            let! subject = subjectGen
            let! predicate = predicateGen
            let! object = termGen
            return { Subject = subject; Predicate = predicate; Object = object }
        }

    Gen.listOf (Gen.zip graph triple) |> Arb.fromGen

let private generated = "https://example.org/obrys/generated/"
let private xsd = "http://www.w3.org/2001/XMLSchema#"

let private generatedPredicates: SparqlEngine.Term list = [ SparqlEngine.Iri(generated + "p"); SparqlEngine.Iri(generated + "q") ]

/// The subjects, with spellings of one IRI the engine may treat as equal where our terms do not, and blank nodes.
let private generatedSubjects: SparqlEngine.Term list =
    [ SparqlEngine.Iri(generated + "a")
      SparqlEngine.Iri(generated + "b")
      SparqlEngine.Iri "https://EXAMPLE.org/obrys/generated/a"
      SparqlEngine.Iri(generated + "%61")
      SparqlEngine.Blank "b1"
      SparqlEngine.Blank "b2" ]

/// Every kind of term a reader converts, with spellings that differ in our terms and may not in the engine's: a plain literal and the same text as xsd:string, language tags in two cases and with a region, an integer in two lexical forms, a decimal and a boolean.
let private everyKindOfTerm: SparqlEngine.Term list =
    generatedSubjects
    @ [ SparqlEngine.Literal("x", None, None)
        SparqlEngine.Literal("x", None, Some(xsd + "string"))
        SparqlEngine.Literal("y", None, None)
        SparqlEngine.Literal("x", Some "en", None)
        SparqlEngine.Literal("x", Some "EN", None)
        SparqlEngine.Literal("x", Some "en-GB", None)
        SparqlEngine.Literal("1", None, Some(xsd + "integer"))
        SparqlEngine.Literal("01", None, Some(xsd + "integer"))
        SparqlEngine.Literal("1.0", None, Some(xsd + "decimal"))
        SparqlEngine.Literal("true", None, Some(xsd + "boolean")) ]

/// Triples of every kind of term, each in the default graph or one of three named ones, so one triple may sit in several.
let private everyKindPlaced: Arbitrary<(string option * SparqlEngine.Triple) list> =
    let graph = Gen.elements [ None; Some(generated + "g1"); Some(generated + "g2"); Some(generated + "g3") ]

    gen {
        let! subject = Gen.elements generatedSubjects
        let! predicate = Gen.elements generatedPredicates
        let! object = Gen.elements everyKindOfTerm
        return { Subject = subject; Predicate = predicate; Object = object }
    }
    |> Gen.zip graph
    |> Gen.listOf
    |> Arb.fromGen

let private datasetOf (placed: (string option * SparqlEngine.Triple) list) : Dataset =
    let dataset = Dataset()

    for graph, triples in placed |> List.groupBy fst do
        match addTriples dataset graph (triples |> List.map snd) with
        | Ok() -> ()
        | Error reason -> failtestf "The triples were refused: %s" reason

    dataset

[<Tests>]
let tests =
    testList
        "The graph reader for eligibility"
        [ testPropertyWithConfig enginePropertyConfig "each lookup gives the union of every graph, each term once"
          <| Prop.forAll placedTriples (fun placed ->
              reading (datasetOf placed) (fun reader ->
                  let triples = placed |> List.map snd
                  let terms = triples |> List.collect (fun triple -> [ triple.Subject; triple.Predicate; triple.Object ]) |> List.distinct

                  let objectsAgree =
                      [ for subject in terms do
                            for predicate in terms do
                                let expected = triples |> List.filter (fun t -> t.Subject = subject && t.Predicate = predicate) |> List.map (fun t -> EligibilityReader.toEligibility t.Object) |> List.distinct |> List.sort
                                yield reader.Objects(EligibilityReader.toEligibility subject, EligibilityReader.toEligibility predicate) |> List.sort = expected ]
                      |> List.forall id

                  let subjectsAgree =
                      [ for predicate in terms do
                            for object in terms do
                                let expected = triples |> List.filter (fun t -> t.Predicate = predicate && t.Object = object) |> List.map (fun t -> EligibilityReader.toEligibility t.Subject) |> List.distinct |> List.sort
                                yield reader.Subjects(EligibilityReader.toEligibility predicate, EligibilityReader.toEligibility object) |> List.sort = expected ]
                      |> List.forall id

                  let once =
                      terms
                      |> List.forall (fun subject ->
                          terms
                          |> List.forall (fun predicate ->
                              let found = reader.Objects(EligibilityReader.toEligibility subject, EligibilityReader.toEligibility predicate)
                              List.length found = List.length (List.distinct found)))

                  (objectsAgree |> Prop.label "objects") .&. (subjectsAgree |> Prop.label "subjects") .&. (once |> Prop.label "each once")))

          testCase "a term converts to eligibility's terms and back unchanged"
          <| fun () ->
              for term in
                  [ SparqlEngine.Iri "https://example.org/a"
                    SparqlEngine.Literal("x", None, None)
                    SparqlEngine.Literal("x", Some "en", None)
                    SparqlEngine.Literal("1", None, Some "http://www.w3.org/2001/XMLSchema#integer")
                    SparqlEngine.Blank "b0" ] do
                  Expect.equal (EligibilityReader.toStore (EligibilityReader.toEligibility term)) term (sprintf "%A" term)

          testPropertyWithConfig enginePropertyConfig "each lookup agrees with a copy of every quad, for every kind of term and spelling"
          <| Prop.forAll everyKindPlaced (fun placed ->
              let dataset = datasetOf placed

              let oracle =
                  match CopyingReader.copy dataset with
                  | Ok reader -> reader
                  | Error reason -> failtestf "The copy could not be made: %s" reason

              let stored =
                  match quads dataset with
                  | Ok found -> found |> List.collect (fun quad -> [ quad.Triple.Subject; quad.Triple.Predicate; quad.Triple.Object ])
                  | Error reason -> failtestf "The quads could not be read: %s" reason

              let asked = stored @ everyKindOfTerm @ generatedPredicates |> List.distinct |> List.map EligibilityReader.toEligibility

              reading dataset (fun reader ->
                  let differ =
                      [ for first in asked do
                            for second in asked do
                                let objects, expectedObjects = reader.Objects(first, second), oracle.Objects(first, second)
                                let subjects, expectedSubjects = reader.Subjects(first, second), oracle.Subjects(first, second)

                                if objects <> expectedObjects then
                                    yield sprintf "Objects(%A, %A) gave %A where the copy gives %A" first second objects expectedObjects

                                if subjects <> expectedSubjects then
                                    yield sprintf "Subjects(%A, %A) gave %A where the copy gives %A" first second subjects expectedSubjects ]

                  List.isEmpty differ |> Prop.label (sprintf "%d lookups differ, the first of them %A" (List.length differ) (List.truncate 3 differ))))

          testCase "what a reader gave does not change after a write, a new reader sees the write, and a reader kept past its function fails"
          <| fun () ->
              let dataset = EligibilityFixtures.load ()
              let kept, before = reading dataset (fun reader -> reader, reader.Objects(ex "asset-open", ex "runsOn"))

              match runUpdate dataset "INSERT DATA { <https://example.org/obrys/fixture/asset-open> <https://example.org/obrys/fixture/runsOn> <https://example.org/obrys/technology/document-database> }" with
              | Ok() -> ()
              | Error failure -> failtestf "The update was refused: %A" failure

              Expect.equal before [ technology "open-relational" ] "The answer given before the write."
              Expect.equal (reading dataset (fun reader -> reader.Objects(ex "asset-open", ex "runsOn")) |> List.length) 2 "A new reader does not see the change, so the check read nothing."
              Expect.throwsT<InvalidOperationException> (fun () -> kept.Objects(ex "asset-open", ex "runsOn") |> ignore) "A reader kept past its function read the dataset without the lock."

          testCase "a fact stated in two graphs is read once"
          <| fun () ->
              Expect.equal (onFixtures (fun reader -> reader.Objects(technology "open-relational", Obrys.Eligibility.Iri "http://www.w3.org/2004/02/skos/core#broader"))) [ technology "relational-database" ] "The deployment's graph restates a link of the vocabulary's."

          testCase "Turtle the parser refuses adds nothing"
          <| fun () ->
              let dataset = Dataset()
              Expect.isError (loadTurtle dataset None "<https://example.org/a> <https://example.org/b> .") "Broken Turtle was accepted."
              Expect.equal (quads dataset |> Result.map List.length) (Ok 0) "Something was added."

          testList
              "Decisions over the fixtures"
              [ testCase "hierarchical match, with a required concept and an exclusion beneath it"
                <| fun () ->
                    expectKind
                        "relational"
                        "runsOn"
                        [ "asset-open", "Permitted"
                          "asset-in-house", "Permitted"
                          "asset-relational", "Undetermined AboveExclusion"
                          "asset-unsupported", "Denied"
                          "asset-unsupported-v1", "Denied"
                          "asset-document", "Denied"
                          "asset-database", "Denied"
                          "asset-queue", "Denied"
                          "asset-mainframe", "Undetermined OutsideScheme"
                          "asset-two", "Undetermined SeveralCandidates"
                          "asset-none", "Undetermined MissingCandidate" ]

                testCase "exact match"
                <| fun () ->
                    expectKind
                        "open-relational-exactly"
                        "runsOn"
                        [ "asset-open", "Permitted"; "asset-in-house", "Denied"; "asset-relational", "Denied"; "asset-mainframe", "Denied"; "asset-none", "Undetermined MissingCandidate" ]

                testCase "set membership"
                <| fun () -> expectKind "open-or-in-house" "runsOn" [ "asset-open", "Permitted"; "asset-in-house", "Permitted"; "asset-unsupported", "Denied" ]

                testCase "exclusions only"
                <| fun () ->
                    expectKind
                        "not-unsupported"
                        "runsOn"
                        [ "asset-document", "Permitted"
                          "asset-queue", "Permitted"
                          "asset-unsupported-v1", "Denied"
                          "asset-relational", "Undetermined AboveExclusion"
                          "asset-mainframe", "Undetermined OutsideScheme" ]

                testCase "negation"
                <| fun () -> expectKind "not-relational" "runsOn" [ "asset-open", "Denied"; "asset-document", "Permitted"; "asset-mainframe", "Undetermined OutsideScheme" ]

                testCase "a scheme with no link"
                <| fun () -> expectKind "cloud-hosted" "hostedAs" [ "asset-none", "Permitted"; "asset-hybrid", "Undetermined NoHierarchy" ]

                testCase "links with one end outside a scheme are ignored, and the plan lists those that touch its members"
                <| fun () ->
                    let broader (lower: string) (upper: string) =
                        { Subject = technology lower; Property = Obrys.Eligibility.Iri "http://www.w3.org/2004/02/skos/core#broader"; Value = technology upper }

                    let listed (condition: string) =
                        onFixtures (fun reader -> Evaluation.plan reader march (ex condition)) |> Result.map Evaluation.warnings

                    let ignored (links: Obrys.Eligibility.Fact list) = Ok(links |> List.map Obrys.Eligibility.IgnoredLink)

                    Expect.equal (listed "relational") (ignored [ broader "hybrid" "database"; broader "mainframe-file" "database"; broader "message-queue" "cloud" ]) "The technology types."
                    Expect.equal (listed "cloud-hosted") (ignored [ broader "hybrid" "database"; broader "message-queue" "cloud" ]) "The hosting models."
                    Expect.equal (listed "open-relational-exactly") (Ok []) "Exact match with a required concept reads no scheme."

                testCase "a cycle among a scheme's members refuses a hierarchical condition and is a warning for an exact and a set condition"
                <| fun () ->
                    let cycle = "https://example.org/obrys/cycle/"
                    let member' (local: string) : Obrys.Eligibility.Term = Obrys.Eligibility.Iri(cycle + local)
                    let broader = Obrys.Eligibility.Iri "http://www.w3.org/2004/02/skos/core#broader"
                    let scheme = member' "cyclic-types"

                    Expect.equal
                        (onFixtures (fun reader -> Evaluation.plan reader march (ex "cyclic-hierarchical")) |> Result.map ignore)
                        (Error(Cycle(scheme, broader, member' "c0")))
                        "The hierarchical condition walks the cycle, and c0 is the first member on it."

                    Expect.equal
                        (onFixtures (fun reader -> decideAsset reader march "cyclic-hierarchical" "cyclicAs" "cyclic-on-cycle"))
                        (Error(Cycle(scheme, broader, member' "c0")))
                        "A decision is refused with the plan."

                    for condition in [ "cyclic-exact"; "cyclic-set" ] do
                        Expect.equal
                            (onFixtures (fun reader -> Evaluation.plan reader march (ex condition)) |> Result.map Evaluation.warnings)
                            (Ok [ CycleAmongMembers(scheme, broader, member' "c0") ])
                            (sprintf "%s warns of the cycle, and of nothing else." condition)

                        expectKind condition "cyclicAs" [ "cyclic-on-cycle", "Permitted"; "cyclic-excluded", "Denied"; "cyclic-outside", "Undetermined OutsideScheme" ]

                testCase "a scheme of the fixtures with no cycle carries no cycle warning"
                <| fun () ->
                    for condition in [ "relational"; "not-unsupported"; "cloud-hosted" ] do
                        let cycles =
                            onFixtures (fun reader -> Evaluation.plan reader march (ex condition))
                            |> Result.map (Evaluation.warnings >> List.filter (fun warning -> match warning with CycleAmongMembers _ -> true | IgnoredLink _ -> false))

                        Expect.equal cycles (Ok []) condition

                testCase "a decision names the facts it read, from several graphs"
                <| fun () ->
                    match onFixtures (fun reader -> decideAsset reader march "relational" "runsOn" "asset-in-house") with
                    | Ok(Permitted evidence) ->
                        let fact (s: Obrys.Eligibility.Term) (p: string) (o: Obrys.Eligibility.Term) = { Subject = s; Property = Obrys.Eligibility.Iri p; Value = o }
                        let skos = "http://www.w3.org/2004/02/skos/core#"

                        Expect.containsAll
                            evidence
                            [ fact (ex "asset-in-house") (fixture + "runsOn") (technology "in-house-relational")
                              fact (technology "in-house-relational") (skos + "inScheme") (technology "technology-types")
                              fact (technology "in-house-relational") (skos + "broader") (technology "open-relational")
                              fact (technology "open-relational") (skos + "broader") (technology "relational-database")
                              fact (ex "relational") "https://www.nebularis.org/neuro-semantic/lattice/eligibility#requiredConcept" (technology "relational-database")
                              fact (ex "technology-contract") "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#boundScheme" (technology "technology-types") ]
                            "The evidence."
                    | other -> failtestf "Expected Permitted, got %A" other ]

          testList
              "Binding resolution over the fixtures"
              [ testCase "the binding whose scopes are a strict superset wins"
                <| fun () ->
                    Expect.equal (schemeFor [ "emea"; "uk" ] (on 3 1) "regional") (Ok "scheme-b") "EMEA and the UK."
                    Expect.equal (schemeFor [ "emea" ] (on 3 1) "regional") (Ok "scheme-a") "EMEA alone."

                testCase "a binding outside its time does not apply"
                <| fun () -> Expect.equal (schemeFor [ "emea"; "uk" ] (on 5 1) "regional") (Ok "scheme-a") "The UK binding ended at the start of May."

                testCase "two applicable bindings with the same scopes are a conflict"
                <| fun () ->
                    Expect.equal
                        (schemeFor [ "emea" ] (on 7 1) "regional")
                        (Error(ConflictingBindings(ex "regional-contract", [ ex "binding-emea"; ex "binding-emea-later" ])))
                        "From June two EMEA bindings apply."

                testCase "a closed binding does not apply after its closure, and the bound scheme is the fallback"
                <| fun () ->
                    Expect.equal (schemeFor [ "apac" ] (on 3 1) "regional") (Ok "scheme-a") "Before the closure."
                    Expect.equal (schemeFor [ "apac" ] (on 4 1) "regional") (Ok "scheme-fallback") "At the closure."
                    Expect.equal (schemeFor [] (on 3 1) "regional") (Ok "scheme-fallback") "No scope."

                testCase "no applicable binding and no bound scheme is NoApplicableBinding"
                <| fun () -> Expect.equal (schemeFor [] (on 3 1) "unbound") (Ok "NoApplicableBinding") "The one binding starts in 2030." ] ]
