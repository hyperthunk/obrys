// SPDX-License-Identifier: MPL-2.0
/// One node for each distinct term (TD-20). The engine's behaviour that sharing rests on is pinned first. Then a dataset that shares its nodes and one that does not, driven by the same generated sequences of edits, imports, removals, plans and reopens, agree after every command on what each command gave, what readers see, what a query answers, what the dataset holds and every byte of the log. Then the sharing itself: one node for each term after a replay and across an import's batches, the import's table dropped at its publish, and no node held by two datasets.
module Obrys.Store.Tests.SharingTests

open Expecto
open Obrys.Store
open Obrys.Store.Commit
open Obrys.Store.Imports
open Obrys.Store.Log
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Generators
open Obrys.Store.Tests.LogSupport
open Obrys.Store.Tests.ImportModel

// ---------------------------------------------------------------------------------------------- the engine

[<Tests>]
let engineTests =
    testList
        "The engine sharing nodes"
        [ testCase "ENGINE ASSUMPTION (TD-20): dotNetRDF treats one node object used by many triples in many graphs as it treats separate equal nodes, and never changes a node. If this fails after an upgrade, sharing nodes may change what the store holds, finds or removes"
          <| fun () ->
              for name, holds in engineSharesNodes () do
                  Expect.isTrue holds (sprintf "The engine no longer gives this, which sharing nodes rests on: %s." name) ]

// ---------------------------------------------------------------------------------------------- sharing changes nothing

/// A dataset, the log it was opened over, kept so its rows can be read, and how it makes its nodes.
type private Side = { Dataset: Dataset; Log: ILog; Sharing: Sharing; Path: string }

let private openSide (sharing: Sharing) (path: string) : Side =
    let log = openLog path
    { Dataset = openDatasetWith sharing log Development |> ok "open the dataset"; Log = log; Sharing = sharing; Path = path }

/// Every row of a log, read through a cursor.
let private rowsOf (log: ILog) : Row list =
    use cursor = log.ReadFrom Sequence.first |> ok "read the log"

    let rec next (found: Row list) =
        match cursor.Next() |> ok "a row" with
        | None -> List.rev found
        | Some row -> next (row :: found)

    next []

/// Queries of constant text that read every quad, group by a term, filter on a language and on a datatype, and ask for a tagged literal.
let private queries =
    [ "SELECT ?g ?s ?p ?o WHERE { GRAPH ?g { ?s ?p ?o } }"
      "SELECT ?o (COUNT(*) AS ?n) WHERE { GRAPH ?g { ?s ?p ?o } } GROUP BY ?o"
      "SELECT ?s ?o WHERE { GRAPH ?g { ?s ?p ?o FILTER(LANG(?o) = \"en\") } }"
      "SELECT ?s ?o WHERE { GRAPH ?g { ?s ?p ?o FILTER(DATATYPE(?o) = <http://www.w3.org/2001/XMLSchema#integer>) } }"
      "ASK { GRAPH ?g { ?s ?p \"a\"@en } }" ]

/// A query's answer with its rows in one order, so two answers compare by what they hold.
let private answer (dataset: Dataset) (text: string) : string =
    match runQuery dataset text with
    | Ok(Solutions(variables, rows)) -> sprintf "%A" (variables, List.sort rows)
    | Ok(Triples triples) -> sprintf "%A" (List.sort triples)
    | other -> sprintf "%A" other

/// Everything a reader, a test of the dataset or the log sees, as text two sides compare.
let private seen (side: Side) : string list =
    [ sprintf "%A" (quads side.Dataset |> ok "quads" |> List.sort)
      sprintf "%A" (heldQuads side.Dataset |> ok "the quads held" |> List.sort)
      sprintf "%A" (position side.Dataset)
      sprintf "%A" (openImports side.Dataset |> ok "the open imports" |> List.map (fun import -> import.Unit, import.Graph) |> List.sort) ]
    @ (queries |> List.map (answer side.Dataset))

let private nowhere: Obrys.Eligibility.ResolutionContext = { At = baseTime; Scopes = Set.empty }

let private triplesOf (graph: string) (triples: Triple list) : Quad list = triples |> List.map (fun triple -> { Graph = Some graph; Triple = triple })

/// The triples readers see in a graph.
let private shownIn (dataset: Dataset) (graph: string) : Set<Triple> =
    quads dataset |> ok "quads" |> List.filter (fun found -> found.Graph = Some graph) |> List.map (fun found -> found.Triple) |> Set.ofList

/// Runs one command of the import model on a side, the imports it began kept by the order they were begun, and gives what the store gave as text. What a removal names and what an addition leaves out are read from the quads `shown` gives, taken before either side runs the command, so both sides are sent the same lists.
let private execute (side: Side) (shown: string -> Set<Triple>) (begun: Import list) (index: int) (command: Command) : Side * Import list * string =
    let dataset = side.Dataset
    let metadata = metadataAt (int64 index)
    let pickOf (unit: ImportUnit) (slot: int) =
        match begun |> List.filter (fun import -> import.Unit = unit) with
        | [] -> None
        | found -> Some found[abs slot % found.Length]

    let kept (result: Result<Import * Position, DatasetFailure>) =
        match result with
        | Ok(import, position) -> begun @ [ import ], sprintf "%A" (Ok position: Result<Position, DatasetFailure>)
        | Error failure -> begun, sprintf "%A" (Error failure: Result<Position, DatasetFailure>)

    let written (result: Result<Position, DatasetFailure>) = begun, sprintf "%A" result

    let removing (graph: string) (share: int) = removedBy share (shown graph) |> Set.toList

    match command with
    | Reopen ->
        dispose dataset
        openSide side.Sharing side.Path, begun, "reopened"
    | _ ->
        let begun, text =
            match command with
            | Reopen -> begun, ""
            | Plan -> begun, sprintf "%A" (eligibilityPlan dataset nowhere (Obrys.Eligibility.Iri "https://example.org/condition"))
            | Edit(g, added, share, intoControl) ->
                let graph = graphAt g
                let removed = removing graph share
                let adding = added |> List.distinct |> List.filter ((shown graph).Contains >> not)
                let control = if intoControl then [ { Graph = Some Obrys.Domain.Namespaces.ControlGraph; Triple = (quad "control" "x").Triple } ] else []
                written (change dataset metadata (triplesOf graph adding @ control) (triplesOf graph removed))
            | StageBegin(g, batch, extra, tight) ->
                let batch = List.distinct batch
                let request: ImportRequest = { Graph = graphAt g; QuadCount = Some(int64 (batch.Length + extra)); Unit = None }
                kept (stage dataset metadata (Begin(settings, request, available tight)) batch)
            | AdoptBegin(g, batch) ->
                let batch = List.distinct batch
                let request: ImportRequest = { Graph = graphAt g; QuadCount = Some(int64 batch.Length); Unit = None }
                kept (adopt dataset metadata (Begin(settings, request, available false)) batch)
            | StagedNext(slot, batch) ->
                match pickOf StageThenPublish slot with
                | Some import ->
                    // `stage` takes a further batch of an adoption too, its place fixed by where its graph is.
                    written (stage dataset metadata (Next import) (List.distinct batch) |> Result.map snd)
                | None -> begun, "no import"
            | Publish slot ->
                match pickOf StageThenPublish slot with
                | Some import -> written (publish dataset metadata import)
                | None -> begun, "no import"
            | Retire(g, limit) -> written (retire dataset metadata (graphAt g) limit |> Result.map fst)
            | OpenInPlace(g, other) ->
                let request: ImportRequest = { Graph = graphAt g; QuadCount = None; Unit = (if other then Some StageThenPublish else None) }
                kept (openInPlace dataset metadata (ImportSettings.Create(BatchesInPlace, 1288L, 60) |> ok "settings") request)
            | BatchInPlace(slot, added, share) ->
                match pickOf BatchesInPlace slot with
                | Some import ->
                    let removed = removing import.Graph share
                    let adding = added |> List.distinct |> List.filter ((shown import.Graph).Contains >> not)
                    written (batchInPlace dataset metadata import adding removed)
                | None -> begun, "no import"
            | CloseInPlace slot ->
                match pickOf BatchesInPlace slot with
                | Some import -> written (closeInPlace dataset metadata import)
                | None -> begun, "no import"
            | RollBack slot ->
                match pickOf BatchesInPlace slot with
                | Some import -> written (rollBackInPlace dataset metadata import)
                | None -> begun, "no import"

        side, begun, text

/// Runs a scenario on a dataset that shares its nodes and one that does not, each over a log of its own, and gives the first command after which they differ.
let private runBoth (scenario: Scenario) : string option =
    use folder = new TempFolder()
    let mutable shared = openSide Shared (createLog folder "shared.db")
    let mutable unshared = openSide Unshared (createLog folder "unshared.db")
    let mutable sharedBegun: Import list = []
    let mutable unsharedBegun: Import list = []

    try
        scenario.Commands
        |> List.indexed
        |> List.tryPick (fun (index, command) ->
            // What the side without sharing shows before the command, so both are sent the same quads.
            let before = quads unshared.Dataset |> ok "quads"
            let shown (graph: string) = before |> List.filter (fun found -> found.Graph = Some graph) |> List.map (fun found -> found.Triple) |> Set.ofList
            let nextUnshared, beganUnshared, gaveUnshared = execute unshared shown unsharedBegun index command
            let nextShared, beganShared, gaveShared = execute shared shown sharedBegun index command
            unshared <- nextUnshared
            shared <- nextShared
            unsharedBegun <- beganUnshared
            sharedBegun <- beganShared

            let problem =
                if gaveShared <> gaveUnshared then
                    Some(sprintf "the command gave %s with sharing and %s without" gaveShared gaveUnshared)
                else
                    match List.zip (seen shared) (seen unshared) |> List.tryFind (fun (one, other) -> one <> other) with
                    | Some(one, other) -> Some(sprintf "with sharing %s, without %s" one other)
                    | None when rowsOf shared.Log <> rowsOf unshared.Log -> Some "the logs' rows differ"
                    | None -> None

            problem |> Option.map (sprintf "after command %d, %A: %s" index command))
    finally
        dispose shared.Dataset
        dispose unshared.Dataset

[<Tests>]
let equivalenceTests =
    testList
        "Sharing nodes changes nothing but memory"
        [ testTiers "a dataset that shares its nodes and one that does not give the same results, readers see the same quads and answers, they hold the same quads, and their logs hold the same bytes, after every command" scenarioArb (fun scenario ->
              match runBoth scenario with
              | None -> true
              | Some problem -> failtestf "%s" problem) ]

// ---------------------------------------------------------------------------------------------- the sharing

let private ns = "https://example.org/obrys/sharing/"
let private xsd = "http://www.w3.org/2001/XMLSchema#"
let private graph = ns + "g"

let private quadOf (subject: string) (predicate: string) (object: Term) : Quad =
    { Graph = Some graph; Triple = { Subject = Iri(ns + subject); Predicate = Iri(ns + predicate); Object = object } }

/// Two entries whose quads name nine distinct terms many times, among them one lexical form under two languages and one under two datatypes.
let private writeTerms (dataset: Dataset) : unit =
    change
        dataset
        (metadataAt 0L)
        [ quadOf "s1" "p" (Literal("x", Some "en", None))
          quadOf "s1" "p" (Literal("x", Some "fr", None))
          quadOf "s2" "p" (Literal("1", None, Some(xsd + "integer")))
          quadOf "s2" "p" (Literal("1", None, Some(xsd + "decimal")))
          quadOf "s3" "p" (Iri(ns + "s1")) ]
        []
    |> ok "the first change"
    |> ignore

    change dataset (metadataAt 1L) [ quadOf "s3" "p" (Literal("x", Some "en", None)); quadOf "s1" "q" (Iri(ns + "s2")) ] [] |> ok "the second change" |> ignore

let private triple (subject: string) (value: Term) : Triple = { Subject = Iri(ns + subject); Predicate = Iri(ns + "p"); Object = value }

[<Tests>]
let sharingTests =
    testList
        "One node for each distinct term"
        [ testCase "a replay makes one node for each distinct term, keeping a lexical form under two languages and under two datatypes apart, and a dataset that does not share makes more"
          <| fun () ->
              use folder = new TempFolder()
              let path = createLog folder "terms.db"
              let first = openAt path
              writeTerms first
              dispose first
              let shared = openDatasetWith Shared (openLog path) Development |> ok "open sharing"

              try
                  let objects, terms = nodeCounts shared
                  Expect.equal terms 9 "The replay holds other than the nine distinct terms written, so two terms share a node or one term is held twice."
                  Expect.equal objects terms "The replay made more than one node for a term."
                  Expect.equal (liveQuads shared |> Set.count) 7 "Readers do not see the seven quads written."
              finally
                  dispose shared

              let unshared = openDatasetWith Unshared (openLog path) Development |> ok "open without sharing"

              try
                  let objects, terms = nodeCounts unshared
                  Expect.equal terms 9 "Without sharing the replay holds other than the nine distinct terms."
                  Expect.isGreaterThan objects terms "Without sharing every term still had one node, so the count cannot tell sharing apart."
              finally
                  dispose unshared

          testCase "an adoption makes one node for each distinct term across its batches, holds one table while open, and drops it at its publish"
          <| fun () ->
              for unit in [ "adopt"; "stage" ] do
                  use folder = new TempFolder()
                  let dataset = openAt (createLog folder (unit + ".db"))

                  try
                      let send = if unit = "adopt" then adopt else stage
                      let request: ImportRequest = { Graph = graph; QuadCount = Some 4L; Unit = None }
                      let import, _ = send dataset (metadataAt 0L) (Begin(ImportSettings.Default, request, 1L <<< 40)) [ triple "a" (Literal("x", Some "en", None)); triple "b" (Literal("1", None, Some(xsd + "integer"))) ] |> ok "the first batch"
                      Expect.equal (importTables dataset) 1 (sprintf "An open %s holds other than one table." unit)
                      send dataset (metadataAt 1L) (Next import) [ triple "a" (Literal("x", Some "fr", None)); triple "b" (Literal("x", Some "en", None)) ] |> ok "the second batch" |> ignore
                      let objects, terms = nodeCounts dataset
                      Expect.equal objects terms (sprintf "The %s's batches made more than one node for a term." unit)
                      publish dataset (metadataAt 2L) import |> ok "the publish" |> ignore
                      Expect.equal (importTables dataset) 0 (sprintf "The %s's table was kept after its publish." unit)
                      Expect.equal (shownIn dataset graph |> Set.count) 4 (sprintf "Readers do not see the four quads the %s published." unit)
                  finally
                      dispose dataset

          testCase "two datasets over equal logs hold no node in common, so no table is shared between them"
          <| fun () ->
              use folder = new TempFolder()
              let paths = [ createLog folder "one.db"; createLog folder "two.db" ]

              for path in paths do
                  let dataset = openAt path
                  writeTerms dataset
                  dispose dataset

              let opened = paths |> List.map openAt

              try
                  let request: ImportRequest = { Graph = ns + "adopted"; QuadCount = Some 1L; Unit = None }

                  for dataset in opened do
                      adopt dataset (metadataAt 2L) (Begin(ImportSettings.Default, request, 1L <<< 40)) [ triple "a" (Literal("x", Some "en", None)) ] |> ok "an adoption" |> ignore

                  match opened with
                  | [ one; two ] -> Expect.equal (nodesInCommon one two) 0 "Two datasets hold one node object, so a table of nodes is shared between them."
                  | _ -> failtest "Two datasets were not opened."
              finally
                  opened |> List.iter dispose ]
