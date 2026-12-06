// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using VDS.RDF;

/// Part 1, question 6. Throughput of the boundary on a load of 100,000 triples with 0, 10 and 100 percent of subject and object IRIs needing encoding, and the memory the held form costs.
static class Cost
{
    const int Triples = 100_000;
    const long Budget = 2L * 1024 * 1024 * 1024;

    /// A Turtle document of the size asked, with the given share of subject and object IRIs outside ASCII. Predicates are ASCII. Each subject has five triples.
    static string Document(int percent)
    {
        var sb = new StringBuilder(Triples * 90);
        for (int i = 0; i < Triples; i++)
        {
            bool sOdd = (i / 5) % 100 < percent, oOdd = i % 100 < percent;
            sb.Append(sOdd ? $"<http://example.org/r/é{i / 5}>" : $"<http://example.org/r/e{i / 5}>")
              .Append($" <http://example.org/p{i % 5}> ")
              .Append(oOdd ? $"<http://example.org/o/é{i}>" : $"<http://example.org/o/e{i}>")
              .Append(" .\n");
        }
        return sb.ToString();
    }

    /// Refuses a step when the machine has less than the budget free above 40 percent of what it has, so the run stays within 60 percent of available memory.
    static bool Room(string step)
    {
        var free = Rep.Available();
        bool ok = free == 0 || Budget < free * 0.6;
        Rep.P($"  memory available before {step}: {free / (1024 * 1024)} MiB{(ok ? "" : ", step skipped")}");
        return ok;
    }

    static double Median(List<double> xs) { xs.Sort(); return xs[xs.Count / 2]; }

    /// The managed heap after a full collection. The engine interns every Uri it makes in a static cache, so the cache is emptied before each baseline and a load is measured with the cache entries it makes, as the store would hold them.
    static long Baseline() { UriFactory.Clear(); return Heap(); }

    static long Heap() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return GC.GetTotalMemory(true); }

    /// One load through the boundary, measured in a method of its own so that nothing it made is alive when the next baseline is taken.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static (double rewriteMs, double loadMs, double decodeMs, long heap, int grown, int count) Held(string text)
    {
        long h0 = Baseline();
        var sw = Stopwatch.StartNew();
        Rewrite.Functions = true;
        var rewritten = Rewrite.Text(text, Lang.Turtle);
        var rewriteMs = sw.Elapsed.TotalMilliseconds;
        int grown = rewritten.Length - text.Length;
        var st = new Store(Mode.Ships);
        sw.Restart();
        st.Load(rewritten, Lang.Turtle);
        var loadMs = sw.Elapsed.TotalMilliseconds;
        rewritten = null;
        long heap = Heap() - h0;
        sw.Restart();
        long chars = 0;
        foreach (var g in st.Triples.Graphs)
            foreach (var t in g.Triples)
                foreach (var n in new[] { t.Subject, t.Predicate, t.Object })
                    if (n is IUriNode u) chars += Codec.Decode(u.Uri.OriginalString).Length;
        var decodeMs = sw.Elapsed.TotalMilliseconds;
        return (rewriteMs, loadMs, decodeMs, heap, grown, st.Triples.Graphs.Sum(g => g.Triples.Count));
    }

    /// The same text loaded by the engine as it ships.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static (double loadMs, long heap) Ships(string text)
    {
        long h0 = Baseline();
        var st = new Store(Mode.Ships);
        var sw = Stopwatch.StartNew();
        st.Load(text, Lang.Turtle);
        var ms = sw.Elapsed.TotalMilliseconds;
        long heap = Heap() - h0;
        GC.KeepAlive(st);
        return (ms, heap);
    }

    public static void Run()
    {
        Fn.Register();
        Rep.P($"\n== 6. Cost on a load of {Triples:N0} triples, Turtle, median of 3 runs");
        Rep.P("| IRIs needing encoding | held | rewrite ms | parse and load ms | load on the engine as it ships ms | decode every quad ms | text grows | heap held MiB | heap as it ships MiB |");
        Rep.P("|---|---|---|---|---|---|---|---|---|");
        foreach (var (percent, all) in new[] { (0, false), (10, false), (100, false), (0, true) })
        {
            if (!Room($"{percent} percent{(all ? ", every IRI encoded" : "")}")) continue;
            Codec.All = all;
            try
            {
                var text = Document(percent);
                var rewrite = new List<double>(); var load = new List<double>(); var ships = new List<double>(); var decode = new List<double>();
                long heldHeap = 0, shipsHeap = 0; int grown = 0;
                for (int run = 0; run < 3; run++)
                {
                    var held = Held(text);
                    rewrite.Add(held.rewriteMs); load.Add(held.loadMs); decode.Add(held.decodeMs);
                    (heldHeap, grown) = (held.heap, held.grown);
                    Rep.Check(held.count == Triples, $"{percent} percent: every triple held");
                    var plain = Ships(text);
                    ships.Add(plain.loadMs); shipsHeap = plain.heap;
                }
                Rep.P($"| {percent} | {(all ? "every IRI encoded" : "encoded where needed")} | {Median(rewrite):F0} | {Median(load):F0} | {Median(ships):F0} | {Median(decode):F0} | {100.0 * grown / text.Length:F0} percent | {heldHeap / 1048576.0:F0} | {shipsHeap / 1048576.0:F0} |");
            }
            finally { Codec.All = false; }
        }

        // The codec alone, one IRI at a time.
        Rep.P("\nThe codec alone, over 100,000 IRIs, median of 3:");
        foreach (var odd in new[] { false, true })
        {
            var iris = Enumerable.Range(0, 100_000).Select(i => odd ? $"http://example.org/r/é{i}" : $"http://example.org/r/e{i}").ToList();
            var enc = new List<double>(); var dec = new List<double>();
            List<string> held = null;
            for (int run = 0; run < 3; run++)
            {
                var sw = Stopwatch.StartNew();
                held = iris.Select(Codec.Encode).ToList();
                enc.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                var back = held.Select(Codec.Decode).ToList();
                dec.Add(sw.Elapsed.TotalMilliseconds);
                Rep.Check(back.SequenceEqual(iris), "codec round trip");
            }
            Rep.P($"- {(odd ? "outside ASCII" : "ASCII")}: encode {Median(enc) * 1e6 / iris.Count:F0} ns, decode {Median(dec) * 1e6 / iris.Count:F0} ns an IRI, held length {held.Average(h => h.Length):F1} against {iris.Average(s => s.Length):F1} characters");
        }
    }
}
