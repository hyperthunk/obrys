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

/// Every question a case poses, with the model's answer and the evaluator's.
let private answers (case: Case) : (string list * Result<Outcome, Refusal> * Result<Outcome, Refusal>) list =
    questions case |> List.map (fun values -> values, answer case values, evaluateCase case values |> Result.map outcomeOf)

let private agrees (case: Case) : bool =
    answers case |> List.forall (fun (_, expected, found) -> found = expected)

[<Tests>]
let tests =
    testList
        "The evaluator against the model"
        [ testPropertyWithConfig propertyConfig "the evaluator agrees with the model on every question of every generated case"
          <| Prop.forAll shapedCaseArb (fun (shape, case) ->
              let disagreements = answers case |> List.filter (fun (_, expected, found) -> found <> expected)

              List.isEmpty disagreements
              |> Prop.label (sprintf "%A" disagreements)
              |> Prop.classify true (sprintf "%A" shape)
              |> Prop.classify (case.Matching = ByHierarchy) "hierarchical"
              |> Prop.classify (List.isEmpty case.Required) "exclusions only"
              |> Prop.classify (not (List.isEmpty case.Stray)) "stray links"
              |> Prop.classify (cycleThrough case |> Option.isSome) "a cycle among the members"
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
                  | Error refused -> Some refused = refusal case))

          testPropertyWithConfig propertyConfig "a decision names the candidates it read, and for no candidate names nothing but the condition's negation"
          <| Prop.forAll caseArb (fun case ->
              questions case
              |> List.forall (fun values ->
                  match evaluateCase case values with
                  | Ok(Undetermined(MissingCandidate, evidence)) -> evidence |> List.forall (fun found -> found.Subject = condition)
                  | Ok decision -> candidateFacts values |> List.forall (fun offered -> List.contains offered decision.Evidence)
                  | Error refused -> Some refused = refusal case))

          testPropertyWithConfig propertyConfig "the plan warns of a cycle among the members under a condition that does not walk, and of every link of its relation with one end in the scheme and the other outside it, and of nothing else"
          <| Prop.forAll caseArb (fun case ->
              let warned =
                  match Evaluation.plan (reader (graphOf case)) context condition, refusal case with
                  | Ok plan, None -> Evaluation.warnings plan = warnings case |> Prop.label (sprintf "%A" (Evaluation.warnings plan))
                  | Error refused, expected -> Some refused = expected |> Prop.label (sprintf "%A" refused)
                  | Ok plan, Some expected -> false |> Prop.label (sprintf "built %A where %A was expected" (Evaluation.warnings plan) expected)

              warned
              |> Prop.classify (warnings case |> List.exists (function IgnoredLink _ -> true | _ -> false)) "links listed"
              |> Prop.classify (warnings case |> List.exists (function CycleAmongMembers _ -> true | _ -> false)) "a cycle warned of")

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
              Expect.equal (evaluateCase case [ "c3" ] |> Result.map outcomeOf) (Ok D) "c3 is beneath the exclusion by one route (L10)."

          // An example that documents the model's refusal, which names the first member on the cycle in the order of their IRIs.
          testCase "the model and the plan name the same member of a cycle"
          <| fun () ->
              let case =
                  { Members = [ "c0"; "c1"; "c2"; "c3" ]
                    Outsiders = []
                    Links = [ "c1", "c0"; "c2", "c1"; "c3", "c2"; "c1", "c3" ]
                    Stray = []
                    Noise = []
                    Matching = ByHierarchy
                    Walked = KindOf
                    Required = [ "c0" ]
                    Excluded = []
                    Candidates = [ "c2" ]
                    Negated = false
                    Unresolved = false }

              Expect.isTrue (agrees case) "The evaluator and the model disagree."
              Expect.equal (refusal case) (Some(Cycle(scheme, kindOf, concept "c1"))) "c1, c2 and c3 lie on the cycle, and c0 does not." ]
