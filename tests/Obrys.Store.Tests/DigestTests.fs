// SPDX-License-Identifier: MPL-2.0
/// The publish's check of staged content made cheaper without changing its result (OB-KDR-008, answer 59). The laws are that the order-independent sum in four 64-bit words gives, for every digest text and every value, the text the sum as one number gave, carries across each word boundary and the modulus included, so a staged graph recorded before the change still publishes. And that an acceptance of IRIs that remembers each distinct IRI for one check gives what `acceptIri` gives for every occurrence, remembers no more than its limit, and shares nothing with another check.
module Obrys.Store.Tests.DigestTests

open System
open System.Globalization
open System.Numerics
open System.Security.Cryptography
open System.Text
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store.Canonical
open Obrys.Store.Imports
open Obrys.Store.Terms
open Obrys.Store.Tests.Generators
open Obrys.Store.Tests.Datasets

// ---------------------------------------------------------------------------------------------- the model, the sum as one number

/// The sum as one number, as the store made it before the sum in four words: a `BigInteger` modulo 2^256, read from and written to the digest's text. Kept here as the model the store's sum is held to.
module private OneNumber =
    let modulus: BigInteger = BigInteger.Pow(BigInteger 2, 256)

    let ofHex (hex: string) : BigInteger = BigInteger.Parse("0" + hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)

    let toHex (value: BigInteger) : string =
        let text = value.ToString("x", CultureInfo.InvariantCulture).TrimStart('0')
        text.PadLeft(64, '0')

    let addHashes (digest: string) (hashes: byte array seq) : string =
        hashes |> Seq.fold (fun (sum: BigInteger) hash -> (sum + BigInteger(ReadOnlySpan<byte>(hash), true, true)) % modulus) (ofHex digest) |> toHex

let private hashOf (quad: LogQuad) : byte array = SHA256.HashData(Encoding.UTF8.GetBytes(line quad))

// ---------------------------------------------------------------------------------------------- generators

/// A 64-bit word drawn mostly from the values that make a carry or stop one, so carries cross every word boundary often.
let private edgeWord: Gen<uint64> =
    Gen.frequency
        [ 3, Gen.constant UInt64.MaxValue
          2, Gen.constant (UInt64.MaxValue - 1UL)
          2, Gen.constant 0UL
          2, Gen.constant 1UL
          1, Gen.constant (1UL <<< 63)
          2, Gen.choose64 (Int64.MinValue, Int64.MaxValue) |> Gen.map uint64 ]

/// A 32-byte value, big-endian, as SHA-256 gives one, made of four words.
let private value: Gen<byte array> =
    Gen.listOfLength 4 edgeWord
    |> Gen.map (fun words ->
        let bytes = Array.zeroCreate<byte> 32

        words |> List.iteri (fun index word -> Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(Span<byte>(bytes, index * 8, 8), word))

        bytes)

let private hexOf (bytes: byte array) : string = Convert.ToHexStringLower bytes

/// A digest's text as the store writes one, 64 lower-case hex digits, or the zero digest.
let private digestText: Gen<string> = Gen.frequency [ 1, Gen.constant emptyDigest; 4, value |> Gen.map hexOf ]

/// A start and the values added to it.
type private Sums = { Start: string; Values: byte array list }

/// Drops one value at a time, then makes the start the zero digest, so a failure is reported as a short sum.
let private shrinkSums (sums: Sums) : Sums seq =
    seq {
        for index in 0 .. sums.Values.Length - 1 do
            yield { sums with Values = sums.Values |> List.removeAt index }

        if sums.Start <> emptyDigest then
            yield { sums with Start = emptyDigest }
    }

let private sumsArb: Arbitrary<Sums> =
    let generate =
        gen {
            let! start = digestText
            let! values = Gen.sized (fun size -> Gen.choose (0, max 1 size) |> Gen.bind (fun count -> Gen.listOfLength count value))
            return { Start = start; Values = values }
        }

    Arb.fromGenShrink (generate, shrinkSums)

/// IRIs drawn from a small pool, so each recurs, made of the empty text, candidates for the acceptance and their variants that share a long prefix with an accepted IRI and are refused: a forbidden character, a dot segment, an upper-case scheme or host, a percent-encoding.
let private iriPool: string list =
    let candidates = Gen.sampleWithSeed (Rnd 20261208UL) 10 60 Log.iriCandidate |> List.ofArray

    let variants =
        [ for base' in [ "https://example.org/obrys/a"; "https://example.org/obrys/abcdefghijklmnopqrstuvwxyz" ] do
              yield base'
              yield base' + "/b"
              yield base' + " b"
              yield base' + "<"
              yield base' + "/../b"
              yield base' + "/./b"
              yield base' + "%7e"
              yield base'.ToUpperInvariant()
              yield "HTTPS" + base'.Substring 5
              yield base' + "é" ]

    List.distinct ("" :: candidates @ variants)

let private irisArb: Arbitrary<string list> =
    let shrinkIris (iris: string list) = seq { for index in 0 .. iris.Length - 1 -> iris |> List.removeAt index }
    Arb.fromGenShrink (Gen.sized (fun size -> Gen.choose (0, 2 * max 1 size) |> Gen.bind (fun count -> Gen.listOfLength count (Gen.elements iriPool))), shrinkIris)

let private distinctAccepted (iris: string list) : int = iris |> List.distinct |> List.filter (fun iri -> Result.isOk (acceptIri iri)) |> List.length

// ---------------------------------------------------------------------------------------------- the tests

[<Tests>]
let tests =
    testList
        "The publish's check of staged content"
        [ testPropertyWithConfig propertyConfig "the sum in four words gives the text the sum as one number gave, for any start and values" (Prop.forAll sumsArb (fun sums ->
              let found = addHashes sums.Start sums.Values
              let expected = OneNumber.addHashes sums.Start sums.Values
              (found = expected) |> Prop.label (sprintf "four words %s, one number %s" found expected)))

          testCase "the carries across each word boundary and the modulus, by example"
          <| fun () ->
              let word (n: int) (value: uint64) =
                  let bytes = Array.zeroCreate<byte> 32
                  Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(Span<byte>(bytes, (3 - n) * 8, 8), value)
                  bytes

              let one = word 0 1UL
              let all = Array.create 32 0xFFuy

              let cases =
                  [ "a carry out of the lowest word", [ word 0 UInt64.MaxValue; one ], "0000000000000000000000000000000000000000000000010000000000000000"
                    "a carry out of the second word", [ word 1 UInt64.MaxValue; word 1 1UL ], "0000000000000000000000000000000100000000000000000000000000000000"
                    "a carry out of the third word", [ word 2 UInt64.MaxValue; word 2 1UL ], "0000000000000001000000000000000000000000000000000000000000000000"
                    "a carry through every word to the modulus", [ all; one ], emptyDigest
                    "a carry into a word that the carry fills", [ Array.append (Array.create 16 0uy) (Array.create 16 0xFFuy); one ], "0000000000000000000000000000000100000000000000000000000000000000"
                    "a word whose two values make the largest word, then a carry in", [ Array.map2 (|||) (word 1 (UInt64.MaxValue - 1UL)) (word 0 UInt64.MaxValue); Array.map2 (|||) (word 1 1UL) (word 0 1UL) ], "0000000000000000000000000000000100000000000000000000000000000000"
                    "the largest value twice", [ all; all ], "fffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffe" ]

              for name, values, expected in cases do
                  Expect.equal (OneNumber.addHashes emptyDigest values) expected (sprintf "The model, %s." name)
                  Expect.equal (addHashes emptyDigest values) expected (sprintf "The sum in four words, %s." name)

          testTiers "the digest of a dataset's quads is the one the sum as one number gave, and does not depend on their order" datasetArb (fun quads ->
              let accepted = quads |> List.choose (fun quad -> acceptQuad quad |> Result.toOption)
              let expected = OneNumber.addHashes emptyDigest (accepted |> List.map hashOf)
              let reversed = List.rev accepted
              let split = List.length accepted / 2
              let inParts = addToDigest (addToDigest emptyDigest (List.skip split reversed)) (List.take split reversed)
              addToDigest emptyDigest accepted = expected && addToDigest emptyDigest reversed = expected && inParts = expected && addToDigest emptyDigest accepted = expected)

          testCase "a digest's text in each form the sum as one number read gives the same sum, and a text it could not read is a fault"
          <| fun () ->
              let hash = SHA256.HashData(Encoding.UTF8.GetBytes "x")

              for start in [ ""; "0"; "1"; "ff"; "FF"; "aBcD"; emptyDigest; String('f', 64); String('F', 64); "8" + String('0', 63) ] do
                  Expect.equal (addHashes start [ hash ]) (OneNumber.addHashes start [ hash ]) (sprintf "The start %s." start)
                  Expect.equal (addHashes start []) (OneNumber.addHashes start []) (sprintf "The start %s with no value." start)

              Expect.throwsT<FormatException> (fun () -> addHashes "zz" [ hash ] |> ignore) "A text that is not hex."
              Expect.throwsT<FormatException> (fun () -> OneNumber.addHashes "zz" [ hash ] |> ignore) "The model refused a text that is not hex too."
              Expect.throwsT<FormatException> (fun () -> addHashes (String('0', 65)) [ hash ] |> ignore) "A text over 64 digits, which the store never writes."

          testPropertyWithConfig propertyConfig "an acceptance for one check gives what acceptIri gives for every occurrence, in any order, and remembers no more than its limit" (Prop.forAll irisArb (fun iris ->
              [ 0; 1; 2; 3; onceLimit ]
              |> List.forall (fun limit ->
                  let once = OnceAcceptance limit
                  let found = iris |> List.map once.Accept
                  let again = List.rev iris |> List.map once.Accept
                  found = (iris |> List.map acceptIri) && again = (List.rev iris |> List.map acceptIri) && once.Held = min limit (distinctAccepted iris))
              |> Prop.label (sprintf "%A" iris)))

          testPropertyWithConfig propertyConfig "two acceptances share nothing, so a table lives for its check alone" (Prop.forAll (Arb.zip (irisArb, irisArb)) (fun (first, second) ->
              let one = OnceAcceptance onceLimit
              first |> List.iter (one.Accept >> ignore)
              let two = OnceAcceptance onceLimit
              let heldAtStart = two.Held
              second |> List.iter (two.Accept >> ignore)
              (heldAtStart = 0 && two.Held = distinctAccepted second && one.Held = distinctAccepted first) |> Prop.label (sprintf "%A then %A" first second)))

          testCase "the pool of IRIs gives both verdicts and refused IRIs that share a long prefix with accepted ones, so the agreement above is not vacuous"
          <| fun () ->
              let accepted = iriPool |> List.filter (fun iri -> Result.isOk (acceptIri iri))
              Expect.isGreaterThan accepted.Length 10 "Accepted."
              Expect.isGreaterThan (iriPool.Length - accepted.Length) 10 "Refused."

              let sharesPrefix =
                  iriPool
                  |> List.filter (fun iri -> Result.isError (acceptIri iri))
                  |> List.filter (fun refused -> accepted |> List.exists (fun ok -> refused.Length > 30 && ok.StartsWith(refused.Substring(0, 30), StringComparison.Ordinal)))

              Expect.isGreaterThan sharesPrefix.Length 3 "Refused IRIs that share 30 characters with an accepted one."

          testTiers "a dataset's quads accepted through an acceptance for one check are the quads acceptQuad gives" datasetArb (fun quads ->
              let once = OnceAcceptance onceLimit
              quads |> List.forall (fun quad -> acceptQuadWith once.Accept quad = acceptQuad quad)) ]
