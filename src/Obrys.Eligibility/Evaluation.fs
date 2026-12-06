// SPDX-License-Identifier: MPL-2.0
/// The one public entry to eligibility (OB-KDR-007, decision 4). It is stated in this project's own types, so a component LATTICE generates can replace the project whole, and nothing outside knows how a decision was reached.
///
/// A page that tries a criterion calls `evaluate`, and so does an evaluation of one question. An evaluation of many candidates against one condition builds the plan once with `plan` and calls `decide` for each, which is the function `evaluate` calls (decision 5). To ask which decisions a change would move, a caller evaluates before and after, each over its own reader.
[<RequireQualifiedAccess>]
module Obrys.Eligibility.Evaluation

/// Builds the plan for a concept condition from the graph the reader gives, for the time and scopes of the context. A condition the plan cannot decide is refused with a value.
let plan (reader: IGraphReader) (context: ResolutionContext) (condition: Term) : Result<Plan, Refusal> =
    Planning.build reader context condition

/// Decides the candidates one question offers, each the value of a fact, against a plan. None and several are Undetermined, each with its reason.
let decide (plan: Plan) (candidates: Fact list) : Decision = Evaluator.decide plan candidates

/// What the plan found that no decision reads, for the application to show: a cycle among the scheme's members under a condition that does not walk it, first, then each link of the walked relation the plan ignored, sorted. Empty where the plan read no scheme (OB-KDR-007, addenda of 2026-12-06).
let warnings (plan: Plan) : Warning list =
    match plan.Scheme with
    | Read scheme ->
        let cycle = scheme.Cycle |> Option.map (fun through -> CycleAmongMembers(scheme.Scheme, plan.Relation, through)) |> Option.toList
        cycle @ (scheme.Ignored |> List.map IgnoredLink)
    | NotNeeded
    | Unresolved _ -> []

/// Builds the plan and decides the candidates.
let evaluate (reader: IGraphReader) (context: ResolutionContext) (condition: Term) (candidates: Fact list) : Result<Decision, Refusal> =
    plan reader context condition |> Result.map (fun built -> decide built candidates)
