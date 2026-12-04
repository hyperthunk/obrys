// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Domain.Tests

open Microsoft.VisualStudio.TestTools.UnitTesting
open Obrys.Domain

[<TestClass>]
type AssetTests() =

    [<TestMethod>]
    member _.``A name is trimmed``() =
        match Asset.create "  Ledger  " with
        | Ok asset -> Assert.AreEqual("Ledger", Asset.name asset)
        | Error reason -> Assert.Fail reason

    [<TestMethod>]
    member _.``A blank or missing name is refused``() =
        for candidate in ([ null; ""; "   " ]: (string | null) list) do
            match Asset.create candidate with
            | Ok _ -> Assert.Fail "A blank name was accepted."
            | Error reason -> Assert.AreEqual("An asset needs a name.", reason)
