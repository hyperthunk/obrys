// SPDX-License-Identifier: MPL-2.0
/// The laws of the function and of the replacement, over generated input (OB-KDR-005, decision 1).
module Obrys.Store.Tests.EngineProperties

open System
open System.Text.RegularExpressions
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store
open Obrys.Store.Check
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.EngineHarness
open Obrys.Store.Tests.Generators

let private sorted (rows: string list) : string list =
    List.sortWith (fun a b -> String.CompareOrdinal(a, b)) rows

let private rowsOf (text: string) : Result<string list, Failure> =
    runQuery (seededDataset ()) text |> Result.map (formatResult >> sorted)

[<Tests>]
let tests =
    testList
        "The function and the replacement"
        [ // RFC 3986 section 2.3 lists A-Z a-z 0-9 - . _ ~ as unreserved, and XPath's fn:encode-for-uri leaves exactly those and encodes each other UTF-8 byte as %XX in upper case. Uri.EscapeDataString does the same on .NET 10, so the two agree on every string made of code points.
          testPropertyWithConfig propertyConfig "the function agrees with Uri.EscapeDataString"
          <| Prop.forAll encodeInputArb (fun text ->
              (EncodeForUri.encode text = Uri.EscapeDataString text)
              |> Prop.classify (text |> Seq.exists Char.IsSurrogate) "with an astral character"
              |> Prop.classify (text |> Seq.exists (fun c -> ":/?#[]@!$&'()*+,;=%".Contains c)) "with a reserved character")

          testPropertyWithConfig propertyConfig "the function keeps the unreserved characters and writes every other byte as % and two upper-case hex digits"
          <| Prop.forAll encodeInputArb (fun text ->
              Regex.IsMatch(EncodeForUri.encode text, "^([A-Za-z0-9._~-]|%[0-9A-F]{2})*$"))

          testPropertyWithConfig propertyConfig "decoding what the function wrote gives the text back"
          <| Prop.forAll encodeInputArb (fun text -> Uri.UnescapeDataString(EncodeForUri.encode text) = text)

          testCase "a lone surrogate is written as the replacement character, as Uri.EscapeDataString writes it"
          <| fun () ->
              Expect.equal (EncodeForUri.encode "a\uD800b") "a%EF%BF%BDb" "A lone surrogate was not written as U+FFFD."
              Expect.equal (EncodeForUri.encode "a\uDC00b") (Uri.EscapeDataString "a\uDC00b") "The two differ on a lone low surrogate."

          testPropertyWithConfig enginePropertyConfig "every spelling of the built-in gives what our own function gives, and the replacement leaves nothing for the check"
          <| Prop.forAll (Arb.fromGen queryWithBuiltIn) (fun (spelled, own) ->
              let replaced =
                  match replaceCalls spelled with
                  | Replacement.Replaced(text, calls) -> Some(text, calls)
                  | _ -> None

              let before = inspectQuery spelled
              let after = replaced |> Option.map (fun (text, _) -> inspectQuery text)

              // Both must run. Two refusals would be equal and prove nothing.
              let sameRows =
                  (match rowsOf own with
                   | Ok rows -> rowsOf spelled = Ok rows
                   | Error _ -> false)
                  |> Prop.label "the same rows as our own function"

              let oneCall =
                  (match replaced with
                   | Some(_, calls) -> calls = 1
                   | None -> false)
                  |> Prop.label "one call replaced"

              let refusedAsWritten =
                  (match before with
                   | Ok(_ :: _) -> true
                   | _ -> false)
                  |> Prop.label "the check refuses the text as written"

              let cleanAfter = (after = Some(Ok [])) |> Prop.label "the check finds nothing in the replaced text"

              sameRows .&. oneCall .&. refusedAsWritten .&. cleanAfter)

          testPropertyWithConfig enginePropertyConfig "replacing is idempotent"
          <| Prop.forAll (Arb.fromGen queryWithBuiltIn) (fun (spelled, _) ->
              match replaceCalls spelled with
              | Replacement.Replaced(once, _) -> replaceCalls once = Replacement.Replaced(once, 0)
              | _ -> false)

          testPropertyWithConfig enginePropertyConfig "text with no call of the built-in comes back unchanged, whatever its strings and comments say"
          <| Prop.forAll (Arb.fromGen queryWithoutBuiltIn) (fun text -> replaceCalls text = Replacement.Replaced(text, 0))

          testPropertyWithConfig enginePropertyConfig "a query with no call of the built-in is never refused for one"
          <| Prop.forAll (Arb.fromGen queryWithoutBuiltIn) (fun text ->
              match runQuery (seededDataset ()) text with
              | Ok _ -> true
              | Error(Refused hits) -> hits |> List.forall (fun hit -> hit.Reason <> BuiltInKeyword && hit.Reason <> BuiltInXPath && hit.Reason <> CallOfBuiltIn)
              | Error _ -> false)

          testPropertyWithConfig enginePropertyConfig "the same query gives the same rows on a repeat, each on a dataset of its own"
          <| Prop.forAll (Arb.fromGen queryWithBuiltIn) (fun (spelled, _) -> rowsOf spelled = rowsOf spelled)

          testPropertyWithConfig propertyConfig "the function is deterministic, a repeat and a permutation of the inputs give the same outputs"
          <| Prop.forAll (Arb.fromGen (Gen.listOf encodeInput)) (fun inputs ->
              let outputs = List.map EncodeForUri.encode inputs

              (List.map EncodeForUri.encode inputs = outputs)
              .&. (List.map EncodeForUri.encode (List.rev inputs) = List.rev outputs)) ]
