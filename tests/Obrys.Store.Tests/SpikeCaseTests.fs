// SPDX-License-Identifier: MPL-2.0
/// The 262 cases of the extension function spike, run through the engine's one entry point (OB-KDR-006, decisions 5 and 6).
module Obrys.Store.Tests.SpikeCaseTests

open System.Text.RegularExpressions
open Expecto
open Obrys.Store
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.EngineHarness
open Obrys.Store.Tests.SpikeCases

/// The one case that holds no call of the function and fails on the engine alone (TSD-85).
let private engineFault = "q15z"

/// The one case whose text holds a path form the check has refused since 2026-12-05, an alternative inside a path (the property path spike's D5). Its id and text are unchanged, and its expected value is no longer asked of the engine.
let private refusedPath = "q17c"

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
                    if case'.Id <> engineFault && case'.Id <> refusedPath then
                        testCase (sprintf "%s %s" case'.Id case'.Position) (fun () -> runsAsExpected case') ]

          // q17c has an alternative inside a path, `^s:next|s:kind`, which the check refuses since 2026-12-05 because the engine counts rows wrongly for it when its start is bound by an earlier pattern. The case keeps its id and text. Its expectation was written for the engine's answer and is not asked of it any more.
          testCase "q17c: an alternative inside a path is refused since the check walks paths, and nothing runs"
          <| fun () ->
              let case' = all |> List.find (fun c -> c.Id = refusedPath)

              match run case' with
              | Error(Refused hits) -> Expect.equal (hits |> List.map (fun hit -> hit.Reason)) [ Check.PathAlternative ] "q17c was refused for another reason."
              | other -> failtestf "q17c was not refused, got %A." other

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
