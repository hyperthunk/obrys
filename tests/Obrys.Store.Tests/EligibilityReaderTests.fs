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

let private snapshotOf (dataset: Dataset) : IGraphReader =
    match EligibilityReader.snapshot dataset with
    | Ok reader -> reader
    | Error reason -> failtestf "The dataset could not be read: %s" reason

/// One reader over the fixtures, shared by the examples. It is a snapshot, so no test can change it.
let private fixtures: Lazy<IGraphReader> = lazy (snapshotOf (EligibilityFixtures.load ()))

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
        match decideAsset fixtures.Value march condition property asset with
        | Ok decision -> Expect.equal (kind decision) wanted (sprintf "%s for %s" condition asset)
        | Error refusal -> failtestf "%s was refused: %A" condition refusal

/// The scheme a decision for tech:shared rests on, read from its evidence.
let private schemeFor (scopes: string list) (at: DateTimeOffset) (condition: string) : Result<string, Refusal> =
    let offered = [ { Subject = ex "question"; Property = ex "offers"; Value = technology "shared" } ]

    Evaluation.evaluate fixtures.Value { At = at; Scopes = scopes |> List.map ex |> Set.ofList } (ex condition) offered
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
              let reader = snapshotOf (datasetOf placed)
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

              (objectsAgree |> Prop.label "objects") .&. (subjectsAgree |> Prop.label "subjects") .&. (once |> Prop.label "each once"))

          testCase "a term converts to eligibility's terms and back unchanged"
          <| fun () ->
              for term in
                  [ SparqlEngine.Iri "https://example.org/a"
                    SparqlEngine.Literal("x", None, None)
                    SparqlEngine.Literal("x", Some "en", None)
                    SparqlEngine.Literal("1", None, Some "http://www.w3.org/2001/XMLSchema#integer")
                    SparqlEngine.Blank "b0" ] do
                  Expect.equal (EligibilityReader.toStore (EligibilityReader.toEligibility term)) term (sprintf "%A" term)

          testCase "a snapshot does not see a change made after it"
          <| fun () ->
              let dataset = EligibilityFixtures.load ()
              let reader = snapshotOf dataset
              let before = reader.Objects(ex "asset-open", ex "runsOn")

              match runUpdate dataset "INSERT DATA { <https://example.org/obrys/fixture/asset-open> <https://example.org/obrys/fixture/runsOn> <https://example.org/obrys/technology/document-database> }" with
              | Ok() -> ()
              | Error failure -> failtestf "The update was refused: %A" failure

              Expect.equal (reader.Objects(ex "asset-open", ex "runsOn")) before "The snapshot saw the change."
              Expect.equal ((snapshotOf dataset).Objects(ex "asset-open", ex "runsOn") |> List.length) 2 "A new snapshot does not see the change, so the check read nothing."

          testCase "a fact stated in two graphs is read once"
          <| fun () ->
              Expect.equal (fixtures.Value.Objects(technology "open-relational", Obrys.Eligibility.Iri "http://www.w3.org/2004/02/skos/core#broader")) [ technology "relational-database" ] "The deployment's graph restates a link of the vocabulary's."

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
                        Evaluation.plan fixtures.Value march (ex condition) |> Result.map Evaluation.warnings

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
                        (Evaluation.plan fixtures.Value march (ex "cyclic-hierarchical") |> Result.map ignore)
                        (Error(Cycle(scheme, broader, member' "c0")))
                        "The hierarchical condition walks the cycle, and c0 is the first member on it."

                    Expect.equal
                        (decideAsset fixtures.Value march "cyclic-hierarchical" "cyclicAs" "cyclic-on-cycle")
                        (Error(Cycle(scheme, broader, member' "c0")))
                        "A decision is refused with the plan."

                    for condition in [ "cyclic-exact"; "cyclic-set" ] do
                        Expect.equal
                            (Evaluation.plan fixtures.Value march (ex condition) |> Result.map Evaluation.warnings)
                            (Ok [ CycleAmongMembers(scheme, broader, member' "c0") ])
                            (sprintf "%s warns of the cycle, and of nothing else." condition)

                        expectKind condition "cyclicAs" [ "cyclic-on-cycle", "Permitted"; "cyclic-excluded", "Denied"; "cyclic-outside", "Undetermined OutsideScheme" ]

                testCase "a scheme of the fixtures with no cycle carries no cycle warning"
                <| fun () ->
                    for condition in [ "relational"; "not-unsupported"; "cloud-hosted" ] do
                        let cycles =
                            Evaluation.plan fixtures.Value march (ex condition)
                            |> Result.map (Evaluation.warnings >> List.filter (fun warning -> match warning with CycleAmongMembers _ -> true | IgnoredLink _ -> false))

                        Expect.equal cycles (Ok []) condition

                testCase "a decision names the facts it read, from several graphs"
                <| fun () ->
                    match decideAsset fixtures.Value march "relational" "runsOn" "asset-in-house" with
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
