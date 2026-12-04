// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Store.Tests

open Microsoft.VisualStudio.TestTools.UnitTesting
open Obrys.Domain
open Obrys.Store

[<TestClass>]
type InMemoryAssetStoreTests() =

    let asset name =
        match Asset.create name with
        | Ok a -> a
        | Error reason -> failwith reason

    [<TestMethod>]
    member _.``Assets come back in the order they were added``() =
        let store = InMemoryAssetStore()
        store.Add(asset "First")
        store.Add(asset "Second")
        Assert.AreEqual<string list>([ "First"; "Second" ], store.All() |> List.map Asset.name)

    [<TestMethod>]
    member _.``A new store is empty``() =
        Assert.IsTrue(List.isEmpty (InMemoryAssetStore().All()))
