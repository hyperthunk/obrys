// SPDX-License-Identifier: MPL-2.0
/// Generators for the domain's tests. Each yields values that obey one stated rule, so a property names the rule it relies on.
module Obrys.Domain.Tests.Generators

open System
open Expecto
open FsCheck
open FsCheck.FSharp

/// Shared settings. The ordinary run keeps the case count modest, and a scheduled run may raise it (OB-KDR-005).
let propertyConfig = { FsCheckConfig.defaultConfig with maxTest = 200 }

let private text (chars: char list) : string = String(Array.ofList chars)

let private whitespaceChar = Gen.elements [ ' '; '\t'; '\n'; '\r'; ' '; ' ' ]

let private visibleChar =
    Gen.elements (List.concat [ [ 'a' .. 'z' ]; [ 'A' .. 'Z' ]; [ '0' .. '9' ]; [ '-'; '_'; '.'; '('; ')'; 'é'; 'Ž' ] ])

/// Text that is empty or all white space. It is never a valid name.
let blankText: Gen<string> = Gen.listOf whitespaceChar |> Gen.map text

/// Text with at least one visible character, possibly with white space around it and inside it. It is always a valid name.
let nonBlankText: Gen<string> =
    gen {
        let! before = Gen.listOf whitespaceChar
        let! first = visibleChar
        let! rest = Gen.listOf (Gen.oneof [ visibleChar; whitespaceChar ])
        let! after = Gen.listOf whitespaceChar
        return text (List.concat [ before; [ first ]; rest; after ])
    }

/// Any text at all, blank or not.
let anyText: Gen<string> = Gen.oneof [ blankText; nonBlankText ]

let blankTextArb: Arbitrary<string> = Arb.fromGen blankText
let nonBlankTextArb: Arbitrary<string> = Arb.fromGen nonBlankText
let anyTextArb: Arbitrary<string> = Arb.fromGen anyText
