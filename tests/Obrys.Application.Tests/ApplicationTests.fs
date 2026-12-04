// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Application.Tests

open Microsoft.VisualStudio.TestTools.UnitTesting
open Obrys.Application

[<TestClass>]
type AssetCatalogueTests() =

    [<TestMethod>]
    member _.``A registered asset is listed``() =
        let catalogue = AssetCatalogue.CreateInMemory()
        let outcome = catalogue.Register "  Ledger "
        Assert.IsTrue outcome.Succeeded
        let listed = catalogue.ListAssets().Result
        Assert.AreEqual(1, listed.Count)
        Assert.AreEqual("Ledger", listed[0].Name)

    [<TestMethod>]
    member _.``A blank name is refused and not listed``() =
        let catalogue = AssetCatalogue.CreateInMemory()
        let outcome = catalogue.Register "   "
        Assert.IsFalse outcome.Succeeded
        Assert.AreEqual("An asset needs a name.", outcome.Error)
        Assert.AreEqual(0, catalogue.ListAssets().Result.Count)
