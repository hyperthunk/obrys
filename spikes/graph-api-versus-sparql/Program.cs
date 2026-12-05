// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;

if (args.Contains("--probe-diamond")) return Reasoners.ProbeDiamond();
if (args.Contains("--probe-cycle")) return Reasoners.ProbeCycle();

var sw = Stopwatch.StartNew();
Rep.P($"graph API versus SPARQL on dotNetRdf.Core 3.5.2, {DateTime.UtcNow:yyyy-MM-dd}");

Rep.P("\n== self test of the hand oracle");
var bad = Oracle.SelfTest();
Rep.P(bad.Count == 0 ? "self test passed" : "SELF TEST FAILED: " + string.Join("; ", bad));

Rep.P("\n== SKOS hierarchies by view");
var views = Hierarchy.Views(out var flat, out _);
foreach (var v in views) Rep.P($"view {v.Name}: kind {v.Kind}, graph API through {v.Src.Name}");
Hierarchy.Run(views);
Calls.Run();
Rep.P("\n== sub-class and sub-property without a reasoner");
Rdfs.Run();
Rdfs.RunSkosSubProperty(flat);
Loading.Run();
Reasoners.Run(Reasoners.Skos());
Reasoners.Run(Reasoners.RdfsInstances());
Reasoners.LaterAndStale();
Reasoners.Probes();
Mutation.Run();
Mutation.Threads();
Repro.Run();
Timings.Run();

Rep.P("\n== tally, passes of the cases of each group by method");
foreach (var g in Rep.Tally.GroupBy(kv => kv.Key.group))
    Rep.P($"{g.Key,-28} " + string.Join("  ", g.Select(kv => $"{kv.Key.method} {kv.Value.pass}/{kv.Value.total}")));
Rep.P($"\nDONE in {sw.Elapsed.TotalSeconds:0} s");
File.WriteAllText("results.txt", Rep.Log.ToString());
return 0;
