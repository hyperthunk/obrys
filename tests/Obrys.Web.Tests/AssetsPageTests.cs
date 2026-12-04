// SPDX-License-Identifier: MPL-2.0
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Obrys.Application;
using Obrys.Web.Components.Pages;

namespace Obrys.Web.Tests;

[TestClass]
public sealed class AssetsPageTests
{
    [TestMethod]
    public async Task ShowsEachRegisteredAssetOnTheServerRenderedPage()
    {
        var catalogue = AssetCatalogue.CreateInMemory();
        catalogue.Register("Ledger");
        catalogue.Register("Payroll");

        var html = await RenderAsync(catalogue);

        StringAssert.Contains(html, "<li>Ledger</li>");
        StringAssert.Contains(html, "<li>Payroll</li>");
    }

    [TestMethod]
    public async Task EncodesAnAssetNameByTheFrameworkDefault()
    {
        var catalogue = AssetCatalogue.CreateInMemory();
        catalogue.Register("<script>alert(1)</script>");

        var html = await RenderAsync(catalogue);

        Assert.IsFalse(html.Contains("<script>", StringComparison.Ordinal));
        StringAssert.Contains(html, "&lt;script&gt;");
    }

    private static async Task<string> RenderAsync(AssetCatalogue catalogue)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(catalogue);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<Assets>(ParameterView.Empty);
            return output.ToHtmlString();
        });
    }
}
