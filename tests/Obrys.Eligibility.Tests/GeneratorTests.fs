// SPDX-License-Identifier: MPL-2.0
/// The generators make the domain we claim, and the shrinker brings a large failing case down to a small one. These tests are what stops the generators quietly narrowing again. Each samples with a seed of its own, so its verdict does not change from run to run.
module Obrys.Eligibility.Tests.GeneratorTests

open Expecto
open FsCheck
open FsCheck.FSharp
open Microsoft.FSharp.Reflection
open Obrys.Eligibility
open Obrys.Eligibility.Tests.Model
open Obrys.Eligibility.Tests.Generators

/// The cases the two tiers draw, sampled as they run, 60 at each size from 1 to 40 and 200 at the large tier's size, each size with its own seed.
let sample () : Case list =
    [ for size in 1..40 do
          yield! Gen.sampleWithSeed (Rnd(uint64 size)) size 60 caseGen

      yield! Gen.sampleWithSeed (Rnd 1000UL) largeSize 200 caseGen ]

let private caseName (value: obj) : string =
    let found, _ = FSharpValue.GetUnionFields(value, value.GetType())
    found.Name

/// The labels of a case: its classes, how its contract resolved, each refusal that applies, or the decision for its own candidates and for each concept it names alone.
let labels (case: Case) : string list =
    let analysis = analyse case

    let resolution =
        match analysis.State with
        | Ok(Resolved Theirs) -> [ "resolved to their scheme" ]
        | Ok(Resolved Ours) when not (List.isEmpty case.Resolution.Bindings) -> [ "resolved by a binding or the fallback" ]
        | Ok Unresolved -> [ "unresolved" ]
        | _ -> []

    let outcomes =
        match refusalsOf analysis with
        | [] ->
            case.Candidates :: (case.Required @ case.Excluded @ case.Outsiders @ case.Members |> List.distinct |> List.truncate 12 |> List.map List.singleton)
            |> List.map (fun values ->
                match decideWith analysis values with
                | P -> "Permitted"
                | D -> "Denied"
                | U reason -> "Undetermined " + caseName reason)
        | refused -> refused |> List.map (fun refusal -> "refusal " + caseName refusal)

    Classes.labels case @ resolution @ outcomes |> List.distinct

/// How many cases of the sample carry each label.
let distribution (cases: Case list) : Map<string, int> =
    cases |> List.collect labels |> List.countBy id |> Map.ofList

/// Each label we claim the generators reach, with the fewest cases of 2,600 that must carry it.
let private claimed: (string * int) list =
    List.concat
        [ Classes.sizeBands |> List.map (fun band -> band, 40)
          Classes.structures |> List.map (fun shape -> shape, 40)
          Classes.depthBands |> List.map (fun band -> band, 10)
          [ "a route through outsiders", 40
            "stray links", 200
            "several linked components", 100
            "noise", 200
            "negated", 200
            "bindings", 200
            "resolved to their scheme", 40
            "resolved by a binding or the fallback", 40
            "unresolved", 40
            "Permitted", 200
            "Denied", 200 ]
          [ "ExactMatch"; "SetMembership"; "HierarchicalMatch" ] |> List.map (fun strategy -> "strategy " + strategy, 200)
          [ "MissingCandidate"; "SeveralCandidates"; "OutsideScheme"; "AboveExclusion"; "NoHierarchy"; "NoApplicableBinding" ]
          |> List.map (fun reason -> "Undetermined " + reason, 20)
          [ "NoMatchStrategy"; "UnsupportedStrategy"; "UnsupportedWildcard"; "NoConcepts"; "SeveralValues"; "UnreadableValue"; "UnknownRelation"; "NoContract"; "NoScheme"; "ConflictingBindings"; "Cycle" ]
          |> List.map (fun refusal -> "refusal " + refusal, 3) ]

/// Shrinks as FsCheck does, taking the first smaller case that still fails until none does, and counts the steps taken.
let shrinkWhile (fails: Case -> bool) (case: Case) : Case * int =
    let rec go (current: Case) (steps: int) =
        match shrinkCase current |> Seq.tryFind fails with
        | Some smaller when steps < 10000 -> go smaller (steps + 1)
        | _ -> current, steps

    go case 0

/// What lies above a concept by a walk that stops once it has reached 64 concepts, the start included, taking the next concepts in sorted order as the evaluator's walk does. It is the seeded fault "the walk stops after 64 concepts" stated in the model's terms.
let private stoppedAbove (links: (string * string) list) : string -> Set<string> =
    let parents = links |> List.groupBy fst |> Map.ofList |> Map.map (fun _ found -> found |> List.map snd |> List.distinct |> List.sortBy concept)

    fun start ->
        let rec walk (reached: Set<string>) (pending: string list) =
            match pending with
            | [] -> reached
            | current :: rest ->
                let fresh = Map.tryFind current parents |> Option.defaultValue [] |> List.filter (reached.Contains >> not)
                let taken = fresh |> List.truncate (64 - reached.Count)
                walk (Set.union reached (Set.ofList taken)) (rest @ taken)

        walk (Set.singleton start) [ start ]

/// Whether the case decides some question it is asked otherwise when the walk stops after 64 concepts.
let walkStopsAfter64 (case: Case) : bool =
    let analysis = analyse case

    Option.isNone (refusalOf analysis)
    && (let stopped = { analysis with Above = stoppedAbove analysis.Within }
        questions case |> List.exists (fun values -> decideWith analysis values <> decideWith stopped values))

/// What lies above a concept by a walk that follows at most 40 links from its start, the seeded fault "the walk stops after 40 links" stated in the model's terms.
let private within40Links (links: (string * string) list) : string -> Set<string> =
    let parents = links |> List.groupBy fst |> Map.ofList |> Map.map (fun _ found -> found |> List.map snd)

    fun start ->
        let rec walk (left: int) (frontier: string list) (reached: Set<string>) =
            if left = 0 || List.isEmpty frontier then
                reached
            else
                let next = frontier |> List.collect (fun current -> Map.tryFind current parents |> Option.defaultValue []) |> List.filter (reached.Contains >> not) |> List.distinct
                walk (left - 1) next (Set.union reached (Set.ofList next))

        walk 40 [ start ] (Set.singleton start)

/// Whether the case decides its own candidates otherwise when the walk stops after 40 links. Only the case's candidates are asked, so the failure rests on the chain from the candidate to the concept the condition names, and a shorter part of the chain does not show it.
let candidateWalkStopsAfter40Links (case: Case) : bool =
    let analysis = analyse case

    Option.isNone (refusalOf analysis)
    && decideWith analysis case.Candidates <> decideWith { analysis with Above = within40Links analysis.Within } case.Candidates

/// A case the plan builds under hierarchical match over our scheme, with a chain of new members of this many links from the candidate, the chain's lowest member, up to a required member of the scheme. The condition names no other member of the chain.
let chained (length: int) : Gen<Case> =
    gen {
        let! case = caseWhere { building with Matchings = [ ByHierarchy ]; Resolutions = [ Plain ]; RequiredMember = true }
        let! top = case.Required |> List.filter (fun name -> List.contains name case.Members) |> Gen.elements
        let chain = List.init length (sprintf "k%d")

        return
            { case with
                Members = case.Members @ chain
                Links = case.Links @ List.pairwise (chain @ [ top ])
                Candidates = [ "k0" ] }
    }

/// The first case of a fixed sample with a chain of this length at the ordinary tier's largest size for which the fault shows.
let private chainFailing (length: int) : Case option =
    Gen.sampleWithSeed (Rnd(1UL + uint64 length)) propertyConfig.endSize 30 (chained length) |> Seq.tryFind candidateWalkStopsAfter40Links

/// A large case of the sample at the large tier's size for which the fault shows.
let private largeFailing (fails: Case -> bool) : Case option =
    Gen.sampleWithSeed (Rnd 2000UL) largeSize 60 caseGen |> Seq.tryFind fails

/// Shrinks a large case that shows a fault, and bounds the concepts left by what the smallest case that shows it needs, with the concept the condition names, since the shrinker keeps a condition's last concept and does not shorten a route through outsiders.
let private shrinks (name: string) (fails: Case -> bool) (most: int) : Test =
    testCase name
    <| fun () ->
        match largeFailing fails with
        | None -> failtest "No large case of the sample shows the fault, so the test shows nothing."
        | Some found ->
            let shrunk, steps = shrinkWhile fails found
            Expect.isGreaterThanOrEqual (List.length found.Members) 500 "The case shrunk is large."
            Expect.isTrue (fails shrunk) "The shrunk case still fails."
            Expect.isLessThanOrEqual (List.length shrunk.Members + List.length shrunk.Outsiders) most (sprintf "Shrunk to %A in %d steps." shrunk steps)
            Expect.isLessThanOrEqual steps 600 (sprintf "%d steps." steps)

[<Tests>]
let tests =
    testList
        "The generators"
        [ testCase "the sample of the two tiers reaches every size band, structure, depth band, strategy, decision, reason for Undetermined and refusal we claim"
          <| fun () ->
              let cases = sample ()
              let found = distribution cases
              let table = found |> Map.toList |> List.map (fun (label, count) -> sprintf "%s: %d" label count) |> String.concat "\n"
              Expect.equal (List.length cases) 2600 "The sample's size."

              for label, least in claimed do
                  let count = Map.tryFind label found |> Option.defaultValue 0
                  Expect.isGreaterThanOrEqual count least (sprintf "%s reached %d times of 2,600, fewer than %d.\n%s" label count least table)

          testCase "the large tier's members lie between 500 and 1,000, and the ordinary tier's at most 400"
          <| fun () ->
              let large = Gen.sampleWithSeed (Rnd 3000UL) largeSize 100 caseGen |> Array.map (fun case -> List.length case.Members)
              Expect.isTrue (large |> Array.forall (fun count -> count >= 500 && count <= 1000)) (sprintf "%A" large)
              let ordinary = Gen.sampleWithSeed (Rnd 3001UL) propertyConfig.endSize 200 caseGen |> Array.map (fun case -> List.length case.Members)
              Expect.isTrue (ordinary |> Array.forall (fun count -> count <= 400)) (sprintf "%A" ordinary)

          testCase "a sample repeated with its seed is the same sample"
          <| fun () -> Expect.equal (Gen.sampleWithSeed (Rnd 7UL) 30 20 caseGen) (Gen.sampleWithSeed (Rnd 7UL) 30 20 caseGen) "The generators read no other random source."

          testList
              "The shrinker brings a failure on a large case down to a small one"
              [ shrinks "a cycle among our members" (fun case -> not (List.isEmpty (cyclicComponents (Classes.ours case)))) 4
                shrinks "a route from a member through outsiders to a member" Classes.strayRoute 6
                shrinks
                    "a required concept strictly above an exclusion"
                    (fun case ->
                        let analysis = analyse case
                        Option.isNone (refusalOf analysis) && case.Required |> List.exists (fun required -> decideWith analysis [ required ] = U AboveExclusion))
                    3
                shrinks
                    "a Permitted candidate under hierarchical match over a scheme of at least three links"
                    (fun case ->
                        let analysis = analyse case
                        Option.isNone (refusalOf analysis) && case.Matching = ByHierarchy && List.length analysis.Within >= 3 && decideWith analysis case.Candidates = P)
                    8

                // TD-12. A fault that needs more than 64 concepts above a candidate. The case found has 560 members and 151 outsiders, and shrinks to 65 concepts in 124 steps.
                testCase "the walk stops after 64 concepts, shrunk to the 65 or 66 concepts that show it"
                <| fun () ->
                    match largeFailing walkStopsAfter64 with
                    | None -> failtest "No large case of the sample shows the fault, so the test shows nothing."
                    | Some found ->
                        let shrunk, steps = shrinkWhile walkStopsAfter64 found
                        let concepts = List.length shrunk.Members + List.length shrunk.Outsiders
                        Expect.isGreaterThanOrEqual (List.length found.Members) 500 "The case shrunk is large."
                        Expect.isTrue (walkStopsAfter64 shrunk) "The shrunk case still fails."
                        Expect.isTrue (concepts = 65 || concepts = 66) (sprintf "Shrunk to %d concepts in %d steps, %A." concepts steps shrunk)
                        Expect.isLessThanOrEqual steps 200 (sprintf "%d steps." steps)

                // TD-12. A fault seen on the candidate alone at the end of a long chain, which the shrinker can shorten only by contracting it. Without the contraction the chain of 300 links stays whole, 301 concepts.
                testCase "the walk stops after 40 links, a chain of 50, 300 or 2,000 links contracted to the 42 concepts that show it"
                <| fun () ->
                    for length in [ 50; 300; 2000 ] do
                        match chainFailing length with
                        | None -> failtestf "No case of the sample with a chain of %d links shows the fault, so the test shows nothing." length
                        | Some found ->
                            let shrunk, steps = shrinkWhile candidateWalkStopsAfter40Links found
                            let concepts = List.length shrunk.Members + List.length shrunk.Outsiders
                            Expect.isTrue (candidateWalkStopsAfter40Links shrunk) "The shrunk case still fails."
                            Expect.equal concepts 42 (sprintf "A chain of %d links shrunk to %d concepts in %d steps, %A." length concepts steps shrunk)
                            Expect.isLessThanOrEqual steps 30 (sprintf "%d steps." steps)

                    match chainFailing 300 with
                    | None -> failtest "No case of the sample with a chain of 300 links shows the fault."
                    | Some found ->
                        let rec without (current: Case) =
                            match shrinkCaseWith false current |> Seq.tryFind candidateWalkStopsAfter40Links with
                            | Some smaller -> without smaller
                            | None -> current

                        let shrunk = without found
                        Expect.isGreaterThan (List.length shrunk.Members + List.length shrunk.Outsiders) 300 "Without the contraction the chain keeps its length." ] ]
