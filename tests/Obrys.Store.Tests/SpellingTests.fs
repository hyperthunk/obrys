// SPDX-License-Identifier: MPL-2.0
/// The spellings of the built-in beyond the 262 cases, and the text the replacement must leave alone (OB-KDR-006, decision 5).
module Obrys.Store.Tests.SpellingTests

open Expecto
open Obrys.Store
open Obrys.Store.Check
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.EngineHarness

let private header = "PREFIX s: <urn:seed:> "
let private xpath = "<http://www.w3.org/2005/xpath-functions#encode-for-uri>"
let private expectedA = "a%20b%2Fc%3Ad"

/// A query over the one seeded label a b/c:d that binds the call as ?e.
let private bindQuery (call: string) : string =
    header + "SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(" + call + " AS ?e) }"

let private rowsOf (text: string) : Result<string list, Failure> =
    runQuery (seededDataset ()) text |> Result.map formatResult

let private isRefusedWith (reason: Reason) (result: Result<'a, Failure>) : bool =
    match result with
    | Error(Refused hits) -> hits |> List.exists (fun hit -> hit.Reason = reason)
    | _ -> false

let private isParseFailed (result: Result<'a, Failure>) : bool =
    match result with
    | Error(ParseFailed _) -> true
    | _ -> false

let private givesA (text: string) : unit =
    Expect.equal (rowsOf text) (Ok [ "e=\"" + expectedA + "\"" ]) "The call did not give the encoded label."

[<Tests>]
let tests =
    testList
        "Spellings of the built-in"
        [ testCase "e01 a QName with a declared prefix"
          <| fun () -> givesA (header + "PREFIX fn: <http://www.w3.org/2005/xpath-functions#> SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(fn:encode-for-uri(?x) AS ?e) }")

          testCase "e02 the SPARQL namespace IRI in upper case"
          <| fun () -> givesA (bindQuery "<http://www.w3.org/ns/sparql#ENCODE_FOR_URI>(?x)")

          testCase "e03 the SPARQL namespace IRI in lower case"
          <| fun () -> givesA (bindQuery "<http://www.w3.org/ns/sparql#encode_for_uri>(?x)")

          testCase "e04 a lower-case keyword with a space and a line break before the bracket, and the keyword in a string and in a comment left alone"
          <| fun () ->
              let text = header + "SELECT ?e WHERE { <urn:s1> s:label ?x . # ENCODE_FOR_URI(?x) in a comment\n BIND(CONCAT(\"ENCODE_FOR_URI(\", encode_for_uri\n (?x)) AS ?e) }"
              Expect.equal (rowsOf text) (Ok [ "e=\"ENCODE_FOR_URI(" + expectedA + "\"" ]) "The string was changed, or the call was not."

          // The parser reads SPARQL 1.1 since 2026-12-05, which refuses CALL and LET. The cases e05, e06 and e10 and the CALL of a variable kept their ids and now assert ParseFailed. They gave a result or a refusal under the engine's Extended syntax.
          testCase "e05 CALL of the XPath IRI is refused as ParseFailed since the syntax is SPARQL 1.1"
          <| fun () -> Expect.isTrue (isParseFailed (rowsOf (bindQuery ("CALL(" + xpath + ", ?x)")))) "The CALL was not a ParseFailed."

          testCase "e06 CALL of our own IRI is refused as ParseFailed since the syntax is SPARQL 1.1"
          <| fun () -> Expect.isTrue (isParseFailed (rowsOf (bindQuery ("CALL(<" + EncodeForUri.FunctionIri + ">, ?x)")))) "The CALL was not a ParseFailed."

          testCase "e08 the empty prefix bound to the XPath namespace"
          <| fun () -> givesA (header + "PREFIX : <http://www.w3.org/2005/xpath-functions#> SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(:encode-for-uri(?x) AS ?e) }")

          testCase "e09 an update with the QName form in its WHERE"
          <| fun () ->
              let dataset = seededDataset ()

              let update =
                  header + "PREFIX fn: <http://www.w3.org/2005/xpath-functions#> INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x . FILTER(fn:encode-for-uri(?x) = \"Los%20Angeles\") BIND(fn:encode-for-uri(?x) AS ?e) }"

              Expect.equal (runUpdate dataset update) (Ok()) "The update did not run."

              let outputs = quads dataset |> Result.map (List.filter (fun quad -> quad.Triple.Predicate = Iri "urn:out") >> List.map formatQuad)
              Expect.equal outputs (Ok [ "default|<urn:s3>|<urn:out>|\"Los%20Angeles\"" ]) "The update did not insert the encoded label."

          testCase "e07 a relative IRI resolved against a BASE is refused, since the tokeniser cannot find it"
          <| fun () ->
              let text = header.Replace("PREFIX", "BASE <http://www.w3.org/2005/xpath-functions> PREFIX") + "SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(<#encode-for-uri>(?x) AS ?e) }"
              Expect.isTrue (isRefusedWith BuiltInXPath (rowsOf text)) "The query was not refused for the built-in it still holds."

          testCase "e10 a CALL with a computed IRI is refused as ParseFailed since the syntax is SPARQL 1.1"
          <| fun () ->
              let text = bindQuery "CALL(IRI(CONCAT(\"http://www.w3.org/2005/xpath-functions#\", \"encode-for-uri\")), ?x)"
              Expect.isTrue (isParseFailed (rowsOf text)) "The CALL was not a ParseFailed."

          testCase "a CALL of a variable is refused as ParseFailed since the syntax is SPARQL 1.1"
          <| fun () -> Expect.isTrue (isParseFailed (rowsOf (bindQuery "CALL(?x, ?x)"))) "The CALL was not a ParseFailed."

          testList
              "CALL and LET are refused as ParseFailed in every position, by the parser and not by the check"
              [ for name, text in
                    [ "CALL in a BIND", bindQuery ("CALL(" + xpath + ", ?x)")
                      "CALL in a FILTER", header + "SELECT ?s WHERE { ?s s:label ?x FILTER(CALL(" + xpath + ", ?x) = \"a\") }"
                      "CALL in a projection", header + "SELECT (CALL(" + xpath + ", ?x) AS ?e) WHERE { ?s s:label ?x }"
                      "CALL in an ORDER BY", header + "SELECT ?s WHERE { ?s s:label ?x } ORDER BY CALL(" + xpath + ", ?x)"
                      "CALL in an EXISTS", header + "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { ?s s:label ?y FILTER(CALL(" + xpath + ", ?y) = \"a\") } }"
                      "LET", header + "SELECT ?e WHERE { <urn:s1> s:label ?x . LET (?e := ?x) }" ] do
                    yield
                        testCase name (fun () ->
                            Expect.isTrue (isParseFailed (rowsOf text)) "The text was not a ParseFailed."
                            Expect.isTrue (isParseFailed (inspectQuery text)) "The text as written was not a ParseFailed.")

                yield
                  testCase "CALL and LET in an update's WHERE" (fun () ->
                    let call = header + "INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x . BIND(CALL(" + xpath + ", ?x) AS ?e) }"
                    let letText = header + "INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x . LET (?e := ?x) }"
                    Expect.isTrue (isParseFailed (runUpdate (seededDataset ()) call)) "The CALL was not a ParseFailed."
                    Expect.isTrue (isParseFailed (runUpdate (seededDataset ()) letText)) "The LET was not a ParseFailed.") ]

          testCase "the text of a string and of a comment is left as it was"
          <| fun () ->
              let text = bindQuery "CONCAT(\"ENCODE_FOR_URI(?x) <http://www.w3.org/2005/xpath-functions#encode-for-uri>\", \"\")" + " # ENCODE_FOR_URI(?x)"

              match replaceCalls text with
              | Replacement.Replaced(changed, calls) ->
                  Expect.equal calls 0 "A call was found in a string or a comment."
                  Expect.equal changed text "The text was changed."
              | other -> failtestf "The replacement gave %A." other

          // Review found the replacement cutting a built-in IRI or QName wherever it appeared, so that a data IRI was rewritten to ours and the query answered about another term.
          // The span is cut only where an argument list opens after it. The first argument of a CALL is left alone too, since the parser refuses CALL.
          testList
              "an IRI or QName that is a term and not a call is left alone"
              [ for name, text in
                    [ "an IRI as a triple object", header + "SELECT * WHERE { ?s ?p " + xpath + " }"
                      "an IRI as a VALUES member", header + "SELECT * WHERE { VALUES ?f { " + xpath + " } }"
                      "the SPARQL namespace IRI as a triple object", header + "SELECT * WHERE { ?s ?p <http://www.w3.org/ns/sparql#ENCODE_FOR_URI> }"
                      "a QName as a triple object", header + "PREFIX fn: <http://www.w3.org/2005/xpath-functions#> SELECT * WHERE { ?s ?p fn:encode-for-uri }"
                      "an IRI as a subject and a predicate", header + "SELECT * WHERE { " + xpath + " " + xpath + " ?o }"
                      "an IRI as the first argument of a CALL", header + "SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(CALL(" + xpath + ", ?x) AS ?e) }"
                      "an IRI as a CALL argument that is not the first", header + "SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(CALL(<urn:other>, " + xpath + ") AS ?e) }" ] ->
                    testCase name (fun () ->
                        match replaceCalls text with
                        | Replacement.Replaced(changed, calls) ->
                            Expect.equal calls 0 "A term was taken for a call."
                            Expect.equal changed text "The text was changed."
                        | other -> failtestf "The replacement gave %A." other) ]

          testCase "a data IRI that is the built-in's own is still the term the query asks about"
          <| fun () ->
              let dataset = seededDataset ()
              Expect.equal (runUpdate dataset (header + "INSERT DATA { <urn:s9> <urn:p> " + xpath + " }")) (Ok()) "The update did not run."

              Expect.equal
                  (runQuery dataset (header + "SELECT ?s WHERE { ?s <urn:p> " + xpath + " }") |> Result.map formatResult)
                  (Ok [ "s=<urn:s9>" ])
                  "The query did not find the subject of the data IRI."

          testList
              "a call is still replaced with a gap, a line break or a comment before its bracket"
              [ for name, gap in [ "a space", " "; "a line break", "\n"; "a comment", " # note\n "; "a comment between line breaks", "\r\n# note\r\n" ] do
                    testCase name (fun () -> givesA (bindQuery ("<http://www.w3.org/2005/xpath-functions#encode-for-uri>" + gap + "(?x)")))
                    testCase (name + ", as a QName") (fun () ->
                        givesA (header + "PREFIX fn: <http://www.w3.org/2005/xpath-functions#> SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(fn:encode-for-uri" + gap + "(?x) AS ?e) }")) ]

          testCase "a call with no argument is still replaced, and the engine then refuses it as a wrong argument count"
          <| fun () ->
              match replaceCalls (bindQuery (xpath + "()")) with
              | Replacement.Replaced(_, calls) -> Expect.equal calls 1 "The call with an empty argument list was not replaced."
              | other -> failtestf "The replacement gave %A." other

          testCase "a call after a line break and an astral character on the same line is replaced"
          <| fun () ->
              // The tokeniser counts positions in characters or in code points. A call after an astral character shows which, and a miscount would be refused by the span check.
              let text = header + "SELECT ?e WHERE {\r\n <urn:s1> s:label ?x . BIND(CONCAT(\"\U0001F600\", ENCODE_FOR_URI(?x)) AS ?e) }"
              Expect.equal (rowsOf text) (Ok [ "e=\"\U0001F600" + expectedA + "\"" ]) "The call after an astral character was not replaced." ]
