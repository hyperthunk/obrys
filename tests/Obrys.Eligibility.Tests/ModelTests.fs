// SPDX-License-Identifier: MPL-2.0
/// The evaluator against the model (OB-KDR-005, decision 2), what every decision's evidence and every warning must be, and the model itself on cases written by hand.
module Obrys.Eligibility.Tests.ModelTests

open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Eligibility
open Obrys.Eligibility.Tests.Model
open Obrys.Eligibility.Tests.Generators

/// Evaluates the values a question offers against a case's graph, in the case's context.
let evaluateCase (case: Case) (values: string list) : Result<Decision, Refusal> =
    Evaluation.evaluate (reader (graphOf case)) (contextOf case) condition (candidateFacts values)

/// The plan for a case's graph, in the case's context.
let planCase (case: Case) : Result<Plan, Refusal> =
    Evaluation.plan (reader (graphOf case)) (contextOf case) condition

/// The decision for each question, from one plan, as `evaluate` gives it, since `evaluate` is `plan` then `decide` (a surface test holds it).
let decisions (case: Case) (asked: string list list) : (string list * Result<Decision, Refusal>) list =
    let built = planCase case
    asked |> List.map (fun values -> values, built |> Result.map (fun plan -> Evaluation.decide plan (candidateFacts values)))

/// Every question a case poses, with the model's answer and the evaluator's.
let private answers (case: Case) : (string list * Result<Outcome, Refusal list> * Result<Outcome, Refusal>) list =
    let analysis = analyse case
    decisions case (questions case) |> List.map (fun (values, found) -> values, answerWith analysis values, found |> Result.map outcomeOf)

/// Whether the evaluator's answer is the model's, a refusal agreeing where it is one of those that apply.
let private agreesOn (expected: Result<Outcome, Refusal list>) (found: Result<Outcome, Refusal>) : bool =
    match expected, found with
    | Ok outcome, Ok decided -> outcome = decided
    | Error refusals, Error refused -> List.contains refused refusals
    | _ -> false

let private agrees (case: Case) : bool =
    answers case |> List.forall (fun (_, expected, found) -> agreesOn expected found)

/// The hand-written case of the examples, with every field a generated case has.
let private handWritten (members: string list) (links: (string * string) list) : Case =
    { Members = members
      TheirMembers = []
      Outsiders = []
      Links = links
      Stray = []
      Noise = []
      Matching = ByHierarchy
      Walked = Broader
      Required = []
      Excluded = []
      Candidates = []
      Negated = false
      Resolution = plain
      Defect = None }

let private binding (name: string) (choice: SchemeChoice) (scopes: string list) (from: int) (until: int option) : BindingCase =
    { Name = name; Binds = Some choice; Period = Some(from, until); Closures = []; Scopes = scopes; Zone = 0 }

[<Tests>]
let tests =
    testList
        "The evaluator against the model"
        [ testTiers "the evaluator agrees with the model on every question of every generated case" caseArb (fun case ->
              let disagreements = answers case |> List.filter (fun (_, expected, found) -> not (agreesOn expected found))

              List.isEmpty disagreements
              |> Prop.label (sprintf "%A" disagreements)
              |> classified case
              |> Prop.classify (Option.isSome (refusal case)) "refused"
              |> Prop.classify (List.isEmpty case.Required) "exclusions only"
              |> Prop.classify (cycleThrough case |> Option.isSome) "a cycle among the members")

          testTiers "every fact a decision names is in the graph it read or offered by the question, and so is every link the plan warns of" caseArb (fun case ->
              let graph = graphOf case |> Set.ofList

              let decided =
                  decisions case (questions case)
                  |> List.forall (fun (values, found) ->
                      let offered = candidateFacts values |> Set.ofList

                      match found with
                      | Ok decision -> decision.Evidence |> List.forall (fun evidence -> graph.Contains evidence || offered.Contains evidence)
                      | Error refused -> List.contains refused (refusals case))

              let warned =
                  match planCase case with
                  | Ok plan -> Evaluation.warnings plan |> List.forall (function IgnoredLink link -> graph.Contains link | CycleAmongMembers _ -> true)
                  | Error _ -> true

              decided && warned)

          testTiers "a decision names the candidates it read, and for no candidate names nothing but the condition's negation" caseArb (fun case ->
              decisions case (questions case)
              |> List.forall (fun (values, found) ->
                  match found with
                  | Ok(Undetermined(MissingCandidate, evidence)) -> evidence |> List.forall (fun named -> named.Subject = condition)
                  | Ok decision -> candidateFacts values |> List.forall (fun offered -> List.contains offered decision.Evidence)
                  | Error refused -> List.contains refused (refusals case))
              |> Prop.ofTestable)

          testTiers "the plan warns of a cycle among the members under a condition that does not walk, and of every link of its relation with one end in the scheme and the other outside it, and of nothing else" caseArb (fun case ->
              let expected = warnings case

              let warned =
                  match planCase case, refusal case with
                  | Ok plan, None -> Evaluation.warnings plan = expected |> Prop.label (sprintf "%A" (Evaluation.warnings plan))
                  | Error refused, _ -> List.contains refused (refusals case) |> Prop.label (sprintf "%A" refused)
                  | Ok plan, Some refused -> false |> Prop.label (sprintf "built %A where %A was expected" (Evaluation.warnings plan) refused)

              warned
              |> Prop.classify (expected |> List.exists (function IgnoredLink _ -> true | _ -> false)) "links listed"
              |> Prop.classify (expected |> List.exists (function CycleAmongMembers _ -> true | _ -> false)) "a cycle warned of")

          // An example that documents L10 over a diamond, whose candidate reaches the required concept by one route and the excluded concept by the other.
          testCase "a diamond's candidate under both the required and the excluded concept is Denied"
          <| fun () ->
              let case =
                  { handWritten [ "c0"; "c1"; "c2"; "c3" ] [ "c1", "c0"; "c2", "c0"; "c3", "c1"; "c3", "c2" ] with
                      Required = [ "c1" ]
                      Excluded = [ "c2" ]
                      Candidates = [ "c3" ] }

              Expect.isTrue (agrees case) "The evaluator and the model disagree."
              Expect.equal (evaluateCase case [ "c3" ] |> Result.map outcomeOf) (Ok D) "c3 is beneath the exclusion by one route (L10)."

          // An example that documents the model's refusal, which names the first member on the cycle in the order of their IRIs.
          testCase "the model and the plan name the same member of a cycle"
          <| fun () ->
              let case =
                  { handWritten [ "c0"; "c1"; "c2"; "c3" ] [ "c1", "c0"; "c2", "c1"; "c3", "c2"; "c1", "c3" ] with
                      Walked = KindOf
                      Required = [ "c0" ]
                      Candidates = [ "c2" ] }

              Expect.isTrue (agrees case) "The evaluator and the model disagree."
              Expect.equal (refusal case) (Some(Cycle(scheme, kindOf, concept "c1"))) "c1, c2 and c3 lie on the cycle, and c0 does not."

          testList
              "The model on cases written by hand"
              [ testCase "what lies above a concept, on a chain of a thousand members, in a diamond and on a cycle"
                <| fun () ->
                    let chain = List.init 1000 (sprintf "c%d")
                    let above = aboveOver (List.pairwise chain)
                    Expect.equal (above "c0").Count 1000 "c0 is beneath every member of the chain, and itself."
                    Expect.equal (above "c999") (Set.singleton "c999") "The top has nothing above it."
                    Expect.equal (above "c500").Count 500 "c500 reaches c999 in 499 links."

                    let diamond = aboveOver [ "d", "b"; "d", "c"; "b", "a"; "c", "a" ]
                    Expect.equal (diamond "d") (set [ "a"; "b"; "c"; "d" ]) "Both routes."
                    Expect.equal (diamond "b") (set [ "a"; "b" ]) "One route."

                    let cyclic = aboveOver [ "a", "b"; "b", "c"; "c", "a"; "c", "d" ]
                    Expect.equal (cyclic "a") (set [ "a"; "b"; "c"; "d" ]) "Around the cycle and out of it."

                testCase "the cyclic components: none, one, two, a link to itself, and a cycle reached from another"
                <| fun () ->
                    Expect.isEmpty (cyclicComponents [ "a", "b"; "b", "c"; "a", "c" ]) "A DAG has none."
                    Expect.equal (cyclicComponents [ "a", "b"; "b", "a" ]) [ set [ "a"; "b" ] ] "Two members."
                    Expect.equal (cyclicComponents [ "a", "a"; "b", "c" ]) [ set [ "a" ] ] "A link to itself."

                    let two = cyclicComponents [ "a", "b"; "b", "a"; "b", "c"; "c", "d"; "d", "e"; "e", "c" ] |> List.sortBy Set.minElement
                    Expect.equal two [ set [ "a"; "b" ]; set [ "c"; "d"; "e" ] ] "Two cycles, the second reached from the first."

                    let ring = List.init 1000 (sprintf "c%d")
                    Expect.equal (cyclicComponents ((List.last ring, List.head ring) :: List.pairwise ring)) [ set ring ] "A ring of a thousand members."

                testCase "the model's resolution: a strict superset wins, a tie and incomparable scopes conflict, the fallback, the period and the closure"
                <| fun () ->
                    let resolution (bindings: BindingCase list) (fallback: SchemeChoice option) (day: int) (scopes: string list) =
                        resolveWith { Bindings = bindings; Fallback = fallback; At = day; Scopes = scopes } None

                    let wide = binding "wide" Ours [ "s0" ] 0 None
                    let narrow = binding "narrow" Theirs [ "s0"; "s1" ] 0 None
                    Expect.equal (resolution [ wide; narrow ] None 10 [ "s0"; "s1" ]) (Ok(Some Theirs)) "The more specific binding."
                    Expect.equal (resolution [ wide; narrow ] None 10 [ "s0" ]) (Ok(Some Ours)) "Only the wide one applies."

                    let tie = binding "tie" Theirs [ "s0" ] 5 None
                    Expect.equal (resolution [ wide; tie ] None 10 [ "s0" ]) (Error(ConflictingBindings(contract, [ concept "tie"; concept "wide" ]))) "A tie."

                    let other = binding "other" Theirs [ "s1" ] 0 None
                    Expect.equal (resolution [ wide; other ] None 10 [ "s0"; "s1" ]) (Error(ConflictingBindings(contract, [ concept "other"; concept "wide" ]))) "Incomparable scopes."

                    let three = binding "three" Theirs [ "s0"; "s1" ] 0 None
                    Expect.equal (resolution [ wide; other; three ] None 10 [ "s0"; "s1" ]) (Ok(Some Theirs)) "A strict superset of both."

                    let later = binding "later" Theirs [] 20 (Some 30)
                    Expect.equal (resolution [ later ] (Some Ours) 19 []) (Ok(Some Ours)) "Before the start, the fallback."
                    Expect.equal (resolution [ later ] (Some Ours) 20 []) (Ok(Some Theirs)) "At the start, which is included."
                    Expect.equal (resolution [ later ] (Some Ours) 30 []) (Ok(Some Ours)) "At the end, which is excluded."
                    Expect.equal (resolution [ later ] None 30 []) (Ok None) "No fallback, unresolved."
                    Expect.equal (resolution [ { later with Closures = [ 25 ] } ] (Some Ours) 25 []) (Ok(Some Ours)) "Closed on day 25."
                    Expect.equal (resolution [ { later with Binds = None } ] None 25 []) (Ok None) "A binding with no scheme is skipped."
                    Expect.equal (resolution [] None 25 []) (Error(NoScheme contract)) "No binding and no fallback."

                testCase "the model's decisions on a scheme of theirs, where a route through one of our members does not connect two of theirs"
                <| fun () ->
                    let case =
                        { handWritten [ "c0"; "c1"; "c2" ] [ "c2", "c1"; "c1", "c0" ] with
                            TheirMembers = [ "c0"; "c2" ]
                            Required = [ "c0" ]
                            Resolution = { plain with Fallback = Some Theirs } }

                    Expect.equal (decide case [ "c2" ]) (U NoHierarchy) "Their scheme has no link between two of its members."
                    Expect.equal (decide case [ "c0" ]) P "c0 is named as required."
                    Expect.equal (decide case [ "c1" ]) (U OutsideScheme) "c1 is ours alone."

                    Expect.equal
                        (warnings case)
                        [ IgnoredLink(fact (concept "c1") (skosTerm "broader") (concept "c0")); IgnoredLink(fact (concept "c2") (skosTerm "broader") (concept "c1")) ]
                        "Both links leave their scheme."

                    Expect.isTrue (agrees case) "The evaluator and the model disagree."

                testCase "the model's refusals for a condition with several defects, in no order"
                <| fun () ->
                    let base' = { handWritten [ "c0"; "c1" ] [ "c1", "c0"; "c0", "c1" ] with Required = [ "c0" ] }
                    let cycle = Cycle(scheme, skosTerm "broader", concept "c0")
                    let wildcard = UnsupportedWildcard(condition, elgTerm "SingleDimensionWildcard")
                    let inAnyOrder (case: Case) = refusals case |> Set.ofList
                    Expect.equal (inAnyOrder base') (set [ cycle ]) "A cycle."
                    Expect.equal (inAnyOrder { base' with Defect = Some UnreadableNegation }) (set [ cycle; UnreadableValue(fact condition (elgTerm "negated") (Literal("yes", None, None))) ]) "A cycle and the negation."
                    Expect.equal (inAnyOrder { base' with Defect = Some OtherWildcard }) (set [ cycle; wildcard ]) "A cycle and the wildcard."
                    Expect.equal (inAnyOrder { base' with Required = []; Defect = Some OtherWildcard }) (set [ cycle; wildcard; NoConcepts condition ]) "A cycle, the wildcard and no concept."
                    Expect.equal (inAnyOrder { base' with Required = [] }) (set [ cycle; NoConcepts condition ]) "A cycle and no concept."
                    Expect.equal (inAnyOrder { base' with Defect = Some OtherStrategy }) (set [ UnsupportedStrategy(condition, elgTerm "IntervalContainment") ]) "A cycle is read only under the strategy that walks."
                    Expect.equal (inAnyOrder { base' with Matching = ByEquality }) Set.empty "A condition that does not walk is not refused for a cycle."

                    for case in [ base'; { base' with Defect = Some UnreadableNegation }; { base' with Defect = Some OtherWildcard }; { base' with Required = [] } ] do
                        Expect.isTrue (agrees case) (sprintf "%A" case.Defect) ] ]
