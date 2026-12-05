// SPDX-License-Identifier: MPL-2.0
/// The 262 cases of the extension function spike, run through the engine's one entry point (OB-KDR-006, decisions 5 and 6).
module Obrys.Store.Tests.SpikeCaseTests

open System.Text.RegularExpressions
open Expecto
open Obrys.Store.Tests.EngineHarness
open Obrys.Store.Tests.SpikeCases

/// The one case that holds no call of the function and fails on the engine alone (TSD-85).
let private engineFault = "q15z"

let private mentionsBuiltIn (text: string) : bool =
    Regex.IsMatch(text, "ENCODE_FOR_URI|encode-for-uri", RegexOptions.IgnoreCase)

let private runsAsExpected (case': Case) : unit =
    match expected case', run case' with
    | Ok wanted, Ok got ->
        Expect.isTrue (same case' wanted got) (sprintf "%s (%s).\nwanted %A\ngot    %A" case'.Id case'.Position wanted got)
    | Error failure, _ -> failtestf "%s: the expectation could not be made, %A" case'.Id failure
    | _, Error failure -> failtestf "%s (%s) did not run: %A" case'.Id case'.Position failure

[<Tests>]
let tests =
    testList
        "The spike's cases"
        [ testCase "the cases are the 262 of the spike, 228 queries and 34 updates, with unique ids"
          <| fun () ->
              Expect.equal all.Length 262 "The spike had 262 cases."
              Expect.equal (all |> List.filter (fun c -> c.Kind = Update) |> List.length) 34 "The spike had 34 updates."
              Expect.equal (all |> List.map (fun c -> c.Id) |> List.distinct |> List.length) 262 "A case id was repeated."

          testCase "260 of them hold a call of the built-in and two do not"
          <| fun () ->
              let without = all |> List.filter (fun c -> not (mentionsBuiltIn c.Sparql)) |> List.map (fun c -> c.Id)
              Expect.equal without [ engineFault; "u05" ] "Only q15z and u05 hold no call of the built-in."

          testList
              "each case gives its expected value"
              [ for case' in all do
                    if case'.Id <> engineFault then
                        testCase (sprintf "%s %s" case'.Id case'.Position) (fun () -> runsAsExpected case') ]

          // q15z holds no call of the function. A BIND of STR(?x) in the same group as a VALUES block does not see the VALUES variable, so ?e is unbound. That is the engine's own defect (TSD-85) and not ours.
          // This test asserts today's wrong value so that the suite is green. The day a corrected dotNetRDF gives the right answer, it fails, and says so.
          testCase "q15z: the engine's own defect with a BIND after a VALUES block, TSD-85, still holds"
          <| fun () ->
              let case' = all |> List.find (fun c -> c.Id = engineFault)

              match run case' with
              | Ok got ->
                  Expect.isFalse (same case' case'.Expect got) "The engine now gives the expected answer for q15z. TSD-85 is corrected upstream, so this test and its note can go."
                  Expect.equal got [ "x=\"a b\"" ] "The engine gave a different wrong answer for q15z than the one TSD-85 records."
              | Error failure -> failtestf "q15z did not run: %A" failure ]
