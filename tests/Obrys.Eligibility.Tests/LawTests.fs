// SPDX-License-Identifier: MPL-2.0
/// The laws of the plan and the evaluator, each a property over generated cases in both tiers (OB-KDR-005, decision 1). The first five are the sketch's, as far as LATTICE's semantics let them hold, then LATTICE's L9 to L16 that apply to a concept condition with one question, then two laws of locality the larger domain makes worth stating. Each property generates its precondition (`Wanted`) rather than filtering for it, and checks it again in its body, so that a case the shrinker makes and that no longer meets it passes rather than reporting another fault.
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

/// The case with a new member beneath a concept, as a deployment adds one, in each scheme that holds the concept.
let private beneath (case: Case) (concept: string) : Case =
    { case with
        Members = case.Members @ [ "added" ]
        TheirMembers = if List.contains concept case.TheirMembers then case.TheirMembers @ [ "added" ] else case.TheirMembers
        Links = case.Links @ [ "added", concept ] }

/// Whether the plan builds for the case, which every law but the cycle law asks of its cases.
let private builds (case: Case) : bool = Option.isNone (refusal case)

/// The single candidate a question offers, where it offers one.
let private single (values: string list) : string option =
    match List.distinct values with
    | [ one ] -> Some one
    | _ -> None

/// Every question of a case whose candidate is one value, with its decision, from one plan.
let private singles (case: Case) : (string * Decision) list =
    decisions case (questions case) |> List.choose (fun (values, found) -> single values |> Option.map (fun candidate -> candidate, decided found))

let private unresolvedFor (case: Case) : bool = (analyse case).State = Ok Unresolved

/// The removals a property tries for one case, at most this many, evenly spread, since each needs a plan of its own.
let private mostRemovals (case: Case) : int = if List.length case.Members > 100 then 8 else 40

let private evenly (most: int) (items: 'a list) : 'a list =
    let count = List.length items
    if count <= most then items else items |> List.indexed |> List.filter (fun (index, _) -> index * most / count <> (index + 1) * most / count) |> List.map snd

[<Tests>]
let tests =
    testList
        "Laws"
        [ testTiers "the order of the facts changes no decision and no warning, a repeated fact changes none, and a repeat of an evaluation gives the same decision" permutedArb (fun (case, permuted, candidates) ->
              let first = evaluateCase case case.Candidates
              let shuffled = Evaluation.evaluate (reader permuted) (contextOf case) condition (candidateFacts candidates)
              let again = evaluateCase case case.Candidates
              let warned (facts: Fact list) = Evaluation.plan (reader facts) (contextOf case) condition |> Result.map Evaluation.warnings

              (first = shuffled |> Prop.label "permuted")
              .&. (first = again |> Prop.label "repeated")
              .&. (warned (graphOf case) = warned permuted |> Prop.label "warnings permuted")
              |> classified case)

          testTiers
              "adding a concept beneath a required one changes no decision of a candidate it does not offer, where the scheme already has a link"
              (caseArbWhere { building with Resolutions = [ Plain ]; RequiredMember = true; Flat = Some false })
              (fun case ->
                  let members = membersOf case

                  match case.Required |> List.tryFind (fun required -> not (needsScheme case) || members.Contains required) with
                  | Some required when builds case && not (case.Matching = ByHierarchy && List.isEmpty (within case)) ->
                      let asked = questions case
                      (decisions case asked = decisions (beneath case required) asked) |> classified case
                  | _ -> Prop.ofTestable true |> Prop.classify true "precondition not met")

          testTiers
              "adding a concept beneath an excluded one changes nothing above the exclusion that was Undetermined"
              (caseArbWhere { building with Matchings = [ ByHierarchy ]; Resolutions = [ Plain ]; ExcludedMember = true })
              (fun case ->
                  let analysis = analyse case

                  match case.Excluded |> List.tryFind analysis.Members.Contains with
                  | Some excluded when builds case ->
                      let above =
                          analysis.Members
                          |> Set.toList
                          |> List.filter (fun candidate -> case.Excluded |> List.exists (fun named -> analysis.Members.Contains named && named <> candidate && (analysis.Above named).Contains candidate))
                          |> List.map List.singleton

                      let before = decisions case above
                      let after = decisions (beneath case excluded) above

                      List.zip before after
                      |> List.forall (fun ((_, earlier), (_, later)) ->
                          match earlier with
                          | Ok(Undetermined _) -> later = earlier
                          | _ -> true)
                      |> Prop.classify (not (List.isEmpty above)) "a member above the exclusion"
                      |> classified case
                  | _ -> Prop.ofTestable true |> Prop.classify true "precondition not met")

          testTiers
              "removing a fact that offers the one candidate, places it in the scheme or links it towards a required concept never moves a decision to Permitted, under a condition that is not negated"
              (caseArbWhere { building with Negation = Some false })
              (fun case ->
                  if not (builds case) || case.Negated then
                      Prop.ofTestable true |> Prop.classify true "precondition not met"
                  else
                      let analysis = analyse case
                      let graph = graphOf case

                      let onExclusionRoute (candidate: string) (lower: string) (upper: string) =
                          case.Excluded
                          |> List.exists (fun excluded ->
                              ((analysis.Above candidate).Contains lower && (analysis.Above upper).Contains excluded)
                              || ((analysis.Above excluded).Contains lower && (analysis.Above upper).Contains candidate))

                      let inScope (candidate: string) (found: Fact) =
                          found.Subject = question
                          || found.Property = skosTerm "inScheme"
                          || (found.Property = relationOf case
                              && match nameOf found.Subject, nameOf found.Value with
                                 | Some lower, Some upper -> not (onExclusionRoute candidate lower upper)
                                 | _ -> false)

                      let removals =
                          decisions case (questions case)
                          |> List.collect (fun (values, found) ->
                              match single values, decided found with
                              | _, Permitted _ -> []
                              | None, _ -> []
                              | Some candidate, decision -> decision.Evidence |> List.filter (inScope candidate) |> List.map (fun removed -> values, removed))
                          |> evenly (mostRemovals case)

                      removals
                      |> List.forall (fun (values, removed) ->
                          let offered = candidateFacts values |> List.filter ((<>) removed)
                          let rest = graph |> List.filter ((<>) removed)

                          match Evaluation.evaluate (reader rest) (contextOf case) condition offered with
                          | Ok(Permitted _) -> false
                          | _ -> true)
                      |> Prop.classify (List.isEmpty removals) "nothing to remove"
                      |> classified case)

          testTiers
              "a scheme whose walked relation holds a cycle among its members is refused under hierarchical match and never evaluated, and under a match by equality each question is decided as without the cycle and the plan warns of it (L9)"
              (cycleAddedArb (
                  Gen.oneof
                      [ caseWhere { building with Matchings = [ ByHierarchy ]; Resolutions = [ Plain ]; Acyclic = true; MinMembers = 1 }
                        caseWhere { building with Matchings = [ ByEquality; ByMembership ]; Walks = [ Broader ]; Resolutions = [ Plain ]; Acyclic = true; ExclusionsOnly = Some true; MinMembers = 1 } ]
              ))
              (fun (acyclic, cyclic) ->
                  let refusedForCycle (result: Result<'a, Refusal>) =
                      match result with
                      | Error(Cycle _) -> true
                      | _ -> false

                  let warnedOfCycle (result: Result<Plan, Refusal>) =
                      match result with
                      | Ok plan ->
                          Evaluation.warnings plan
                          |> List.exists (function
                              | CycleAmongMembers(found, relation, _) -> found = scheme && relation = readRelation cyclic
                              | _ -> false)
                      | Error _ -> false

                  let built = planCase cyclic
                  let asked = questions cyclic
                  let met = builds acyclic && readsScheme cyclic && Option.isSome (cycleThrough cyclic) && Option.isNone (cycleThrough acyclic)

                  if not met then
                      Prop.ofTestable true |> Prop.classify true "precondition not met"
                  elif cyclic.Matching = ByHierarchy then
                      (refusedForCycle built && decisions cyclic asked |> List.forall (snd >> refusedForCycle))
                      |> Prop.classify true "hierarchical"
                      |> classified cyclic
                  else
                      (warnedOfCycle built && decisions cyclic asked = decisions acyclic asked)
                      |> Prop.classify true "by equality"
                      |> classified cyclic)

          testTiers
              "L9, under hierarchical match a Permitted candidate is a member at or below a required member where one is named, a candidate outside the scheme is Undetermined, and with no resolved scheme every candidate is Undetermined"
              (caseArbWhere { building with Matchings = [ ByHierarchy ]; Negation = Some false })
              (fun case ->
                  if not (builds case) || case.Negated || case.Matching <> ByHierarchy then
                      Prop.ofTestable true |> Prop.classify true "precondition not met"
                  else
                      let analysis = analyse case
                      let unresolved = unresolvedFor case

                      decisions case (questions case)
                      |> List.forall (fun (values, found) ->
                          match decided found, single values with
                          | Undetermined(NoApplicableBinding, _), _ -> unresolved
                          | _, _ when unresolved -> false
                          | Permitted _, Some candidate ->
                              analysis.Members.Contains candidate
                              && (List.isEmpty case.Required
                                  || case.Required |> List.exists (fun required -> analysis.Members.Contains required && (analysis.Above candidate).Contains required))
                          | Permitted _, None -> false
                          | Undetermined(OutsideScheme, _), Some candidate -> not (analysis.Members.Contains candidate)
                          | _, Some candidate when not (analysis.Members.Contains candidate) -> false
                          | _ -> true)
                      |> classified case)

          testTiers
              "L10, a candidate that matches an excluded concept is Denied, whether or not it matches a required one"
              (caseArbWhere { building with Negation = Some false; Resolutions = [ Plain; Bound ] })
              (fun case ->
                  if not (builds case) || case.Negated || unresolvedFor case then
                      Prop.ofTestable true |> Prop.classify true "precondition not met"
                  else
                      let analysis = analyse case
                      let atOrBelow (candidate: string) (named: string) = if case.Matching = ByHierarchy then (analysis.Above candidate).Contains named else named = candidate

                      singles case
                      |> List.forall (fun (candidate, decision) ->
                          let placed = not (needsScheme case) || analysis.Members.Contains candidate

                          if placed && List.exists (atOrBelow candidate) case.Excluded then outcomeOf decision = D else true)
                      |> classified case)

          testTiers
              "L11, under hierarchical match an admitted candidate strictly above an excluded concept, and beneath none, is Undetermined"
              (caseArbWhere { building with Matchings = [ ByHierarchy ]; Negation = Some false; Resolutions = [ Plain ]; Flat = Some false; ExcludedMember = true })
              (fun case ->
                  let analysis = analyse case

                  if not (builds case) || case.Negated || case.Matching <> ByHierarchy || unresolvedFor case || List.isEmpty analysis.Within then
                      Prop.ofTestable true |> Prop.classify true "precondition not met"
                  else
                      let atOrBelow (candidate: string) (named: string) = (analysis.Above candidate).Contains named
                      let strictlyAbove (candidate: string) (excluded: string) = analysis.Members.Contains excluded && excluded <> candidate && (analysis.Above excluded).Contains candidate

                      let checkedCount =
                          singles case
                          |> List.filter (fun (candidate, _) ->
                              let admitted = List.isEmpty case.Required || List.exists (atOrBelow candidate) case.Required
                              analysis.Members.Contains candidate && admitted && not (List.exists (atOrBelow candidate) case.Excluded) && List.exists (strictlyAbove candidate) case.Excluded)

                      checkedCount
                      |> List.forall (fun (_, decision) -> outcomeOf decision = U AboveExclusion)
                      |> Prop.classify (not (List.isEmpty checkedCount)) "a candidate above an exclusion"
                      |> classified case)

          testTiers
              "L12, a condition with exclusions only admits a member it does not exclude, and with no resolved scheme is Undetermined for every candidate, an excluded one included"
              (caseArbWhere { building with Negation = Some false; ExclusionsOnly = Some true; Resolutions = [ Plain; Unresolvable; Bound ] })
              (fun case ->
                  if not (builds case) || case.Negated || not (List.isEmpty case.Required) then
                      Prop.ofTestable true |> Prop.classify true "precondition not met"
                  else
                      let analysis = analyse case
                      let atOrBelow (candidate: string) (named: string) = if case.Matching = ByHierarchy then (analysis.Above candidate).Contains named else named = candidate
                      let strictlyAbove (candidate: string) (excluded: string) = analysis.Members.Contains excluded && excluded <> candidate && (analysis.Above excluded).Contains candidate

                      singles case
                      |> List.forall (fun (candidate, decision) ->
                          if unresolvedFor case then
                              outcomeOf decision = U NoApplicableBinding
                          elif
                              analysis.Members.Contains candidate
                              && not (List.exists (atOrBelow candidate) case.Excluded)
                              && (case.Matching <> ByHierarchy || (not (List.isEmpty analysis.Within) && not (List.exists (strictlyAbove candidate) case.Excluded)))
                          then
                              outcomeOf decision = P
                          else
                              true)
                      |> classified case)

          testTiers
              "L14, under hierarchical match over a scheme with no link of the relation, a member the condition does not name is Undetermined, before default inclusion"
              (caseArbWhere { building with Matchings = [ ByHierarchy ]; Negation = Some false; Resolutions = [ Plain ]; Flat = Some true })
              (fun case ->
                  if not (builds case) || case.Negated || case.Matching <> ByHierarchy || unresolvedFor case || not (List.isEmpty (within case)) then
                      Prop.ofTestable true |> Prop.classify true "precondition not met"
                  else
                      let members = membersOf case

                      singles case
                      |> List.forall (fun (candidate, decision) ->
                          if members.Contains candidate && not (List.contains candidate case.Required) && not (List.contains candidate case.Excluded) then
                              outcomeOf decision = U NoHierarchy
                          else
                              true)
                      |> classified case)

          testTiers
              "L16, a negated condition swaps Permitted and Denied, and Undetermined keeps its reason"
              (caseArbWhere { building with Negation = Some false })
              (fun case ->
                  if not (builds case) || case.Negated then
                      Prop.ofTestable true |> Prop.classify true "precondition not met"
                  else
                      let asked = questions case

                      List.zip (decisions case asked) (decisions { case with Negated = true } asked)
                      |> List.forall (fun ((_, plain), (_, negated)) ->
                          match decided plain, decided negated with
                          | Permitted _, Denied _
                          | Denied _, Permitted _ -> true
                          | Undetermined(reason, _), Undetermined(again, _) -> reason = again
                          | _ -> false)
                      |> classified case)

          testTiers
              "a decision depends only on what the candidate reaches and the condition names, so adding a component unrelated to both changes no decision, evidence included"
              unrelatedComponentArb
              (fun (case, larger) ->
                  let flatBefore = case.Matching = ByHierarchy && List.isEmpty (within case)

                  if not (builds case) || not (builds larger) || (flatBefore && not (List.isEmpty (within larger))) then
                      Prop.ofTestable true |> Prop.classify true "precondition not met"
                  else
                      let asked = questions case
                      (decisions case asked = decisions larger asked) |> classified larger)

          testTiers
              "links of the other relation and links with an end outside the scheme change no decision, evidence included"
              (caseArbWhere building)
              (fun case ->
                  if not (builds case) then
                      Prop.ofTestable true |> Prop.classify true "precondition not met"
                  else
                      let asked = questions case
                      let bare = { case with Noise = []; Stray = [] }

                      (decisions case asked = decisions bare asked)
                      |> Prop.classify (not (List.isEmpty case.Noise && List.isEmpty case.Stray)) "with links removed"
                      |> classified case) ]
