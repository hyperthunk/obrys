// SPDX-License-Identifier: MPL-2.0
/// A generated case, the graph it stands for, a reader of our own over a list of facts, and a model that decides a case from sets and a parent map (OB-KDR-005, decision 2). The model is written from LATTICE's decision table (Eligibility README, 5.1) and shares no code with the evaluator.
module Obrys.Eligibility.Tests.Model

open System
open Obrys.Eligibility

/// How the case's condition matches.
type Matching =
    | ByEquality
    | ByMembership
    | ByHierarchy

/// The relation a hierarchical condition walks, skos:broader or a property of ours declared a sub-property of it.
type Walked =
    | Broader
    | KindOf

/// A condition, a scheme and the candidates one question offers, named by short words that become example.org IRIs.
type Case =
    { Members: string list
      /// Concepts that are not in the scheme.
      Outsiders: string list
      /// Links of the walked relation, narrower then broader, each between two members. They may close a cycle among the members.
      Links: (string * string) list
      /// Links of the walked relation with at least one end outside the scheme, which the plan ignores and lists (OB-KDR-007, addendum of 2026-12-06). One may close a route from a member through a concept outside the scheme back to a member.
      Stray: (string * string) list
      /// Links of the other relation, which the walk must not read. Each is between two members and points to an earlier one, so it never makes a cycle.
      Noise: (string * string) list
      Matching: Matching
      Walked: Walked
      Required: string list
      Excluded: string list
      /// The values the question offers. A value may repeat and may be outside the scheme.
      Candidates: string list
      Negated: bool
      /// The contract has one binding that does not apply at the time given, and no bound scheme.
      Unresolved: bool }

// ---------------------------------------------------------------------------------------------- terms

let private ex = "https://example.org/obrys/test/"
let private elg = "https://www.nebularis.org/neuro-semantic/lattice/eligibility#"
let private voc = "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#"
let private fnd = "https://www.nebularis.org/neuro-semantic/lattice/foundation#"
let private skos = "http://www.w3.org/2004/02/skos/core#"

let concept (name: string) : Term = Iri(ex + name)
let condition: Term = Iri(ex + "condition")
let question: Term = Iri(ex + "question")
let scheme: Term = Iri(ex + "scheme")
let contract: Term = Iri(ex + "contract")
let binding: Term = Iri(ex + "binding")
let period: Term = Iri(ex + "period")
let kindOf: Term = Iri(ex + "kindOf")

let elgTerm (local: string) : Term = Iri(elg + local)
let vocTerm (local: string) : Term = Iri(voc + local)
let fndTerm (local: string) : Term = Iri(fnd + local)
let skosTerm (local: string) : Term = Iri(skos + local)
let subPropertyOf: Term = Iri "http://www.w3.org/2000/01/rdf-schema#subPropertyOf"

let dateTime (text: string) : Term = Literal(text, None, Some "http://www.w3.org/2001/XMLSchema#dateTime")
let boolean (text: string) : Term = Literal(text, None, Some "http://www.w3.org/2001/XMLSchema#boolean")

let fact (subject: Term) (property: Term) (value: Term) : Fact = { Subject = subject; Property = property; Value = value }

/// The time every generated case is resolved at, and the context with no scope.
let at: DateTimeOffset = DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero)
let context: ResolutionContext = { At = at; Scopes = Set.empty }

// ---------------------------------------------------------------------------------------------- the graph

let relationOf (case: Case) : Term =
    match case.Walked with
    | Broader -> skosTerm "broader"
    | KindOf -> kindOf

let private otherRelation (case: Case) : Term =
    match case.Walked with
    | Broader -> kindOf
    | KindOf -> skosTerm "broader"

/// The facts a question offers its candidates by.
let candidateFacts (values: string list) : Fact list =
    values |> List.map (fun value -> fact question (elgTerm "candidateConcept") (concept value))

/// The graph a case stands for, without the question's facts.
let graphOf (case: Case) : Fact list =
    let strategy =
        match case.Matching with
        | ByEquality -> "ExactMatch"
        | ByMembership -> "SetMembership"
        | ByHierarchy -> "HierarchicalMatch"

    let resolution =
        if case.Unresolved then
            // A binding that starts after the time every case is resolved at, so none applies.
            [ fact binding (vocTerm "forContract") contract
              fact binding (vocTerm "bindsScheme") scheme
              fact binding (fndTerm "hasTemporalScope") period
              fact period (fndTerm "validFrom") (dateTime "2030-01-01T00:00:00Z") ]
        else
            [ fact contract (vocTerm "boundScheme") scheme ]

    List.concat
        [ [ fact condition (elgTerm "matchStrategy") (elgTerm strategy)
            fact condition (elgTerm "wildcardSemantics") (elgTerm "NoWildcard")
            fact condition (elgTerm "constrainedByContract") contract
            fact kindOf subPropertyOf (skosTerm "broader") ]
          (match case.Walked with
           | KindOf -> [ fact condition (elgTerm "hierarchyRelation") kindOf ]
           | Broader -> [])
          (if case.Negated then [ fact condition (elgTerm "negated") (boolean "true") ] else [])
          case.Required |> List.map (fun name -> fact condition (elgTerm "requiredConcept") (concept name))
          case.Excluded |> List.map (fun name -> fact condition (elgTerm "excludedConcept") (concept name))
          resolution
          case.Members |> List.map (fun name -> fact (concept name) (skosTerm "inScheme") scheme)
          case.Outsiders |> List.map (fun name -> fact (concept name) (Iri "http://www.w3.org/1999/02/22-rdf-syntax-ns#type") (skosTerm "Concept"))
          case.Links @ case.Stray |> List.map (fun (lower, upper) -> fact (concept lower) (relationOf case) (concept upper))
          case.Noise |> List.map (fun (lower, upper) -> fact (concept lower) (otherRelation case) (concept upper)) ]

/// A reader of our own over a list of facts. It answers in the order the facts are given, so a permutation of them reaches the plan.
type MemoryReader(facts: Fact list) =
    let held = List.distinct facts

    interface IGraphReader with
        member _.Objects(subject, property) =
            held |> List.filter (fun found -> found.Subject = subject && found.Property = property) |> List.map (fun found -> found.Value) |> List.distinct

        member _.Subjects(property, value) =
            held |> List.filter (fun found -> found.Property = property && found.Value = value) |> List.map (fun found -> found.Subject) |> List.distinct

let reader (facts: Fact list) : IGraphReader = MemoryReader facts :> IGraphReader

// ---------------------------------------------------------------------------------------------- the model

/// The decision's kind the model gives, with the reason where it is Undetermined.
type Outcome =
    | P
    | D
    | U of Reason

/// The decision's kind and reason, with its evidence left out.
let outcomeOf (decision: Decision) : Outcome =
    match decision with
    | Permitted _ -> P
    | Denied _ -> D
    | Undetermined(reason, _) -> U reason

/// The links of the walked relation whose two ends are members, the only ones a decision reads (L9, restricted to the scheme).
let within (case: Case) : (string * string) list =
    let members = Set.ofList case.Members
    case.Links @ case.Stray |> List.filter (fun (lower, upper) -> members.Contains lower && members.Contains upper)

/// A concept and every concept above it by the links within the scheme, as the least fixed point of a set.
let up (case: Case) (start: string) : Set<string> =
    let inner = within case

    let rec grow (found: Set<string>) =
        let next = Set.union found (inner |> List.filter (fun (lower, _) -> found.Contains lower) |> List.map snd |> Set.ofList)
        if next = found then found else grow next

    grow (Set.singleton start)

/// Whether the case's condition needs its scheme, which it does under hierarchical match and for exclusions only.
let needsScheme (case: Case) : bool =
    case.Matching = ByHierarchy || List.isEmpty case.Required

/// The model's decision for the values a question offers.
let decide (case: Case) (values: string list) : Outcome =
    let members = Set.ofList case.Members
    let hierarchical = case.Matching = ByHierarchy

    let plain =
        if needsScheme case && case.Unresolved then
            U NoApplicableBinding
        else
            match List.distinct values with
            | [] -> U MissingCandidate
            | [ candidate ] ->
                let above = up case candidate
                let atOrBelow (named: string) = if hierarchical then above.Contains named else named = candidate
                let strictlyAbove (excluded: string) = members.Contains excluded && excluded <> candidate && (up case excluded).Contains candidate

                if needsScheme case && not (members.Contains candidate) then U OutsideScheme
                elif List.exists atOrBelow case.Excluded then D
                elif hierarchical && List.isEmpty (within case) then (if List.contains candidate case.Required then P else U NoHierarchy)
                elif not (List.isEmpty case.Required || List.exists atOrBelow case.Required) then D
                elif hierarchical && List.exists strictlyAbove case.Excluded then U AboveExclusion
                else P
            | _ -> U SeveralCandidates

    match case.Negated, plain with
    | true, P -> D
    | true, D -> P
    | _ -> plain

/// Whether the plan reads the scheme, and so the links among its members, which it does where the condition needs it, its contract resolves, and the relation it reads is the case's. A condition that does not walk reads skos:broader, whatever relation it names.
let readsScheme (case: Case) : bool =
    needsScheme case && not case.Unresolved && (case.Matching = ByHierarchy || case.Walked = Broader)

/// The first member, in the order of their IRIs, that lies on a cycle of the links within the scheme, where the plan reads the scheme. A cycle that passes through a concept outside the scheme is not one.
let cycleThrough (case: Case) : string option =
    if readsScheme case then
        within case
        |> List.filter (fun (lower, upper) -> (up case upper).Contains lower)
        |> List.map fst
        |> List.sort
        |> List.tryHead
    else
        None

/// The refusal the plan gives for a case, a cycle among the members under hierarchical match (L9), and none otherwise.
let refusal (case: Case) : Refusal option =
    match case.Matching, cycleThrough case with
    | ByHierarchy, Some through -> Some(Cycle(scheme, relationOf case, concept through))
    | _ -> None

/// The model's answer for the values a question offers, the refusal where the plan refuses.
let answer (case: Case) (values: string list) : Result<Outcome, Refusal> =
    match refusal case with
    | Some refused -> Error refused
    | None -> Ok(decide case values)

/// The warnings the plan gives where it builds: the cycle among the members, under a condition that does not walk, then each stray link of the relation the plan reads with at least one end in the scheme, sorted. A link between two concepts outside it is ignored and not listed.
let warnings (case: Case) : Warning list =
    let members = Set.ofList case.Members

    if readsScheme case then
        let cycle =
            cycleThrough case
            |> Option.map (fun through -> CycleAmongMembers(scheme, relationOf case, concept through))
            |> Option.toList

        let links =
            case.Stray
            |> List.filter (fun (lower, upper) -> members.Contains lower || members.Contains upper)
            |> List.map (fun (lower, upper) -> fact (concept lower) (relationOf case) (concept upper))
            |> List.distinct
            |> List.sort
            |> List.map IgnoredLink

        cycle @ links
    else
        []

/// Every concept the case names, each offered alone, and the case's own candidates.
let questions (case: Case) : string list list =
    case.Candidates :: (case.Members @ case.Outsiders |> List.map List.singleton)
