// SPDX-License-Identifier: MPL-2.0
/// Pins the defect in the engine that our function and the replacement stand in for (OB-KDR-006, decision 5).
module Obrys.Store.Tests.UpstreamTests

open Expecto
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms

[<Tests>]
let tests =
    testList
        "The engine's own ENCODE_FOR_URI"
        [ // This is the test that says when the function, the replacement and the check can go. It runs the engine's own built-in with no replacement and asserts today's wrong value.
          // On dotNetRdf.Core 3.5.2 the call returns a literal with no text and the partly encoded text as its language tag.
          // The day a corrected release makes this test fail, the built-in is right. Remove EncodeForUri.fs, Replacement.fs and the check of the built-in, and the technical debt row that names this test.
          testCase "UPSTREAM DEFECT: the engine's ENCODE_FOR_URI still gives a literal with no text and the encoded text as its language tag"
          <| fun () ->
              match upstreamEncodeForUri () with
              | Ok(Some got) ->
                  // The right value would be a literal with the text a%20b%2Fc%3Ad and no language tag.
                  Expect.isFalse
                      (got.Lexical = Some "a%20b%2Fc%3Ad" && got.Language.IsNone)
                      "The engine now gives the right value. dotNetRdf has corrected ENCODE_FOR_URI, so the function, the replacement and this test can go. See the technical debt row."

                  Expect.equal got { Lexical = None; Language = Some "a%20b/c:d" } "The engine gave a different wrong value than the one recorded."
              | other -> failtestf "The engine gave %A." other ]
