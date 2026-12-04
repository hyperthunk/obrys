// SPDX-License-Identifier: MPL-2.0
using Obrys.Application;
using Obrys.Publication;

namespace Obrys.Publication.Tests;

[TestClass]
public sealed class AssetListDocumentTests
{
    [TestMethod]
    public void WritesOneLinePerAsset()
    {
        var catalogue = AssetCatalogue.CreateInMemory();
        catalogue.Register("Ledger");
        catalogue.Register("Payroll");

        var document = AssetListDocument.Write(catalogue.ListAssets().Result);

        Assert.AreEqual("Assets\n- Ledger\n- Payroll\n", document);
    }
}
