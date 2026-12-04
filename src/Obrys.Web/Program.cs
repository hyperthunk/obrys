// SPDX-License-Identifier: MPL-2.0
using Obrys.Application;
using Obrys.Web.Components;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents();
builder.Services.AddSingleton(_ => SeedCatalogue());

var app = builder.Build();
app.UseAntiforgery();
app.MapRazorComponents<App>();
app.Run();

static AssetCatalogue SeedCatalogue()
{
    var catalogue = AssetCatalogue.CreateInMemory();
    catalogue.Register("Example payroll application").Match(
        registered => registered,
        reason => throw new InvalidOperationException(reason));
    return catalogue;
}
