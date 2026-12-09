// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Eligibility

open System
open System.Collections.Generic
open System.Globalization
open System.Text.RegularExpressions
open Obrys.Eligibility.ResultExpression

/// How a condition matches its candidate. Exact and set membership both match by equality.
type internal Strategy =
    | Exact
    | Membership
    | Hierarchical

/// The scheme a contract resolved to, as the plan read it once. Links are held between members only, sorted. A link of the relation with an end outside the members is ignored, as LATTICE's plan module and reference evaluator ignore it, and listed (OB-KDR-007, addendum of 2026-12-06).
type internal SchemeRead =
    { Scheme: Term
      /// The facts that chose the scheme, the condition's contract and either the binding's scheme or the contract's bound scheme.
      Resolution: Fact list
      /// The members, held for a lookup by hash with equality by content (`TermSet`).
      Members: TermSet
      /// Each member's links of the relation to other members, sorted.
      Links: TermMap<Term list>
      /// Whether any member has a link of the relation to another member (L14). An ignored link does not count.
      HasLinks: bool
      /// The links of the relation with one end a member and the other outside the members or not an IRI, which no decision reads, sorted.
      Ignored: Fact list
      /// The first member, in sorted order, on a cycle of the links among the members, under a condition that does not walk them. A condition that walks them is refused instead (L9).
      Cycle: Term option }

type internal SchemeState =
    /// Exact or set membership with a required concept, which decides by equality alone.
    | NotNeeded
    | Read of SchemeRead
    /// The contract has bindings, none applies, and no scheme is bound as a fallback. The fact names the contract.
    | Unresolved of Fact

/// A plan for one concept condition, built from the graph for a time and scopes. It is opaque outside this project, so nothing outside knows how a decision is reached.
type Plan =
    internal
        { Condition: Term
          Strategy: Strategy
          Relation: Term
          Required: Term list
          Excluded: Term list
          Scheme: SchemeState
          /// The fact that negates the condition (L16), when it does.
          Negation: Fact option }

/// Builds a plan from a condition held as data, by LATTICE's plan for concept conditions, refusing with a value what it cannot decide.
module internal Planning =

    let private fact (subject: Term) (property: Term) (value: Term) : Fact = { Subject = subject; Property = property; Value = value }

    let private all (reader: IGraphReader) (subject: Term) (property: Term) : Term list =
        reader.Objects(subject, property) |> List.distinct |> List.sort

    /// The value of a property that takes one value. Absent is a value, several is a refusal.
    let private one (reader: IGraphReader) (subject: Term) (property: Term) : Result<Term option, Refusal> =
        match all reader subject property with
        | [] -> Ok None
        | [ value ] -> Ok(Some value)
        | values -> Error(SeveralValues(subject, property, values))

    let private sequence (results: Result<'a, Refusal> list) : Result<'a list, Refusal> =
        List.foldBack (fun next collected -> Result.bind (fun values -> Result.map (fun value -> value :: values) next) collected) results (Ok [])

    let private zoned = Regex(@"^-?\d{4,}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)

    /// An xsd:dateTime with a zone, as Foundation requires of a validity period and Vocabulary of a closure. Any other value is unreadable.
    let private instant (source: Fact) : Result<DateTimeOffset, Refusal> =
        match source.Value with
        | Literal(text, None, Some datatype) when datatype = Names.xsdDateTime && zoned.IsMatch text ->
            match DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None) with
            | true, parsed -> Ok parsed
            | _ -> Error(UnreadableValue source)
        | _ -> Error(UnreadableValue source)

    let private optionalInstant (subject: Term) (property: Term) (value: Term option) : Result<DateTimeOffset option, Refusal> =
        match value with
        | None -> Ok None
        | Some found -> instant (fact subject property found) |> Result.map Some

    type private Binding =
        { Node: Term
          Scheme: Term
          Scopes: Set<Term>
          From: DateTimeOffset
          Until: DateTimeOffset option }

    /// One binding of the contract, or none where it lacks a scheme, a temporal scope or a start, which LATTICE's resolver skips as a structural defect its shapes report.
    let private readBinding (reader: IGraphReader) (node: Term) : Result<Binding option, Refusal> =
        let closures () =
            reader.Subjects(Names.closesBinding, node)
            |> List.distinct
            |> List.sort
            |> List.map (fun closure -> one reader closure Names.closedAt |> Result.bind (optionalInstant closure Names.closedAt))
            |> sequence
            |> Result.map (List.choose id)

        result {
            let! scheme = one reader node Names.bindsScheme
            let! period = one reader node Names.hasTemporalScope

            match scheme, period with
            | Some scheme, Some period ->
                let! start = one reader period Names.validFrom

                match start with
                | None -> return None
                | Some start ->
                    let! from = instant (fact period Names.validFrom start)
                    let! validTo = one reader period Names.validTo
                    let! until = optionalInstant period Names.validTo validTo
                    let! closed = closures ()
                    // A closure ends the binding at its instant, the earliest one winning, so a binding is never edited.
                    let ends = Option.toList until @ closed

                    return
                        Some
                            { Node = node
                              Scheme = scheme
                              Scopes = all reader node Names.bindingScope |> Set.ofList
                              From = from
                              Until = if List.isEmpty ends then None else Some(List.min ends) }
            | _ -> return None
        }

    /// The scheme a contract resolves to for the context, with the fact that names it, or none where its bindings apply at no instant or in no scope and no scheme is bound (Vocabulary README, 5.1). The binding whose scopes are a strict superset of every other applicable binding's wins, and two that remain conflict.
    let private resolve (reader: IGraphReader) (context: ResolutionContext) (contract: Term) : Result<(Term * Fact) option, Refusal> =
        let fallback () =
            one reader contract Names.boundScheme
            |> Result.map (Option.map (fun scheme -> scheme, fact contract Names.boundScheme scheme))

        match reader.Subjects(Names.forContract, contract) |> List.distinct |> List.sort with
        | [] ->
            fallback ()
            |> Result.bind (fun found ->
                match found with
                | Some resolved -> Ok(Some resolved)
                | None -> Error(NoScheme contract))
        | nodes ->
            nodes
            |> List.map (readBinding reader)
            |> sequence
            |> Result.bind (fun read ->
                let applicable =
                    read
                    |> List.choose id
                    |> List.filter (fun binding ->
                        Set.isSubset binding.Scopes context.Scopes
                        && binding.From <= context.At
                        && (match binding.Until with
                            | Some until -> context.At < until
                            | None -> true))

                let maximal =
                    applicable
                    |> List.filter (fun binding -> not (applicable |> List.exists (fun other -> Set.isProperSubset binding.Scopes other.Scopes)))

                match maximal with
                | [] -> fallback ()
                | [ winner ] -> Ok(Some(winner.Scheme, fact winner.Node Names.bindsScheme winner.Scheme))
                | several -> Error(ConflictingBindings(contract, several |> List.map (fun binding -> binding.Node))))

    /// The relation a hierarchical condition walks, skos:broader when it names none. Another relation is accepted only where it is declared a sub-property of skos:broader, at any depth (L9).
    let private relation (reader: IGraphReader) (condition: Term) : Result<Term, Refusal> =
        one reader condition Names.hierarchyRelation
        |> Result.bind (fun named ->
            match named with
            | None -> Ok Names.broader
            | Some relation when relation = Names.broader -> Ok relation
            | Some relation ->
                if Walk.reach (fun property -> all reader property Names.subPropertyOf) relation |> Map.containsKey Names.broader then
                    Ok relation
                else
                    Error(UnknownRelation(condition, relation)))

    /// The first member, in the order of the list given, that lies on a cycle of the links among the members, by one pass of Tarjan's strongly connected components. A member is on a cycle when its component holds more than one member or it links to itself. The pass is iterative, so a chain of any length does not overflow the stack, and costs the members plus the links. Each member's links are given in the same order as the members, and name members alone.
    let private firstOnCycle (links: (Term * Term list) list) : Term option =
        // A hot path over schemes of real size, so the arrays, the stacks and the counter are mutable and local, and only the member found is returned.
        let nodes = links |> List.map fst |> Array.ofList
        let count = nodes.Length
        let position = Dictionary<Term, int>(count)
        nodes |> Array.iteri (fun at node -> position[node] <- at)
        let next = links |> List.map (fun (_, above) -> above |> List.map (fun upper -> position[upper]) |> Array.ofList) |> Array.ofList
        let index = Array.create count -1
        let low = Array.zeroCreate<int> count
        let onStack = Array.zeroCreate<bool> count
        let cyclic = Array.zeroCreate<bool> count
        let open' = Stack<int>()
        let calls = Stack<struct (int * int)>()
        let mutable counter = 0

        let visit (node: int) =
            index[node] <- counter
            low[node] <- counter
            counter <- counter + 1
            open'.Push node
            onStack[node] <- true
            calls.Push(struct (node, 0))

        for root in 0 .. count - 1 do
            if index[root] < 0 then
                visit root

                while calls.Count > 0 do
                    let struct (node, edge) = calls.Pop()

                    if edge < next[node].Length then
                        calls.Push(struct (node, edge + 1))
                        let upper = next[node][edge]

                        if upper = node then
                            cyclic[node] <- true

                        if index[upper] < 0 then visit upper
                        elif onStack[upper] then low[node] <- min low[node] index[upper]
                    else
                        if calls.Count > 0 then
                            let struct (caller, _) = calls.Peek()
                            low[caller] <- min low[caller] low[node]

                        if low[node] = index[node] then
                            let mutable found = []
                            let mutable more = true

                            while more do
                                let taken = open'.Pop()
                                onStack[taken] <- false
                                found <- taken :: found
                                more <- taken <> node

                            if List.length found > 1 then
                                for taken in found do
                                    cyclic[taken] <- true

        Array.tryFindIndex id cyclic |> Option.map (fun at -> nodes[at])

    /// Reads the scheme's members and their links of the relation once. The walk stays among the members, so a link with an end outside them is ignored and listed. A cycle among the members is refused where the condition walks the relation (L9), and otherwise held for a warning, since a match by equality never follows a link (OB-KDR-007, addenda of 2026-12-06). A cycle that passes through a concept outside the scheme is broken by the restriction and is no cycle of the scheme, as in LATTICE's plan module.
    let private readScheme (reader: IGraphReader) (walks: bool) (relation: Term) (scheme: Term) (resolution: Fact list) : Result<SchemeRead, Refusal> =
        let ordered = reader.Subjects(Names.inScheme, scheme) |> List.distinct |> List.sort
        let members = TermSet.ofSeq ordered

        // A blank node or a literal is never walked, so a link to one is ignored even where the node is a member.
        let inside (value: Term) =
            match value with
            | Iri _ -> TermSet.contains value members
            | _ -> false

        let outgoing = ordered |> List.map (fun concept -> concept, all reader concept relation)
        let links = outgoing |> List.map (fun (concept, above) -> concept, above |> List.filter inside)

        let leaving =
            outgoing
            |> List.collect (fun (concept, above) -> above |> List.filter (inside >> not) |> List.map (fact concept relation))

        let entering =
            ordered
            |> List.collect (fun concept ->
                reader.Subjects(relation, concept)
                |> List.filter (fun lower -> not (TermSet.contains lower members))
                |> List.map (fun lower -> fact lower relation concept))

        let held = TermMap.ofSeq links

        let cyclic = firstOnCycle links

        match cyclic with
        | Some concept when walks -> Error(Cycle(scheme, relation, concept))
        | _ ->
            Ok
                { Scheme = scheme
                  Resolution = resolution
                  Members = members
                  Links = held
                  HasLinks = links |> List.exists (fun (_, above) -> not (List.isEmpty above))
                  Ignored = leaving @ entering |> List.distinct |> List.sort
                  Cycle = cyclic }

    let private strategy (reader: IGraphReader) (condition: Term) : Result<Strategy, Refusal> =
        one reader condition Names.matchStrategy
        |> Result.bind (fun named ->
            match named with
            | None -> Error(NoMatchStrategy condition)
            | Some found when found = Names.exactMatch -> Ok Exact
            | Some found when found = Names.setMembership -> Ok Membership
            | Some found when found = Names.hierarchicalMatch -> Ok Hierarchical
            | Some found -> Error(UnsupportedStrategy(condition, found)))

    let private wildcard (reader: IGraphReader) (condition: Term) : Result<unit, Refusal> =
        one reader condition Names.wildcardSemantics
        |> Result.bind (fun policy ->
            match policy with
            | None -> Ok()
            | Some found when found = Names.noWildcard -> Ok()
            | Some found -> Error(UnsupportedWildcard(condition, found)))

    let private negation (reader: IGraphReader) (condition: Term) : Result<Fact option, Refusal> =
        one reader condition Names.negated
        |> Result.bind (fun value ->
            match value with
            | None -> Ok None
            | Some found ->
                let source = fact condition Names.negated found

                match found with
                | Literal(("true" | "1"), None, Some datatype) when datatype = Names.xsdBoolean -> Ok(Some source)
                | Literal(("false" | "0"), None, Some datatype) when datatype = Names.xsdBoolean -> Ok None
                | _ -> Error(UnreadableValue source))

    /// The scheme a condition is matched against, which the decision table needs under hierarchical match and for a condition with exclusions only.
    let private scheme (reader: IGraphReader) (context: ResolutionContext) (condition: Term) (walks: bool) (relation: Term) : Result<SchemeState, Refusal> =
        one reader condition Names.constrainedByContract
        |> Result.bind (fun contract ->
            match contract with
            | None -> Error(NoContract condition)
            | Some contract ->
                let named = fact condition Names.constrainedByContract contract

                resolve reader context contract
                |> Result.bind (fun resolved ->
                    match resolved with
                    | None -> Ok(Unresolved named)
                    | Some(scheme, chosen) -> readScheme reader walks relation scheme [ named; chosen ] |> Result.map Read))

    /// Builds the plan for a condition, or the refusal that says why none was built. A condition with several defects is refused for one of them, and which one is unspecified, since the order in which the plan reads a condition is not part of its contract.
    let build (reader: IGraphReader) (context: ResolutionContext) (condition: Term) : Result<Plan, Refusal> =
        result {
            let! strategy = strategy reader condition
            do! wildcard reader condition
            let required = all reader condition Names.requiredConcept
            let excluded = all reader condition Names.excludedConcept

            if List.isEmpty required && List.isEmpty excluded then
                return! Error(NoConcepts condition)
            else
                let! relation =
                    if strategy = Hierarchical then
                        relation reader condition
                    else
                        Ok Names.broader

                let needed = strategy = Hierarchical || List.isEmpty required
                let! read = if needed then scheme reader context condition (strategy = Hierarchical) relation else Ok NotNeeded
                let! negation = negation reader condition

                return
                    { Condition = condition
                      Strategy = strategy
                      Relation = relation
                      Required = required
                      Excluded = excluded
                      Scheme = read
                      Negation = negation }
        }
