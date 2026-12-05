// SPDX-License-Identifier: MPL-2.0
/// A query or update the check refuses does not run (OB-KDR-006, decision 6, and threat T3).
module Obrys.Store.Tests.RefusalTests

open Expecto
open Obrys.Store.Check
open Obrys.Store.SparqlEngine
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

          testCase "text the parser refuses is a value too"
          <| fun () ->
              match runQuery (seededDataset ()) "SELECT WHERE {" with
              | Error(ParseFailed _) -> ()
              | other -> failtestf "Expected ParseFailed, got %A." other

              match runUpdate (seededDataset ()) "INSERT {" with
              | Error(ParseFailed _) -> ()
              | other -> failtestf "Expected ParseFailed, got %A." other ]
