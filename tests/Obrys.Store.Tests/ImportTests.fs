// SPDX-License-Identifier: MPL-2.0
/// Imports on a dataset with a log (OB-KDR-008, answers 31, 33, 50, 51, 52, 56, 59 and 60, the OB-3c sketch's sections 4, 5 and 8). The store agrees with its model on generated sequences that mix every named operation with edits, plans and reopens. After every command readers see only live graphs under their logical names, the dataset and the graphs it builds apart equal a replay of its log (answer 59), and a replay's readers see what the live dataset's see. A reopen mid-stage and mid-import in place finds each import open. Every entry is in format 2 with the values in force and the authority of its kind (answers 63 and 65). Each refusal is reached, and the publish's check refuses a graph built apart that lost a quad.
module Obrys.Store.Tests.ImportTests

open Expecto
open Obrys.Store
open Obrys.Store.Canonical
open Obrys.Store.Commit
open Obrys.Store.Imports
open Obrys.Store.Log
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Generators
open Obrys.Store.Tests.LogSupport
open Obrys.Store.Tests.ImportModel

// ---------------------------------------------------------------------------------------------- the model

/// The dataset under test and the log it was opened over, kept so the test can replay it.
type private Live = { Dataset: Dataset; Log: ILog }

let private openLive (path: string) : Live =
    let log = openLog path
    { Dataset = openDataset log Development |> ok "open the dataset"; Log = log }

let private sequenceOf (position: Position option) : int64 = position |> Option.map (fun p -> p.Sequence.Value) |> Option.defaultValue 0L

/// A resolution context with no scopes, at the tests' fixed instant.
let private nowhere: Obrys.Eligibility.ResolutionContext = { At = baseTime; Scopes = Set.empty }

let private condition = Obrys.Eligibility.Iri "https://example.org/condition"

/// The quads the model says readers see.
let private expectedQuads (model: Model) : Set<LogQuad> =
    model.Visible
    |> Map.toSeq
    |> Seq.collect (fun (graph, triples) -> triples |> Seq.map (fun triple -> acceptQuad { Graph = Some graph; Triple = triple } |> ok "a quad of the model"))
    |> Set.ofSeq

let private request (graph: string) (count: int64 option) (unit: ImportUnit option) : ImportRequest = { Graph = graph; QuadCount = count; Unit = unit }

/// What the store gave for a command, in the shape the model's outcome is compared with.
type private Actual =
    | Written of Result<Position, DatasetFailure>
    | Planned of Result<Obrys.Eligibility.Plan, PlanFailure>
    | Nothing

let private agrees (expected: Outcome) (actual: Actual) (head: int64) : bool =
    match expected, actual with
    | Done, Nothing -> true
    | Wrote _, Written(Ok position) -> position.Sequence.Value = head
    | PatchRefusedO, Written(Error(PatchRefused _)) -> true
    | ImportRefusedO name, Written(Error(ImportRefused refusal)) -> refusalName refusal = name
    | PlanRefusedO graph, Planned(Error(ImportInPlaceOpen named)) -> named = graph
    | PlanBuilt, Planned(Error(ImportInPlaceOpen _)) -> false
    | PlanBuilt, Planned _ -> true
    | _ -> false

let private triplesOf (graph: string) (triples: Triple list) : Quad list = triples |> List.map (fun triple -> { Graph = Some graph; Triple = triple })

/// The authority each kind of entry holds, where its kind decides it. A batch of stage then publish or of an adoption holds content, or only its control quads where it brings no triple, so either.
let private authorityByKind: Map<string, Authority> =
    Map
        [ Obrys.Domain.Namespaces.ChangeCause, Authoritative
          Obrys.Domain.Namespaces.BatchInPlaceCause, Authoritative
          Obrys.Domain.Namespaces.RetireCause, Authoritative
          Obrys.Domain.Namespaces.RollBackInPlaceCause, Authoritative
          Obrys.Domain.Namespaces.PublishCause, DerivedOperational
          Obrys.Domain.Namespaces.OpenInPlaceCause, DerivedOperational
          Obrys.Domain.Namespaces.CloseInPlaceCause, DerivedOperational ]

/// The first entry the door wrote other than in format 2, with the pack digest and the profile in force, no source and the authority of its kind (answers 63 and 65).
let private doorRefusal (log: ILog) : string option =
    recordedIn log
    |> List.tryPick (fun (sequence, recorded) ->
        match recorded.Form with
        | Format2 provenance when
            recorded.PackDigest = packInForce
            && recorded.Profile = profileInForce
            && provenance.Source.IsNone
            && (Map.tryFind recorded.Kind authorityByKind |> Option.forall ((=) provenance.Authority))
            ->
            None
        | _ -> Some(sprintf "the entry at %d holds %A" sequence recorded))

/// Every check made after a command: readers see the model's quads and nothing of a staged, retired or control graph, the head is the model's, the dataset and its graphs built apart equal a replay (answer 59), a replay's readers see what the dataset's see, and the open imports are the model's.
let private checkAfter (live: Live) (model: Model) : string option =
    let shown = liveQuads live.Dataset
    let seen = position live.Dataset |> ok "position" |> sequenceOf
    let rebuilt = rebuild live.Log |> ok "replay"
    let held = heldQuads live.Dataset |> ok "the quads held" |> Set.ofList
    let replayed = rebuiltQuads rebuilt |> ok "the quads a replay holds" |> Set.ofList
    let replayReadable = rebuiltReadable rebuilt |> ok "the quads a replay's readers see" |> List.map (fun quad -> acceptQuad quad |> ok "a quad") |> Set.ofList
    let opened = openImports live.Dataset |> ok "the open imports" |> List.map (fun import -> import.Unit, import.Graph) |> List.sort

    let modelOpen =
        model.Imports
        |> Map.toList
        |> List.map snd
        |> List.filter (fun import -> import.Open)
        |> List.map (fun import -> (if import.Kind = InPlaceKind then BatchesInPlace else StageThenPublish), import.Graph)
        |> List.sort

    let ownShown = shown |> Seq.tryFind (fun quad -> ownIri quad.Graph.Text)

    if ownShown.IsSome then Some(sprintf "readers see a quad of the store's own graph %A" ownShown)
    elif shown <> expectedQuads model then Some(sprintf "readers see %d quads where the model has %d" shown.Count (expectedQuads model).Count)
    elif seen <> model.Head then Some(sprintf "readers see position %d where the model has %d" seen model.Head)
    elif held <> replayed then Some(sprintf "the dataset and its graphs built apart hold %d quads, and a replay of its log %d (answer 59)" held.Count replayed.Count)
    elif replayReadable <> shown then Some "a replay's readers see other quads than the dataset's"
    elif opened <> modelOpen then Some(sprintf "the open imports are %A where the model has %A" opened modelOpen)
    else doorRefusal live.Log

/// Runs a scenario on a new log and on the model, comparing after every command, and gives the first disagreement.
let private run (scenario: Scenario) : string option =
    use folder = new TempFolder()
    let path = createLog folder "imports.db"
    let mutable live = openLive path
    // The store's imports, by the model's id.
    let mutable begun: Map<int, Import> = Map.empty

    try
        scenario.Commands
        |> List.indexed
        |> List.fold
            (fun (model: Model, failure) (index, command) ->
                match failure with
                | Some _ -> model, failure
                | None ->
                    let next, expected = step model command
                    let metadata = metadataAt (int64 index)
                    let dataset = live.Dataset
                    let keep (result: Result<Import * Position, DatasetFailure>) =
                        match result with
                        | Ok(import, position) ->
                            begun <- Map.add model.Imports.Count import begun
                            Written(Ok position)
                        | Error failure -> Written(Error failure)

                    let storeImport (kinds: Kind list) (slot: int) = pick kinds slot model |> Option.map (fun found -> found, begun[found.Id])

                    let actual =
                        match command with
                        | Reopen ->
                            dispose live.Dataset
                            live <- openLive path
                            Nothing
                        | Plan -> Planned(eligibilityPlan dataset nowhere condition)
                        | Edit(g, added, share, intoControl) ->
                            let graph = graphAt g
                            let present = visibleIn model graph
                            let removed = removedBy share present |> Set.toList
                            let adding = added |> List.distinct |> List.filter (present.Contains >> not)

                            let control =
                                if intoControl then triplesOf Obrys.Domain.Namespaces.ControlGraph (List.truncate 1 (if List.isEmpty added then removed else added))
                                else []

                            let control =
                                if intoControl && List.isEmpty control then
                                    [ { Graph = Some Obrys.Domain.Namespaces.ControlGraph; Triple = (quad "control" "x").Triple } ]
                                else control

                            Written(change dataset metadata (triplesOf graph adding @ control) (triplesOf graph removed))
                        | StageBegin(g, batch, extra, tight) ->
                            let batch = List.distinct batch
                            let asked = request (graphAt g) (Some(stated batch extra)) None
                            stage dataset metadata (Begin(settings, asked, available tight)) batch |> keep
                        | AdoptBegin(g, batch, extra) ->
                            let batch = List.distinct batch
                            adopt dataset metadata (Begin(settings, request (graphAt g) (Some(stated batch extra)) None, available false)) batch |> keep
                        | StagedNext(slot, batch) ->
                            match storeImport [ Staging; Adopting ] slot with
                            | None -> Nothing
                            | Some(found, import) ->
                                let send = if found.Kind = Adopting then adopt else stage
                                send dataset metadata (Next import) (List.distinct batch) |> Result.map snd |> Written
                        | Publish slot ->
                            match storeImport [ Staging; Adopting ] slot with
                            | None -> Nothing
                            | Some(_, import) -> Written(publish dataset metadata import)
                        | Retire(g, limit) -> Written(retire dataset metadata (graphAt g) limit |> Result.map fst)
                        | OpenInPlace(g, other) ->
                            openInPlace dataset metadata (ImportSettings.Create(BatchesInPlace, 1288L, 60) |> ok "settings") (request (graphAt g) None (if other then Some StageThenPublish else None))
                            |> keep
                        | BatchInPlace(slot, added, share) ->
                            match storeImport [ InPlaceKind ] slot with
                            | None -> Nothing
                            | Some(found, import) ->
                                let present = visibleIn model found.Graph
                                let removed = removedBy share present |> Set.toList
                                let adding = added |> List.distinct |> List.filter (present.Contains >> not)
                                Written(batchInPlace dataset metadata import adding removed)
                        | CloseInPlace slot ->
                            match storeImport [ InPlaceKind ] slot with
                            | None -> Nothing
                            | Some(_, import) -> Written(closeInPlace dataset metadata import)
                        | RollBack slot ->
                            match storeImport [ InPlaceKind ] slot with
                            | None -> Nothing
                            | Some(_, import) -> Written(rollBackInPlace dataset metadata import)

                    let problem =
                        if not (agrees expected actual next.Head) then Some(sprintf "expected %A, the store gave %A" expected actual)
                        else checkAfter live next

                    next, problem |> Option.map (sprintf "after command %d, %A: %s" index command))
            (initial, None)
        |> snd
    finally
        dispose live.Dataset

[<Tests>]
let modelTests =
    testList
        "Imports against their model"
        [ testTiers "after every command the store agrees with the model, readers see only live graphs, and the dataset with its graphs built apart equals a replay of its log" scenarioArb (fun scenario ->
              match run scenario with
              | None -> true
              | Some problem -> failtestf "%s" problem) ]

// ---------------------------------------------------------------------------------------------- examples

let private graphL = "https://example.org/obrys/import/l"
let private graphM = "https://example.org/obrys/import/m"

let private triple (subject: string) (value: string) : Triple = (quad subject value).Triple

let private some (prefix: string) (count: int) : Triple list = [ for n in 1..count -> triple (sprintf "%s%d" prefix n) "v" ]

let private plenty: int64 = 1L <<< 40

let private withDataset (test: string -> Live ref -> unit) : unit =
    use folder = new TempFolder()
    let path = createLog folder "example.db"
    let live = ref (openLive path)

    try
        test path live
    finally
        dispose live.Value.Dataset

let private reopen (path: string) (live: Live ref) : unit =
    dispose live.Value.Dataset
    live.Value <- openLive path

let private shownIn (dataset: Dataset) (graph: string) : Set<Triple> =
    quads dataset |> ok "quads" |> List.filter (fun found -> found.Graph = Some graph) |> List.map (fun found -> found.Triple) |> Set.ofList

let private graphNames (dataset: Dataset) : Set<string> =
    match runQuery dataset "SELECT DISTINCT ?g WHERE { GRAPH ?g { ?s ?p ?o } }" with
    | Ok(Solutions(_, rows)) ->
        rows
        |> List.choose (fun row ->
            match Map.tryFind "g" row with
            | Some(Iri name) -> Some name
            | _ -> None)
        |> Set.ofList
    | other -> failtestf "the query of graph names gave %A" other

let private stageBegin (dataset: Dataset) (millis: int64) (graph: string) (batch: Triple list) (count: int64) : Import =
    stage dataset (metadataAt millis) (Begin(ImportSettings.Default, request graph (Some count) None, plenty)) batch |> ok "the first staged batch" |> fst

let private assertLaw (live: Live) : unit =
    let held = heldQuads live.Dataset |> ok "held" |> Set.ofList
    let replayed = rebuild live.Log |> ok "replay" |> rebuiltQuads |> ok "replayed" |> Set.ofList
    Expect.equal held replayed "The dataset and its graphs built apart differ from a replay of its log (answer 59)."

[<Tests>]
let exampleTests =
    testList
        "Imports"
        [ testCase "a staged replacement is invisible until its publish, then readers see it under its logical name and never the old graph"
          <| fun () ->
              withDataset (fun _ live ->
                  let dataset = live.Value.Dataset
                  change dataset (metadataAt 0L) (triplesOf graphL (some "old" 2)) [] |> ok "the old graph" |> ignore
                  let import = stageBegin dataset 1L graphL (some "new" 2) 3L
                  stage dataset (metadataAt 2L) (Next import) (some "late" 1) |> ok "a second batch" |> ignore
                  Expect.equal (shownIn dataset graphL) (Set.ofList (some "old" 2)) "Readers saw a staged quad before the publish."
                  Expect.equal (graphNames dataset) (Set.singleton graphL) "A query saw a graph other than the logical one."
                  publish dataset (metadataAt 3L) import |> ok "publish" |> ignore
                  Expect.equal (shownIn dataset graphL) (Set.ofList (some "new" 2 @ some "late" 1)) "Readers do not see the published graph."
                  Expect.equal (graphNames dataset) (Set.singleton graphL) "A query does not give the logical name of the published graph."

                  match runQuery dataset "ASK { GRAPH ?g { ?s ?p ?o FILTER(STRSTARTS(STR(?s), \"https://example.org/obrys/log/old\")) } }" with
                  | Ok(Answer false) -> ()
                  | other -> failtestf "A query saw the retired graph: %A" other

                  let _, left = retire dataset (metadataAt 4L) graphL 1 |> ok "retire one"
                  Expect.equal left 1L "Retire did not leave one retired quad."
                  let _, left = retire dataset (metadataAt 5L) graphL 10 |> ok "retire the rest"
                  Expect.equal left 0L "Retire left quads."
                  Expect.equal (retire dataset (metadataAt 6L) graphL 10) (Error(ImportRefused(NothingRetired graphL))) "A third retire was not refused."
                  assertLaw live.Value)

          testCase "an edit runs between two batches of an adoption, and the publish adds the graph built apart by reference"
          <| fun () ->
              withDataset (fun _ live ->
                  let dataset = live.Value.Dataset
                  let seam = { DropNext = false; KeptReference = None; LastHold = System.TimeSpan.Zero; CheckedIris = None }
                  importSeams.AddOrUpdate(dataset, seam)
                  let import, _ = adopt dataset (metadataAt 0L) (Begin(ImportSettings.Default, request graphM (Some 3L) None, plenty)) (some "a" 2) |> ok "the first batch"
                  change dataset (metadataAt 1L) (triplesOf graphL (some "edit" 1)) [] |> ok "an edit between batches" |> ignore
                  assertLaw live.Value
                  adopt dataset (metadataAt 2L) (Next import) (some "b" 1) |> ok "the second batch" |> ignore
                  Expect.isEmpty (shownIn dataset graphM) "Readers saw an adopted quad before the publish."
                  publish dataset (metadataAt 3L) import |> ok "publish" |> ignore
                  Expect.equal seam.KeptReference (Some true) "The store does not hold the graph built apart by reference after the publish (answer 60)."
                  Expect.equal (shownIn dataset graphM) (Set.ofList (some "a" 2 @ some "b" 1)) "Readers do not see the adopted graph."
                  Expect.equal (shownIn dataset graphL) (Set.ofList (some "edit" 1)) "The edit between batches was lost."
                  assertLaw live.Value)

          testCase "ENGINE ASSUMPTION (answer 60): dotNetRDF's TripleStore.Add keeps the graph object it is given, so adoption copies nothing. If this fails after an upgrade, adoption's publish copies or loses its graph"
          <| fun () ->
              let same, seen, queried = engineKeepsGraph ()
              Expect.isTrue same "TripleStore gives back another object than the graph added."
              Expect.isTrue seen "A triple asserted on the added graph is not seen through the store."
              Expect.isTrue queried "A triple asserted on the added graph is not seen by a query."

          testCase "a batch that takes the staged quads over the stated count is refused at the first batch, at a later one and after a reopen, and the publish removes the stated count"
          <| fun () ->
              withDataset (fun path live ->
                  let stated () =
                      heldQuads live.Value.Dataset
                      |> ok "held"
                      |> List.filter (fun (quad: Quad) -> quad.Graph = Some Obrys.Domain.Namespaces.ControlGraph && quad.Triple.Predicate = Iri Obrys.Domain.Namespaces.StatedCount)

                  let head () = position live.Value.Dataset |> ok "position"
                  let before = head ()
                  let first = stage live.Value.Dataset (metadataAt 0L) (Begin(ImportSettings.Default, request graphL (Some 1L) None, plenty)) (some "s" 2)
                  Expect.equal first (Error(ImportRefused(MoreThanStated(1L, 2L)))) "A first batch over its stated count."
                  let adopted = adopt live.Value.Dataset (metadataAt 0L) (Begin(ImportSettings.Default, request graphM (Some 0L) None, plenty)) (some "a" 1)
                  Expect.equal adopted (Error(ImportRefused(MoreThanStated(0L, 1L)))) "An adoption's first batch over its stated count."
                  Expect.equal (head ()) before "A refused first batch wrote an entry."
                  let import = stageBegin live.Value.Dataset 1L graphL (some "s" 2) 3L
                  Expect.equal (stated () |> List.length) 1 "The first batch did not record its stated count."
                  let before = head ()
                  Expect.equal (stage live.Value.Dataset (metadataAt 2L) (Next import) (some "t" 2) |> Result.map snd) (Error(ImportRefused(MoreThanStated(3L, 4L)))) "A batch over the stated count."
                  Expect.equal (head ()) before "A refused batch wrote an entry."
                  reopen path live
                  let dataset = live.Value.Dataset
                  let import = openImports dataset |> ok "open" |> List.exactlyOne
                  Expect.equal (stage dataset (metadataAt 3L) (Next import) (some "t" 2) |> Result.map snd) (Error(ImportRefused(MoreThanStated(3L, 4L)))) "A batch over the stated count after a reopen."
                  stage dataset (metadataAt 4L) (Next import) (some "t" 1) |> ok "a batch up to the stated count" |> ignore
                  Expect.equal (stage dataset (metadataAt 5L) (Next import) (some "u" 1) |> Result.map snd) (Error(ImportRefused(MoreThanStated(3L, 4L)))) "A batch once the stated count is reached."
                  publish dataset (metadataAt 6L) import |> ok "publish" |> ignore
                  Expect.isEmpty (stated ()) "The publish left the stated count in the control graph."
                  Expect.equal (shownIn dataset graphL) (Set.ofList (some "s" 2 @ some "t" 1)) "The staged graph is not live."
                  assertLaw live.Value)

          testCase "a reopen mid-stage and mid-adoption finds each import open, and each continues to its publish"
          <| fun () ->
              withDataset (fun path live ->
                  stageBegin live.Value.Dataset 0L graphL (some "s" 2) 3L |> ignore
                  adopt live.Value.Dataset (metadataAt 1L) (Begin(ImportSettings.Default, request graphM (Some 2L) None, plenty)) (some "a" 1) |> ok "adopt" |> ignore
                  reopen path live
                  let dataset = live.Value.Dataset
                  let found = openImports dataset |> ok "the open imports"
                  Expect.equal (found |> List.map (fun i -> i.Unit, i.Graph) |> List.sort) [ StageThenPublish, graphL; StageThenPublish, graphM ] "The reopen did not find both imports open."
                  let staged = found |> List.find (fun i -> i.Graph = graphL)
                  let adopted = found |> List.find (fun i -> i.Graph = graphM)
                  stage dataset (metadataAt 2L) (Next staged) (some "t" 1) |> ok "a batch after the reopen" |> ignore
                  adopt dataset (metadataAt 3L) (Next adopted) (some "b" 1) |> ok "an adoption's batch after the reopen" |> ignore
                  assertLaw live.Value
                  publish dataset (metadataAt 4L) staged |> ok "publish the staged graph" |> ignore
                  publish dataset (metadataAt 5L) adopted |> ok "publish the adopted graph" |> ignore
                  Expect.equal (shownIn dataset graphL) (Set.ofList (some "s" 2 @ some "t" 1)) "The staged graph is not live."
                  Expect.equal (shownIn dataset graphM) (Set.ofList (some "a" 1 @ some "b" 1)) "The adopted graph is not live."
                  Expect.isEmpty (openImports dataset |> ok "open imports") "An import is still open."
                  assertLaw live.Value)

          testCase "a restart leaves an import in place open and plans refused, and an operator's roll back appends inverse batches and a closing marker"
          <| fun () ->
              withDataset (fun path live ->
                  change live.Value.Dataset (metadataAt 0L) (triplesOf graphL (some "kept" 2)) [] |> ok "the graph" |> ignore
                  let settings = ImportSettings.Create(BatchesInPlace, 1288L, 60) |> ok "settings"
                  let import, _ = openInPlace live.Value.Dataset (metadataAt 1L) settings (request graphL None None) |> ok "open in place"
                  batchInPlace live.Value.Dataset (metadataAt 2L) import (some "in" 2) [ triple "kept1" "v" ] |> ok "a batch" |> ignore
                  change live.Value.Dataset (metadataAt 3L) (triplesOf graphM (some "other" 1)) [] |> ok "an edit of another graph" |> ignore
                  batchInPlace live.Value.Dataset (metadataAt 4L) import (some "more" 1) [] |> ok "a second batch" |> ignore
                  reopen path live
                  let dataset = live.Value.Dataset
                  Expect.equal (eligibilityPlan dataset nowhere condition) (Error(ImportInPlaceOpen graphL)) "A plan was not refused while the import in place is open."
                  let found = openImports dataset |> ok "the open imports"
                  Expect.equal (found |> List.map (fun i -> i.Unit, i.Graph)) [ BatchesInPlace, graphL ] "The restart did not leave the import open."
                  let before = position dataset |> ok "position" |> sequenceOf
                  let closed = rollBackInPlace dataset (metadataAt 5L) found.Head |> ok "roll back"
                  Expect.equal closed.Sequence.Value (before + 3L) "The roll back did not append two inverses and a closing marker."
                  Expect.equal (shownIn dataset graphL) (Set.ofList (some "kept" 2)) "The roll back did not restore the graph."
                  Expect.equal (shownIn dataset graphM) (Set.ofList (some "other" 1)) "The roll back touched another graph."
                  Expect.isEmpty (openImports dataset |> ok "open imports") "The import is still open."
                  Expect.isFalse (match eligibilityPlan dataset nowhere condition with Error(ImportInPlaceOpen _) -> true | _ -> false) "A plan is refused after the roll back."
                  Expect.equal (closeInPlace dataset (metadataAt 6L) import) (Error(ImportRefused(NotOpen graphL))) "A closed import closed again."
                  assertLaw live.Value)

          testCase "a roll back that an edit since a batch has made impossible is refused and writes nothing"
          <| fun () ->
              withDataset (fun _ live ->
                  let dataset = live.Value.Dataset
                  let settings = ImportSettings.Create(BatchesInPlace, 1288L, 60) |> ok "settings"
                  let import, _ = openInPlace dataset (metadataAt 0L) settings (request graphL None None) |> ok "open"
                  batchInPlace dataset (metadataAt 1L) import (some "in" 1) [] |> ok "a batch" |> ignore
                  change dataset (metadataAt 2L) [] (triplesOf graphL (some "in" 1)) |> ok "an edit removing the batch's quad" |> ignore
                  let before = position dataset |> ok "position"

                  match rollBackInPlace dataset (metadataAt 3L) import with
                  | Error(PatchRefused _) -> ()
                  | other -> failtestf "The roll back gave %A." other

                  Expect.equal (position dataset |> ok "position") before "The refused roll back wrote an entry."
                  Expect.equal (openImports dataset |> ok "open" |> List.length) 1 "The refused roll back closed the import.")

          testCase "each refusal of an import is a value and writes nothing"
          <| fun () ->
              withDataset (fun _ live ->
                  let dataset = live.Value.Dataset
                  change dataset (metadataAt 0L) (triplesOf graphL (some "old" 4)) [] |> ok "the graph" |> ignore
                  let head () = position dataset |> ok "position"
                  let before = head ()
                  let stageWith (settings: ImportSettings) (asked: ImportRequest) (available: int64) = stage dataset (metadataAt 1L) (Begin(settings, asked, available)) (some "n" 1)
                  let inPlaceSettings = ImportSettings.Create(BatchesInPlace, 1288L, 60) |> ok "settings"
                  Expect.equal (stageWith inPlaceSettings (request graphL (Some 1L) None) plenty) (Error(ImportRefused(UnitDiffers BatchesInPlace))) "A stage under a default of batches in place."
                  Expect.equal (stageWith ImportSettings.Default (request graphL (Some 1L) (Some BatchesInPlace)) plenty) (Error(ImportRefused(UnitDiffers BatchesInPlace))) "A stage naming batches in place."
                  Expect.equal (openInPlace dataset (metadataAt 1L) ImportSettings.Default (request graphL None None)) (Error(ImportRefused(UnitDiffers StageThenPublish))) "An import in place under the default of stage then publish."
                  Expect.equal (stageWith ImportSettings.Default (request graphL None None) plenty) (Error(ImportRefused CountNotStated)) "A stage with no count."
                  // Four old quads and one new at 3,072 bytes need 15,360 bytes, and 60 percent of 25,000 is 15,000.
                  Expect.equal (stageWith ImportSettings.Default (request graphL (Some 1L) None) 25_000L) (Error(ImportRefused(DoesNotFit(15_360L, 15_000L, BatchesInPlace)))) "A replacement that does not fit."
                  // And at 25,600 the allowed 15,360 bytes are just enough.
                  Expect.isOk (Imports.estimate ImportSettings.Default 4L 1L 25_600L) "A replacement that just fits."
                  // The estimate reads the stated count and not the first batch's, so ten stated with one sent need 43,008 bytes.
                  Expect.equal (stageWith ImportSettings.Default (request graphL (Some 10L) None) 25_600L) (Error(ImportRefused(DoesNotFit(43_008L, 15_360L, BatchesInPlace)))) "A replacement whose stated count does not fit."
                  Expect.isOk (ImportSettings.Create(StageThenPublish, 1L, 100)) "The smallest settings."
                  Expect.isError (ImportSettings.Create(StageThenPublish, 0L, 60)) "Settings of no bytes a quad."
                  Expect.isError (ImportSettings.Create(StageThenPublish, 1288L, 101)) "Settings of a share over 100 percent."
                  Expect.isError (stageWith ImportSettings.Default (request graphL (Some -1L) None) plenty) "A negative count."
                  Expect.isError (stageWith ImportSettings.Default (request graphL (Some 1L) None) -1L) "A negative memory available."
                  Expect.isError (stageWith ImportSettings.Default (request Obrys.Domain.Namespaces.ControlGraph (Some 1L) None) plenty) "A stage into the control graph."
                  Expect.isError (stageWith ImportSettings.Default (request "https://EXAMPLE.org/g" (Some 1L) None) plenty) "A stage into a graph the engine would rewrite."
                  Expect.equal (adopt dataset (metadataAt 1L) (Begin(ImportSettings.Default, request graphL (Some 1L) None, plenty)) (some "n" 1)) (Error(ImportRefused(GraphShowsQuads graphL))) "An adoption into a graph readers see."
                  Expect.equal (retire dataset (metadataAt 1L) graphL 0) (Error(ImportRefused(RequestRefused "the limit 0 is under 1"))) "A retire of no quads."

                  match change dataset (metadataAt 1L) [ { Graph = Some Obrys.Domain.Namespaces.ControlGraph; Triple = triple "x" "y" } ] [] with
                  | Error(PatchRefused reason) -> Expect.stringContains reason "store's own" "The refusal of a write to the control graph."
                  | other -> failtestf "A write to the control graph gave %A." other

                  Expect.equal (head ()) before "A refusal wrote an entry."
                  let import = stageBegin dataset 2L graphL (some "n" 1) 1L
                  Expect.equal (stageWith ImportSettings.Default (request graphL (Some 1L) None) plenty) (Error(ImportRefused(ImportOpen graphL))) "A second import on a graph."
                  Expect.equal (openInPlace dataset (metadataAt 3L) inPlaceSettings (request graphL None None)) (Error(ImportRefused(ImportOpen graphL))) "An import in place on a graph being staged."
                  publish dataset (metadataAt 3L) import |> ok "publish" |> ignore
                  Expect.equal (publish dataset (metadataAt 4L) import) (Error(ImportRefused(NotOpen graphL))) "A second publish."
                  Expect.equal (stage dataset (metadataAt 4L) (Next import) (some "z" 1) |> Result.map snd) (Error(ImportRefused(NotOpen graphL))) "A batch after the publish.")

          testCase "the publish's check refuses a graph built apart that lost a quad, and readers see nothing of it (answer 59, a seeded fault)"
          <| fun () ->
              withDataset (fun _ live ->
                  let dataset = live.Value.Dataset
                  let seam = { DropNext = false; KeptReference = None; LastHold = System.TimeSpan.Zero; CheckedIris = None }
                  importSeams.AddOrUpdate(dataset, seam)
                  let import, _ = adopt dataset (metadataAt 0L) (Begin(ImportSettings.Default, request graphM (Some 3L) None, plenty)) (some "a" 2) |> ok "the first batch"
                  seam.DropNext <- true
                  adopt dataset (metadataAt 1L) (Next import) (some "b" 1) |> ok "a batch that loses its quad" |> ignore
                  let before = position dataset |> ok "position"

                  match publish dataset (metadataAt 2L) import with
                  | Error(ImportRefused(StagedDiffers reason)) -> Expect.stringContains reason "recorded 3 quads" "The refusal names the recorded count."
                  | other -> failtestf "The publish of a graph that lost a quad gave %A." other

                  Expect.equal (position dataset |> ok "position") before "The refused publish wrote an entry."
                  Expect.isEmpty (shownIn dataset graphM) "Readers see the graph whose publish was refused."
                  let held = heldQuads dataset |> ok "held" |> Set.ofList
                  let replayed = rebuild live.Value.Log |> ok "replay" |> rebuiltQuads |> ok "replayed" |> Set.ofList
                  Expect.notEqual held replayed "The seeded fault left the dataset equal to a replay, so the law would not catch it.")

          testCase "the publish's check accepts each distinct IRI of the staged graph once, with a table that lives for that check alone (answer 59)"
          <| fun () ->
              withDataset (fun _ live ->
                  let dataset = live.Value.Dataset
                  let seam = { DropNext = false; KeptReference = None; LastHold = System.TimeSpan.Zero; CheckedIris = None }
                  importSeams.AddOrUpdate(dataset, seam)

                  // The distinct IRIs of a staged graph's quads, its own name among them.
                  let irisOf (import: Import) (triples: Triple list) =
                      let staged =
                          match import.Held with
                          | Staged(_, staged) -> staged.Text
                          | InPlace _ -> failtest "An adoption is staged."

                      let ofTerm (term: Term) =
                          match term with
                          | Iri iri -> [ iri ]
                          | Literal(_, None, Some datatype) when datatype <> xsdString -> [ datatype ]
                          | _ -> []

                      staged :: (triples |> List.collect (fun triple -> ofTerm triple.Subject @ ofTerm triple.Predicate @ ofTerm triple.Object)) |> List.distinct |> List.length

                  let typed (n: int) = { Subject = Iri(sprintf "https://example.org/obrys/typed/%d" (n % 2)); Predicate = Iri "https://example.org/obrys/p"; Object = Literal(string n, None, Some "http://www.w3.org/2001/XMLSchema#integer") }

                  for graph, triples, at in [ graphL, some "a" 3 @ [ typed 1; typed 2; typed 3 ], 0L; graphM, some "b" 4, 10L ] do
                      let import, _ = adopt dataset (metadataAt at) (Begin(ImportSettings.Default, request graph (Some(int64 triples.Length)) None, plenty)) triples |> ok "the batch"
                      publish dataset (metadataAt (at + 1L)) import |> ok "publish" |> ignore
                      Expect.equal seam.CheckedIris (Some(irisOf import triples)) (sprintf "The check of %s did not remember its graph's distinct IRIs alone." graph)

                  assertLaw live.Value) ]
