// SPDX-License-Identifier: MPL-2.0
/// The plan's own collections, `TermSet` and `TermMap`, against F#'s `Set` and `Map` as their model for every operation they offer, with the equality of their keys shown to be the one `Set` and `Map` used, their equality and hash shown to follow content whatever the order of the input and its repeats, and readers on many threads at once. Each is a property over terms drawn from small pools of strings that differ only in case, normalisation, a null character or a lone surrogate, so equal and nearly equal terms are common.
module Obrys.Eligibility.Tests.TermCollectionTests

open System
open System.Threading
open System.Threading.Tasks
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Eligibility
open Obrys.Eligibility.Tests.Model
open Obrys.Eligibility.Tests.Generators

/// Strings an ordinal equality tells apart and a cultural or normalising one might not.
let private awkward =
    [ ""
      "a"
      "A"
      "ss"
      "ß"
      "é"
      "é"
      "i"
      "I"
      "İ"
      "ı"
      "\u0000"
      "a\u0000"
      "😀"
      "\ud83d"
      "en"
      "EN"
      "en-GB"
      "en-gb"
      "https://example.org/c/1"
      "https://example.org/C/1"
      "https://example.org/c/1/" ]

let private text: Gen<string> =
    Gen.frequency [ 3, Gen.elements awkward; 2, Gen.choose (0, 40) |> Gen.map (fun n -> "https://example.org/c/" + string n) ]

let private termGen: Gen<Term> =
    Gen.frequency
        [ 3, Gen.map Iri text
          2,
          gen {
              let! lexical = text
              let! language = Gen.optionOf text
              let! datatype = Gen.optionOf text
              return Literal(lexical, language, datatype)
          }
          1, Gen.map Blank text ]

/// A string made anew, so that an equal term never shares an instance with the one it should equal.
let private fresh (value: string) : string = String(value.AsSpan())

let private copy (term: Term) : Term =
    match term with
    | Iri value -> Iri(fresh value)
    | Literal(lexical, language, datatype) -> Literal(fresh lexical, Option.map fresh language, Option.map fresh datatype)
    | Blank value -> Blank(fresh value)

let private without (index: int) (items: 'a list) : 'a list = items |> List.indexed |> List.filter (fun (at, _) -> at <> index) |> List.map snd

/// Every list one item shorter, the first removed first.
let private shrinkList (items: 'a list) : 'a list seq = Seq.init (List.length items) (fun index -> without index items)

/// Shrinks a pair of lists by one item of either, so a failure is reported with the fewest items that show it.
let private shrinkPair (one: 'a list, two: 'a list) : ('a list * 'a list) seq =
    Seq.append (shrinkList one |> Seq.map (fun smaller -> smaller, two)) (shrinkList two |> Seq.map (fun smaller -> one, smaller))

/// Two lists that are often related: independent, the first's items reordered with repeats and every term made anew, one item fewer, one more, or one item changed, which for a map keeps its key and changes its value.
let private relatedGen (items: Gen<'a list>) (item: Gen<'a>) (changed: 'a -> Gen<'a>) (renew: 'a -> 'a) : Gen<'a list * 'a list> =
    gen {
        let! first = items
        let! how = Gen.choose (0, 4)

        match how with
        | 0 ->
            let! second = items
            return first, second
        | 1 ->
            let! repeated = Gen.subListOf first
            let! order = Gen.shuffle (first @ List.ofSeq repeated)
            return first, order |> Array.map renew |> List.ofArray
        | 2 when not (List.isEmpty first) ->
            let! dropped = Gen.choose (0, List.length first - 1)
            return first, without dropped first |> List.map renew
        | 3 when not (List.isEmpty first) ->
            let! at = Gen.choose (0, List.length first - 1)
            let! replacement = changed (List.item at first)
            return first, first |> List.mapi (fun index found -> if index = at then replacement else found) |> List.map renew
        | _ ->
            let! added = item
            return first, (added :: first) |> List.map renew
    }

let private pairArb (items: Gen<'a list>) (item: Gen<'a>) (changed: 'a -> Gen<'a>) (renew: 'a -> 'a) : Arbitrary<'a list * 'a list> =
    Arb.fromGenShrink (relatedGen items item changed renew, shrinkPair)

/// A pair of terms, unrelated or one a copy of the other.
let private keyPairArb: Arbitrary<Term * Term> =
    let shrink (one: Term, two: Term) = if one = two then Seq.empty else Seq.singleton (one, copy one)
    Arb.fromGenShrink (Gen.frequency [ 2, Gen.zip termGen termGen; 1, termGen |> Gen.map (fun term -> term, copy term) ], shrink)

let private termsGen: Gen<Term list> = Gen.listOf termGen

/// A value of the plan's links, a short list from a small pool, so equal values under distinct keys are common.
let private valueGen: Gen<Term list> = Gen.listOf (Gen.elements [ Iri "https://example.org/c/1"; Iri "https://example.org/c/2"; Blank "b" ]) |> Gen.resize 3

let private entryGen: Gen<Term * Term list> = Gen.zip termGen valueGen

/// An entry with the same key and a value drawn again.
let private revalued (key: Term, _: Term list) : Gen<Term * Term list> = valueGen |> Gen.map (fun value -> key, value)

let private renewEntry (key: Term, value: Term list) : Term * Term list = copy key, List.map copy value

/// A list of entries and one with the same entries in another order and some of them repeated whole, each made anew, so every key keeps its value whichever repeat is last.
let private sameEntriesArb: Arbitrary<(Term * Term list) list * (Term * Term list) list> =
    let shrink (entries: (Term * Term list) list, _: (Term * Term list) list) = shrinkList entries |> Seq.map (fun smaller -> smaller, smaller |> List.rev |> List.map renewEntry)

    Arb.fromGenShrink (
        gen {
            let! entries = Gen.listOf entryGen |> Gen.map (fun found -> found |> Map.ofList |> Map.toList)
            let! repeated = Gen.subListOf entries
            let! order = Gen.shuffle (entries @ List.ofSeq repeated)
            return entries, order |> Array.map renewEntry |> List.ofArray
        },
        shrink
    )

/// Whether two orders agree in sign.
let private sameOrder (one: int) (two: int) : bool = sign one = sign two

/// What every read of a set gives for the probes, as `Set` would answer.
let private setAgrees (terms: Term list) (probes: Term list) : Property =
    let built = TermSet.ofSeq terms
    let model = Set.ofList terms
    let wrong = probes |> List.filter (fun probe -> TermSet.contains probe built <> model.Contains probe)

    (List.isEmpty wrong |> Prop.label (sprintf "contains disagrees for %A" wrong))
    .&. (TermSet.count built = model.Count |> Prop.label (sprintf "count %d where the model has %d" (TermSet.count built) model.Count))

let private mapAgrees (entries: (Term * Term list) list) (probes: Term list) : Property =
    let built = TermMap.ofSeq entries
    let model = Map.ofList entries
    let wrong = probes |> List.filter (fun probe -> ValueOption.toOption (TermMap.tryFind probe built) <> Map.tryFind probe model)

    (List.isEmpty wrong |> Prop.label (sprintf "tryFind disagrees for %A" wrong))
    .&. (TermMap.count built = model.Count |> Prop.label (sprintf "count %d where the model has %d" (TermMap.count built) model.Count))

/// Equality, hash and order of two collections against those of their models.
let private likeModel (built: 'c * 'c) (model: 'm * 'm) : Property =
    let one, two = built
    let modelOne, modelTwo = model
    let equal = one = two

    (equal = (modelOne = modelTwo) |> Prop.label (sprintf "equality %b where the model gives %b" equal (modelOne = modelTwo)))
    .&. ((not equal || hash one = hash two) |> Prop.label "equal collections with unequal hashes")
    .&. (sameOrder (compare one two) (compare modelOne modelTwo) |> Prop.label (sprintf "order %d where the model gives %d" (compare one two) (compare modelOne modelTwo)))
    .&. ((compare one two = 0) = equal |> Prop.label "an order of zero where the collections are unequal, or the reverse")
    |> Prop.classify equal "equal"

[<Tests>]
let tests =
    testList
        "The plan's term collections"
        [ testPropertyWithConfig propertyConfig "the key equality is F#'s equality of terms, and both are a comparison of zero, the equality Set and Map used, with equal hashes for equal terms"
          <| Prop.forAll keyPairArb (fun (one, two) ->
              let byOrder = compare one two = 0
              let byEquality = one = two
              let byKey = TermKey.comparer.Equals(one, two)
              let hashes = TermKey.comparer.GetHashCode one = TermKey.comparer.GetHashCode two

              (byOrder = byEquality && byEquality = byKey && (not byKey || hashes))
              |> Prop.label (sprintf "compare %b, = %b, the key %b, hashes equal %b" byOrder byEquality byKey hashes)
              |> Prop.classify byKey "equal")

          testPropertyWithConfig propertyConfig "a set answers contains and count as Set does, for its own terms made anew and for others"
          <| Prop.forAll (pairArb termsGen termGen (fun _ -> termGen) copy) (fun (terms, probes) -> setAgrees terms (probes @ List.map copy terms))

          testPropertyWithConfig propertyConfig "two sets are equal, hash and order as their Sets do"
          <| Prop.forAll (pairArb termsGen termGen (fun _ -> termGen) copy) (fun (one, two) -> likeModel (TermSet.ofSeq one, TermSet.ofSeq two) (Set.ofList one, Set.ofList two))

          testPropertyWithConfig propertyConfig "a set of the same terms in any order, with repeats and every term made anew, is equal with the same hash, and so is a repeat of the build"
          <| Prop.forAll (pairArb termsGen termGen (fun _ -> termGen) copy) (fun (terms, _) ->
              let built = TermSet.ofSeq terms
              let reordered = TermSet.ofSeq (List.rev terms @ terms |> List.map copy)
              let again = TermSet.ofSeq terms

              ((built = reordered && hash built = hash reordered) |> Prop.label "reordered")
              .&. ((built = again && hash built = hash again) |> Prop.label "repeated"))

          testPropertyWithConfig propertyConfig "a map answers tryFind and count as Map does, the last value winning for a repeated key"
          <| Prop.forAll (pairArb (Gen.listOf entryGen) entryGen revalued renewEntry) (fun (entries, others) -> mapAgrees entries ((entries @ others) |> List.map (fst >> copy)))

          testPropertyWithConfig propertyConfig "two maps are equal, hash and order as their Maps do"
          <| Prop.forAll (pairArb (Gen.listOf entryGen) entryGen revalued renewEntry) (fun (one, two) -> likeModel (TermMap.ofSeq one, TermMap.ofSeq two) (Map.ofList one, Map.ofList two))

          testPropertyWithConfig propertyConfig "a map of the same entries in any order, with repeats and every term made anew, is equal with the same hash, and so is a repeat of the build"
          <| Prop.forAll sameEntriesArb (fun (entries, reordered) ->
              let built = TermMap.ofSeq entries
              let other = TermMap.ofSeq reordered
              let again = TermMap.ofSeq entries

              ((built = other && hash built = hash other) |> Prop.label "reordered")
              .&. ((built = again && hash built = hash again) |> Prop.label "repeated"))

          testPropertyWithConfig { propertyConfig with maxTest = 20 * scale } "readers on many threads at once each get the model's answers"
          <| Prop.forAll (pairArb (Gen.listOf entryGen |> Gen.resize 400) entryGen revalued renewEntry) (fun (entries, others) ->
              let keys = entries |> List.map fst
              let set = TermSet.ofSeq keys
              let map = TermMap.ofSeq entries
              let probes = (entries @ others) |> List.map (fst >> copy) |> Array.ofList
              let expected = probes |> Array.map (fun probe -> List.contains probe keys, Map.tryFind probe (Map.ofList entries))
              let readers = 8
              // Every reader waits at the barrier, so the reads overlap rather than run one after another.
              use start = new Barrier(readers)

              let read () =
                  start.SignalAndWait()
                  [| for _ in 1..20 -> probes |> Array.map (fun probe -> TermSet.contains probe set, ValueOption.toOption (TermMap.tryFind probe map)) |]

              let answers = [| for _ in 1..readers -> Task.Factory.StartNew(read, TaskCreationOptions.LongRunning) |] |> Array.map (fun task -> task.Result)
              answers |> Array.forall (Array.forall ((=) expected)) |> Prop.label "a reader got an answer the model does not give")

          testTiers "a plan built from the facts in another order, with repeats, equals the plan from the case, with the same hash and an order of zero" permutedArb (fun (case, permuted, _) ->
              let first = Evaluation.plan (reader (graphOf case)) (contextOf case) condition
              let other = Evaluation.plan (reader permuted) (contextOf case) condition
              (first = other && hash first = hash other && compare first other = 0) |> classified case) ]
