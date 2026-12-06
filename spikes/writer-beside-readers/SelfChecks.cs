// SPDX-License-Identifier: MPL-2.0
// The detectors are shown to fail before any of their passes is believed: a half-applied write, a lost write, an index that disagrees, and a hang.
using VDS.RDF;

namespace WriterBesideReaders;

/// <summary>An indexed collection that leaves one triple out of its indexes, so the index check has a fault to find.</summary>
sealed class FaultyCollection(Triple skip) : TreeIndexedTripleCollection
{
    protected override void IndexAsserted(Triple t)
    {
        if (!t.Equals(skip)) base.IndexAsserted(t);
    }
}

static class SelfChecks
{
    static int _failed;

    static void Check(string what, bool ok, string detail = "")
    {
        if (!ok) _failed++;
        Program.Say($"  {(ok ? "pass" : "FAIL")}  {what}{(detail.Length > 0 ? ": " + detail : "")}");
    }

    public static bool Run(int size)
    {
        Program.Say();
        Program.Say("SELF CHECKS");
        int small = Math.Min(size, 50_000);
        var w = World.Build(small, 20261206);
        Program.Say($"  data: {w.Vocab.Count:N0} vocabulary triples, {w.AssetCount:N0} assets, {w.TripleCount(0, 0, 0):N0} triples, L0 {w.L0:N0}, R0 {w.R0:N0}, G {World.G}, movers {World.Movers}");
        Check("the same seed gives the same data, another seed other data",
            Same(World.Build(small, 20261206), w) && !Same(World.Build(small, 7), w));
        Check("the expected state holds no triple twice", w.Expected(3, 2, 5).Select(x => World.Canon(x.Graph, x.Triple, true)).Distinct().Count() == w.TripleCount(3, 2, 5));

        // Every reader passes on whole states and fails on a half-applied batch, on every target it runs on.
        foreach (var variant in new[] { "graph", "tsgraph", "dataset", "tsdataset", "locked", "snapshot", "toy" })
        {
            var kinds = new List<string> { Readers.Lookup, Readers.Walk, Readers.Copy };
            var t = Target.Make(variant);
            if (t.HasSparql) kinds.AddRange(new[] { Readers.SparqlGen, Readers.SparqlSides });
            t.Load(w);
            var b = w.BatchA(1);
            var atZero = kinds.Select(k => (k, Readers.Read(k, t, w))).ToList();
            t.ApiApply(new Batch(b.Remove, new List<Triple>()), false);
            var half = kinds.Select(k => (k, Readers.Read(k, t, w))).ToList();
            t.ApiApply(new Batch(new List<Triple>(), b.Add), false);
            var atOne = kinds.Select(k => (k, Readers.Read(k, t, w))).ToList();
            Check($"{variant}: each reader passes at generation 0 and at 1, and fails half way",
                atZero.All(x => x.Item2.Ok) && atOne.All(x => x.Item2.Ok) && half.All(x => !x.Item2.Ok),
                string.Join("; ", half.Select(x => x.k + " half way " + (x.Item2.Ok ? "passed" : "failed (" + x.Item2.Detail + ")"))));
            Check($"{variant}: the final state equals the model after one whole batch, and a lost batch is seen",
                After.FinalState(t, w, 1, 0, 0) == "same" && After.FinalState(t, w, 0, 0, 0).StartsWith("differs"));
            if (t.HasSparql)
            {
                t.SparqlApply(World.UpdateText(w.BatchA(2), World.G));
                var after = kinds.Select(k => Readers.Read(k, t, w)).ToList();
                Check($"{variant}: a whole batch by SPARQL update reads as generation 2 and equals the model",
                    after.All(x => x.Ok) && After.FinalState(t, w, 2, 0, 0) == "same");
                t.SparqlApply(World.IncrementText);
                Check($"{variant}: the increment by SPARQL update makes the counter 1", After.FinalState(t, w, 2, 0, 1) == "same");
            }
        }

        // A dropped triple is a lost write.
        var drop = Target.Make("dataset");
        drop.Load(w);
        var batch = w.BatchA(1);
        drop.ApiApply(new Batch(batch.Remove, batch.Add.Skip(1).ToList()), false);
        Check("a batch with one triple dropped differs from the model", After.FinalState(drop, w, 1, 0, 0).StartsWith("differs"), After.FinalState(drop, w, 1, 0, 0));

        // An index that leaves one triple out is caught, and a clean one is not.
        var probes = w.Expected(0, 0, 0).Select(x => x.Triple).ToList();
        var clean = new Graph();
        clean.Assert(probes);
        Check("the index check finds nothing on a clean graph", After.IndexIssues(clean, probes).Count == 0);
        var faulty = new Graph(new FaultyCollection(probes[^1]));
        faulty.Assert(probes);
        var found = After.IndexIssues(faulty, probes);
        Check("the index check finds a triple left out of the indexes", found.Count > 0, found.FirstOrDefault() ?? "nothing found");

        // The harness, threads and all, finds torn reads and lost updates on the toy, which has no lock.
        var torn = new Tally();
        var lost = new Tally();
        for (int i = 0; i < 3; i++)
        {
            torn.Add(Program.Spawn(new[] { "api-rw", "toy", "20000", (20261206 + i).ToString(), "1000" }, 120_000));
            lost.Add(Program.Spawn(new[] { "api-ww", "toy", "20000", (20261206 + i).ToString(), "1000" }, 120_000));
        }
        Check("on the toy, readers beside a writer see torn reads", torn.TornRuns > 0, $"{torn.Torn:N0} of {torn.Reads:N0} reads in {torn.TornRuns} of {torn.Runs} runs, e.g. {torn.Examples.FirstOrDefault()}");
        Check("on the toy, two writers lose an update", lost.FinalDiffers > 0, $"{lost.FinalDiffers} of {lost.Runs} runs, e.g. {lost.Examples.FirstOrDefault()}");

        // A hang is reported by the child's watchdog, and one the watchdog cannot see is killed by the parent.
        var dead = Program.Spawn(new[] { "selfcheck-deadlock", "none", "0", "0", "0" }, 60_000);
        Check("a deadlock is reported as a hang by the child's watchdog", dead.Exit == 3 && dead.Lines.Any(l => l.StartsWith("HANG")), string.Join(" ", dead.Lines));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var spin = Program.Spawn(new[] { "selfcheck-deadlock", "none", "0", "0", "0", "nowatchdog" }, 10_000);
        Check("a hang with no watchdog is killed by the parent at its timeout", spin.Killed, $"killed after {sw.Elapsed.TotalSeconds:F1} s");

        Program.Say(_failed == 0 ? "  all self checks pass" : $"  {_failed} self checks failed");
        return _failed == 0;
    }

    static bool Same(World a, World b) =>
        a.Expected(0, 0, 0).Select(x => World.Canon(x.Graph, x.Triple, true)).SequenceEqual(b.Expected(0, 0, 0).Select(x => World.Canon(x.Graph, x.Triple, true)));
}
