// SPDX-License-Identifier: MPL-2.0
/// Runs a case through the engine's one entry point and prints the result in the form the cases state it in.
module internal Obrys.Store.Tests.EngineHarness

open System
open System.Text.RegularExpressions
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.SpikeCases

/// The data every case runs over, written by an update that holds no call of the function.
let private seed =
    """INSERT DATA {
  <urn:s1> <urn:seed:label> "a b/c:d" ; <urn:seed:kind> "k1" ; <urn:seed:next> <urn:s2> .
  <urn:s2> <urn:seed:label> "~bébé?x=1&y=#z" ; <urn:seed:next> <urn:s3> .
  <urn:s3> <urn:seed:label> "Los Angeles"@en ; <urn:seed:kind> "k3" .
  GRAPH <urn:g1> { <urn:s1> <urn:seed:label> "a b/c:d" ; <urn:seed:kind> "k1" . <urn:s2> <urn:seed:label> "~bébé?x=1&y=#z" ; <urn:seed:kind> "k2" . }
  GRAPH <urn:g2> { <urn:s3> <urn:seed:label> "Los Angeles"@en ; <urn:seed:kind> "k3" . }
}"""

/// A new dataset holding the seed.
let seededDataset () : Dataset =
    let dataset = Dataset.Create()

    match runUpdate dataset seed with
    | Ok() -> dataset
    | Error failure -> failwithf "The seed was refused: %A" failure

let private xsd = "http://www.w3.org/2001/XMLSchema#"

/// A term as the cases write it.
let format (term: Term) : string =
    match term with
    | Iri iri -> "<" + iri + ">"
    | Blank id -> "_:" + id
    | Literal(lexical, Some language, _) -> "\"" + lexical + "\"@" + language
    | Literal(lexical, None, None) -> "\"" + lexical + "\""
    | Literal(lexical, None, Some datatype) -> "\"" + lexical + "\"^^<" + datatype + ">"

/// A solution as the cases write it, the bound variables in name order, or {} for none.
let formatRow (row: Map<string, Term>) : string =
    if Map.isEmpty row then
        "{}"
    else
        row |> Map.toList |> List.sortWith (fun (a, _) (b, _) -> String.CompareOrdinal(a, b)) |> List.map (fun (name, term) -> name + "=" + format term) |> String.concat ", "

let formatTriple (triple: Triple) : string =
    format triple.Subject + " " + format triple.Predicate + " " + format triple.Object

/// A quad as the cases write it, with default for the default graph.
let formatQuad (quad: Quad) : string =
    let graph = defaultArg quad.Graph "default"
    graph + "|" + format quad.Triple.Subject + "|" + format quad.Triple.Predicate + "|" + format quad.Triple.Object

let formatResult (result: QueryResult) : string list =
    match result with
    | Answer value -> [ (if value then "true" else "false") ]
    | Solutions(_, rows) -> rows |> List.map formatRow
    | Triples triples -> triples |> List.map formatTriple

/// Sorts the pieces of a string joined with a pipe, for a GROUP_CONCAT whose order the engine does not define.
let private sortPipes (rows: string list) : string list =
    rows
    |> List.map (fun row ->
        Regex.Replace(row, "\"([^\"]*\\|[^\"]*)\"", fun found -> "\"" + String.Join("|", found.Groups[1].Value.Split('|') |> Array.sortWith (fun a b -> String.CompareOrdinal(a, b))) + "\""))

let private normalise (case': Case) (rows: string list) : string list =
    if case'.SortPipes then sortPipes rows else rows

/// The rows a query gives, or the reason it did not.
let queryRows (case': Case) (text: string) : Result<string list, Failure> =
    runQuery (seededDataset ()) text |> Result.map (formatResult >> normalise case')

/// The triples an update leaves in the dataset, less the seed's own predicates.
let updateTriples (case': Case) (text: string) : Result<string list, Failure> =
    let dataset = seededDataset ()

    runUpdate dataset text
    |> Result.bind (fun () -> quads dataset |> Result.mapError EvaluationFailed)
    |> Result.map (fun found ->
        found
        |> List.filter (fun quad ->
            match quad.Triple.Predicate with
            | Iri predicate -> not (predicate.StartsWith "urn:seed:")
            | _ -> true)
        |> List.map formatQuad
        |> normalise case')

/// What a case gives when its text runs.
let run (case': Case) : Result<string list, Failure> =
    match case'.Kind with
    | Update -> updateTriples case' case'.Sparql
    | _ -> queryRows case' case'.Sparql

/// What a case should give. A differential case should give what its control query gives, and a control holds no call of the function.
let expected (case': Case) : Result<string list, Failure> =
    match case'.Kind, case'.Control with
    | Differential, Some control -> queryRows case' control
    | _ -> Ok(normalise case' case'.Expect)

/// Compares as a case says. Only an ordered case keeps the order.
let same (case': Case) (wanted: string list) (got: string list) : bool =
    match case'.Kind with
    | Ordered -> wanted = got
    | _ -> List.sortWith (fun a b -> String.CompareOrdinal(a, b)) wanted = List.sortWith (fun a b -> String.CompareOrdinal(a, b)) got
