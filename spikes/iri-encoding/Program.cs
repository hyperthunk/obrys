// SPDX-License-Identifier: MPL-2.0
// How far can a reversible encoding at the store's boundary, with functions of our own, hold an IRI as written on dotNetRdf.Core 3.5.2. See README.md.
using System.Runtime.CompilerServices;

var part = args.FirstOrDefault() ?? "all";
var fault = args.FirstOrDefault(a => a.StartsWith("fault="))?["fault=".Length..];
switch (fault)
{
    case null: break;
    case "off": Codec.FaultOff = true; break;
    case "no-prefix-guard": Codec.FaultNoPrefixGuard = true; break;
    case "forget-decode": Codec.FaultForgetDecode = true; break;
    case "str-no-decode": Fn.FaultStrNoDecode = true; break;
    case "trust-token-value": Rewrite.FaultTrustTokenValue = true; break;
    default: Console.WriteLine("unknown fault " + fault); return 2;
}
Rep.P($"IRI encoding on dotNetRdf.Core 3.5.2, .NET {Environment.Version}, {DateTime.UtcNow:yyyy-MM-dd}, part {part}{(fault == null ? "" : ", seeded fault " + fault)}");
if (part is "all" or "points") Points.Run();
if (part is "all" or "points-every-iri")
{
    // The setting that keeps order, run over the same observation points.
    Codec.All = true;
    try { Points.Run("every IRI held encoded"); } finally { Codec.All = false; }
}
if (part is "all" or "ordering") Ordering.Run(400, 20261206);
if (part is "all" or "inputs") Inputs.Run();
if (part is "all" or "safety") Safety.Run(20000, 20261206);
if (part is "all" or "cost") Cost.Run();
if (part is "all" or "property") Property.Run(400, 20261206);
if (part is "all" or "property-every-iri")
{
    Codec.All = true;
    try { Property.Run(400, 20261206, "every IRI held encoded"); } finally { Codec.All = false; }
}
Rep.P(Rep.Failed.Count == 0 ? $"\nDONE, {Rep.Checks} checks, every check passed" : $"\nDONE, {Rep.Failed.Count} of {Rep.Checks} checks failed:\n  " + string.Join("\n  ", Rep.Failed));
if (part == "all" && fault == null) File.WriteAllText(Path.Combine(Here(), "results.txt"), Rep.Log.ToString());
return Rep.Failed.Count == 0 ? 0 : 1;

static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path);
