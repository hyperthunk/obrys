// SPDX-License-Identifier: MPL-2.0
module Obrys.Store.Tests.StoreTests

open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Domain
open Obrys.Store
open Obrys.Store.Tests.Generators

let private names (store: InMemoryAssetStore) : string list = store.All() |> List.map Asset.name

[<Tests>]
let tests =
    testList
        "InMemoryAssetStore"
        [ testPropertyWithConfig propertyConfig "assets come back in the order they were added, duplicates kept"
          <| Prop.forAll assetListArb (fun assets ->
              let store = InMemoryAssetStore()
              assets |> List.iter store.Add

              (names store = List.map Asset.name assets)
              |> Prop.label (if List.isEmpty assets then "none added" else "some added")
              |> Prop.classify (List.length (List.distinct (List.map Asset.name assets)) < List.length assets) "with a duplicate")

          testPropertyWithConfig propertyConfig "reading does not change the store"
          <| Prop.forAll assetListArb (fun assets ->
              let store = InMemoryAssetStore()
              assets |> List.iter store.Add
              let first = names store
              let second = names store
              first = second)

          // An example, documenting the empty case.
          testCase "a new store is empty"
          <| fun () -> Expect.isEmpty (InMemoryAssetStore().All()) "A new store held an asset." ]
