// SPDX-License-Identifier: MPL-2.0
/// The plans the store builds for eligibility (OB-KDR-007, decisions 2 and 3), against the copying oracle over generated datasets, and decisions over the hand-written fixtures.
module Obrys.Store.Tests.EligibilityReaderTests

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Eligibility
open Obrys.Store
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Generators

let private fixture = "https://example.org/obrys/fixture/"
let private tech = "https://example.org/obrys/technology/"
let private ex (local: string) : Obrys.Eligibility.Term = Obrys.Eligibility.Iri(fixture + local)
let private technology (local: string) : Obrys.Eligibility.Term = Obrys.Eligibility.Iri(tech + local)

/// The plan the store builds for a condition, failing the test on a fault of the store.
let private planOn (dataset: Dataset) (context: ResolutionContext) (condition: Obrys.Eligibility.Term) : Result<Plan, Refusal> =
    match eligibilityPlan dataset context condition with
    | Ok plan -> Ok plan
    | Error(EligibilityRefused refusal) -> Error refusal
    | Error(StoreFault reason) -> failtestf "The dataset could not be read: %s" reason
    | Error(StoreRefused reason) -> failtestf "The store refused to plan: %s" reason
    | Error(ImportInPlaceOpen graph) -> failtestf "The store refused to plan while an import in place is open on %s" graph

/// One dataset of the fixtures, shared by the examples. No test writes to it.
let private fixtures: Lazy<Dataset> = lazy (EligibilityFixtures.load ())

/// A copy of the fixtures, from which a test reads the candidates an asset offers.
let private fixtureCopy: Lazy<IGraphReader> =
    lazy
        (match CopyingReader.copy fixtures.Value with
         | Ok reader -> reader
         | Error reason -> failwithf "The copy could not be made: %s" reason)

let private march: ResolutionContext = { At = DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero); Scopes = Set.empty }

/// The kind of a decision and its reason, with its evidence left out.
let private kind (decision: Decision) : string =
    match decision with
    | Permitted _ -> "Permitted"
    | Denied _ -> "Denied"
    | Undetermined(reason, _) -> "Undetermined " + string reason

/// The decision for an asset, whose candidates are the values of one property on it, from the plan the store builds over the fixtures.
let private decideAsset (context: ResolutionContext) (condition: string) (property: string) (asset: string) : Result<Decision, Refusal> =
    let candidates = fixtureCopy.Value.Objects(ex asset, ex property) |> List.map (fun value -> { Subject = ex asset; Property = ex property; Value = value })
    planOn fixtures.Value context (ex condition) |> Result.map (fun plan -> Evaluation.decide plan candidates)

let private expectKind (condition: string) (property: string) (expected: (string * string) list) =
    for asset, wanted in expected do
        match decideAsset march condition property asset with
        | Ok decision -> Expect.equal (kind decision) wanted (sprintf "%s for %s" condition asset)
        | Error refusal -> failtestf "%s was refused: %A" condition refusal

/// The scheme a decision for tech:shared rests on, read from its evidence.
let private schemeFor (scopes: string list) (at: DateTimeOffset) (condition: string) : Result<string, Refusal> =
    let offered = [ { Subject = ex "question"; Property = ex "offers"; Value = technology "shared" } ]

    planOn fixtures.Value { At = at; Scopes = scopes |> List.map ex |> Set.ofList } (ex condition)
    |> Result.map (fun plan -> Evaluation.decide plan offered)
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

/// The plan the copying oracle gives for the generated condition.
let private oraclePlan (dataset: Dataset) (context: ResolutionContext) : Result<Plan, Refusal> =
    match CopyingReader.copy dataset with
    | Ok reader -> Evaluation.plan reader context (SparqlEngine.toEligibility EligibilityFixtures.generatedCondition)
    | Error reason -> failtestf "The copy could not be made: %s" reason

let private generatedContexts: ResolutionContext list =
    [ { At = DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero); Scopes = Set.empty }
      { At = DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero); Scopes = Set.singleton (SparqlEngine.toEligibility EligibilityFixtures.generatedScope) } ]

[<Tests>]
let tests =
    testList
        "The store's plans for eligibility"
        [ testPropertyWithConfig enginePropertyConfig "the plan the store builds is the plan over a copy of every quad, for every kind of term, spelling and graph, and is built from its own copy outside the lock whenever it reads a scheme"
          <| Prop.forAll (Arb.fromGen EligibilityFixtures.eligibilityShaped) (fun placed ->
              let dataset = EligibilityFixtures.datasetOf placed
              let seam = EligibilityFixtures.countingSeam dataset

              generatedContexts
              |> List.map (fun context ->
                  let built = planOn dataset context (SparqlEngine.toEligibility EligibilityFixtures.generatedCondition)
                  let expected = oraclePlan dataset context
                  built = expected |> Prop.label (sprintf "At %O the store gave %A where the copy gives %A" context.At built expected))
              |> List.reduce (.&.)
              |> (.&.) ((seam.Rebuilt = 0) |> Prop.label (sprintf "%d plans asked their copy for a fact it does not hold and were built again under the lock" seam.Rebuilt))
              |> (.&.) ((seam.FromCopy + seam.WithinHold = List.length generatedContexts) |> Prop.label (sprintf "the seam counted %d plans from a copy and %d within the hold" seam.FromCopy seam.WithinHold))
              |> Prop.classify (generatedContexts |> List.exists (fun context -> Result.isOk (oraclePlan dataset context))) "a plan built"
              |> Prop.classify (seam.FromCopy > 0) "a plan from a copy")

          testCase "a plan that walks a relation its condition names is built from a copy that holds that relation's links"
          <| fun () ->
              let named = "https://example.org/obrys/named/"
              let at (local: string) = Terms.Iri(named + local)
              let skos = "http://www.w3.org/2004/02/skos/core#"
              let elg = "https://www.nebularis.org/neuro-semantic/lattice/eligibility#"
              let fact (s: Terms.Term) (p: string) (o: Terms.Term) : Terms.Triple = { Subject = s; Predicate = Terms.Iri p; Object = o }
              let dataset = Dataset.Create()

              match
                  addTriples
                      dataset
                      None
                      [ fact (at "kind") "http://www.w3.org/2000/01/rdf-schema#subPropertyOf" (Terms.Iri(skos + "broader"))
                        fact (at "top") (skos + "inScheme") (at "scheme")
                        fact (at "low") (skos + "inScheme") (at "scheme")
                        fact (at "low") (named + "kind") (at "top")
                        fact (at "contract") "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#boundScheme" (at "scheme")
                        fact (at "condition") (elg + "matchStrategy") (Terms.Iri(elg + "HierarchicalMatch"))
                        fact (at "condition") (elg + "hierarchyRelation") (at "kind")
                        fact (at "condition") (elg + "constrainedByContract") (at "contract")
                        fact (at "condition") (elg + "requiredConcept") (at "top") ]
              with
              | Ok() -> ()
              | Error reason -> failtestf "The triples were refused: %s" reason

              let seam = EligibilityFixtures.countingSeam dataset
              let offered = [ { Subject = toEligibility (at "question"); Property = toEligibility (at "offers"); Value = toEligibility (at "low") } ]

              match planOn dataset march (toEligibility (at "condition")) with
              | Ok plan -> Expect.equal (kind (Evaluation.decide plan offered)) "Permitted" "low is beneath top by the named relation."
              | Error refusal -> failtestf "The plan was refused: %A" refusal

              Expect.equal (seam.FromCopy, seam.Rebuilt, seam.WithinHold) (1, 0, 0) "The plan was built from its copy, and asked it for nothing it did not hold."

          testCase "a term converts to eligibility's terms and back unchanged"
          <| fun () ->
              for term in
                  [ Terms.Iri "https://example.org/a"
                    Terms.Literal("x", None, None)
                    Terms.Literal("x", Some "en", None)
                    Terms.Literal("1", None, Some "http://www.w3.org/2001/XMLSchema#integer")
                    Terms.Blank "b0" ] do
                  Expect.equal (SparqlEngine.toStore (SparqlEngine.toEligibility term)) term (sprintf "%A" term)

          testCase "a plan given does not change after a write, and a new plan sees the write"
          <| fun () ->
              let dataset = EligibilityFixtures.load ()
              let open' = [ { Subject = ex "asset-open"; Property = ex "runsOn"; Value = technology "open-relational" } ]
              let before = planOn dataset march (ex "open-relational-exactly")

              match runUpdate dataset "DELETE DATA { <https://example.org/obrys/fixture/open-relational-exactly> <https://www.nebularis.org/neuro-semantic/lattice/eligibility#requiredConcept> <https://example.org/obrys/technology/open-relational> } ; INSERT DATA { <https://example.org/obrys/fixture/open-relational-exactly> <https://www.nebularis.org/neuro-semantic/lattice/eligibility#requiredConcept> <https://example.org/obrys/technology/document-database> }" with
              | Ok() -> ()
              | Error failure -> failtestf "The update was refused: %A" failure

              let after = planOn dataset march (ex "open-relational-exactly")
              Expect.equal (before |> Result.map (fun plan -> Evaluation.decide plan open' |> kind)) (Ok "Permitted") "The plan given before the write."
              Expect.equal (after |> Result.map (fun plan -> Evaluation.decide plan open' |> kind)) (Ok "Denied") "A new plan sees the write."

          testCase "a fact stated in two graphs is read once"
          <| fun () ->
              match decideAsset march "relational" "runsOn" "asset-in-house" with
              | Ok(Permitted evidence) ->
                  let link = { Subject = technology "open-relational"; Property = Obrys.Eligibility.Iri "http://www.w3.org/2004/02/skos/core#broader"; Value = technology "relational-database" }
                  Expect.equal (evidence |> List.filter ((=) link) |> List.length) 1 "The deployment's graph restates a link of the vocabulary's, and the evidence names it once."
              | other -> failtestf "Expected Permitted, got %A" other

          testCase "Turtle the parser refuses adds nothing"
          <| fun () ->
              let dataset = Dataset.Create()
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
                        planOn fixtures.Value march (ex condition) |> Result.map Evaluation.warnings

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
                        (planOn fixtures.Value march (ex "cyclic-hierarchical") |> Result.map ignore)
                        (Error(Cycle(scheme, broader, member' "c0")))
                        "The hierarchical condition walks the cycle, and c0 is the first member on it."

                    Expect.equal
                        (decideAsset march "cyclic-hierarchical" "cyclicAs" "cyclic-on-cycle")
                        (Error(Cycle(scheme, broader, member' "c0")))
                        "A decision is refused with the plan."

                    for condition in [ "cyclic-exact"; "cyclic-set" ] do
                        Expect.equal
                            (planOn fixtures.Value march (ex condition) |> Result.map Evaluation.warnings)
                            (Ok [ CycleAmongMembers(scheme, broader, member' "c0") ])
                            (sprintf "%s warns of the cycle, and of nothing else." condition)

                        expectKind condition "cyclicAs" [ "cyclic-on-cycle", "Permitted"; "cyclic-excluded", "Denied"; "cyclic-outside", "Undetermined OutsideScheme" ]

                testCase "a scheme of the fixtures with no cycle carries no cycle warning"
                <| fun () ->
                    for condition in [ "relational"; "not-unsupported"; "cloud-hosted" ] do
                        let cycles =
                            planOn fixtures.Value march (ex condition)
                            |> Result.map (Evaluation.warnings >> List.filter (fun warning -> match warning with CycleAmongMembers _ -> true | IgnoredLink _ -> false))

                        Expect.equal cycles (Ok []) condition

                testCase "a decision names the facts it read, from several graphs"
                <| fun () ->
                    match decideAsset march "relational" "runsOn" "asset-in-house" with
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
