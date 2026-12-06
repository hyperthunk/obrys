// SPDX-License-Identifier: MPL-2.0
/// The laws of the plan and the evaluator, each a property over generated cases (OB-KDR-005, decision 1). The first five are the sketch's, as far as LATTICE's semantics let them hold, and the rest are LATTICE's L9 to L16 that apply to a concept condition with one question.
module Obrys.Eligibility.Tests.LawTests

open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Eligibility
open Obrys.Eligibility.Tests.Model
open Obrys.Eligibility.Tests.Generators
open Obrys.Eligibility.Tests.ModelTests

let private ex = "https://example.org/obrys/test/"

/// The short name of a concept of a case.
let private nameOf (term: Term) : string option =
    match term with
    | Iri iri when iri.StartsWith ex -> Some(iri.Substring ex.Length)
    | _ -> None

let private decided (result: Result<Decision, Refusal>) : Decision =
    match result with
    | Ok decision -> decision
    | Error refusal -> failtestf "A generated case was refused: %A" refusal

/// The case with a new member beneath a concept, as a deployment adds one.
let private beneath (case: Case) (concept: string) : Case =
    { case with Members = case.Members @ [ "added" ]; Links = case.Links @ [ "added", concept ] }

/// Cases the plan builds, which keep the property given. A hierarchical case with a cycle among the members is refused, and the cycle law holds it.
let private filtered (keep: Case -> bool) : Arbitrary<Case> =
    caseArb |> Arb.filter (fun case -> Option.isNone (refusal case) && keep case)

let private memberOf (case: Case) (name: string) : bool = List.contains name case.Members

/// The single candidate a question offers, where it offers one.
let private single (values: string list) : string option =
    match List.distinct values with
    | [ one ] -> Some one
    | _ -> None

let private atOrBelow (case: Case) (candidate: string) (named: string) : bool =
    if case.Matching = ByHierarchy then (up case candidate).Contains named else named = candidate

let private strictlyAbove (case: Case) (candidate: string) (excluded: string) : bool =
    memberOf case excluded && excluded <> candidate && (up case excluded).Contains candidate

/// Every question of a case whose candidate is one value, with its decision.
let private singles (case: Case) : (string * Decision) list =
    questions case |> List.choose (fun values -> single values |> Option.map (fun candidate -> candidate, decided (evaluateCase case values)))

let private resolved (case: Case) : bool = not (needsScheme case && case.Unresolved)

[<Tests>]
let tests =
    testList
        "Laws"
        [ testPropertyWithConfig propertyConfig "the order of the facts changes no decision and no warning, a repeated fact changes none, and a repeat of an evaluation gives the same decision"
          <| Prop.forAll permutedArb (fun (case, permuted, candidates) ->
              let first = evaluateCase case case.Candidates
              let shuffled = Evaluation.evaluate (reader permuted) context condition (candidateFacts candidates)
              let again = evaluateCase case case.Candidates
              let warned (facts: Fact list) = Evaluation.plan (reader facts) context condition |> Result.map Evaluation.warnings

              (first = shuffled |> Prop.label "permuted")
              .&. (first = again |> Prop.label "repeated")
              .&. (warned (graphOf case) = warned permuted |> Prop.label "warnings permuted"))

          testPropertyWithConfig propertyConfig "adding a concept beneath a required one changes no decision of a candidate it does not offer, where the scheme already has a link"
          <| Prop.forAll
              (filtered (fun case -> resolved case && List.exists (memberOf case) case.Required && (case.Matching <> ByHierarchy || not (List.isEmpty case.Links))))
              (fun case ->
                  let required = case.Required |> List.find (memberOf case)
                  let after = beneath case required

                  questions case
                  |> List.forall (fun values -> evaluateCase case values = evaluateCase after values)
                  |> Prop.classify (case.Matching = ByHierarchy) "hierarchical")

          testPropertyWithConfig propertyConfig "adding a concept beneath an excluded one changes nothing above the exclusion that was Undetermined"
          <| Prop.forAll (filtered (fun case -> resolved case && List.exists (memberOf case) case.Excluded)) (fun case ->
              let excluded = case.Excluded |> List.find (memberOf case)
              let after = beneath case excluded

              let above =
                  case.Members |> List.filter (fun candidate -> case.Excluded |> List.exists (strictlyAbove case candidate))

              above
              |> List.forall (fun candidate ->
                  match evaluateCase case [ candidate ] with
                  | Ok(Undetermined _ as before) -> evaluateCase after [ candidate ] = Ok before
                  | _ -> true)
              |> Prop.classify (not (List.isEmpty above)) "a member above the exclusion")

          testPropertyWithConfig propertyConfig "removing a fact that offers the one candidate, places it in the scheme or links it towards a required concept never moves a decision to Permitted, under a condition that is not negated"
          <| Prop.forAll (filtered (fun case -> not case.Negated)) (fun case ->
              let graph = graphOf case

              let onExclusionRoute (candidate: string) (lower: string) (upper: string) =
                  case.Excluded
                  |> List.exists (fun excluded ->
                      ((up case candidate).Contains lower && (up case upper).Contains excluded)
                      || ((up case excluded).Contains lower && (up case upper).Contains candidate))

              let inScope (candidate: string) (found: Fact) =
                  found.Subject = question
                  || found.Property = skosTerm "inScheme"
                  || (found.Property = relationOf case
                      && match nameOf found.Subject, nameOf found.Value with
                         | Some lower, Some upper -> not (onExclusionRoute candidate lower upper)
                         | _ -> false)

              questions case
              |> List.forall (fun values ->
                  match single values, decided (evaluateCase case values) with
                  | _, Permitted _ -> true
                  | None, _ -> true
                  | Some candidate, decision ->
                      decision.Evidence
                      |> List.filter (inScope candidate)
                      |> List.forall (fun removed ->
                          let offered = candidateFacts values |> List.filter ((<>) removed)
                          let rest = graph |> List.filter ((<>) removed)

                          match Evaluation.evaluate (reader rest) context condition offered with
                          | Ok(Permitted _) -> false
                          | _ -> true)))

          testPropertyWithConfig propertyConfig "a scheme whose walked relation holds a cycle among its members is refused under hierarchical match and never evaluated, and under a match by equality each question is decided as without the cycle and the plan warns of it (L9)"
          <| Prop.forAll
              (Arb.fromGen (
                  gen {
                      let! case = caseGen |> Gen.map snd |> Gen.filter (fun case -> readsScheme case && Option.isNone (cycleThrough case))
                      let! lower = Gen.elements case.Members
                      let! upper = Gen.elements (Set.toList (up case lower))
                      return case, { case with Links = case.Links @ [ upper, lower ] }
                  }
              ))
              (fun (acyclic, cyclic) ->
                  let refusedForCycle (result: Result<'a, Refusal>) =
                      match result with
                      | Error(Cycle _) -> true
                      | _ -> false

                  let warnedOfCycle (result: Result<Plan, Refusal>) =
                      match result with
                      | Ok plan -> Evaluation.warnings plan |> List.exists (function CycleAmongMembers(found, relation, _) -> found = scheme && relation = skosTerm "broader" | _ -> false)
                      | Error _ -> false

                  let built = Evaluation.plan (reader (graphOf cyclic)) context condition

                  if cyclic.Matching = ByHierarchy then
                      (refusedForCycle built && questions cyclic |> List.forall (fun values -> refusedForCycle (evaluateCase cyclic values)))
                      |> Prop.classify true "hierarchical"
                  else
                      (warnedOfCycle built && questions cyclic |> List.forall (fun values -> evaluateCase cyclic values = evaluateCase acyclic values))
                      |> Prop.classify true "by equality")

          testPropertyWithConfig propertyConfig "L9, under hierarchical match a Permitted candidate is a member at or below a required member where one is named, a candidate outside the scheme is Undetermined, and with no resolved scheme every candidate is Undetermined"
          <| Prop.forAll (filtered (fun case -> case.Matching = ByHierarchy && not case.Negated)) (fun case ->
              questions case
              |> List.forall (fun values ->
                  match decided (evaluateCase case values), single values with
                  | Undetermined(NoApplicableBinding, _), _ -> case.Unresolved
                  | _, _ when case.Unresolved -> false
                  | Permitted _, Some candidate ->
                      memberOf case candidate
                      && (List.isEmpty case.Required || case.Required |> List.exists (fun required -> memberOf case required && (up case candidate).Contains required))
                  | Permitted _, None -> false
                  | Undetermined(OutsideScheme, _), Some candidate -> not (memberOf case candidate)
                  | _, Some candidate when not (memberOf case candidate) -> false
                  | _ -> true))

          testPropertyWithConfig propertyConfig "L10, a candidate that matches an excluded concept is Denied, whether or not it matches a required one"
          <| Prop.forAll (filtered (fun case -> not case.Negated && resolved case)) (fun case ->
              singles case
              |> List.forall (fun (candidate, decision) ->
                  let placed = not (needsScheme case) || memberOf case candidate

                  if placed && List.exists (atOrBelow case candidate) case.Excluded then
                      outcomeOf decision = D
                  else
                      true))

          testPropertyWithConfig propertyConfig "L11, under hierarchical match an admitted candidate strictly above an excluded concept, and beneath none, is Undetermined"
          <| Prop.forAll (filtered (fun case -> case.Matching = ByHierarchy && not case.Negated && not case.Unresolved && not (List.isEmpty case.Links))) (fun case ->
              singles case
              |> List.forall (fun (candidate, decision) ->
                  let admitted = List.isEmpty case.Required || List.exists (atOrBelow case candidate) case.Required

                  if memberOf case candidate && admitted && not (List.exists (atOrBelow case candidate) case.Excluded) && List.exists (strictlyAbove case candidate) case.Excluded then
                      outcomeOf decision = U AboveExclusion
                  else
                      true))

          testPropertyWithConfig propertyConfig "L12, a condition with exclusions only admits a member it does not exclude, and with no resolved scheme is Undetermined for every candidate, an excluded one included"
          <| Prop.forAll (filtered (fun case -> List.isEmpty case.Required && not case.Negated)) (fun case ->
              singles case
              |> List.forall (fun (candidate, decision) ->
                  if case.Unresolved then
                      outcomeOf decision = U NoApplicableBinding
                  elif
                      memberOf case candidate
                      && not (List.exists (atOrBelow case candidate) case.Excluded)
                      && (case.Matching <> ByHierarchy || (not (List.isEmpty case.Links) && not (List.exists (strictlyAbove case candidate) case.Excluded)))
                  then
                      outcomeOf decision = P
                  else
                      true))

          testPropertyWithConfig propertyConfig "L14, under hierarchical match over a scheme with no link of the relation, a member the condition does not name is Undetermined, before default inclusion"
          <| Prop.forAll (filtered (fun case -> case.Matching = ByHierarchy && not case.Negated && not case.Unresolved && List.isEmpty case.Links)) (fun case ->
              singles case
              |> List.forall (fun (candidate, decision) ->
                  if memberOf case candidate && not (List.contains candidate case.Required) && not (List.contains candidate case.Excluded) then
                      outcomeOf decision = U NoHierarchy
                  else
                      true))

          testPropertyWithConfig propertyConfig "L16, a negated condition swaps Permitted and Denied, and Undetermined keeps its reason"
          <| Prop.forAll (filtered (fun case -> not case.Negated)) (fun case ->
              let negated = { case with Negated = true }

              questions case
              |> List.forall (fun values ->
                  match decided (evaluateCase case values), decided (evaluateCase negated values) with
                  | Permitted _, Denied _
                  | Denied _, Permitted _ -> true
                  | Undetermined(reason, _), Undetermined(again, _) -> reason = again
                  | _ -> false)) ]
