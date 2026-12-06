// SPDX-License-Identifier: MPL-2.0
// What each rule costs: a read alone, four readers together, a write, and a whole copy of the graph, on each target. Times are observations, never a verdict.
using System.Diagnostics;
using VDS.RDF;

namespace WriterBesideReaders;

static class Costs
{
    static string Median(List<double> xs)
    {
        xs.Sort();
        return xs.Count == 0 ? "-" : $"{xs[xs.Count / 2]:F3}";
    }

    static List<double> Time(int reps, Action a)
    {
        a(); // one call first, so the first call's costs are not in the sample
        var xs = new List<double>(reps);
        for (int i = 0; i < reps; i++)
        {
            var sw = Stopwatch.StartNew();
            a();
            xs.Add(sw.Elapsed.TotalMilliseconds);
        }
        return xs;
    }

    public static void Run(int size)
    {
        Program.Say();
        var w = World.Build(size, 20261206);
        bool large = size > 200_000;
        Program.Say($"COSTS at {w.TripleCount(0, 0, 0):N0} triples. Medians in milliseconds, one thread, no writer, unless a line says otherwise");

        foreach (var variant in new[] { "dataset", "tsdataset", "locked", "snapshot" })
        {
            var t = Target.Make(variant);
            var load = Stopwatch.StartNew();
            t.Load(w);
            Program.Say($"  {variant}: load {load.Elapsed.TotalSeconds:F2} s");
            Program.Say($"  {variant}: lookup {Median(Time(large ? 200 : 2000, () => Readers.ReadLookup(t)))}, walk {Median(Time(large ? 10 : 100, () => Readers.ReadWalk(t, w)))}, copy {Median(Time(large ? 3 : 10, () => Readers.ReadCopy(t, w)))}" +
                        (t.HasSparql ? $", sparql-gen {Median(Time(large ? 10 : 100, () => Readers.ReadSparqlGen(t)))}, sparql-sides {Median(Time(large ? 3 : 20, () => Readers.ReadSparqlSides(t, w)))}" : ""));

            // Four readers together, two by lookup and two by walk, for two seconds with no writer.
            long lookups = 0, walks = 0;
            var stop = Stopwatch.StartNew();
            var threads = Enumerable.Range(0, 4).Select(i => new Thread(() =>
            {
                while (stop.ElapsedMilliseconds < 2000)
                {
                    if (i % 2 == 0) { Readers.ReadLookup(t); Interlocked.Increment(ref lookups); }
                    else { Readers.ReadWalk(t, w); Interlocked.Increment(ref walks); }
                }
            })).ToList();
            threads.ForEach(x => x.Start());
            threads.ForEach(x => x.Join());
            Program.Say($"  {variant}: four readers, no writer, two seconds: {lookups / 2.0:N0} lookups a second over two threads, {walks / 2.0:N0} walks a second over two");

            // A write by the graph API, as the store's merge, and a write by SPARQL update, each a whole batch of 250 triples.
            long k = 0;
            var api = Time(large ? 10 : 50, () => { k++; t.ApiApply(w.BatchA(k), false); });
            var sparql = t.HasSparql ? Time(large ? 10 : 50, () => { k++; t.SparqlApply(World.UpdateText(w.BatchA(k), World.G)); }) : new List<double>();
            Program.Say($"  {variant}: a batch by the graph API {Median(api)}{(t.HasSparql ? ", by SPARQL update " + Median(sparql) : "")}");
        }

        // The cost of a copy, as the store's eligibility snapshot makes one today and as a snapshot target makes one at each commit.
        var g = new Graph();
        g.Assert(w.Expected(0, 0, 0).Select(x => x.Triple));
        var toList = Time(large ? 3 : 10, () => g.Triples.ToList());
        var toGraph = Time(3, () => { var c = new Graph(); c.Assert(g.Triples.ToList()); });
        var before = GC.GetTotalMemory(true);
        var copy = new Graph();
        copy.Assert(g.Triples.ToList());
        var after = GC.GetTotalMemory(true);
        Program.Say($"  copy: every triple into a list {Median(toList)}, into a new indexed graph {Median(toGraph)}, which holds {(after - before) / 1048576.0:F0} MiB, {(after - before) / (double)g.Triples.Count:F0} bytes a triple");
        GC.KeepAlive(copy);
    }
}
