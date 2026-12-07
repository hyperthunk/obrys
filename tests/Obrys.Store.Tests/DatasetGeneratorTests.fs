// SPDX-License-Identifier: MPL-2.0
/// The store's generators make the datasets and command sequences we claim, and the shrinkers bring a large failing case down to a small one. These tests are what stops the generators quietly narrowing again. Each samples with a seed of its own, so its verdict does not change from run to run.
module Obrys.Store.Tests.DatasetGeneratorTests

open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Generators
open Obrys.Store.Tests.Datasets
open Obrys.Store.Tests.QuadModel

/// The datasets the two tiers draw, 25 at each size from 1 to 40 and 30 at the large tier's size, each size with its own seed.
let private datasets: Lazy<Quad list list> =
    lazy
        [ for size in 1..40 do
              yield! Gen.sampleWithSeed (Rnd(uint64 size)) size 25 (sizedDataset |> Gen.map snd)

          yield! Gen.sampleWithSeed (Rnd 1000UL) largeSize 30 (sizedDataset |> Gen.map snd) ]

/// The scenarios the two tiers draw, 6 at each size from 1 to 40 and 8 at the large tier's size.
let private scenarios: Lazy<Scenario list> =
    lazy
        [ for size in 1..40 do
              yield! Gen.sampleWithSeed (Rnd(uint64 (100 + size))) size 6 scenarioGen

          yield! Gen.sampleWithSeed (Rnd 1100UL) largeSize 8 scenarioGen ]

let private table (found: Map<string, int>) : string =
    found |> Map.toList |> List.map (fun (label, count) -> sprintf "%s: %d" label count) |> String.concat "\n"

let private expectReached (claimed: (string * int) list) (found: Map<string, int>) (total: int) : unit =
    for label, least in claimed do
        let count = Map.tryFind label found |> Option.defaultValue 0
        Expect.isGreaterThanOrEqual count least (sprintf "%s reached %d times of %d, fewer than %d.\n%s" label count total least (table found))

/// Each dataset label we claim the generators reach, with the fewest datasets of 1,030 that must carry it.
let private claimedDatasets: (string * int) list =
    List.concat
        [ Classes.sizeBands |> List.map (fun band -> band, 20)
          Classes.graphBands |> List.map (fun band -> band, 40)
          Classes.termKinds |> List.map (fun kind -> kind, 250)
          [ "quads in the default graph", 500
            "a triple in several graphs", 150
            "a quad written twice", 100
            "an awkward IRI", 250
            "an awkward lexical form", 250
            "a language tag in capitals", 150 ] ]

/// The least share, in percent, of the objects of the sample's quads that each kind of term must have.
let private claimedShares: (string * int) list =
    [ "IRI", 20; "blank node", 2; "language-tagged literal", 10; "xsd:string literal", 3; "typed literal", 10; "simple literal", 10 ]

/// The labels of a scenario's commands, each read against the model as it stands when the command runs: the command's kind, and what makes it hard.
let private commandLabels (scenario: Scenario) : string list =
    let initial = scenario.Initial |> List.map canonicalQuad |> Set.ofList

    scenario.Commands
    |> List.mapFold
        (fun (model: Model) command ->
            let graphs = model |> Seq.choose (fun quad -> quad.Graph) |> Set.ofSeq

            let labels =
                [ kindOf command
                  match command with
                  | DeleteData quads when
                      quads
                      |> List.map canonicalQuad
                      |> List.exists (fun quad -> not (model.Contains quad) && model |> Seq.exists (fun held -> held.Triple = quad.Triple))
                      ->
                      "DELETE DATA naming a triple held only in another graph"
                  | Select _ when answer model command = Some(Solutions([], [])) -> "a SELECT that matches nothing"
                  | MoveInto(from, _) when from <> DefaultGraph -> "a move out of named graphs"
                  | CopyInto(AnyNamed, _) -> "a copy out of every named graph"
                  | AddTriples(Some graph, _)
                  | LoadTurtle(Some graph, _) when not (graphs.Contains graph) -> "a write into a new graph"
                  | Plan case ->
                      match modelPlan (step model command) case.Condition with
                      | Ok _ -> "a plan built"
                      | Error _ -> "a plan refused"
                  | _ -> ""
                  match command with
                  | DeleteWhere _ when step model command = model -> "a DELETE WHERE that matches nothing"
                  | DeleteWhere _ -> "a DELETE WHERE that deletes"
                  | _ -> "" ]
                |> List.filter ((<>) "")

            labels, step model command)
        initial
    |> fst
    |> List.concat

/// Each command label we claim, with the fewest commands of the sample that must carry it.
let private claimedCommands: (string * int) list =
    List.concat
        [ commandKinds |> List.map (fun kind -> kind, 15)
          [ "DELETE DATA naming a triple held only in another graph", 15
            "a SELECT that matches nothing", 15
            "a DELETE WHERE that matches nothing", 15
            "a DELETE WHERE that deletes", 15
            "a move out of named graphs", 4
            "a copy out of every named graph", 4
            "a write into a new graph", 15
            "a plan built", 15
            "a plan refused", 8 ] ]

/// Shrinks as FsCheck does, taking the first smaller value that still fails until none does, and counts the steps taken.
let private shrinkWhile (shrink: 'a -> 'a seq) (fails: 'a -> bool) (value: 'a) : 'a * int =
    let rec go (current: 'a) (steps: int) =
        match shrink current |> Seq.tryFind fails with
        | Some smaller when steps < 10000 -> go smaller (steps + 1)
        | _ -> current, steps

    go value 0

/// The model with a seeded fault, a DELETE DATA that removes its triples from every graph. It is the seeded fault of the Validation Pack stated in the model's terms, so the shrinker can be shown on it without the store.
let private deleteEverywhere (model: Model) (command: Command) : Model =
    match command with
    | DeleteData quads ->
        let triples = quads |> List.map (canonicalQuad >> fun quad -> quad.Triple) |> Set.ofList
        model |> Set.filter (fun quad -> not (triples.Contains quad.Triple))
    | _ -> step model command

/// Whether the faulty model and the model part at some command.
let private parts (scenario: Scenario) : bool =
    let initial = scenario.Initial |> List.map canonicalQuad |> Set.ofList
    let right = scenario.Commands |> List.scan step initial
    let wrong = scenario.Commands |> List.scan deleteEverywhere initial
    right <> wrong

let private written (scenario: Scenario) : int =
    List.length scenario.Initial
    + (scenario.Commands
       |> List.sumBy (function
           | AddTriples(_, triples)
           | LoadTurtle(_, triples)
           | RefusedTurtle(_, triples) -> List.length triples
           | InsertData quads
           | DeleteData quads -> List.length quads
           | Plan case -> List.length case.Placed
           | _ -> 0))

[<Tests>]
let tests =
    testList
        "The store's generators"
        [ testCase "the sample of datasets reaches every size band, graph band, kind of term and awkward form we claim"
          <| fun () ->
              let sample = datasets.Value
              let found = sample |> List.collect Classes.labels |> List.countBy id |> Map.ofList
              Expect.equal (List.length sample) 1030 "The sample's size."
              expectReached claimedDatasets found 1030

          testCase "each kind of term has the share of the sample's objects we claim"
          <| fun () ->
              let terms = datasets.Value |> List.collect (List.map (fun quad -> quad.Triple.Object))
              let total = List.length terms
              let shares = terms |> List.countBy Classes.termKind |> Map.ofList |> Map.map (fun _ count -> 100 * count / total)

              for kind, least in claimedShares do
                  let share = Map.tryFind kind shares |> Option.defaultValue 0
                  Expect.isGreaterThanOrEqual share least (sprintf "%s is %d%% of %d terms, less than %d%%. %A" kind share total least shares)

          testCase "the sample of sequences reaches every kind of command and every case of one we claim"
          <| fun () ->
              let sample = scenarios.Value
              let found = sample |> List.collect commandLabels |> List.countBy id |> Map.ofList
              Expect.equal (List.length sample) 248 "The sample's size."
              expectReached claimedCommands found (sample |> List.sumBy (fun scenario -> List.length scenario.Commands))
              Expect.isGreaterThanOrEqual (sample |> List.filter (fun scenario -> List.isEmpty scenario.Commands) |> List.length) 5 "Sequences of no command."

          testCase "the large tier's datasets write 1,000 to 6,000 quads, and the ordinary tier's at most 600"
          <| fun () ->
              let large = Gen.sampleWithSeed (Rnd 3000UL) largeSize 10 (sizedDataset |> Gen.map (snd >> List.length))
              Expect.isTrue (large |> Array.forall (fun count -> count >= 1000 && count <= 6000)) (sprintf "%A" large)
              let ordinary = Gen.sampleWithSeed (Rnd 3001UL) datasetConfig.endSize 200 (sizedDataset |> Gen.map (snd >> List.length))
              Expect.isTrue (ordinary |> Array.forall (fun count -> count <= 600)) (sprintf "%A" ordinary)
              Expect.isTrue (ordinary |> Array.exists (fun count -> count >= 300)) (sprintf "%A" ordinary)

          testCase "a sample repeated with its seed is the same sample"
          <| fun () -> Expect.equal (Gen.sampleWithSeed (Rnd 7UL) 30 10 scenarioGen) (Gen.sampleWithSeed (Rnd 7UL) 30 10 scenarioGen) "The generators read no other random source."

          testList
              "The shrinkers bring a failure on a large case down to a small one"
              [ testCase "a dataset with a language-tagged literal in a named graph that also holds a blank node shrinks to the two quads that show it"
                <| fun () ->
                    let fails (quads: Quad list) =
                        quads
                        |> List.groupBy (fun quad -> quad.Graph)
                        |> List.exists (fun (graph, found) ->
                            graph.IsSome
                            && found |> List.exists (fun quad -> Classes.termKind quad.Triple.Object = "language-tagged literal")
                            && found |> List.exists (fun quad -> not (List.isEmpty (blanksOf quad.Triple))))

                    match Gen.sampleWithSeed (Rnd 2000UL) largeSize 20 (sizedDataset |> Gen.map snd) |> Seq.tryFind fails with
                    | None -> failtest "No large dataset of the sample shows the fault, so the test shows nothing."
                    | Some found ->
                        let shrunk, steps = shrinkWhile shrinkDataset fails found
                        Expect.isGreaterThanOrEqual (List.length found) 1000 "The dataset shrunk is large."
                        Expect.isTrue (fails shrunk) "The shrunk dataset still fails."
                        Expect.isLessThanOrEqual (List.length shrunk) 2 (sprintf "Shrunk from %d quads to %A in %d steps." (List.length found) shrunk steps)
                        Expect.isLessThanOrEqual steps 100 (sprintf "%d steps." steps)

                testCase "a sequence that shows a DELETE DATA removing from every graph shrinks to one or two commands and three quads at most"
                <| fun () ->
                    match Gen.sampleWithSeed (Rnd 2001UL) largeSize 10 scenarioGen |> Seq.tryFind parts with
                    | None -> failtest "No large sequence of the sample shows the fault, so the test shows nothing."
                    | Some found ->
                        let shrunk, steps = shrinkWhile shrinkScenario parts found
                        Expect.isGreaterThanOrEqual (List.length found.Initial) 1000 "The sequence shrunk starts from a large dataset."
                        Expect.isTrue (parts shrunk) "The shrunk sequence still fails."
                        Expect.isLessThanOrEqual (List.length shrunk.Commands) 2 (sprintf "Shrunk from %d commands to %A in %d steps." (List.length found.Commands) shrunk steps)
                        Expect.isLessThanOrEqual (written shrunk) 3 (sprintf "Shrunk to %A in %d steps." shrunk steps)
                        Expect.isLessThanOrEqual steps 200 (sprintf "%d steps." steps) ] ]
