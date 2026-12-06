// SPDX-License-Identifier: MPL-2.0
/// A generated case, the graph it stands for, a reader of our own over a list of facts, and a model that decides a case from sets and a parent map (OB-KDR-005, decision 2). The model is written from LATTICE's decision table (Eligibility README, 5.1), the resolution of a scheme contract (Vocabulary README, 5.1) and the order in which the plan reads a condition, and shares no code with the evaluator. It finds what lies above a concept by growing a set from a frontier, memoised for each concept, and finds cycles as strongly connected components, so it answers for a scheme of a thousand members in reasonable time.
module Obrys.Eligibility.Tests.Model

open System
open System.Collections.Generic
open System.Globalization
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

/// One of the two schemes a case holds, ours or theirs, whose members are some of ours.
type SchemeChoice =
    | Ours
    | Theirs

/// A binding of the condition's contract. A day counts from `origin`.
type BindingCase =
    { Name: string
      /// The scheme it binds, or none where it names no scheme, which the resolver skips.
      Binds: SchemeChoice option
      /// The first day of its validity, included, and the day it ends, excluded, or none where it has no temporal scope, which the resolver skips.
      Period: (int * int option) option
      /// The days on which closures of the binding take effect.
      Closures: int list
      Scopes: string list
      /// The offset in minutes its instants are written in. The instant is the same in every zone.
      Zone: int }

/// How the condition's contract resolves: its bindings, the scheme it binds as a fallback, and the day and scopes of the context.
type Resolution =
    { Bindings: BindingCase list
      Fallback: SchemeChoice option
      At: int
      Scopes: string list }

/// A defect of the condition or its contract, which the plan refuses where it reads it.
type Defect =
    | NoStrategy
    | OtherStrategy
    | TwoStrategies
    | OtherWildcard
    | UndeclaredRelation
    | NoContractNamed
    | UnreadableNegation
    | UnzonedBinding

/// A condition, the schemes it may resolve to and the candidates one question offers, named by short words that become example.org IRIs.
type Case =
    { /// The members of our scheme.
      Members: string list
      /// The members of their scheme, some of ours.
      TheirMembers: string list
      /// Concepts that are in neither scheme.
      Outsiders: string list
      /// Links of the walked relation, narrower then broader, each between two of our members. They may close cycles among the members, of any length, a link to itself included.
      Links: (string * string) list
      /// Links of the walked relation with at least one end outside our scheme, which the plan ignores and lists (OB-KDR-007, addendum of 2026-12-06). They may route from a member through concepts outside the scheme to another member, and close a cycle through them.
      Stray: (string * string) list
      /// Links of the other relation between any two concepts, which a walk must not read. They may close cycles.
      Noise: (string * string) list
      Matching: Matching
      Walked: Walked
      Required: string list
      Excluded: string list
      /// The values the question offers. A value may repeat and may be outside the scheme.
      Candidates: string list
      Negated: bool
      Resolution: Resolution
      Defect: Defect option }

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
let theirScheme: Term = Iri(ex + "their-scheme")
let contract: Term = Iri(ex + "contract")
let kindOf: Term = Iri(ex + "kindOf")

let elgTerm (local: string) : Term = Iri(elg + local)
let vocTerm (local: string) : Term = Iri(voc + local)
let fndTerm (local: string) : Term = Iri(fnd + local)
let skosTerm (local: string) : Term = Iri(skos + local)
let subPropertyOf: Term = Iri "http://www.w3.org/2000/01/rdf-schema#subPropertyOf"

let dateTime (text: string) : Term = Literal(text, None, Some "http://www.w3.org/2001/XMLSchema#dateTime")
let boolean (text: string) : Term = Literal(text, None, Some "http://www.w3.org/2001/XMLSchema#boolean")

let fact (subject: Term) (property: Term) (value: Term) : Fact = { Subject = subject; Property = property; Value = value }

let schemeOf (choice: SchemeChoice) : Term =
    match choice with
    | Ours -> scheme
    | Theirs -> theirScheme

let scopeTerm (name: string) : Term = concept ("scope-" + name)

/// The day every generated day counts from.
let origin: DateTimeOffset = DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)

/// The instant of a day, written as an xsd:dateTime in a zone of the given offset in minutes.
let instantText (zone: int) (day: int) : string =
    origin.AddDays(float day).ToOffset(TimeSpan.FromMinutes(float zone)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)

/// A day written with no zone, which names no instant.
let unzonedText (day: int) : string =
    origin.AddDays(float day).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)

/// The day of the time the examples are resolved at, 2026-12-05.
let atDay = 338

/// The time the examples are resolved at, and the context with no scope.
let at: DateTimeOffset = origin.AddDays(float atDay)
let context: ResolutionContext = { At = at; Scopes = Set.empty }

/// A contract with no binding and our scheme bound as its fallback.
let plain: Resolution = { Bindings = []; Fallback = Some Ours; At = atDay; Scopes = [] }

/// A contract with one binding that starts after the day of the context, in 2030, and no fallback, so no scheme applies.
let unresolved: Resolution =
    { Bindings = [ { Name = "binding"; Binds = Some Ours; Period = Some(1461, None); Closures = []; Scopes = []; Zone = 0 } ]
      Fallback = None
      At = atDay
      Scopes = [] }

/// The context a case is resolved in.
let contextOf (case: Case) : ResolutionContext =
    { At = origin.AddDays(float case.Resolution.At); Scopes = case.Resolution.Scopes |> List.map scopeTerm |> Set.ofList }

// ---------------------------------------------------------------------------------------------- the graph

let relationOf (case: Case) : Term =
    match case.Walked with
    | Broader -> skosTerm "broader"
    | KindOf -> kindOf

let otherRelation (case: Case) : Term =
    match case.Walked with
    | Broader -> kindOf
    | KindOf -> skosTerm "broader"

/// The relation the plan reads the scheme by: the walked one under hierarchical match, and skos:broader for a match by equality, whatever relation the case names.
let readRelation (case: Case) : Term =
    if case.Matching = ByHierarchy then relationOf case else skosTerm "broader"

/// The links of a relation in the case's graph.
let linksOf (case: Case) (relation: Term) : (string * string) list =
    (if relation = relationOf case then case.Links @ case.Stray else [])
    @ (if relation = otherRelation case then case.Noise else [])

let strategyName (matching: Matching) : string =
    match matching with
    | ByEquality -> "ExactMatch"
    | ByMembership -> "SetMembership"
    | ByHierarchy -> "HierarchicalMatch"

/// The second strategy the defect TwoStrategies names, one the plan decides and other than the case's.
let secondStrategy (matching: Matching) : string =
    match matching with
    | ByHierarchy -> "ExactMatch"
    | _ -> "HierarchicalMatch"

let bindingNode (binding: BindingCase) : Term = concept binding.Name
let periodNode (binding: BindingCase) : Term = concept (binding.Name + "-period")

/// The binding the defect UnzonedBinding writes without a zone: the first, by its IRI, that names a scheme and a period.
let unzonedBinding (case: Case) : BindingCase option =
    if case.Defect = Some UnzonedBinding then
        case.Resolution.Bindings
        |> List.filter (fun binding -> Option.isSome binding.Binds && Option.isSome binding.Period)
        |> List.sortBy (fun binding -> binding.Name)
        |> List.tryHead
    else
        None

let private bindingFacts (case: Case) (binding: BindingCase) : Fact list =
    let node = bindingNode binding
    let unzoned = unzonedBinding case = Some binding

    List.concat
        [ [ fact node (vocTerm "forContract") contract ]
          binding.Binds |> Option.map (fun choice -> fact node (vocTerm "bindsScheme") (schemeOf choice)) |> Option.toList
          binding.Scopes |> List.map (fun scope -> fact node (vocTerm "bindingScope") (scopeTerm scope))
          (match binding.Period with
           | None -> []
           | Some(from, until) ->
               let period = periodNode binding
               let start = if unzoned then unzonedText from else instantText binding.Zone from

               [ fact node (fndTerm "hasTemporalScope") period; fact period (fndTerm "validFrom") (dateTime start) ]
               @ (until |> Option.map (fun day -> fact period (fndTerm "validTo") (dateTime (instantText binding.Zone day))) |> Option.toList))
          binding.Closures
          |> List.mapi (fun index day ->
              let closure = concept (sprintf "%s-closure-%d" binding.Name index)
              [ fact closure (vocTerm "closesBinding") node; fact closure (vocTerm "closedAt") (dateTime (instantText binding.Zone day)) ])
          |> List.concat ]

/// The facts a question offers its candidates by.
let candidateFacts (values: string list) : Fact list =
    values |> List.map (fun value -> fact question (elgTerm "candidateConcept") (concept value))

/// The graph a case stands for, without the question's facts.
let graphOf (case: Case) : Fact list =
    let strategy = fact condition (elgTerm "matchStrategy") (elgTerm (strategyName case.Matching))

    let strategies =
        match case.Defect with
        | Some NoStrategy -> []
        | Some OtherStrategy -> [ fact condition (elgTerm "matchStrategy") (elgTerm "IntervalContainment") ]
        | Some TwoStrategies -> [ strategy; fact condition (elgTerm "matchStrategy") (elgTerm (secondStrategy case.Matching)) ]
        | _ -> [ strategy ]

    let wildcard = if case.Defect = Some OtherWildcard then "SingleDimensionWildcard" else "NoWildcard"

    let negation =
        match case.Defect, case.Negated with
        | Some UnreadableNegation, _ -> [ fact condition (elgTerm "negated") (Literal("yes", None, None)) ]
        | _, true -> [ fact condition (elgTerm "negated") (boolean "true") ]
        | _, false -> []

    List.concat
        [ strategies
          [ fact condition (elgTerm "wildcardSemantics") (elgTerm wildcard) ]
          (if case.Defect = Some NoContractNamed then [] else [ fact condition (elgTerm "constrainedByContract") contract ])
          (if case.Defect = Some UndeclaredRelation then [] else [ fact kindOf subPropertyOf (skosTerm "broader") ])
          (match case.Walked with
           | KindOf -> [ fact condition (elgTerm "hierarchyRelation") kindOf ]
           | Broader -> [])
          negation
          case.Required |> List.map (fun name -> fact condition (elgTerm "requiredConcept") (concept name))
          case.Excluded |> List.map (fun name -> fact condition (elgTerm "excludedConcept") (concept name))
          case.Resolution.Fallback |> Option.map (fun choice -> fact contract (vocTerm "boundScheme") (schemeOf choice)) |> Option.toList
          case.Resolution.Bindings |> List.collect (bindingFacts case)
          case.Members |> List.map (fun name -> fact (concept name) (skosTerm "inScheme") scheme)
          case.TheirMembers |> List.map (fun name -> fact (concept name) (skosTerm "inScheme") theirScheme)
          case.Outsiders |> List.map (fun name -> fact (concept name) (Iri "http://www.w3.org/1999/02/22-rdf-syntax-ns#type") (skosTerm "Concept"))
          case.Links @ case.Stray |> List.map (fun (lower, upper) -> fact (concept lower) (relationOf case) (concept upper))
          case.Noise |> List.map (fun (lower, upper) -> fact (concept lower) (otherRelation case) (concept upper)) ]

/// A reader of our own over a list of facts, indexed once. It answers in the order the facts are given, so a permutation of them reaches the plan.
type MemoryReader(facts: Fact list) =
    let held = List.distinct facts

    let index (key: Fact -> Term * Term) (value: Fact -> Term) : IReadOnlyDictionary<Term * Term, Term list> =
        held |> List.groupBy key |> List.map (fun (found, group) -> found, group |> List.map value) |> readOnlyDict

    let bySubject = index (fun found -> found.Subject, found.Property) (fun found -> found.Value)
    let byValue = index (fun found -> found.Property, found.Value) (fun found -> found.Subject)

    let lookup (table: IReadOnlyDictionary<Term * Term, Term list>) (key: Term * Term) : Term list =
        match table.TryGetValue key with
        | true, found -> found
        | _ -> []

    interface IGraphReader with
        member _.Objects(subject, property) = lookup bySubject (subject, property)
        member _.Subjects(property, value) = lookup byValue (property, value)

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

/// A function from a concept to the set of it and every concept above it by the links, each answer grown from a frontier until nothing new is found, and kept.
let aboveOver (links: (string * string) list) : string -> Set<string> =
    let parents = links |> List.groupBy fst |> List.map (fun (lower, group) -> lower, group |> List.map snd) |> Map.ofList
    // A property asks for the same concept many times over a scheme of up to a thousand members, so each answer is kept in a cache local to the function returned.
    let cache = Dictionary<string, Set<string>>()

    let rec grow (found: Set<string>) (frontier: Set<string>) =
        if Set.isEmpty frontier then
            found
        else
            let next = frontier |> Seq.collect (fun concept -> Map.tryFind concept parents |> Option.defaultValue []) |> Set.ofSeq
            let fresh = Set.difference next found
            grow (Set.union found fresh) fresh

    fun start ->
        match cache.TryGetValue start with
        | true, found -> found
        | _ ->
            let found = grow (Set.singleton start) (Set.singleton start)
            cache[start] <- found
            found

/// The strongly connected components of the links that hold a cycle, each of more than one concept or of one with a link to itself, by Kosaraju's two passes.
let cyclicComponents (links: (string * string) list) : Set<string> list =
    let adjacency (pairs: (string * string) list) =
        pairs |> List.groupBy fst |> List.map (fun (from, group) -> from, group |> List.map snd) |> Map.ofList

    let forward = adjacency links
    let backward = adjacency (links |> List.map (fun (lower, upper) -> upper, lower))
    let next (table: Map<string, string list>) (node: string) = Map.tryFind node table |> Option.defaultValue []
    let selfLinked = links |> List.filter (fun (lower, upper) -> lower = upper) |> List.map fst |> Set.ofList
    // Two depth-first passes over up to a thousand members, so the visited sets and the finishing order are mutable and local.
    let visited = HashSet<string>()
    let finished = Stack<string>()

    let rec finish (node: string) =
        if visited.Add node then
            for upper in next forward node do
                finish upper

            finished.Push node

    for lower, upper in links do
        finish lower
        finish upper

    let assigned = HashSet<string>()

    let rec collect (node: string) (found: string list) =
        if assigned.Add node then next backward node |> List.fold (fun acc lower -> collect lower acc) (node :: found) else found

    [ for node in finished do
          if not (assigned.Contains node) then
              let componentFound = collect node [] |> Set.ofList

              if componentFound.Count > 1 || selfLinked.Contains node then
                  yield componentFound ]

/// Whether the case's condition needs its scheme, which it does under hierarchical match and for exclusions only.
let needsScheme (case: Case) : bool =
    case.Matching = ByHierarchy || List.isEmpty case.Required

/// What the condition's contract gave the plan.
type SchemeState =
    | NotNeeded
    | Unresolved
    | Resolved of SchemeChoice

/// The scheme the contract resolves to (Vocabulary README, 5.1). A binding applies where its scopes are among the context's and the context's day lies in its period and before each closure. The one applicable binding whose scopes strictly contain every other's wins, and with none applicable the fallback is used. With no binding at all and no fallback the contract names no scheme.
let resolveWith (resolution: Resolution) (unzoned: BindingCase option) : Result<SchemeChoice option, Refusal> =
    if List.isEmpty resolution.Bindings then
        match resolution.Fallback with
        | Some choice -> Ok(Some choice)
        | None -> Error(NoScheme contract)
    else
        match unzoned with
        | Some binding ->
            let from = binding.Period |> Option.map fst |> Option.defaultValue 0
            Error(UnreadableValue(fact (periodNode binding) (fndTerm "validFrom") (dateTime (unzonedText from))))
        | None ->
            let scopes (binding: BindingCase) = Set.ofList binding.Scopes
            let context = Set.ofList resolution.Scopes

            let live =
                resolution.Bindings
                |> List.choose (fun binding ->
                    match binding.Binds, binding.Period with
                    | Some choice, Some(from, until) ->
                        let ends = Option.toList until @ binding.Closures

                        if Set.isSubset (scopes binding) context && from <= resolution.At && List.forall (fun ending -> resolution.At < ending) ends then
                            Some(binding, choice)
                        else
                            None
                    | _ -> None)

            let dominates (winner: BindingCase) =
                live |> List.forall (fun (other, _) -> other.Name = winner.Name || Set.isProperSuperset (scopes winner) (scopes other))

            match live, live |> List.filter (fst >> dominates) with
            | [], _ -> Ok resolution.Fallback
            | _, [ (_, choice) ] -> Ok(Some choice)
            | _ ->
                let undominated =
                    live
                    |> List.filter (fun (binding, _) -> not (live |> List.exists (fun (other, _) -> Set.isProperSuperset (scopes other) (scopes binding))))
                    |> List.map (fun (binding, _) -> binding.Name)
                    |> List.sort
                    |> List.map concept

                Error(ConflictingBindings(contract, undominated))

/// The scheme the case's contract resolves to.
let resolve (case: Case) : Result<SchemeChoice option, Refusal> = resolveWith case.Resolution (unzonedBinding case)

/// What the model reads of a case once, so a property can ask many questions of a large case.
type Analysis =
    { Case: Case
      State: Result<SchemeState, Refusal>
      /// The members of the scheme the contract resolved to, empty where it resolved to none.
      Members: Set<string>
      /// The links of the relation the plan reads whose two ends are members (L9, restricted to the scheme).
      Within: (string * string) list
      /// A concept and every concept above it by the links within the scheme.
      Above: string -> Set<string>
      /// The components of the links within the scheme that hold a cycle.
      Cycles: Set<string> list }

let analyse (case: Case) : Analysis =
    let state =
        if not (needsScheme case) then Ok NotNeeded
        elif case.Defect = Some NoContractNamed then Error(NoContract condition)
        else
            resolve case
            |> Result.map (fun resolved ->
                match resolved with
                | Some choice -> Resolved choice
                | None -> Unresolved)

    let members =
        match state with
        | Ok(Resolved Ours) -> Set.ofList case.Members
        | Ok(Resolved Theirs) -> Set.ofList case.TheirMembers
        | _ -> Set.empty

    let within =
        linksOf case (readRelation case) |> List.filter (fun (lower, upper) -> members.Contains lower && members.Contains upper)

    { Case = case
      State = state
      Members = members
      Within = within
      Above = aboveOver within
      Cycles = cyclicComponents within }

/// The first member, in the order of their IRIs, on a cycle of the links within the scheme.
let firstOnCycle (analysis: Analysis) : string option =
    Set.unionMany analysis.Cycles |> Set.toList |> List.tryHead

/// The refusals that apply to a case, any one of which the plan may give, since the order in which it reads a condition is not part of its contract. Where the strategy cannot be read, a refusal that rests on it does not apply: the relation, a cycle, and the scheme unless the condition names no required concept.
let refusalsOf (analysis: Analysis) : Refusal list =
    let case = analysis.Case

    let strategy =
        match case.Defect with
        | Some NoStrategy -> Some(NoMatchStrategy condition)
        | Some TwoStrategies ->
            Some(SeveralValues(condition, elgTerm "matchStrategy", List.sort [ elgTerm (strategyName case.Matching); elgTerm (secondStrategy case.Matching) ]))
        | Some OtherStrategy -> Some(UnsupportedStrategy(condition, elgTerm "IntervalContainment"))
        | _ -> None

    let wildcard =
        if case.Defect = Some OtherWildcard then Some(UnsupportedWildcard(condition, elgTerm "SingleDimensionWildcard")) else None

    let concepts =
        if List.isEmpty case.Required && List.isEmpty case.Excluded then Some(NoConcepts condition) else None

    let relation =
        if case.Matching = ByHierarchy && case.Walked = KindOf && case.Defect = Some UndeclaredRelation then Some(UnknownRelation(condition, kindOf)) else None

    let schemeRefused =
        match analysis.State with
        | Error refused -> Some refused
        | _ -> None

    let cycle =
        match analysis.State with
        | Ok(Resolved choice) when case.Matching = ByHierarchy ->
            firstOnCycle analysis |> Option.map (fun through -> Cycle(schemeOf choice, readRelation case, concept through))
        | _ -> None

    let negation =
        if case.Defect = Some UnreadableNegation then Some(UnreadableValue(fact condition (elgTerm "negated") (Literal("yes", None, None)))) else None

    let onStrategy =
        if Option.isNone strategy then [ relation; schemeRefused; cycle ]
        elif List.isEmpty case.Required then [ schemeRefused ]
        else []

    [ strategy; wildcard; concepts ] @ onStrategy @ [ negation ] |> List.choose id

/// One refusal that applies to a case, or none where the plan builds.
let refusalOf (analysis: Analysis) : Refusal option = refusalsOf analysis |> List.tryHead

/// The model's decision for the values a question offers, where the plan builds.
let decideWith (analysis: Analysis) (values: string list) : Outcome =
    let case = analysis.Case
    let hierarchical = case.Matching = ByHierarchy

    let plain =
        match analysis.State with
        | Ok Unresolved -> U NoApplicableBinding
        | _ ->
            match List.distinct values with
            | [] -> U MissingCandidate
            | [ candidate ] ->
                let placed =
                    match analysis.State with
                    | Ok(Resolved _) -> true
                    | _ -> false

                let above = if hierarchical then analysis.Above candidate else Set.singleton candidate
                let atOrBelow (named: string) = above.Contains named

                let strictlyAbove (excluded: string) =
                    analysis.Members.Contains excluded && excluded <> candidate && (analysis.Above excluded).Contains candidate

                if placed && not (analysis.Members.Contains candidate) then U OutsideScheme
                elif List.exists atOrBelow case.Excluded then D
                elif hierarchical && List.isEmpty analysis.Within then (if List.contains candidate case.Required then P else U NoHierarchy)
                elif not (List.isEmpty case.Required || List.exists atOrBelow case.Required) then D
                elif hierarchical && List.exists strictlyAbove case.Excluded then U AboveExclusion
                else P
            | _ -> U SeveralCandidates

    match case.Negated, plain with
    | true, P -> D
    | true, D -> P
    | _ -> plain

/// The model's answer for the values a question offers, the refusals that apply where the plan refuses.
let answerWith (analysis: Analysis) (values: string list) : Result<Outcome, Refusal list> =
    match refusalsOf analysis with
    | [] -> Ok(decideWith analysis values)
    | refusals -> Error refusals

/// The warnings the plan gives where it builds and reads a scheme: the cycle among the members, under a condition that does not walk, then each link of the relation it reads with one end a member and the other not, sorted.
let warningsWith (analysis: Analysis) : Warning list =
    match analysis.State, refusalOf analysis with
    | Ok(Resolved choice), None ->
        let relation = readRelation analysis.Case

        let cycle =
            if analysis.Case.Matching = ByHierarchy then
                []
            else
                firstOnCycle analysis |> Option.map (fun through -> CycleAmongMembers(schemeOf choice, relation, concept through)) |> Option.toList

        let ignored =
            linksOf analysis.Case relation
            |> List.filter (fun (lower, upper) -> analysis.Members.Contains lower <> analysis.Members.Contains upper)
            |> List.map (fun (lower, upper) -> fact (concept lower) relation (concept upper))
            |> List.distinct
            |> List.sort
            |> List.map IgnoredLink

        cycle @ ignored
    | _ -> []

/// A concept and every concept above it by the links within the resolved scheme.
let up (case: Case) (start: string) : Set<string> = (analyse case).Above start

/// The links of the relation the plan reads whose two ends are members of the resolved scheme.
let within (case: Case) : (string * string) list = (analyse case).Within

/// The members of the scheme the contract resolved to, empty where it resolved to none or was not read.
let membersOf (case: Case) : Set<string> = (analyse case).Members

/// Whether the plan reads a scheme's members and links.
let readsScheme (case: Case) : bool =
    match (analyse case).State with
    | Ok(Resolved _) -> true
    | _ -> false

/// The first member, in the order of their IRIs, that lies on a cycle of the links within the scheme the plan reads. A cycle that passes through a concept outside the scheme is not one.
let cycleThrough (case: Case) : string option =
    let analysis = analyse case

    match analysis.State with
    | Ok(Resolved _) -> firstOnCycle analysis
    | _ -> None

let refusal (case: Case) : Refusal option = refusalOf (analyse case)
let refusals (case: Case) : Refusal list = refusalsOf (analyse case)
let decide (case: Case) (values: string list) : Outcome = decideWith (analyse case) values
let answer (case: Case) (values: string list) : Result<Outcome, Refusal list> = answerWith (analyse case) values
let warnings (case: Case) : Warning list = warningsWith (analyse case)

/// A hash of a name that is the same in every process, FNV-1a over its characters, since a string's own hash code changes from run to run.
let private stableHash (name: string) : uint32 =
    name |> Seq.fold (fun hash character -> (hash ^^^ uint32 character) * 16777619u) 2166136261u

/// The names whose hash the largest power of two no greater than the count over the target divides, about between the target and twice it. A name's place in the list does not matter, so removing other names never drops one, and a smaller list is asked about every name a larger one was, since the step only halves.
let private sampled (target: int) (names: string list) : string list =
    let step = Seq.unfold (fun power -> if power * 2 <= List.length names / target then Some(power * 2, power * 2) else None) 1 |> Seq.fold (fun _ power -> power) 1
    names |> List.filter (fun name -> stableHash name % uint32 step = 0u)

/// The questions a property asks of a case: its own candidates, and each concept alone. Where the case names more than 64 concepts, each concept alone is replaced by those that matter to the condition (the named ones, their neighbours, the ends of stray links and the members on a cycle) and a sample of about 40 to 80 members and 8 to 16 outsiders chosen by their names, so a large case is asked about 100 questions and a shrink that removes other concepts keeps every question a failure was found on.
let questions (case: Case) : string list list =
    let concepts = case.Members @ case.Outsiders

    let singles =
        if List.length concepts <= 64 then
            concepts
        else
            let named = case.Required @ case.Excluded @ case.Candidates |> Set.ofList

            let near =
                case.Links
                |> List.filter (fun (lower, upper) -> named.Contains lower || named.Contains upper)
                |> List.truncate 16
                |> List.collect (fun (lower, upper) -> [ lower; upper ])

            let stray = case.Stray |> List.truncate 6 |> List.collect (fun (lower, upper) -> [ lower; upper ])
            let cyclic = cyclicComponents case.Links |> List.collect Set.toList |> List.truncate 6
            let sample = sampled 40 case.Members @ sampled 8 case.Outsiders
            List.distinct (Set.toList named @ near @ stray @ cyclic @ sample)

    case.Candidates :: (singles |> List.map List.singleton)
