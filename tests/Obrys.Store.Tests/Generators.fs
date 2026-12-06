// SPDX-License-Identifier: MPL-2.0
/// Generators for the store's tests.
module Obrys.Store.Tests.Generators

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Domain

/// A scheduled run multiplies every property's case count by the whole number in OBRYS_PROPERTY_SCALE, 1 when it is unset (OB-KDR-005).
let scale: int =
    match Environment.GetEnvironmentVariable "OBRYS_PROPERTY_SCALE" |> Option.ofObj |> Option.map Int32.TryParse with
    | Some(true, value) when value >= 1 -> value
    | _ -> 1

/// Shared settings. The ordinary run keeps the case count modest, and a scheduled run raises it (OB-KDR-005).
let propertyConfig = { FsCheckConfig.defaultConfig with maxTest = 200 * scale }

/// The size the large tier of datasets runs at, where a dataset has 1,000 to 4,000 triples.
let largeSize = 100

/// The ordinary tier of datasets and command sequences, with many cases and the size growing to 40, so a dataset has up to 400 triples.
let datasetConfig = { FsCheckConfig.defaultConfig with maxTest = 100 * scale; startSize = 1; endSize = 40 }

/// The large tier, a few cases at the large size.
let largeDatasetConfig = { FsCheckConfig.defaultConfig with maxTest = 4 * scale; startSize = largeSize; endSize = largeSize }

/// A property run in both tiers, as two tests of one list.
let testTiers (name: string) (arbitrary: Arbitrary<'a>) (property: 'a -> 'p) : Test =
    testList
        name
        [ testPropertyWithConfig datasetConfig "ordinary sizes" (Prop.forAll arbitrary property)
          testPropertyWithConfig largeDatasetConfig "large datasets" (Prop.forAll arbitrary property) ]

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

// ---------------------------------------------------------------------------------------------- the SPARQL engine

let private runeGen: Gen<Text.Rune> =
    Gen.frequency
        [ 4, Gen.choose (0x20, 0x7E)
          3, Gen.elements (List.map int (List.ofSeq ":/?#[]@!$&'()*+,;=%-_.~ "))
          1, Gen.choose (0, 0x1F)
          2, Gen.choose (0x80, 0x7FF)
          2, Gen.choose (0x800, 0xD7FF)
          1, Gen.choose (0xE000, 0xFFFD)
          2, Gen.choose (0x10000, 0x10FFFF) ]
    |> Gen.map Text.Rune

/// A string of code points, with the printable ASCII characters, every reserved character, the controls, the rest of the basic plane and the astral planes. It holds no lone surrogate.
let encodeInput: Gen<string> =
    Gen.listOf runeGen |> Gen.map (fun runes -> runes |> List.map (fun rune -> rune.ToString()) |> String.concat "")

let encodeInputArb: Arbitrary<string> = Arb.fromGen encodeInput

/// A configuration for the properties that run a query. Each builds a dataset, so the count is smaller.
let enginePropertyConfig = { FsCheckConfig.defaultConfig with maxTest = 60 * scale }

let private upperOrLower (word: string) : Gen<string> =
    Gen.listOfLength word.Length (Gen.elements [ true; false ])
    |> Gen.map (fun flags -> List.zip (List.ofSeq word) flags |> List.map (fun (letter, upper) -> if upper then Char.ToUpperInvariant letter else Char.ToLowerInvariant letter) |> text)

let private space: Gen<string> = Gen.elements [ ""; " "; "  "; "\t"; "\n"; "\r\n"; " \n " ]

/// A prologue and a call of the built-in over ?x, in a spelling the engine reads as the built-in.
let builtInCall: Gen<string * string> =
    gen {
        let! keyword = upperOrLower "ENCODE_FOR_URI"
        let! before = space
        let! local = upperOrLower "ENCODE_FOR_URI"
        let! prefix = Gen.elements [ "fn"; "f"; "xp"; "" ]

        return!
            Gen.elements
                [ "", keyword + before + "(?x)"
                  "", "<http://www.w3.org/2005/xpath-functions#encode-for-uri>" + before + "(?x)"
                  "", "<http://www.w3.org/ns/sparql#" + local + ">" + before + "(?x)"
                  "PREFIX " + prefix + ": <http://www.w3.org/2005/xpath-functions#> ", prefix + ":encode-for-uri" + before + "(?x)" ]
    }

/// Text that holds the words of the built-in without calling it, for a string literal and a comment.
let decoy: Gen<string> =
    Gen.elements
        [ "ENCODE_FOR_URI(?x)"
          "<http://www.w3.org/2005/xpath-functions#encode-for-uri>"
          "fn:encode-for-uri(?x)"
          "encode_for_uri"
          "CALL(<http://www.w3.org/2005/xpath-functions#encode-for-uri>, ?x)"
          "plain words"
          "" ]

/// The queries a call of a function over ?x sits in. Each is valid over the seed.
let queryShapes: (string -> string -> string -> string) list =
    [ fun call note decoyText -> "SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(CONCAT(\"" + decoyText + "\", " + call + ") AS ?e) }" + note
      fun call note _ -> "SELECT ?s WHERE { ?s s:label ?x . FILTER(" + call + " = \"Los%20Angeles\") }" + note
      fun call note _ -> "SELECT ?s (" + call + " AS ?e) WHERE { ?s s:label ?x }" + note
      fun call note _ -> "SELECT ?s WHERE { ?s s:label ?x } ORDER BY " + call + note
      fun call note decoyText -> "SELECT ?s WHERE { ?s s:label ?x FILTER NOT EXISTS { ?s s:kind ?k FILTER(CONCAT(\"" + decoyText + "\", " + call + ") = \"zz\") } }" + note ]

let private prefixSeed = "PREFIX s: <urn:seed:> "

/// A query holding one call of the built-in in some spelling, with a comment and a string that hold its words.
let queryWithBuiltIn: Gen<string * string> =
    gen {
        let! prologue, call = builtInCall
        let! shape = Gen.elements queryShapes
        let! decoyText = decoy
        let! comment = decoy
        let! lead = space
        // The text of a comment runs to the end of its line, so the line break is part of it.
        let note = lead + "# " + comment + "\n"
        // The same query with the call written as our own function, which no replacement is needed for.
        let own = "<" + Obrys.Domain.Namespaces.EncodeForUri + ">(?x)"
        return prefixSeed + prologue + shape call note decoyText, prefixSeed + shape own note decoyText
    }

/// A query with no call of the built-in, holding its words in a string and a comment and spaced as the generator pleases.
let queryWithoutBuiltIn: Gen<string> =
    gen {
        let! function' = Gen.elements [ "STR(?x)"; "STRLEN(?x)"; "UCASE(?x)"; "LCASE(?x)"; "CONCAT(?x, \"!\")"; "COALESCE(?nope, ?x)" ]
        let! shape = Gen.elements queryShapes
        let! decoyText = decoy
        let! comment = decoy
        let! lead = space
        return prefixSeed + shape function' (lead + "# " + comment + "\n") decoyText
    }
