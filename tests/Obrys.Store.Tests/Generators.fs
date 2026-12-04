// SPDX-License-Identifier: MPL-2.0
/// Generators for the store's tests.
module Obrys.Store.Tests.Generators

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Domain

/// Shared settings. The ordinary run keeps the case count modest, and a scheduled run may raise it (OB-KDR-005).
let propertyConfig = { FsCheckConfig.defaultConfig with maxTest = 200 }

let private text (chars: char list) : string = String(Array.ofList chars)

let private visibleChar =
    Gen.elements (List.concat [ [ 'a' .. 'z' ]; [ 'A' .. 'Z' ]; [ '0' .. '9' ]; [ '-'; '_'; '.' ] ])

/// A name with at least one visible character and possible space around it, so it is always a valid name.
let nameText: Gen<string> =
    gen {
        let! before = Gen.listOf (Gen.constant ' ')
        let! first = visibleChar
        let! rest = Gen.listOf (Gen.oneof [ visibleChar; Gen.constant ' ' ])
        let! after = Gen.listOf (Gen.constant ' ')
        return text (List.concat [ before; [ first ]; rest; after ])
    }

/// A name drawn from a handful, so that a sequence of commands registers the same name more than once.
let repeatedNameText: Gen<string> = Gen.elements [ "Ledger"; " Payroll "; "Portal"; "Ledger " ]

/// An asset made from a valid name. A name the domain refuses fails the test that drew it.
let asset (name: string) : Asset =
    match Asset.create name with
    | Ok made -> made
    | Error reason -> failwithf "The generator made a name the domain refused (%s)." reason

let assetGen: Gen<Asset> = Gen.oneof [ nameText; repeatedNameText ] |> Gen.map asset

let assetListArb: Arbitrary<Asset list> = Arb.fromGen (Gen.listOf assetGen)
