// SPDX-License-Identifier: MPL-2.0
/// Generators for the application layer's tests.
module Obrys.Application.Tests.Generators

open System
open Expecto
open FsCheck
open FsCheck.FSharp

/// Shared settings. The ordinary run keeps the case count modest, and a scheduled run may raise it (OB-KDR-005).
let propertyConfig = { FsCheckConfig.defaultConfig with maxTest = 200 }

let private text (chars: char list) : string = String(Array.ofList chars)

let private visibleChar =
    Gen.elements (List.concat [ [ 'a' .. 'z' ]; [ 'A' .. 'Z' ]; [ '0' .. '9' ]; [ '-'; '_'; '.' ] ])

let private spaces = Gen.listOf (Gen.constant ' ')

/// A name with at least one visible character and possible space around it.
let validName: Gen<string> =
    gen {
        let! before = spaces
        let! first = visibleChar
        let! rest = Gen.listOf (Gen.oneof [ visibleChar; Gen.constant ' ' ])
        let! after = spaces
        return text (List.concat [ before; [ first ]; rest; after ])
    }

/// Empty text or white space alone.
let blankName: Gen<string> = spaces |> Gen.map text

/// A sequence of attempts to register a name, some valid and some blank, in the order they are made.
let attempts: Gen<string list> =
    Gen.listOf (Gen.frequency [ 4, validName; 1, blankName ])

let validNameArb: Arbitrary<string> = Arb.fromGen validName
let blankNameArb: Arbitrary<string> = Arb.fromGen blankName
let attemptsArb: Arbitrary<string list> = Arb.fromGen attempts

/// An integer payload for the laws over an option.
let payloadArb: Arbitrary<int> = Arb.fromGen (Gen.choose (-1000, 1000))
