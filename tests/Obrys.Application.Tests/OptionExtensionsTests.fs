// SPDX-License-Identifier: MPL-2.0
/// The laws of the option extensions C# reads an option with. Called from F# as C# calls them, with delegates.
module Obrys.Application.Tests.OptionExtensionsTests

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Application
open Obrys.Application.Tests.Generators

[<Tests>]
let tests =
    testList
        "OptionExtensions"
        [ testPropertyWithConfig propertyConfig "Match on a Some applies the function for the value"
          <| Prop.forAll payloadArb (fun value ->
              OptionExtensions.Match(Some value, Func<int, string>(sprintf "some %d"), Func<string>(fun () -> "none")) = sprintf "some %d" value)

          testPropertyWithConfig propertyConfig "Match on a None gives the other function's result"
          <| Prop.forAll payloadArb (fun _ ->
              let none: int option = None
              OptionExtensions.Match(none, Func<int, string>(sprintf "some %d"), Func<string>(fun () -> "none")) = "none")

          testPropertyWithConfig propertyConfig "IsSome and IsNone are opposites"
          <| Prop.forAll payloadArb (fun value ->
              let some = Some value
              let none: int option = None

              OptionExtensions.IsSome some
              && not (OptionExtensions.IsNone some)
              && OptionExtensions.IsNone none
              && not (OptionExtensions.IsSome none))

          testPropertyWithConfig propertyConfig "Match with the identity agrees with Option.defaultValue"
          <| Prop.forAll payloadArb (fun value ->
              let option = if value % 2 = 0 then Some value else None
              OptionExtensions.Match(option, Func<int, int>(id), Func<int>(fun () -> -1)) = Option.defaultValue (-1) option) ]
