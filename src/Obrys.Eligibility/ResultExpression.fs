// SPDX-License-Identifier: MPL-2.0
/// A computation expression over `Result`, so a run of steps that can each refuse reads top to bottom. The first refusal ends the expression and later steps do not run, as `Result.bind` does.
module internal Obrys.Eligibility.ResultExpression

type ResultBuilder() =
    member _.Bind(step: Result<'a, 'e>, continuation: 'a -> Result<'b, 'e>) : Result<'b, 'e> = Result.bind continuation step
    member _.Return(value: 'a) : Result<'a, 'e> = Ok value
    member _.ReturnFrom(step: Result<'a, 'e>) : Result<'a, 'e> = step

/// Opens a `result { ... }` expression. Use `let!` for a step that can refuse, `let` for one that cannot.
let result = ResultBuilder()
