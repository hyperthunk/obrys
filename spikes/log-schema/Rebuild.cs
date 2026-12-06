// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using VDS.RDF;

/// <summary>The full rebuild into dotNetRDF's in-memory store, as the earlier spike did from a file, with the database as the source.</summary>
static class Rebuild
{
    public sealed record Result(double Seconds, long Count, Digest D, long HeapBytes, long Lines);

    public static Result Run(Db db, Variant v)
    {
        var baseline = Mem.Snap();
        var store = new TripleStore();
        var graphs = new Dictionary<string, IGraph>();
        var cache = new NodeCache();
        long lines = 0;
        var sw = Stopwatch.StartNew();
        Replay.Read(db, v, 0, (add, s, p, o, g) =>
        {
            lines++;
            if (!graphs.TryGetValue(g, out var graph)) { graph = new Graph((IRefNode)Terms.Make(g)); graphs[g] = graph; store.Add(graph); }
            var t = new Triple(cache.Get(s), cache.Get(p), cache.Get(o));
            if (add) graph.Assert(t); else graph.Retract(t);
        });
        sw.Stop();
        cache = null;
        var after = Mem.Snap();
        var count = store.Graphs.Sum(g => (long)g.Triples.Count);
        var d = DigestOf(store);
        var heap = after.Heap - baseline.Heap;
        GC.KeepAlive(store);
        store = null;
        graphs = null;
        Mem.Snap();
        return new Result(sw.Elapsed.TotalSeconds, count, d, heap, lines);
    }

    public static Digest DigestOf(ITripleStore store)
    {
        var d = new Digest();
        foreach (var g in store.Graphs)
        {
            var name = Terms.Canon(g.Name);
            foreach (var t in g.Triples) d.Add(Terms.Canon(t.Subject), Terms.Canon(t.Predicate), Terms.Canon(t.Object), name);
        }
        return d;
    }
}

static class Mem
{
    public readonly record struct S(long Heap, long Ws);

    public static S Snap()
    {
        for (var i = 0; i < 2; i++) { GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
        using var p = Process.GetCurrentProcess();
        return new S(GC.GetTotalMemory(true), p.WorkingSet64);
    }

    public static long Peak() { using var p = Process.GetCurrentProcess(); return p.PeakWorkingSet64; }
}
