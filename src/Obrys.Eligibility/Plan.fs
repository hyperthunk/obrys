// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Eligibility

open System
open System.Globalization
open System.Text.RegularExpressions

/// How a condition matches its candidate. Exact and set membership both match by equality.
type internal Strategy =
    | Exact
    | Membership
    | Hierarchical

/// The scheme a contract resolved to, as the plan read it once. Links are held for members only, sorted, and a member's link to a concept outside the scheme is refused before this is made.
type internal SchemeRead =
    { Scheme: Term
      /// The facts that chose the scheme, the condition's contract and either the binding's scheme or the contract's bound scheme.
      Resolution: Fact list
      Members: Set<Term>
      Links: Map<Term, Term list>
      /// Whether any member has a link of the relation to another member (L14).
      HasLinks: bool }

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

        one reader node Names.bindsScheme
        |> Result.bind (fun scheme ->
            one reader node Names.hasTemporalScope
            |> Result.bind (fun period ->
                match scheme, period with
                | Some scheme, Some period ->
                    one reader period Names.validFrom
                    |> Result.bind (fun start ->
                        match start with
                        | None -> Ok None
                        | Some start ->
                            instant (fact period Names.validFrom start)
                            |> Result.bind (fun from ->
                                one reader period Names.validTo
                                |> Result.bind (optionalInstant period Names.validTo)
                                |> Result.bind (fun until ->
                                    closures ()
                                    |> Result.map (fun closed ->
                                        // A closure ends the binding at its instant, the earliest one winning, so a binding is never edited.
                                        let ends = Option.toList until @ closed

                                        Some
                                            { Node = node
                                              Scheme = scheme
                                              Scopes = all reader node Names.bindingScope |> Set.ofList
                                              From = from
                                              Until = if List.isEmpty ends then None else Some(List.min ends) }))))
                | _ -> Ok None))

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

    /// Reads the scheme's members and their links of the relation once, refusing a link that leaves the members and a cycle.
    let private readScheme (reader: IGraphReader) (relation: Term) (scheme: Term) (resolution: Fact list) : Result<SchemeRead, Refusal> =
        let members = reader.Subjects(Names.inScheme, scheme) |> Set.ofList

        let links =
            members
            |> Set.toList
            |> List.map (fun concept ->
                concept,
                all reader concept relation
                |> List.filter (fun value ->
                    match value with
                    | Iri _ -> true
                    | _ -> false))

        let leaving =
            links
            |> List.collect (fun (concept, above) -> above |> List.filter (fun value -> not (members.Contains value)) |> List.map (fun value -> fact concept relation value))

        match leaving with
        | link :: _ -> Error(LinkLeavesScheme(scheme, link))
        | [] ->
            let held = Map.ofList links
            let step (concept: Term) = Map.tryFind concept held |> Option.defaultValue []

            let cyclic =
                links
                |> List.tryFind (fun (concept, above) -> above |> List.exists (fun next -> Walk.reach step next |> Map.containsKey concept))

            match cyclic with
            | Some(concept, _) -> Error(Cycle(scheme, relation, concept))
            | None ->
                Ok
                    { Scheme = scheme
                      Resolution = resolution
                      Members = members
                      Links = held
                      HasLinks = links |> List.exists (fun (_, above) -> not (List.isEmpty above)) }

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
    let private scheme (reader: IGraphReader) (context: ResolutionContext) (condition: Term) (relation: Term) : Result<SchemeState, Refusal> =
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
                    | Some(scheme, chosen) -> readScheme reader relation scheme [ named; chosen ] |> Result.map Read))

    /// Builds the plan for a condition, or the refusal that says why none was built.
    let build (reader: IGraphReader) (context: ResolutionContext) (condition: Term) : Result<Plan, Refusal> =
        strategy reader condition
        |> Result.bind (fun strategy ->
            wildcard reader condition
            |> Result.bind (fun () ->
                let required = all reader condition Names.requiredConcept
                let excluded = all reader condition Names.excludedConcept

                if List.isEmpty required && List.isEmpty excluded then
                    Error(NoConcepts condition)
                else
                    let walked =
                        if strategy = Hierarchical then
                            relation reader condition
                        else
                            Ok Names.broader

                    walked
                    |> Result.bind (fun relation ->
                        let needed = strategy = Hierarchical || List.isEmpty required

                        (if needed then scheme reader context condition relation else Ok NotNeeded)
                        |> Result.bind (fun read ->
                            negation reader condition
                            |> Result.map (fun negation ->
                                { Condition = condition
                                  Strategy = strategy
                                  Relation = relation
                                  Required = required
                                  Excluded = excluded
                                  Scheme = read
                                  Negation = negation })))))
