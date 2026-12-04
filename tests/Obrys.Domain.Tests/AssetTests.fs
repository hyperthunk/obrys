// SPDX-License-Identifier: MPL-2.0
module Obrys.Domain.Tests.AssetTests

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Domain
open Obrys.Domain.Tests.Generators

let private nameOf (candidate: string) : string option =
    match Asset.create candidate with
    | Ok asset -> Some(Asset.name asset)
    | Error _ -> None

let private classify (candidate: string) : string =
    if candidate = candidate.Trim() then "already trimmed" else "needed trimming"

[<Tests>]
let tests =
    testList
        "Asset.create"
        [ testPropertyWithConfig propertyConfig "a name that is not blank is accepted and trimmed"
          <| Prop.forAll nonBlankTextArb (fun candidate ->
              (nameOf candidate = Some(candidate.Trim())) |> Prop.label (classify candidate))

          testPropertyWithConfig propertyConfig "a blank name is always refused with the same reason"
          <| Prop.forAll blankTextArb (fun candidate ->
              (Asset.create candidate = Error "An asset needs a name.")
              |> Prop.label (if candidate.Length = 0 then "empty" else "white space"))

          testPropertyWithConfig propertyConfig "an accepted name is never blank and has no surrounding space"
          <| Prop.forAll anyTextArb (fun candidate ->
              match nameOf candidate with
              | Some name -> (name.Length > 0 && name = name.Trim()) |> Prop.label "accepted"
              | None -> Prop.label "refused" true)

          testPropertyWithConfig propertyConfig "trimming is idempotent, so a name made from a name is the same name"
          <| Prop.forAll nonBlankTextArb (fun candidate ->
              let once = nameOf candidate
              let twice = once |> Option.bind nameOf
              (once = twice) |> Prop.label (classify candidate))

          testPropertyWithConfig propertyConfig "a refusal and an acceptance together cover every text"
          <| Prop.forAll anyTextArb (fun candidate ->
              (String.IsNullOrWhiteSpace candidate = (nameOf candidate = None)))

          // An example, documenting a case no generator reaches. A caller that ignores nullness and passes null is refused like a blank name.
          testCase "a null name from a caller that ignores nullness is refused as blank"
          <| fun () ->
              let result = Asset.create (Unchecked.defaultof<string>)
              Expect.equal result (Error "An asset needs a name.") "A null name was not refused as blank." ]
