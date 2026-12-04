// SPDX-License-Identifier: MPL-2.0
module Obrys.Application.Tests.CatalogueTests

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Application
open Obrys.Application.Tests.Generators

let private blankReason = "An asset needs a name."

/// Reads a result the way C# does, through Match.
let private read (result: RegisterResult) : Result<string, string> =
    result.Match((fun asset -> Ok asset.Name), (fun reason -> Error reason))

let private listed (catalogue: AssetCatalogue) : string list =
    catalogue.ListAssets().Result |> Seq.map (fun asset -> asset.Name) |> List.ofSeq

[<Tests>]
let tests =
    testList
        "AssetCatalogue"
        [ testPropertyWithConfig propertyConfig "a valid name is registered, trimmed, and listed"
          <| Prop.forAll validNameArb (fun candidate ->
              let catalogue = AssetCatalogue.CreateInMemory()
              let result = read (catalogue.Register candidate)

              ((result = Ok(candidate.Trim())) && (listed catalogue = [ candidate.Trim() ]))
              |> Prop.classify (candidate <> candidate.Trim()) "padded")

          testPropertyWithConfig propertyConfig "a blank name is always refused with the same reason and never listed"
          <| Prop.forAll blankNameArb (fun candidate ->
              let catalogue = AssetCatalogue.CreateInMemory()
              let result = read (catalogue.Register candidate)

              ((result = Error blankReason) && List.isEmpty (listed catalogue))
              |> Prop.label (if candidate.Length = 0 then "empty" else "white space"))

          testPropertyWithConfig propertyConfig "listing preserves registration order and leaves out what was refused"
          <| Prop.forAll attemptsArb (fun names ->
              let catalogue = AssetCatalogue.CreateInMemory()
              names |> List.iter (fun name -> catalogue.Register name |> ignore)
              let expected = names |> List.filter (String.IsNullOrWhiteSpace >> not) |> List.map (fun name -> name.Trim())

              (listed catalogue = expected)
              |> Prop.label (if List.isEmpty expected then "nothing listed" else "some listed"))

          testPropertyWithConfig propertyConfig "listing twice gives the same list"
          <| Prop.forAll attemptsArb (fun names ->
              let catalogue = AssetCatalogue.CreateInMemory()
              names |> List.iter (fun name -> catalogue.Register name |> ignore)
              listed catalogue = listed catalogue)

          // An example, documenting the wording a page would show.
          testCase "a refusal reads as its reason"
          <| fun () ->
              let catalogue = AssetCatalogue.CreateInMemory()
              Expect.equal (read (catalogue.Register "   ")) (Error blankReason) "The reason was not the documented one." ]
