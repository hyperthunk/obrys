// SPDX-License-Identifier: MPL-2.0
/// Generators of schemes, conditions and candidates, with a shrinker of our own (OB-KDR-005, decision 3). A scheme is a tree, a diamond, flat, or a tree with additions beneath its concepts. Every link between members points from a later concept to an earlier one, and one case in five then has a link back from a member to itself or to a member beneath it, which closes a cycle among the members. Stray links with an end outside the scheme may close a cycle through an outsider, which the plan ignores.
module Obrys.Eligibility.Tests.Generators

open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Eligibility
open Obrys.Eligibility.Tests.Model

/// Shared settings. The ordinary run keeps the case count modest, and a scheduled run may raise it (OB-KDR-005).
let propertyConfig = { FsCheckConfig.defaultConfig with maxTest = 300 }

/// The shape of a generated scheme, kept for labelling.
type Shape =
    | Tree
    | Diamond
    | Flat
    | Additions

let private parents (shape: Shape) (index: int) : Gen<int list> =
    if index = 0 then
        Gen.constant []
    else
        match shape with
        | Flat -> Gen.constant []
        | Tree
        | Additions -> Gen.frequency [ 4, Gen.choose (0, index - 1) |> Gen.map List.singleton; 1, Gen.constant [] ]
        | Diamond ->
            Gen.frequency
                [ 2, Gen.choose (0, index - 1) |> Gen.map List.singleton
                  3, Gen.listOfLength 2 (Gen.choose (0, index - 1)) |> Gen.map List.distinct
                  1, Gen.constant [] ]

let private links (names: string list) (shape: Shape) : Gen<(string * string) list> =
    names
    |> List.mapi (fun index name -> parents shape index |> Gen.map (List.map (fun parent -> name, names[parent])))
    |> Gen.sequenceToList
    |> Gen.map List.concat

/// A scheme of our own concepts, c0 to cn, and for the shape with additions, d0 to dn beneath them, which a deployment adds.
let private scheme: Gen<Shape * string list * (string * string) list> =
    gen {
        let! shape = Gen.elements [ Tree; Diamond; Flat; Additions ]
        let! size = Gen.choose (1, 7)
        let ours = List.init size (sprintf "c%d")
        let! ourLinks = links ours shape

        match shape with
        | Additions ->
            let! added = Gen.choose (1, 3)
            let theirs = List.init added (sprintf "d%d")
            let! beneath = Gen.listOfLength added (Gen.elements ours)
            return shape, ours @ theirs, ourLinks @ List.zip theirs beneath
        | _ -> return shape, ours, ourLinks
    }

let private subset (names: string list) (most: int) : Gen<string list> =
    gen {
        let! count = Gen.choose (0, most)
        let! picked = Gen.listOfLength count (Gen.elements names)
        return List.distinct picked
    }

/// Links of the walked relation with an end outside the scheme: some at random, and some in pairs that lead from one member through a concept outside the scheme to another, which must not connect the two members and may close a cycle through the outsider.
let private stray (members: string list) (outsiders: string list) : Gen<(string * string) list> =
    if List.isEmpty outsiders then
        Gen.constant []
    else
        let named = members @ outsiders
        let touchesOutside (lower: string, upper: string) = List.contains lower outsiders || List.contains upper outsiders

        let single = Gen.zip (Gen.elements named) (Gen.elements named) |> Gen.map (fun link -> [ link ] |> List.filter touchesOutside)

        let through =
            gen {
                let! lower = Gen.elements members
                let! outsider = Gen.elements outsiders
                let! upper = Gen.elements members
                return [ lower, outsider; outsider, upper ]
            }

        gen {
            let! count = Gen.choose (0, 3)
            let! parts = Gen.listOfLength count (Gen.frequency [ 1, single; 1, through ])
            return parts |> List.concat |> List.distinct
        }

/// A case, with the shape its scheme was generated as.
let caseGen: Gen<Shape * Case> =
    gen {
        let! shape, members, schemeLinks = scheme
        let! outsiderCount = Gen.choose (0, 2)
        let outsiders = List.init outsiderCount (sprintf "o%d")
        let named = members @ outsiders
        let! noise = links members Diamond
        let! strayLinks = stray members outsiders
        let! matching = Gen.frequency [ 2, Gen.constant ByEquality; 1, Gen.constant ByMembership; 4, Gen.constant ByHierarchy ]
        let! walked = Gen.elements [ Broader; KindOf ]
        let! required = subset named 2
        let! excluded = subset named 2
        let! fallback = Gen.elements members
        let! candidateCount = Gen.frequency [ 1, Gen.constant 0; 8, Gen.constant 1; 1, Gen.constant 2; 1, Gen.constant 3 ]
        let! candidates = Gen.listOfLength candidateCount (Gen.elements named)
        let! negated = Gen.frequency [ 4, Gen.constant false; 1, Gen.constant true ]
        let! unresolved = Gen.frequency [ 9, Gen.constant false; 1, Gen.constant true ]
        let! cyclic = Gen.frequency [ 4, Gen.constant false; 1, Gen.constant true ]
        let! lower = Gen.elements members

        let acyclic =
            { Members = members
              Outsiders = outsiders
              Links = schemeLinks
              Stray = strayLinks
              Noise = noise |> List.filter (fun link -> not (List.contains link schemeLinks))
              Matching = matching
              Walked = walked
              Required = if List.isEmpty required && List.isEmpty excluded then [ fallback ] else required
              Excluded = excluded
              Candidates = candidates
              Negated = negated
              Unresolved = unresolved }

        if cyclic then
            // A link from a concept at or above the member back down to it, so the member and each concept on the way lie on a cycle.
            let! upper = Gen.elements (Set.toList (up acyclic lower))
            return shape, { acyclic with Links = acyclic.Links @ [ upper, lower ] }
        else
            return shape, acyclic
    }

let private without (index: int) (items: 'a list) : 'a list =
    items |> List.indexed |> List.filter (fun (at, _) -> at <> index) |> List.map snd

/// Removes one concept from everything that names it. A condition left with no concept keeps the one it had, so it stays one the plan builds.
let private removeConcept (case: Case) (name: string) : Case option =
    let keep (items: string list) = items |> List.filter ((<>) name)
    let keepLinks (items: (string * string) list) = items |> List.filter (fun (lower, upper) -> lower <> name && upper <> name)
    let required, excluded = keep case.Required, keep case.Excluded

    if List.isEmpty required && List.isEmpty excluded then
        None
    elif List.isEmpty case.Members |> not && keep case.Members |> List.isEmpty then
        None
    else
        Some
            { case with
                Members = keep case.Members
                Outsiders = keep case.Outsiders
                Links = keepLinks case.Links
                Stray = keepLinks case.Stray
                Noise = keepLinks case.Noise
                Required = required
                Excluded = excluded
                Candidates = keep case.Candidates }

/// The shrinker removes candidates first, then concepts, then links, stray links and noise, so a failure is reported as a short case.
let shrinkCase (case: Case) : Case seq =
    seq {
        for index in 0 .. case.Candidates.Length - 1 do
            yield { case with Candidates = without index case.Candidates }

        for name in case.Outsiders @ List.rev case.Members do
            match removeConcept case name with
            | Some smaller -> yield smaller
            | None -> ()

        for index in 0 .. case.Links.Length - 1 do
            yield { case with Links = without index case.Links }

        for index in 0 .. case.Stray.Length - 1 do
            yield { case with Stray = without index case.Stray }

        for index in 0 .. case.Noise.Length - 1 do
            yield { case with Noise = without index case.Noise }

        if case.Negated then
            yield { case with Negated = false }

        if case.Unresolved then
            yield { case with Unresolved = false }
    }

/// Cases, shrunk by our own shrinker. The shape is dropped once a case is made, and kept in its label.
let caseArb: Arbitrary<Case> = Arb.fromGenShrink (caseGen |> Gen.map snd, shrinkCase)

/// Cases with the shape they were generated as, for a property that labels its cases by shape.
let shapedCaseArb: Arbitrary<Shape * Case> =
    Arb.fromGenShrink (caseGen, fun (shape, case) -> shrinkCase case |> Seq.map (fun smaller -> shape, smaller))

/// A case, a permutation of its graph's facts with some of them repeated, and a permutation of its candidates.
let permutedArb: Arbitrary<Case * Fact list * string list> =
    Arb.fromGen (
        gen {
            let! _, case = caseGen
            let facts = graphOf case
            let! repeated = Gen.subListOf facts
            let! shuffled = Gen.shuffle (facts @ List.ofSeq repeated)
            let! candidates = Gen.shuffle case.Candidates
            return case, List.ofArray shuffled, List.ofArray candidates
        }
    )
