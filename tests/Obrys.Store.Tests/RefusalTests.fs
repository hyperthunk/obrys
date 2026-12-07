// SPDX-License-Identifier: MPL-2.0
/// A query or update the check refuses does not run (OB-KDR-006, decision 6, and threat T3).
module Obrys.Store.Tests.RefusalTests

open Expecto
open Obrys.Store.Check
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.EngineHarness
open Obrys.Store.Tests.SpikeCases

let private header = "PREFIX s: <urn:seed:> "

let private reasonsOf (result: Result<'a, Failure>) : Reason list =
    match result with
    | Error(Refused hits) -> hits |> List.map (fun hit -> hit.Reason)
    | _ -> []

/// The cases whose text holds a call of the built-in.
let private withCalls: Case list =
    all |> List.filter (fun c -> c.Id <> "q15z" && c.Id <> "u05")

[<Tests>]
let tests =
    testList
        "Refusals"
        [ testCase "a function the engine does not know is refused and not answered with unbound"
          <| fun () ->
              let text = header + "SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(<urn:example:fn:unregistered>(?x) AS ?e) }"
              Expect.equal (reasonsOf (runQuery (seededDataset ()) text)) [ UnknownFunction "urn:example:fn:unregistered" ] "The query was not refused for its unknown function."

          testCase "an unknown function in an update's WHERE, a sub-query and an EXISTS is refused, where the engine's own option would miss it"
          <| fun () ->
              let unknown = "<urn:example:fn:unregistered>(?x)"

              let update = header + "INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x . BIND(" + unknown + " AS ?e) }"
              let sub = header + "SELECT ?s WHERE { { SELECT ?s WHERE { ?s s:label ?x FILTER(" + unknown + " = \"a\") } } }"
              let exists = header + "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { ?s s:label ?y FILTER(" + unknown.Replace("?x", "?y") + " = \"a\") } }"

              Expect.isNonEmpty (reasonsOf (runUpdate (seededDataset ()) update)) "The update was not refused."
              Expect.isNonEmpty (reasonsOf (runQuery (seededDataset ()) sub)) "The sub-query was not refused."
              Expect.isNonEmpty (reasonsOf (runQuery (seededDataset ()) exists)) "The EXISTS was not refused."

          testCase "a refused update changes nothing"
          <| fun () ->
              let dataset = seededDataset ()
              let before = quads dataset
              let text = header + "INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x . BIND(<urn:example:fn:unregistered>(?x) AS ?e) }"
              Expect.isNonEmpty (reasonsOf (runUpdate dataset text)) "The update was not refused."
              Expect.equal (quads dataset) before "A refused update changed the dataset."

          // The 260 cases with a call are each refused by the check when the replacement is skipped, which is what a caller that parses the text itself would get. Without the check the engine answers wrongly in silence.
          testList
              "text whose replacement was skipped is refused"
              [ for case' in withCalls do
                    testCase (sprintf "%s %s" case'.Id case'.Position) (fun () ->
                        let hits = if case'.Kind = Update then inspectUpdate case'.Sparql else inspectQuery case'.Sparql

                        match hits with
                        | Ok(_ :: _) -> ()
                        | other -> failtestf "The check found nothing in the text as written, %A." other) ]

          testCase "a SERVICE is refused, with its SILENT form and one nested in an OPTIONAL and an EXISTS"
          <| fun () ->
              let queries =
                  [ "SELECT * WHERE { SERVICE <http://example.org/sparql> { ?s ?p ?o } }"
                    "SELECT * WHERE { SERVICE SILENT <http://example.org/sparql> { ?s ?p ?o } }"
                    "SELECT * WHERE { ?s ?p ?o OPTIONAL { SERVICE <http://example.org/sparql> { ?s ?q ?r } } }"
                    "SELECT * WHERE { ?s ?p ?o FILTER EXISTS { SERVICE <http://example.org/sparql> { ?s ?q ?r } } }" ]

              for text in queries do
                  Expect.contains (reasonsOf (runQuery (seededDataset ()) text)) Service (sprintf "Not refused for a SERVICE: %s" text)

          testCase "a SERVICE in an update's WHERE is refused"
          <| fun () ->
              let text = "INSERT { ?s <urn:out> ?o } WHERE { SERVICE <http://example.org/sparql> { ?s ?p ?o } }"
              Expect.contains (reasonsOf (runUpdate (seededDataset ()) text)) Service "Not refused for a SERVICE."

          testCase "a LOAD is refused"
          <| fun () ->
              Expect.contains (reasonsOf (runUpdate (seededDataset ()) "LOAD <http://example.org/data.ttl>")) Load "Not refused for a LOAD."
              Expect.contains (reasonsOf (runUpdate (seededDataset ()) "LOAD SILENT <http://example.org/data.ttl> INTO GRAPH <urn:g>")) Load "Not refused for a LOAD SILENT."

          testCase "a LOAD after another command in the same update is refused and the first command does not run"
          <| fun () ->
              let dataset = seededDataset ()
              let before = quads dataset

              Expect.contains
                  (reasonsOf (runUpdate dataset "INSERT DATA { <urn:a> <urn:b> <urn:c> } ; LOAD <http://example.org/data.ttl>"))
                  Load
                  "Not refused for a LOAD."

              Expect.equal (quads dataset) before "The command before the LOAD ran."

          // The property path spike found the engine evaluating these forms wrongly (D2, D3, D5, D6). The parser keeps each as a path pattern with its path object, so the check reads them there. A sequence of plain properties and an inverse also reach the check as paths and are allowed.
          // Full IRIs are written everywhere, since a prefixed name in an expression inside an EXISTS inside a BIND makes the engine's parser raise (TSD-122, tested below).
          testList
              "a path form the engine evaluates wrongly is refused in every position"
              [ for form, path, reason in
                    [ "negated set", "!(<urn:seed:kind>)", PathNegatedSet
                      "negated set with an inverse member", "!(<urn:seed:kind>|^<urn:seed:next>)", PathNegatedSet
                      "zero or one", "<urn:seed:next>?", PathZeroOrOne
                      "alternative", "(<urn:seed:next>|<urn:seed:kind>)", PathAlternative
                      "alternative without brackets", "<urn:seed:next>|<urn:seed:kind>", PathAlternative
                      "alternative under a star", "(<urn:seed:next>|<urn:seed:kind>)*", PathAlternative
                      "zero or one in a sequence", "<urn:seed:next>/<urn:seed:next>?", PathZeroOrOne
                      "zero or one under an inverse", "^<urn:seed:next>?", PathZeroOrOne
                      "negated set after a plus", "<urn:seed:next>+/!(<urn:seed:kind>)", PathNegatedSet ] do
                    for place, template in
                        [ "the main pattern", "SELECT * WHERE { ?s PATH ?o }"
                          "an OPTIONAL", "SELECT * WHERE { ?s <urn:seed:label> ?l OPTIONAL { ?s PATH ?o } }"
                          "a MINUS", "SELECT * WHERE { ?s <urn:seed:label> ?l MINUS { ?s PATH ?o } }"
                          "a UNION", "SELECT * WHERE { { ?s <urn:seed:label> ?l } UNION { ?s PATH ?o } }"
                          "a GRAPH", "SELECT * WHERE { GRAPH ?g { ?s PATH ?o } }"
                          "an EXISTS in a FILTER", "SELECT ?s WHERE { ?s <urn:seed:label> ?l FILTER EXISTS { ?s PATH ?o } }"
                          "a NOT EXISTS in a FILTER", "SELECT ?s WHERE { ?s <urn:seed:label> ?l FILTER NOT EXISTS { ?s PATH ?o } }"
                          "an EXISTS in a BIND", "SELECT ?s ?d WHERE { ?s <urn:seed:label> ?l . BIND(IF(EXISTS { ?s PATH ?o }, \"yes\", \"no\") AS ?d) }"
                          "a sub-query", "SELECT ?s WHERE { { SELECT ?s WHERE { ?s PATH ?o } } }" ] do
                        yield
                            testCase (sprintf "%s in %s" form place) (fun () ->
                                let text = template.Replace("PATH", path)
                                Expect.contains (reasonsOf (runQuery (seededDataset ()) text)) reason (sprintf "Not refused for the path: %s" text))

                    yield
                        testCase (sprintf "%s in an update's WHERE" form) (fun () ->
                            let dataset = seededDataset ()
                            let before = quads dataset
                            let text = "INSERT { ?s <urn:out> ?o } WHERE { ?s PATH ?o }".Replace("PATH", path)
                            Expect.contains (reasonsOf (runUpdate dataset text)) reason (sprintf "Not refused for the path: %s" text)
                            Expect.equal (quads dataset) before "A refused update changed the dataset.")

                    yield
                        testCase (sprintf "%s in a DELETE and INSERT WHERE" form) (fun () ->
                            let text = "DELETE { ?s <urn:seed:kind> ?k } INSERT { ?s <urn:out> ?o } WHERE { ?s <urn:seed:kind> ?k . ?s PATH ?o }".Replace("PATH", path)
                            Expect.contains (reasonsOf (runUpdate (seededDataset ()) text)) reason (sprintf "Not refused for the path: %s" text)) ]

          testList
              "the path forms we keep are not refused and still evaluate"
              [ for form, path, expected in
                    [ "star", "<urn:s1> s:next* ?o", [ "o=<urn:s1>"; "o=<urn:s2>"; "o=<urn:s3>" ]
                      "plus", "<urn:s1> s:next+ ?o", [ "o=<urn:s2>"; "o=<urn:s3>" ]
                      "sequence", "<urn:s1> s:next/s:next ?o", [ "o=<urn:s3>" ]
                      "inverse", "<urn:s3> ^s:next ?o", [ "o=<urn:s2>" ]
                      "inverse with a plus", "<urn:s3> ^s:next+ ?o", [ "o=<urn:s1>"; "o=<urn:s2>" ]
                      "sequence ending in a star", "<urn:s1> s:next/s:next* ?o", [ "o=<urn:s2>"; "o=<urn:s3>" ] ] do
                    yield
                        testCase form (fun () ->
                            let text = header + "SELECT ?o WHERE { " + path + " }"
                            Expect.equal (runQuery (seededDataset ()) text |> Result.map (formatResult >> List.sort)) (Ok expected) "The path was refused or gave other rows.")

                yield
                    testCase "a path kept in an update's WHERE and in an EXISTS runs" (fun () ->
                        let dataset = seededDataset ()
                        let text = header + "INSERT { ?s <urn:out> ?o } WHERE { ?s s:next+ ?o FILTER EXISTS { ?o s:next/s:next* ?z } }"
                        Expect.equal (runUpdate dataset text) (Ok()) "The update was refused or failed."
                        Expect.equal (quads dataset |> Result.map (List.filter (fun quad -> quad.Triple.Predicate = Iri "urn:out") >> List.map formatQuad >> List.sort)) (Ok [ "default|<urn:s1>|<urn:out>|<urn:s2>" ]) "The update inserted other triples.") ]

          // TSD-122. The engine's parser raises a NullReferenceException for a prefixed name in an expression, such as a FILTER, inside an EXISTS inside a BIND. It escaped as an exception, against the rule that a failure is a value.
          // A prefixed name in a triple pattern of the same EXISTS parses and runs on 3.5.2, which the third test shows, so the record's reproduction names a narrower case than the one that raises.
          // The first test fails the day the engine is corrected, and says the note can go. The second documents the text that works meanwhile.
          testList
              "TSD-122, a prefixed name in an expression inside an EXISTS inside a BIND"
              [ testCase "the parser's NullReferenceException is a ParseFailed that names the exception, for a query and for an update" (fun () ->
                    let exists = "EXISTS { ?c s:next+ ?t FILTER(?t != s:none) }"
                    let query = header + "SELECT ?q ?d WHERE { ?q s:next ?c . BIND(IF(" + exists + ", \"above\", \"no\") AS ?d) }"
                    let update = header + "INSERT { ?q <urn:out> ?d } WHERE { ?q s:next ?c . BIND(IF(" + exists + ", \"above\", \"no\") AS ?d) }"

                    for name, result in [ "query", runQuery (seededDataset ()) query |> Result.map ignore; "update", runUpdate (seededDataset ()) update ] do
                        match result with
                        | Error(ParseFailed message) -> Expect.stringContains message "NullReferenceException" (sprintf "The message of the %s did not name the exception." name)
                        | other -> failtestf "Expected ParseFailed for the %s, got %A. If it ran, TSD-122 is corrected upstream and this test and its note can go." name other

                    match inspectQuery query, inspectUpdate update with
                    | Error(ParseFailed _), Error(ParseFailed _) -> ()
                    | other -> failtestf "The inspection did not give ParseFailed twice, got %A." other)

                testCase "the same query with full IRIs in the EXISTS runs and gives the right rows" (fun () ->
                    let exists = "EXISTS { ?c <urn:seed:next>+ ?t FILTER(?t != <urn:seed:none>) }"
                    let query = "SELECT ?q ?d WHERE { ?q <urn:seed:next> ?c . BIND(IF(" + exists + ", \"above\", \"no\") AS ?d) }"

                    Expect.equal
                        (runQuery (seededDataset ()) query |> Result.map (formatResult >> List.sort))
                        (Ok [ "d=\"above\", q=<urn:s1>"; "d=\"no\", q=<urn:s2>" ])
                        "The query with full IRIs gave other rows."

                    let dataset = seededDataset ()
                    let update = "INSERT { ?q <urn:out> ?d } WHERE { ?q <urn:seed:next> ?c . BIND(IF(" + exists + ", \"above\", \"no\") AS ?d) }"
                    Expect.equal (runUpdate dataset update) (Ok()) "The update with full IRIs did not run."

                    Expect.equal
                        (quads dataset |> Result.map (List.filter (fun quad -> quad.Triple.Predicate = Iri "urn:out") >> List.map formatQuad >> List.sort))
                        (Ok [ "default|<urn:s1>|<urn:out>|\"above\""; "default|<urn:s2>|<urn:out>|\"no\"" ])
                        "The update with full IRIs inserted other triples.")

                testCase "a prefixed name in a triple pattern of the same EXISTS parses and runs on 3.5.2" (fun () ->
                    let query = header + "SELECT ?q ?d WHERE { ?q s:next ?c . BIND(IF(EXISTS { ?c s:next+ ?t }, \"above\", \"no\") AS ?d) }"

                    Expect.equal
                        (runQuery (seededDataset ()) query |> Result.map (formatResult >> List.sort))
                        (Ok [ "d=\"above\", q=<urn:s1>"; "d=\"no\", q=<urn:s2>" ])
                        "The query gave other rows.") ]

          testCase "text the parser refuses is a value too"
          <| fun () ->
              match runQuery (seededDataset ()) "SELECT WHERE {" with
              | Error(ParseFailed _) -> ()
              | other -> failtestf "Expected ParseFailed, got %A." other

              match runUpdate (seededDataset ()) "INSERT {" with
              | Error(ParseFailed _) -> ()
              | other -> failtestf "Expected ParseFailed, got %A." other ]
