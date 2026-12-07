// SPDX-License-Identifier: MPL-2.0
/// Generators and tiers for the log's tests, as the store's tests have them (OB-KDR-005).
module Obrys.Store.Sqlite.Tests.Generators

open System
open Expecto
open FsCheck
open FsCheck.FSharp

/// A scheduled run multiplies every property's case count by the whole number in OBRYS_PROPERTY_SCALE, 1 when it is unset (OB-KDR-005).
let scale: int =
    match Environment.GetEnvironmentVariable "OBRYS_PROPERTY_SCALE" |> Option.ofObj |> Option.map Int32.TryParse with
    | Some(true, value) when value >= 1 -> value
    | _ -> 1

/// Shared settings for a property with no tiers.
let propertyConfig = { FsCheckConfig.defaultConfig with maxTest = 100 * scale }

/// The size the large tier runs at, where a sequence has 200 to 400 commands.
let largeSize = 100

/// The ordinary tier, many sequences with the size growing to 40, so a sequence has up to 80 commands.
let ordinaryConfig = { FsCheckConfig.defaultConfig with maxTest = 100 * scale; startSize = 1; endSize = 40 }

/// The large tier, a few sequences at the large size.
let largeConfig = { FsCheckConfig.defaultConfig with maxTest = 4 * scale; startSize = largeSize; endSize = largeSize }

/// A property run in both tiers, as two tests of one list.
let testTiers (name: string) (arbitrary: Arbitrary<'a>) (property: 'a -> 'p) : Test =
    testList
        name
        [ testPropertyWithConfig ordinaryConfig "ordinary sizes" (Prop.forAll arbitrary property)
          testPropertyWithConfig largeConfig "large sequences" (Prop.forAll arbitrary property) ]

let private runeGen: Gen<Text.Rune> =
    Gen.frequency
        [ 6, Gen.choose (0x20, 0x7E)
          1, Gen.choose (1, 0x1F)
          2, Gen.choose (0x80, 0x7FF)
          2, Gen.choose (0x800, 0xD7FF)
          1, Gen.choose (0xE000, 0xFFFD)
          2, Gen.choose (0x10000, 0x10FFFF) ]
    |> Gen.map Text.Rune

/// Text of one or more code points, with controls other than NUL, the basic plane on both sides of the surrogates and the astral planes. Every value is text the log takes.
let logText: Gen<string> =
    Gen.sized (fun size -> Gen.choose (1, max 1 size))
    |> Gen.bind (fun length -> Gen.listOfLength length runeGen)
    |> Gen.map (fun runes -> runes |> List.map (fun rune -> rune.ToString()) |> String.concat "")

/// A digest of 64 lower-case hex characters.
let digestText: Gen<string> =
    Gen.arrayOfLength 64 (Gen.elements (List.ofSeq "0123456789abcdef")) |> Gen.map String

/// Bytes of a patch, one or more.
let patchBytes: Gen<byte array> =
    Gen.sized (fun size -> Gen.choose (1, max 1 (2 * size)))
    |> Gen.bind (fun length -> Gen.arrayOfLength length (Gen.choose (0, 255) |> Gen.map byte))
