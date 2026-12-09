// SPDX-License-Identifier: MPL-2.0
/// Decides a candidate from a plan by LATTICE's decision table for concept conditions (Eligibility README, 5.1, laws L9 to L12, L14 and L16). Each decision carries the facts it read.
module internal Obrys.Eligibility.Evaluator

let private fact (subject: Term) (property: Term) (value: Term) : Fact = { Subject = subject; Property = property; Value = value }

/// A decision for exactly one candidate, before negation.
let private single (plan: Plan) (offered: Fact list) (candidate: Term) : Decision =
    let named (property: Term) (concept: Term) = fact plan.Condition property concept

    match plan.Scheme with
    | Read scheme when not (TermSet.contains candidate scheme.Members) -> Undetermined(OutsideScheme, offered @ scheme.Resolution)
    | _ ->
        let scheme, read =
            match plan.Scheme with
            | Read scheme -> Some scheme, offered @ (fact candidate Names.inScheme scheme.Scheme :: scheme.Resolution)
            | _ -> None, offered

        let step (concept: Term) =
            match scheme with
            | Some found -> TermMap.tryFind concept found.Links |> ValueOption.defaultValue []
            | None -> []

        let hierarchical = plan.Strategy = Hierarchical

        // The candidate and every member above it by the relation (L9), or the candidate alone where matching is by equality.
        let above = if hierarchical then Walk.reach step candidate else Map.ofList [ candidate, None ]
        let links (pairs: (Term * Term) list) = pairs |> List.map (fun (lower, upper) -> fact lower plan.Relation upper)
        let route (concept: Term) = Walk.path above concept |> links
        let matched (concepts: Term list) = concepts |> List.filter above.ContainsKey

        match matched plan.Excluded with
        | excluded :: _ -> Denied(read @ (named Names.excludedConcept excluded :: route excluded)) // L10
        | [] ->
            match scheme with
            | Some found when hierarchical && not found.HasLinks ->
                // L14, which takes precedence over default inclusion (L12).
                if List.contains candidate plan.Required then
                    Permitted(read @ [ named Names.requiredConcept candidate ])
                else
                    Undetermined(NoHierarchy, read)
            | _ ->
                let admission =
                    match matched plan.Required with
                    | required :: _ -> Some(named Names.requiredConcept required :: route required)
                    | [] when List.isEmpty plan.Required -> Some [] // L12, exclusions only and a member of the scheme
                    | [] -> None

                match admission with
                | None -> Denied(read @ (plan.Required |> List.map (named Names.requiredConcept)))
                | Some admitted ->
                    // L11, an admitted candidate strictly above an excluded member of the scheme.
                    let under =
                        match scheme with
                        | Some found when hierarchical ->
                            plan.Excluded
                            |> List.filter (fun excluded -> TermSet.contains excluded found.Members)
                            |> List.tryPick (fun excluded ->
                                let up = Walk.reach step excluded

                                if excluded <> candidate && up.ContainsKey candidate then
                                    Some(named Names.excludedConcept excluded :: links (Walk.path up candidate))
                                else
                                    None)
                        | _ -> None

                    match under with
                    | Some exclusion -> Undetermined(AboveExclusion, read @ admitted @ exclusion)
                    | None -> Permitted(read @ admitted)

/// Decides the candidates a question offers, each the value of a fact. Several facts with one value are one candidate.
let decide (plan: Plan) (candidates: Fact list) : Decision =
    let offered = candidates |> List.distinct |> List.sort

    let decision =
        match plan.Scheme with
        | Unresolved contract -> Undetermined(NoApplicableBinding, offered @ [ contract ])
        | _ ->
            match offered |> List.map (fun found -> found.Value) |> List.distinct with
            | [] -> Undetermined(MissingCandidate, [])
            | [ candidate ] -> single plan offered candidate
            | _ -> Undetermined(SeveralCandidates, offered)

    // L16, a negated condition swaps Permitted and Denied, and Undetermined keeps its reason.
    match plan.Negation, decision with
    | Some negation, Permitted evidence -> Denied(List.distinct (evidence @ [ negation ]))
    | Some negation, Denied evidence -> Permitted(List.distinct (evidence @ [ negation ]))
    | Some negation, Undetermined(reason, evidence) -> Undetermined(reason, List.distinct (evidence @ [ negation ]))
    | None, Permitted evidence -> Permitted(List.distinct evidence)
    | None, Denied evidence -> Denied(List.distinct evidence)
    | None, Undetermined(reason, evidence) -> Undetermined(reason, List.distinct evidence)
