// SPDX-License-Identifier: MPL-2.0
/// The `result` expression ends at the first refusal, runs no later step, and passes a result through with `return!`.
module Obrys.Eligibility.Tests.ResultExpressionTests

open Expecto
open Obrys.Eligibility.ResultExpression

[<Tests>]
let tests =
    testList
        "The result expression"
        [ testCase "steps that succeed give the final value"
          <| fun () ->
              let outcome =
                  result {
                      let! one = Ok 1
                      let two = one + 1
                      let! three = Ok(two + 1)
                      return one + two + three
                  }

              Expect.equal outcome (Ok 6 : Result<int, string>) "Each step's value reaches the next."

          testCase "the first refusal wins when several steps refuse"
          <| fun () ->
              let outcome =
                  result {
                      let! _ = Ok 1
                      let! _ = Error "first"
                      let! _ = Error "second"
                      return 0
                  }

              Expect.equal outcome (Error "first" : Result<int, string>) "The second refusal is never reached."

          testCase "no later step runs after a refusal"
          <| fun () ->
              // A counter is the only way to observe that a step did not run.
              let mutable ran = 0

              let step () =
                  ran <- ran + 1
                  Ok ran

              let outcome =
                  result {
                      let! _ = step ()
                      let! _ = Error "stop"
                      let! _ = step ()
                      return 0
                  }

              Expect.equal outcome (Error "stop" : Result<int, string>) "The refusal is reported."
              Expect.equal ran 1 "Only the step before the refusal ran."

          testCase "return! passes a result through, an error as well as a value"
          <| fun () ->
              Expect.equal (result { return! (Ok 7 : Result<int, string>) }) (Ok 7) "A value passes."
              Expect.equal (result { return! (Error "no" : Result<int, string>) }) (Error "no") "A refusal passes."

              let after =
                  result {
                      let! one = Ok 1
                      return! (if one > 0 then Error "late" else Ok one)
                  }

              Expect.equal after (Error "late" : Result<int, string>) "A refusal from return! ends the expression."

          testCase "do! continues on Ok and ends on Error"
          <| fun () ->
              let check (ok: bool) = if ok then Ok() else Error "unit"

              let run (ok: bool) : Result<int, string> =
                  result {
                      do! check ok
                      return 1
                  }

              Expect.equal (run true) (Ok 1) "Ok continues."
              Expect.equal (run false) (Error "unit") "Error ends." ]
