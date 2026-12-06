// SPDX-License-Identifier: MPL-2.0
/// Examples, each documenting one case where no law states it alone: a case for each reason for Undetermined, each refusal, each warning, the resolution of a contract's bindings, and the cases where the sketch's laws as first written do not hold under LATTICE's semantics.
module Obrys.Eligibility.Tests.ExampleTests

open System
open Expecto
open Obrys.Eligibility
open Obrys.Eligibility.Tests.Model
open Obrys.Eligibility.Tests.ModelTests

/// A small hierarchical case, with c0 at the top, c1 and c2 beneath it, c3 beneath c1. c1 is required and c3 excluded.
let private technology: Case =
    { Members = [ "c0"; "c1"; "c2"; "c3" ]
      TheirMembers = []
      Outsiders = [ "o0" ]
      Links = [ "c1", "c0"; "c2", "c0"; "c3", "c1" ]
      Stray = []
      Noise = []
      Matching = ByHierarchy
      Walked = Broader
      Required = [ "c1" ]
      Excluded = [ "c3" ]
      Candidates = []
      Negated = false
      Resolution = plain
      Defect = None }

/// The sketch's clause, "an application runs on a relational database, and not on one whose vendor has ended support", over a small scheme of technology types. The relational database is required and the unsupported one excluded beneath it. The in-house relational database is the one concept the deployment adds, beneath one of ours. The message queue is a member joined to nothing, and the mainframe file a concept outside the scheme.
let private clause: Case =
    { Members = [ "database"; "relational"; "unsupported"; "unsupported-v1"; "open"; "document"; "queue"; "in-house" ]
      TheirMembers = []
      Outsiders = [ "mainframe" ]
      Links = [ "relational", "database"; "unsupported", "relational"; "unsupported-v1", "unsupported"; "open", "relational"; "document", "database"; "in-house", "open" ]
      Stray = []
      Noise = []
      Matching = ByHierarchy
      Walked = Broader
      Required = [ "relational" ]
      Excluded = [ "unsupported" ]
      Candidates = []
      Negated = false
      Resolution = plain
      Defect = None }

/// The small scheme with a link from c0 back down to c3, which closes a cycle of c3, c1 and c0 among the members. c0 is the first of them by IRI.
let private cyclic: Case = { technology with Links = technology.Links @ [ "c0", "c3" ] }

/// The warning the plan gives for the cycle of the small scheme.
let private cycleWarning: Warning = CycleAmongMembers(scheme, skosTerm "broader", concept "c0")

let private outcome (case: Case) (values: string list) : Result<Outcome, Refusal> = evaluateCase case values |> Result.map outcomeOf

let private warned (facts: Fact list) : Result<Warning list, Refusal> =
    Evaluation.plan (reader facts) context condition |> Result.map Evaluation.warnings

let private refusal (facts: Fact list) : Refusal option =
    match Evaluation.plan (reader facts) context condition with
    | Error refused -> Some refused
    | Ok _ -> None

// ---------------------------------------------------------------------------------------------- binding resolution

let private schemeA, schemeB, schemeC = concept "scheme-a", concept "scheme-b", concept "scheme-c"
let private emea, uk = concept "emea", concept "uk"

/// A hierarchical condition whose contract has the bindings given, and c1 in each scheme as its required concept.
let private bound (bindings: Fact list) : Fact list =
    List.concat
        [ [ fact condition (elgTerm "matchStrategy") (elgTerm "HierarchicalMatch")
            fact condition (elgTerm "constrainedByContract") contract
            fact condition (elgTerm "requiredConcept") (concept "c1") ]
          [ schemeA; schemeB; schemeC ] |> List.map (fun scheme -> fact (concept "c1") (skosTerm "inScheme") scheme)
          bindings ]

let private binding (name: string) (scheme: Term) (scopes: Term list) (from: string) (until: string option) : Fact list =
    let node = concept name
    let period = concept (name + "-period")

    List.concat
        [ [ fact node (vocTerm "forContract") contract
            fact node (vocTerm "bindsScheme") scheme
            fact node (fndTerm "hasTemporalScope") period
            fact period (fndTerm "validFrom") (dateTime from) ]
          until |> Option.toList |> List.map (fun ending -> fact period (fndTerm "validTo") (dateTime ending))
          scopes |> List.map (fun scope -> fact node (vocTerm "bindingScope") scope) ]

/// The scheme a decision for c1 rests on, read from its evidence.
let private resolvedScheme (facts: Fact list) (scopes: Term list) (time: DateTimeOffset) : Result<Term option, Refusal> =
    Evaluation.evaluate (reader facts) { At = time; Scopes = Set.ofList scopes } condition (candidateFacts [ "c1" ])
    |> Result.map (fun decision ->
        decision.Evidence
        |> List.tryPick (fun found -> if found.Property = skosTerm "inScheme" then Some found.Value else None))

let private march = DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero)

[<Tests>]
let tests =
    testList
        "Examples"
        [ testList
              "A reason for each Undetermined"
              [ testCase "no candidate is MissingCandidate"
                <| fun () -> Expect.equal (outcome technology []) (Ok(U MissingCandidate)) "No candidate offered."

                testCase "two candidates are SeveralCandidates"
                <| fun () -> Expect.equal (outcome technology [ "c1"; "c2" ]) (Ok(U SeveralCandidates)) "Two candidates offered."

                testCase "two facts offering one value are one candidate"
                <| fun () ->
                    let offered = [ fact question (elgTerm "candidateConcept") (concept "c1"); fact (concept "asset") (elgTerm "candidateConcept") (concept "c1") ]
                    let decision = Evaluation.evaluate (reader (graphOf { technology with Excluded = [] })) context condition offered
                    Expect.equal (decision |> Result.map outcomeOf) (Ok P) "One value offered twice is one candidate."

                testCase "a candidate outside the scheme is OutsideScheme"
                <| fun () -> Expect.equal (outcome technology [ "o0" ]) (Ok(U OutsideScheme)) "o0 is not in the scheme."

                testCase "a candidate strictly above the exclusion is AboveExclusion (L11)"
                <| fun () -> Expect.equal (outcome technology [ "c1" ]) (Ok(U AboveExclusion)) "c1 is admitted and stands above c3."

                testCase "an unnamed member of a scheme with no link is NoHierarchy (L14)"
                <| fun () -> Expect.equal (outcome { technology with Links = [] } [ "c2" ]) (Ok(U NoHierarchy)) "c2 cannot be placed."

                testCase "a contract whose bindings do not apply, with no bound scheme, is NoApplicableBinding for every candidate (L9)"
                <| fun () ->
                    for values in [ []; [ "c1" ]; [ "c3" ]; [ "o0" ]; [ "c1"; "c2" ] ] do
                        Expect.equal (outcome { technology with Resolution = unresolved } values) (Ok(U NoApplicableBinding)) (sprintf "%A" values)

                testCase "each reason has the IRI of LATTICE's diagnostic"
                <| fun () ->
                    let executable = "https://www.nebularis.org/neuro-semantic/lattice/executable#"

                    for reason, local in
                        [ MissingCandidate, "MissingCandidate"
                          SeveralCandidates, "SeveralCandidates"
                          OutsideScheme, "OutsideScheme"
                          AboveExclusion, "AboveExclusion"
                          NoHierarchy, "NoHierarchy"
                          NoApplicableBinding, "NoApplicableBinding" ] do
                        Expect.equal reason.Iri (executable + local) local

                testCase "the other decisions of the small scheme"
                <| fun () ->
                    Expect.equal (outcome technology [ "c3" ]) (Ok D) "c3 is excluded (L10)."
                    Expect.equal (outcome technology [ "c2" ]) (Ok D) "c2 is not beneath c1."
                    Expect.equal (outcome technology [ "c0" ]) (Ok D) "c0 is above c1, not beneath it."
                    Expect.equal (outcome { technology with Excluded = [] } [ "c3" ]) (Ok P) "c3 is beneath c1." ]

          testList
              "The sketch's table of assets, row by row, under its clause"
              [ testCase "Permitted, a type beneath the required concept that is neither the exclusion nor above or beneath it, ours and the deployment's"
                <| fun () ->
                    Expect.equal (outcome clause [ "open" ]) (Ok P) "Ours."
                    Expect.equal (outcome clause [ "in-house" ]) (Ok P) "The deployment's, beneath ours."

                testCase "Denied, a type that is the exclusion or beneath it, and a member of the scheme outside the required concept"
                <| fun () ->
                    Expect.equal (outcome clause [ "unsupported" ]) (Ok D) "The exclusion (L10)."
                    Expect.equal (outcome clause [ "unsupported-v1" ]) (Ok D) "Beneath the exclusion (L10)."
                    Expect.equal (outcome clause [ "document" ]) (Ok D) "A sibling of the required concept."
                    Expect.equal (outcome clause [ "database" ]) (Ok D) "Above the required concept."
                    Expect.equal (outcome clause [ "queue" ]) (Ok D) "A member joined to nothing, in a scheme with links."

                testCase "Undetermined, no type, several types, a type outside the scheme, and the required concept itself, which is strictly above the exclusion"
                <| fun () ->
                    Expect.equal (outcome clause []) (Ok(U MissingCandidate)) "No type."
                    Expect.equal (outcome clause [ "open"; "document" ]) (Ok(U SeveralCandidates)) "Two types."
                    Expect.equal (outcome clause [ "mainframe" ]) (Ok(U OutsideScheme)) "Outside the scheme."
                    Expect.equal (outcome clause [ "relational" ]) (Ok(U AboveExclusion)) "The broad concept itself (L11)." ]

          testList
              "Where the sketch's laws as first written do not hold under LATTICE's semantics"
              [ // The law holds where the scheme already has a link, and the property says so. Over a flat scheme, L14 leaves an unnamed member Undetermined, and the first link makes the scheme one that can place it.
                testCase "adding a concept beneath a required one in a scheme with no link moves an unnamed member from Undetermined to Denied"
                <| fun () ->
                    let flat = { technology with Links = []; Excluded = [] }
                    Expect.equal (outcome flat [ "c2" ]) (Ok(U NoHierarchy)) "c2 is unplaced in a flat scheme."
                    let added = { flat with Members = flat.Members @ [ "added" ]; Links = [ "added", "c1" ] }
                    Expect.equal (outcome added [ "c2" ]) (Ok D) "With one link the scheme places c2 outside c1."

                // The scheme is read as complete (L10, L12), so a link that was the only route to an exclusion carried the Denied.
                testCase "removing the link that placed a candidate beneath an exclusion moves it from Denied to Permitted"
                <| fun () ->
                    let diamond = { technology with Links = [ "c1", "c0"; "c3", "c1"; "c2", "c3"; "c2", "c1" ] }
                    Expect.equal (outcome diamond [ "c2" ]) (Ok D) "c2 is beneath the exclusion c3."
                    Expect.equal (outcome { diamond with Links = [ "c1", "c0"; "c3", "c1"; "c2", "c1" ] } [ "c2" ]) (Ok P) "Without the link c2 is beneath c1 alone."

                testCase "removing one of two candidates moves SeveralCandidates to the other's decision"
                <| fun () ->
                    let case = { technology with Excluded = [] }
                    Expect.equal (outcome case [ "c1"; "c3" ]) (Ok(U SeveralCandidates)) "Two candidates."
                    Expect.equal (outcome case [ "c3" ]) (Ok P) "One candidate, beneath c1."

                testCase "under negation, removing a link towards the required concept moves Denied to Permitted (L16)"
                <| fun () ->
                    let case = { technology with Excluded = []; Negated = true }
                    Expect.equal (outcome case [ "c3" ]) (Ok D) "c3 is beneath c1, negated."
                    Expect.equal (outcome { case with Links = [ "c1", "c0"; "c2", "c0"; "c3", "c0" ] } [ "c3" ]) (Ok P) "Not beneath c1, negated."

                // The sketch lists "a type joined to nothing in it" as Undetermined. LATTICE's table makes it Denied where the scheme has a link, and Undetermined only outside the scheme (OutsideScheme) or over a flat one (L14).
                testCase "a member joined to nothing in a scheme with links is Denied"
                <| fun () ->
                    let case = { technology with Members = technology.Members @ [ "alone" ] }
                    Expect.equal (outcome case [ "alone" ]) (Ok D) "The otherwise row of the table." ]

          testList
              "Links that leave the scheme are ignored and listed (OB-KDR-007, addendum of 2026-12-06)"
              [ let broader (lower: string) (upper: string) = fact (concept lower) (skosTerm "broader") (concept upper)

                testCase "a link out of the scheme and one into it from a concept outside are ignored, and the plan lists both"
                <| fun () ->
                    let case = { technology with Stray = [ "c2", "o0"; "o0", "c1" ] }
                    Expect.equal (outcome case [ "c2" ]) (Ok D) "c2 is still beneath c0 alone."
                    Expect.equal (outcome case [ "c3" ]) (Ok D) "c3 is still excluded."
                    Expect.equal (outcome case [ "o0" ]) (Ok(U OutsideScheme)) "o0 is still outside the scheme."

                    Expect.equal (warned (graphOf case)) (Ok [ IgnoredLink(broader "c2" "o0"); IgnoredLink(broader "o0" "c1") ]) "Both links, sorted."

                testCase "a route from a member through a concept outside the scheme to another member does not connect them"
                <| fun () ->
                    let case = { technology with Excluded = []; Stray = [ "c2", "o0"; "o0", "c1" ] }
                    Expect.equal (outcome case [ "c2" ]) (Ok D) "c2 reaches c1 only through o0, so it is not beneath c1."
                    Expect.equal (outcome case [ "c3" ]) (Ok P) "c3 is beneath c1 within the scheme."

                testCase "a scheme whose only links are ignored ones is read as flat (L14)"
                <| fun () ->
                    let case = { technology with Links = []; Stray = [ "c2", "o0"; "o0", "c1" ] }
                    Expect.equal (outcome case [ "c2" ]) (Ok(U NoHierarchy)) "c2 cannot be placed."
                    Expect.equal (outcome case [ "c1" ]) (Ok P) "c1 is named as required."
                    Expect.equal (outcome case [ "c3" ]) (Ok D) "c3 is named as excluded (L10)."

                testCase "a cycle that passes through a concept outside the scheme is no cycle of the scheme, and the plan is built"
                <| fun () ->
                    // c3 is beneath c1 and c1 beneath c0 in the scheme, and c0 to o0 to c3 would close a cycle.
                    let case = { technology with Stray = [ "c0", "o0"; "o0", "c3" ] }
                    Expect.equal (outcome case [ "c1" ]) (Ok(U AboveExclusion)) "c1 is still strictly above c3."
                    Expect.equal (outcome case [ "c3" ]) (Ok D) "c3 is still excluded."

                    Expect.equal (warned (graphOf case)) (Ok [ IgnoredLink(broader "c0" "o0"); IgnoredLink(broader "o0" "c3") ]) "Both links of the route, and no cycle."

                testCase "a cycle that passes through a concept outside the scheme is not warned of under a match by equality"
                <| fun () ->
                    let case = { technology with Matching = ByEquality; Required = []; Stray = [ "c0", "o0"; "o0", "c3" ] }
                    Expect.equal (warned (graphOf case)) (Ok [ IgnoredLink(broader "c0" "o0"); IgnoredLink(broader "o0" "c3") ]) "Both links of the route, and no cycle."

                testCase "a link between two concepts outside the scheme is ignored and not listed"
                <| fun () ->
                    let facts = broader "o0" "o1" :: graphOf technology

                    Expect.equal (warned facts) (Ok []) "It touches no member."

                testCase "a link whose value is a literal is not read, and is listed"
                <| fun () ->
                    let link = fact (concept "c2") (skosTerm "broader") (Literal("c1", None, None))
                    let facts = link :: graphOf technology
                    Expect.equal (Evaluation.evaluate (reader facts) context condition (candidateFacts [ "c2" ]) |> Result.map outcomeOf) (Ok D) "c2 is still not beneath c1."

                    Expect.equal (warned facts) (Ok [ IgnoredLink link ]) "The literal is no member."

                testCase "a plan that reads no scheme lists no link"
                <| fun () ->
                    let exact = { technology with Matching = ByEquality; Stray = [ "c2", "o0" ] }
                    let unresolved = { technology with Resolution = unresolved; Stray = [ "c2", "o0" ] }

                    for case in [ exact; unresolved ] do
                        Expect.equal (warned (graphOf case)) (Ok []) (sprintf "%A" case.Matching) ]

          testList
              "A cycle among the members is refused only where the condition walks it (OB-KDR-007, second addendum of 2026-12-06)"
              [ testCase "a hierarchical condition on a cyclic scheme is refused for every question"
                <| fun () ->
                    let refused = Cycle(scheme, skosTerm "broader", concept "c0")
                    Expect.equal (refusal (graphOf cyclic)) (Some refused) "c0 is the first member on the cycle."

                    for values in questions cyclic @ [ []; [ "c1"; "c2" ] ] do
                        Expect.equal (outcome cyclic values) (Error refused) (sprintf "%A" values)

                for matching in [ ByEquality; ByMembership ] do
                    let exclusionsOnly = { cyclic with Matching = matching; Required = [] }

                    testCase (sprintf "a condition with exclusions only, matched %A, on a cyclic scheme decides every row of the table that applies and warns of the cycle" matching)
                    <| fun () ->
                        Expect.equal (warned (graphOf exclusionsOnly)) (Ok [ cycleWarning ]) "The cycle, and nothing else."
                        Expect.equal (outcome exclusionsOnly []) (Ok(U MissingCandidate)) "No candidate."
                        Expect.equal (outcome exclusionsOnly [ "c1"; "c2" ]) (Ok(U SeveralCandidates)) "Two candidates."
                        Expect.equal (outcome exclusionsOnly [ "o0" ]) (Ok(U OutsideScheme)) "Outside the scheme."
                        Expect.equal (outcome exclusionsOnly [ "c3" ]) (Ok D) "The exclusion (L10)."

                        for admitted in [ "c0"; "c1"; "c2" ] do
                            Expect.equal (outcome exclusionsOnly [ admitted ]) (Ok P) (sprintf "%s is a member not excluded (L12), on the cycle or not." admitted)

                        let negated = { exclusionsOnly with Negated = true }
                        Expect.equal (warned (graphOf negated)) (Ok [ cycleWarning ]) "The negated condition warns of the cycle too."
                        Expect.equal (outcome negated [ "c3" ]) (Ok P) "The exclusion, negated (L16)."
                        Expect.equal (outcome negated [ "c1" ]) (Ok D) "A member not excluded, negated (L16)."
                        Expect.equal (outcome negated [ "o0" ]) (Ok(U OutsideScheme)) "Undetermined keeps its reason (L16)."

                        let unresolved = { exclusionsOnly with Resolution = unresolved }
                        Expect.equal (warned (graphOf unresolved)) (Ok []) "No scheme was read, so no cycle is known."
                        Expect.equal (outcome unresolved [ "c1" ]) (Ok(U NoApplicableBinding)) "No binding applies (L12)."

                    testCase (sprintf "membership of the scheme is unaffected by a cycle, matched %A" matching)
                    <| fun () ->
                        let acyclic = { exclusionsOnly with Links = technology.Links }

                        for values in questions exclusionsOnly @ [ []; [ "c1"; "c2" ] ] do
                            Expect.equal (evaluateCase exclusionsOnly values) (evaluateCase acyclic values) (sprintf "%A decides as without the cycle, evidence included." values)

                testCase "a cycle of one link is warned of under a match by equality"
                <| fun () ->
                    let facts = fact (concept "c2") (skosTerm "broader") (concept "c2") :: graphOf { technology with Matching = ByEquality; Required = [] }
                    Expect.equal (warned facts) (Ok [ CycleAmongMembers(scheme, skosTerm "broader", concept "c2") ]) "c2 above itself."

                testCase "an exact condition with a required concept reads no scheme, so a cycle in it is neither refused nor warned of"
                <| fun () ->
                    let exact = { cyclic with Matching = ByEquality }
                    Expect.equal (warned (graphOf exact)) (Ok []) "No scheme was read."
                    Expect.equal (outcome exact [ "c1" ]) (Ok P) "c1 is required, by equality."
                    Expect.equal (outcome exact [ "c3" ]) (Ok D) "c3 is excluded (L10)."
                    Expect.equal (outcome exact [ "c2" ]) (Ok D) "c2 is not the required concept."

                testCase "a scheme with no cycle carries no cycle warning"
                <| fun () ->
                    for case in [ technology; { technology with Matching = ByEquality; Required = [] }; { technology with Matching = ByMembership; Required = [] } ] do
                        Expect.equal (warned (graphOf case)) (Ok []) (sprintf "%A" case.Matching)

                testCase "Match reads a warning from C#, one function for each case"
                <| fun () ->
                    let read (warning: Warning) =
                        warning.Match(Func<_, _>(fun link -> "link " + string link.Subject), Func<_, _, _, _>(fun _ _ through -> "cycle " + string through))

                    Expect.equal (read (IgnoredLink(fact (concept "c2") (skosTerm "broader") (concept "o0")))) ("link " + string (concept "c2")) ""
                    Expect.equal (read cycleWarning) ("cycle " + string (concept "c0")) "" ]

          testList
              "Refusals"
              [ let plain = graphOf technology
                let without (property: Term) = plain |> List.filter (fun found -> not (found.Subject = condition && found.Property = property))

                testCase "a condition with no match strategy"
                <| fun () -> Expect.equal (refusal (without (elgTerm "matchStrategy"))) (Some(NoMatchStrategy condition)) ""

                testCase "a condition matching by an interval or a wildcard"
                <| fun () ->
                    for strategy in [ "IntervalContainment"; "Wildcard" ] do
                        let facts = fact condition (elgTerm "matchStrategy") (elgTerm strategy) :: without (elgTerm "matchStrategy")
                        Expect.equal (refusal facts) (Some(UnsupportedStrategy(condition, elgTerm strategy))) strategy

                testCase "a condition with a wildcard policy other than NoWildcard"
                <| fun () ->
                    let facts = fact condition (elgTerm "wildcardSemantics") (elgTerm "SingleDimensionWildcard") :: without (elgTerm "wildcardSemantics")
                    Expect.equal (refusal facts) (Some(UnsupportedWildcard(condition, elgTerm "SingleDimensionWildcard"))) ""

                testCase "a condition with neither a required nor an excluded concept"
                <| fun () ->
                    let facts = without (elgTerm "requiredConcept") |> List.filter (fun found -> found.Property <> elgTerm "excludedConcept")
                    Expect.equal (refusal facts) (Some(NoConcepts condition)) ""

                testCase "two match strategies"
                <| fun () ->
                    let facts = fact condition (elgTerm "matchStrategy") (elgTerm "ExactMatch") :: plain
                    Expect.isTrue (refusal facts |> Option.exists (function SeveralValues(_, property, _) -> property = elgTerm "matchStrategy" | _ -> false)) ""

                testCase "a relation that is not declared a sub-property of skos:broader"
                <| fun () ->
                    let other = concept "partOf"
                    let facts = fact condition (elgTerm "hierarchyRelation") other :: plain
                    Expect.equal (refusal facts) (Some(UnknownRelation(condition, other))) ""

                testCase "a relation declared a sub-property of skos:broader in two steps is walked"
                <| fun () ->
                    let middle, lowest = concept "linkedTo", concept "kindOfKind"

                    let facts =
                        [ fact condition (elgTerm "hierarchyRelation") lowest
                          fact lowest subPropertyOf middle
                          fact middle subPropertyOf (skosTerm "broader")
                          fact (concept "c2") lowest (concept "c1") ]
                        @ (plain |> List.filter (fun found -> found.Property <> skosTerm "broader"))

                    let decision = Evaluation.evaluate (reader facts) context condition (candidateFacts [ "c2" ])
                    Expect.equal (decision |> Result.map outcomeOf) (Ok P) "c2 is beneath c1 by the named relation and by no skos:broader link."

                testCase "a hierarchical condition with no contract"
                <| fun () -> Expect.equal (refusal (without (elgTerm "constrainedByContract"))) (Some(NoContract condition)) ""

                testCase "a contract with neither a binding nor a bound scheme"
                <| fun () ->
                    let facts = plain |> List.filter (fun found -> found.Property <> vocTerm "boundScheme")
                    Expect.equal (refusal facts) (Some(NoScheme contract)) ""

                testCase "a cycle of one link"
                <| fun () ->
                    let facts = fact (concept "c2") (skosTerm "broader") (concept "c2") :: plain
                    Expect.equal (refusal facts) (Some(Cycle(scheme, skosTerm "broader", concept "c2"))) ""

                // The cycle check is one iterative pass (TD-06), so a chain far longer than a recursive walk's stack allows is planned, and a cycle in its middle is found and named by its first member.
                testCase "a chain of 100,000 members is planned and walked, and a cycle in its middle names its first member"
                <| fun () ->
                    let members = List.init 100000 (sprintf "c%06d")

                    let chain =
                        { technology with
                            Members = members
                            Outsiders = []
                            Links = List.pairwise members
                            Required = [ "c099999" ]
                            Excluded = [] }

                    Expect.equal (outcome chain [ "c000000" ]) (Ok P) "The bottom of the chain is beneath the required top."
                    let cyclic = { chain with Links = ("c070000", "c050000") :: chain.Links }
                    Expect.equal (refusal (graphOf cyclic)) (Some(Cycle(scheme, skosTerm "broader", concept "c050000"))) "c050000 to c070000 lie on the cycle, and c050000 is the first of them."

                testCase "a negation that is not a boolean"
                <| fun () ->
                    let value = Literal("yes", None, None)
                    Expect.equal (refusal (fact condition (elgTerm "negated") value :: plain)) (Some(UnreadableValue(fact condition (elgTerm "negated") value))) "" ]

          testList
              "Binding resolution"
              [ testCase "the binding whose scopes are a strict superset wins"
                <| fun () ->
                    let facts = bound (binding "wide" schemeA [ emea ] "2026-01-01T00:00:00Z" None @ binding "narrow" schemeB [ emea; uk ] "2026-01-01T00:00:00Z" None)
                    Expect.equal (resolvedScheme facts [ emea; uk ] march) (Ok(Some schemeB)) "The binding for EMEA and the UK is the more specific."
                    Expect.equal (resolvedScheme facts [ emea ] march) (Ok(Some schemeA)) "Only the EMEA binding applies in EMEA alone."

                testCase "two bindings with the same scopes are a conflict"
                <| fun () ->
                    let facts = bound (binding "one" schemeA [ emea ] "2026-01-01T00:00:00Z" None @ binding "two" schemeB [ emea ] "2026-02-01T00:00:00Z" None)
                    Expect.equal (resolvedScheme facts [ emea ] march) (Error(ConflictingBindings(contract, [ concept "one"; concept "two" ]))) "A tie is a conflict."

                testCase "two bindings with incomparable scopes are a conflict"
                <| fun () ->
                    let facts = bound (binding "one" schemeA [ emea ] "2026-01-01T00:00:00Z" None @ binding "two" schemeB [ uk ] "2026-01-01T00:00:00Z" None)
                    Expect.isTrue (resolvedScheme facts [ emea; uk ] march |> function Error(ConflictingBindings _) -> true | _ -> false) "Neither is a strict superset."

                testCase "with no applicable binding the contract's bound scheme is used"
                <| fun () ->
                    let facts = bound (fact contract (vocTerm "boundScheme") schemeC :: binding "later" schemeA [] "2027-01-01T00:00:00Z" None)
                    Expect.equal (resolvedScheme facts [] march) (Ok(Some schemeC)) "The binding starts after the time given."

                testCase "a binding is outside its time before its start and at its end, and in it at its start"
                <| fun () ->
                    let facts = bound (binding "spring" schemeA [] "2026-03-01T00:00:00Z" (Some "2026-06-01T00:00:00Z") @ [ fact contract (vocTerm "boundScheme") schemeC ])
                    Expect.equal (resolvedScheme facts [] (march.AddTicks -1L)) (Ok(Some schemeC)) "Before the start."
                    Expect.equal (resolvedScheme facts [] march) (Ok(Some schemeA)) "At the start, which is included."
                    Expect.equal (resolvedScheme facts [] (DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero))) (Ok(Some schemeC)) "At the end, which is excluded."

                testCase "an instant in another zone is compared as an instant"
                <| fun () ->
                    let facts = bound (binding "spring" schemeA [] "2026-03-01T02:00:00+02:00" None @ [ fact contract (vocTerm "boundScheme") schemeC ])
                    Expect.equal (resolvedScheme facts [] march) (Ok(Some schemeA)) "02:00 at +02:00 is midnight UTC."

                testCase "a closure ends a binding at its instant"
                <| fun () ->
                    let closure =
                        [ fact (concept "closure") (vocTerm "closesBinding") (concept "open")
                          fact (concept "closure") (vocTerm "closedAt") (dateTime "2026-02-01T00:00:00Z") ]

                    let facts = bound (binding "open" schemeA [] "2026-01-01T00:00:00Z" None @ closure @ [ fact contract (vocTerm "boundScheme") schemeC ])
                    Expect.equal (resolvedScheme facts [] march) (Ok(Some schemeC)) "The binding was closed in February."

                testCase "a binding with no scheme is skipped, as LATTICE's resolver skips it"
                <| fun () ->
                    let partial = binding "partial" schemeA [] "2026-01-01T00:00:00Z" None |> List.filter (fun found -> found.Property <> vocTerm "bindsScheme")
                    let facts = bound (partial @ [ fact contract (vocTerm "boundScheme") schemeC ])
                    Expect.equal (resolvedScheme facts [] march) (Ok(Some schemeC)) "The fallback applies."

                testCase "a time with no zone is refused"
                <| fun () ->
                    let facts = bound (binding "unzoned" schemeA [] "2026-01-01T00:00:00" None)
                    Expect.isTrue (resolvedScheme facts [] march |> function Error(UnreadableValue _) -> true | _ -> false) "Foundation requires a zone."

                testCase "no applicable binding and no bound scheme is NoApplicableBinding"
                <| fun () ->
                    let facts = bound (binding "later" schemeA [] "2027-01-01T00:00:00Z" None)

                    let decision = Evaluation.evaluate (reader facts) { At = march; Scopes = Set.empty } condition (candidateFacts [ "c1" ])
                    Expect.equal (decision |> Result.map outcomeOf) (Ok(U NoApplicableBinding)) "" ]

          testList
              "The decision from C#"
              [ testCase "Match calls the function for the decision's case with its evidence"
                <| fun () ->
                    let evidence = [ fact question (elgTerm "candidateConcept") (concept "c1") ]

                    let read (decision: Decision) =
                        decision.Match(
                            Func<_, _>(fun found -> sprintf "P%d" found.Count),
                            Func<_, _>(fun found -> sprintf "D%d" found.Count),
                            Func<_, _, _>(fun reason found -> sprintf "U%s%d" reason.Iri found.Count)
                        )

                    Expect.equal (read (Permitted evidence)) "P1" ""
                    Expect.equal (read (Denied [])) "D0" ""
                    Expect.equal (read (Undetermined(NoHierarchy, evidence))) (sprintf "U%s1" NoHierarchy.Iri) "" ] ]
