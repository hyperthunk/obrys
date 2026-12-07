// SPDX-License-Identifier: MPL-2.0
/// The store against a model of a set of quads (OB-KDR-005, decision 2), over generated datasets and sequences of commands in two tiers, and what the engine's equality of terms does to the store, pinned by examples.
module Obrys.Store.Tests.DatasetModelTests

open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Generators
open Obrys.Store.Tests.Datasets
open Obrys.Store.Tests.QuadModel

let private commandBand (scenario: Scenario) : string =
    match List.length scenario.Commands with
    | 0 -> "no command"
    | n when n < 10 -> "1 to 9 commands"
    | _ -> "10 commands or more"

/// A dataset and the same quads in another order, shrunk by the dataset, the second the first reversed.
let private permutedArb: Arbitrary<Quad list * Quad list> =
    Arb.fromGenShrink (
        gen {
            let! _, quads = sizedDataset
            let! order = Gen.shuffle (List.toArray quads)
            return quads, List.ofArray order
        },
        fun (quads, _) -> shrinkDataset quads |> Seq.map (fun smaller -> smaller, List.rev smaller)
    )

/// What a dataset answers: its quads up to the names of blank nodes, and three queries.
let private answers (dataset: Dataset) : Result<(string list * string list) * string list list, string> =
    let queries = [ CountByGraph; Select(DefaultGraph, { S = None; P = None; O = None }); Select(AnyNamed, { S = None; P = None; O = None }) ]

    quads dataset
    |> Result.bind (fun found ->
        queries
        |> List.map (fun query ->
            runQuery dataset (textOf query |> Option.defaultValue "")
            |> Result.map resultKeys
            |> Result.mapError (sprintf "%A"))
        |> List.fold (fun all next -> all |> Result.bind (fun gathered -> next |> Result.map (fun one -> gathered @ [ one ]))) (Ok [])
        |> Result.map (fun rows -> snapshot found, rows))

let private ex (local: string) : Term = Iri("https://example.org/obrys/equality/" + local)

let private held (dataset: Dataset) : Quad list =
    match quads dataset with
    | Ok found -> found
    | Error reason -> failtestf "quads failed: %s" reason

[<Tests>]
let tests =
    testList
        "The store against a model of a set of quads"
        [ testTiers "every command gives what the model gives, and the quads agree after each" scenarioArb (fun scenario ->
              let problem = run scenario

              problem.IsNone
              |> Prop.label (defaultArg problem "")
              |> Prop.classify true (Classes.sizeBand scenario.Initial)
              |> Prop.classify true (commandBand scenario)
              |> Prop.classify (scenario.Commands |> List.exists (function
                  | Plan _ -> true
                  | _ -> false)) "with a plan")

          testTiers "a dataset loaded with its quads in another order holds the same quads and gives the same answers, and so does a repeat" permutedArb (fun (quads, order) ->
              let first = answers (datasetHolding quads)
              let again = answers (datasetHolding quads)
              let permuted = answers (datasetHolding order)

              (Result.isOk first |> Prop.label (sprintf "%A" first))
              .&. ((again = first) |> Prop.label "a repeat")
              .&. ((permuted = first) |> Prop.label "another order")
              |> Prop.classify true (Classes.sizeBand quads))

          testList
              "The engine's equality of terms, which the model and the generators keep apart from"
              [ // The engine compares IRIs by their parsed components (the graph-api-versus-sparql spike), and RDF 1.1 by their characters. So a graph that holds one spelling drops a quad written with another, and gives back the first spelling for both. The generators keep to one spelling of each node for this reason. The day this test fails, the engine holds the spellings apart, and the generators' `engineKey` can go.
                testCase "ENGINE EQUALITY: a quad whose IRI differs from a held one only in the host's case or an encoded unreserved character is dropped"
                <| fun () ->
                    let dataset = Dataset.Create()
                    let p = ex "p"
                    let one = Literal("1", None, None)

                    let written =
                        [ { Subject = ex "a"; Predicate = p; Object = one }
                          { Subject = Iri "https://EXAMPLE.org/obrys/equality/a"; Predicate = p; Object = one }
                          { Subject = Iri "https://example.org/obrys/equality/%61"; Predicate = p; Object = one } ]

                    Expect.equal (addTriples dataset None written) (Ok()) "The write."
                    Expect.equal (held dataset) [ { Graph = None; Triple = written[0] } ] "Three quads of RDF 1.1 written, one held, in the first spelling."

                // Two writes that name one blank node give two nodes when both go into one graph and one node shared by two graphs when they go into two (the graph-api-versus-sparql spike). The generators name each write's blank nodes apart for this reason.
                testCase "ENGINE EQUALITY: a blank node named in two writes is two nodes in one graph and one node across two graphs"
                <| fun () ->
                    let dataset = Dataset.Create()
                    let triple (value: string) = { Subject = Blank "x"; Predicate = ex "p"; Object = Literal(value, None, None) }
                    Expect.equal (addTriples dataset None [ triple "first" ]) (Ok()) "The first write."
                    Expect.equal (addTriples dataset None [ triple "second" ]) (Ok()) "The second write, into the same graph."
                    Expect.equal (addTriples dataset (Some "https://example.org/obrys/equality/g") [ triple "third" ]) (Ok()) "The third write, into another graph."

                    let subjects =
                        held dataset
                        |> List.map (fun quad -> (match quad.Triple.Object with
                                                  | Literal(value, _, _) -> value
                                                  | _ -> ""), quad.Triple.Subject)
                        |> Map.ofList

                    Expect.notEqual subjects["first"] subjects["second"] "Two writes into one graph give two nodes."
                    Expect.equal subjects["first"] subjects["third"] "Two writes into two graphs give one node."

                // Found by the model on 2026-12-06 (OB-3l). The engine's Turtle and SPARQL parsers make an IRI into its URI form, so an IRI outside ASCII, with a host in capitals, a default port or dot segments, is held and given back in another spelling than the one written, which RDF 1.1 reads as another IRI. `addTriples` holds it as written. The generators give such an IRI only to `addTriples` and to text that matches it, never to text that writes it (`Datasets.parserStable`). The day this test fails, the parsers keep an IRI as written, and that restriction and the technical debt row can go.
                testCase "STORE DEFECT: an IRI written through loadTurtle, an update or a CONSTRUCT template is held in its URI form, where addTriples holds it as written"
                <| fun () ->
                    let raw = "https://example.org/obrys/equality/é"
                    let encoded = "https://example.org/obrys/equality/%C3%A9"
                    let capitals = "https://EXAMPLE.org/obrys/equality/h"
                    let p = ex "p"
                    let subjectsIn (dataset: Dataset) = held dataset |> List.map (fun quad -> quad.Triple.Subject)

                    let byApi = Dataset.Create()
                    Expect.equal (addTriples byApi None [ { Subject = Iri raw; Predicate = p; Object = Iri capitals } ]) (Ok()) "addTriples."
                    Expect.equal (held byApi |> List.map (fun quad -> quad.Triple.Subject, quad.Triple.Object)) [ Iri raw, Iri capitals ] "addTriples holds the IRIs as written."

                    let byTurtle = Dataset.Create()
                    Expect.equal (loadTurtle byTurtle None ("<" + raw + "> <" + "https://example.org/obrys/equality/p> <" + capitals + "> .")) (Ok()) "loadTurtle."
                    Expect.equal (held byTurtle |> List.map (fun quad -> quad.Triple.Subject, quad.Triple.Object)) [ Iri encoded, Iri "https://example.org/obrys/equality/h" ] "loadTurtle holds the URI form."

                    let byUpdate = Dataset.Create()
                    Expect.equal (runUpdate byUpdate ("INSERT DATA { <" + raw + "> <https://example.org/obrys/equality/p> \"v\" }")) (Ok()) "INSERT DATA."
                    Expect.equal (subjectsIn byUpdate) [ Iri encoded ] "An update holds the URI form."

                    match runQuery byApi "CONSTRUCT { ?s <https://example.org/obrys/equality/qé> ?o } WHERE { ?s ?p ?o }" with
                    | Ok(Triples [ triple ]) -> Expect.equal triple.Predicate (Iri "https://example.org/obrys/equality/q%C3%A9") "A CONSTRUCT template gives the URI form."
                    | other -> failtestf "The CONSTRUCT gave %A." other

                // Found by the model on 2026-12-06 (OB-3l). SPARQL 1.1 Update deletes only from the graphs a DELETE template names. On dotNetRDF 3.5.2 a DELETE INSERT WHERE that deletes a triple from a named graph, while the WHERE has two solutions or more, deletes it from the default graph as well. The same DELETE with no INSERT does not. The generators move out of a named graph only where the default graph holds none of the triples moved. The day this test fails, the engine deletes as the standard says, and that restriction can go.
                testCase "UPSTREAM DEFECT: a DELETE INSERT WHERE that deletes a triple from a named graph deletes it from the default graph too"
                <| fun () ->
                    let dataset = Dataset.Create()
                    let t = "<https://example.org/obrys/equality/s> <https://example.org/obrys/equality/p> <https://example.org/obrys/equality/o> ."
                    let u = "<https://example.org/obrys/equality/u> <https://example.org/obrys/equality/p> <https://example.org/obrys/equality/o> ."
                    Expect.equal (runUpdate dataset ("INSERT DATA { " + t + " GRAPH <https://example.org/obrys/equality/g1> { " + t + " " + u + " } }")) (Ok()) "The data."

                    Expect.equal
                        (runUpdate dataset "DELETE { GRAPH <https://example.org/obrys/equality/g1> { ?s ?p ?o } } INSERT { GRAPH <https://example.org/obrys/equality/g2> { ?s ?p ?o } } WHERE { GRAPH <https://example.org/obrys/equality/g1> { ?s ?p ?o } }")
                        (Ok())
                        "The move."

                    let inDefault = held dataset |> List.filter (fun quad -> quad.Graph.IsNone)
                    Expect.isEmpty inDefault "The engine now keeps the default graph's triple, which is right. Remove the restriction on moves in `QuadModel` and this test."
                    Expect.equal (held dataset |> List.filter (fun quad -> quad.Graph = Some "https://example.org/obrys/equality/g2") |> List.length) 2 "Both triples moved into g2."

                // RDF 1.1 allows a language tag to be given back in lower case, and the model expects it.
                testCase "a language tag is given back in lower case, and two tags that differ only in case are one"
                <| fun () ->
                    let dataset = Dataset.Create()
                    let triple (language: string) = { Subject = ex "a"; Predicate = ex "p"; Object = Literal("x", Some language, None) }
                    Expect.equal (addTriples dataset None [ triple "en-GB"; triple "EN-gb" ]) (Ok()) "The write."
                    Expect.equal (held dataset) [ { Graph = None; Triple = triple "en-gb" } ] "One quad, its tag in lower case." ] ]
