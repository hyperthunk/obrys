// SPDX-License-Identifier: MPL-2.0
using Microsoft.FSharp.Core;
using Obrys.Application;

namespace Obrys.Web.Tests;

/// <summary>OB-KDR-003, addendum: how C# reads an absent value and a refusal from the application layer.</summary>
[TestClass]
public sealed class InteropTests
{
    [TestMethod]
    public void ARegisteredAssetIsReadByTheFirstFunction()
    {
        var catalogue = AssetCatalogue.CreateInMemory();

        var read = catalogue.Register("  Ledger ").Match(registered => $"registered {registered.Name}", reason => $"refused {reason}");

        Assert.AreEqual("registered Ledger", read);
    }

    [TestMethod]
    public void ABlankNameIsReadByTheSecondFunctionAndNotListed()
    {
        var catalogue = AssetCatalogue.CreateInMemory();

        var read = catalogue.Register("   ").Match(registered => $"registered {registered.Name}", reason => $"refused {reason}");

        Assert.AreEqual("refused An asset needs a name.", read);
        Assert.AreEqual(0, catalogue.ListAssets().Result.Count);
    }

    [TestMethod]
    public void AnOptionIsReadWithoutTestingForNull()
    {
        var some = FSharpOption<string>.Some("value");
        var none = FSharpOption<string>.None;

        Assert.IsTrue(some.IsSome());
        Assert.IsFalse(some.IsNone());
        Assert.IsTrue(none.IsNone());
        Assert.IsFalse(none.IsSome());
        Assert.AreEqual("some value", some.Match(value => $"some {value}", () => "none"));
        Assert.AreEqual("none", none.Match(value => $"some {value}", () => "none"));
    }
}
