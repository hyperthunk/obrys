// SPDX-License-Identifier: MPL-2.0
/// The evaluator against the model (OB-KDR-005, decision 2), and what every decision's evidence must be.
module Obrys.Eligibility.Tests.ModelTests

open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Eligibility
open Obrys.Eligibility.Tests.Model
open Obrys.Eligibility.Tests.Generators

/// Evaluates the values a question offers against a case's graph.
let evaluateCase (case: Case) (values: string list) : Result<Decision, Refusal> =
    Evaluation.evaluate (reader (graphOf case)) context condition (candidateFacts values)

/// Every question a case poses, with the model's outcome and the evaluator's decision.
let private answers (case: Case) : (string list * Outcome * Result<Decision, Refusal>) list =
    questions case |> List.map (fun values -> values, decide case values, evaluateCase case values)

let private agrees (case: Case) : bool =
    answers case
    |> List.forall (fun (_, expected, found) ->
        match found with
        | Ok decision -> outcomeOf decision = expected
        | Error _ -> false)

[<Tests>]
let tests =
    testList
        "The evaluator against the model"
        [ testPropertyWithConfig propertyConfig "the evaluator agrees with the model on every question of every generated case"
          <| Prop.forAll shapedCaseArb (fun (shape, case) ->
              let disagreements =
                  answers case
                  |> List.filter (fun (_, expected, found) ->
                      match found with
                      | Ok decision -> outcomeOf decision <> expected
                      | Error _ -> true)

              List.isEmpty disagreements
              |> Prop.label (sprintf "%A" disagreements)
              |> Prop.classify true (sprintf "%A" shape)
              |> Prop.classify (case.Matching = ByHierarchy) "hierarchical"
              |> Prop.classify (List.isEmpty case.Required) "exclusions only"
              |> Prop.classify (not (List.isEmpty case.Stray)) "stray links"
              |> Prop.classify case.Negated "negated"
              |> Prop.classify case.Unresolved "unresolved")

          testPropertyWithConfig propertyConfig "every fact a decision names is in the graph it read or offered by the question"
          <| Prop.forAll caseArb (fun case ->
              let graph = graphOf case |> Set.ofList

              questions case
              |> List.forall (fun values ->
                  let offered = candidateFacts values |> Set.ofList

                  match evaluateCase case values with
                  | Ok decision -> decision.Evidence |> List.forall (fun found -> graph.Contains found || offered.Contains found)
                  | Error _ -> false))

          testPropertyWithConfig propertyConfig "a decision names the candidates it read, and for no candidate names nothing but the condition's negation"
          <| Prop.forAll caseArb (fun case ->
              questions case
              |> List.forall (fun values ->
                  match evaluateCase case values with
                  | Ok(Undetermined(MissingCandidate, evidence)) -> evidence |> List.forall (fun found -> found.Subject = condition)
                  | Ok decision -> candidateFacts values |> List.forall (fun offered -> List.contains offered decision.Evidence)
                  | Error _ -> false))

          testPropertyWithConfig propertyConfig "the plan lists every link of its relation with one end in the scheme and the other outside it, and nothing else"
          <| Prop.forAll caseArb (fun case ->
              let listed =
                  match Evaluation.plan (reader (graphOf case)) context condition with
                  | Ok plan -> Evaluation.ignoredLinks plan = ignored case |> Prop.label (sprintf "%A" (Evaluation.ignoredLinks plan))
                  | Error refused -> false |> Prop.label (sprintf "%A" refused)

              listed |> Prop.classify (not (List.isEmpty (ignored case))) "links listed")

          // An example that documents L10 over a diamond, whose candidate reaches the required concept by one route and the excluded concept by the other.
          testCase "a diamond's candidate under both the required and the excluded concept is Denied"
          <| fun () ->
              let case =
                  { Members = [ "c0"; "c1"; "c2"; "c3" ]
                    Outsiders = []
                    Links = [ "c1", "c0"; "c2", "c0"; "c3", "c1"; "c3", "c2" ]
                    Stray = []
                    Noise = []
                    Matching = ByHierarchy
                    Walked = Broader
                    Required = [ "c1" ]
                    Excluded = [ "c2" ]
                    Candidates = [ "c3" ]
                    Negated = false
                    Unresolved = false }

              Expect.isTrue (agrees case) "The evaluator and the model disagree."
              Expect.equal (evaluateCase case [ "c3" ] |> Result.map outcomeOf) (Ok D) "c3 is beneath the exclusion by one route (L10)." ]
