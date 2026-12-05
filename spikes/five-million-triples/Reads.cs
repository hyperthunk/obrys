// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using VDS.RDF;

/// <summary>
/// The evaluator's walks over the asserted triples of the union view. Breadth first with a visited set, one or more steps, objects that are
/// not IRIs ignored, no reasoner. The start is in the result only when a step leads back to it.
/// </summary>
static class Walk
{
    public static readonly IUriNode Broader = new UriNode(new Uri(Model.Skos + "broader"));
    public static readonly IUriNode ClassifiedAs = new UriNode(new Uri(Model.Ns + "classifiedAs"));

    static HashSet<INode> Reach(Func<INode, IEnumerable<INode>> step, INode start)
    {
        var seen = new HashSet<INode>();
        var q = new Queue<INode>();
        foreach (var x in step(start)) if (seen.Add(x)) q.Enqueue(x);
        while (q.Count > 0) foreach (var y in step(q.Dequeue())) if (seen.Add(y)) q.Enqueue(y);
        return seen;
    }

    public static HashSet<INode> Ancestors(TripleStore st, INode c) =>
        Reach(n => st.GetTriplesWithSubjectPredicate(n, Broader).Select(t => t.Object).OfType<IUriNode>().ToList(), c);

    public static HashSet<INode> Descendants(TripleStore st, INode c) =>
        Reach(n => st.GetTriplesWithPredicateObject(Broader, n).Select(t => t.Subject).OfType<IUriNode>().ToList(), c);

    /// <summary>Assets typed by the concept or by a concept beneath it.</summary>
    public static HashSet<INode> AssetsUnder(TripleStore st, INode c)
    {
        var d = Descendants(st, c);
        d.Add(c);
        var assets = new HashSet<INode>();
        foreach (var x in d) foreach (var t in st.GetTriplesWithPredicateObject(ClassifiedAs, x)) assets.Add(t.Subject);
        return assets;
    }
}

static class Reads
{
    static long Pct(long[] sorted, double p) => sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(p * sorted.Length) - 1)];

    /// <summary>Times each call over the items, after one untimed pass over the first few. Prints the median and the 95th percentile.</summary>
    static void Bench<T>(string name, IReadOnlyList<T> items, Func<T, long> op, int warm, int passes)
    {
        for (var i = 0; i < Math.Min(warm, items.Count); i++) op(items[i]);
        var ticks = new List<long>();
        long results = 0;
        for (var p = 0; p < passes; p++)
            foreach (var it in items)
            {
                var t0 = Stopwatch.GetTimestamp();
                results += op(it);
                ticks.Add(Stopwatch.GetTimestamp() - t0);
            }
        var a = ticks.ToArray();
        Array.Sort(a);
        double ms(long t) => t * 1000.0 / Stopwatch.Frequency;
        Console.WriteLine($"  read {name,-34} calls {a.Length,6}  median {ms(Pct(a, 0.5)),10:0.000} ms  p95 {ms(Pct(a, 0.95)),10:0.000} ms  mean result {results / (double)a.Length,10:0.0}");
    }

    public static IUriNode U(string iri) => new UriNode(new Uri(iri));

    public static void Run(TripleStore st, Model m, bool light, bool check, bool minimal = false)
    {
        var kids = m.Children();
        var n = 1;
        int Sample(long i, long salt) => (int)(m.H(i, salt) % (ulong)m.Concepts);
        var anyConcepts = Enumerable.Range(0, minimal ? 3 : light ? 5 : 300).Select(i => Sample(i, 100)).ToList();
        int Pick(int level, int i)
        {
            var size = Model.LevelSizes[level];
            return m.LevelStart[level] + (int)(m.H(i, 200 + level) % (ulong)size);
        }
        var bands = new (string, int)[] { ("level 2 concept", 2), ("level 4 concept", 4), ("level 7 concept", 7) };
        var assetSample = Enumerable.Range(0, minimal ? 3 : light ? 5 : 5000).Select(i => (long)(m.H(i, 300) % (ulong)m.Assets)).ToList();
        var ownerSample = Enumerable.Range(0, light ? 3 : 300).Select(i => (int)(m.H(i, 301) % Model.Owners)).ToList();
        var conceptSample = Enumerable.Range(0, light ? 3 : 1000).Select(i => Sample(i, 302)).ToList();
        var bad = new List<string>();

        Bench("ancestors of a concept", anyConcepts, c =>
        {
            var r = Walk.Ancestors(st, U(Model.ConceptIri(c)[1..^1]));
            if (check && !r.Select(x => ((IUriNode)x).Uri.AbsoluteUri).ToHashSet().SetEquals(m.OracleAncestors(c).Select(x => Model.ConceptIri(x)[1..^1]))) bad.Add("ancestors " + c);
            return r.Count;
        }, light ? 0 : 20, n);

        foreach (var (label, level) in bands)
        {
            if (minimal && level != 7) continue;
            var items = Enumerable.Range(0, minimal ? 1 : light ? (level == 2 ? 1 : 2) : 30).Select(i => Pick(level, i)).ToList();
            Bench($"assets typed at or beneath, {label}", items, c =>
            {
                var r = Walk.AssetsUnder(st, U(Model.ConceptIri(c)[1..^1]));
                if (check && r.Count != m.OracleAssetsUnder(c, kids)) bad.Add($"assets under {c}: {r.Count} against {m.OracleAssetsUnder(c, kids)}");
                return r.Count;
            }, light ? 0 : 2, light ? 1 : 3);
        }

        Bench("subject and predicate (asset, owner)", assetSample, i => st.GetTriplesWithSubjectPredicate(U(Model.AssetIri(i)[1..^1]), U(Model.Ns + "owner")).Count(), light ? 0 : 200, n);
        Bench("predicate and object (owner)", ownerSample, k => st.GetTriplesWithPredicateObject(U(Model.Ns + "owner"), U(Model.Ex + "owner/" + k)).Count(), light ? 0 : 20, n);
        Bench("predicate and object (classifiedAs)", conceptSample, c => st.GetTriplesWithPredicateObject(Walk.ClassifiedAs, U(Model.ConceptIri(c)[1..^1])).Count(), light ? 0 : 20, n);
        Bench("subject and predicate (concept, broader)", conceptSample, c => st.GetTriplesWithSubjectPredicate(U(Model.ConceptIri(c)[1..^1]), Walk.Broader).Count(), light ? 0 : 200, n);
        if (check) Console.WriteLine(bad.Count == 0 ? "  walks agree with the generator's own tables" : "  WALKS DISAGREE: " + string.Join("; ", bad.Take(5)));
    }

    /// <summary>Lookups that only the single-term indexes serve, by subject alone and by object alone.</summary>
    public static void Scans(TripleStore st, Model m)
    {
        var assets = Enumerable.Range(0, 20).Select(i => (long)(m.H(i, 400) % (ulong)m.Assets)).ToList();
        var concepts = Enumerable.Range(0, 20).Select(i => (int)(m.H(i, 401) % (ulong)m.Concepts)).ToList();
        Console.WriteLine("  reads that need a single-term index");
        Bench("subject alone (asset)", assets, i => st.GetTriplesWithSubject(U(Model.AssetIri(i)[1..^1])).Count(), 0, 1);
        Bench("object alone (concept)", concepts, c => st.GetTriplesWithObject(U(Model.ConceptIri(c)[1..^1])).Count(), 0, 1);
    }

    /// <summary>Asserts and retracts a 100-quad batch (ten assets) many times at full size. The nodes of the retraction are separate objects with the same values.</summary>
    public static void Writes(TripleStore st, Model m, int batches)
    {
        var byName = st.Graphs.ToDictionary(g => Terms.Canon(g.Name));
        var before = Loaders.CountOf(st);
        var asserts = new List<long>(); var retracts = new List<long>();
        var apart = 0;
        for (var b = 0; b < batches; b++)
        {
            List<Q> quads = Enumerable.Range(0, 10).SelectMany(j => m.AssetQuads(m.Assets + 1000 + b * 10 + j)).ToList();
            Dictionary<string, List<Triple>> Build() => quads.GroupBy(q => q.G).ToDictionary(g => g.Key, g => g.Select(Terms.T).ToList());
            var add = Build(); var del = Build();
            var t0 = Stopwatch.GetTimestamp();
            foreach (var (g, ts) in add) byName[g].Assert(ts);
            var t1 = Stopwatch.GetTimestamp();
            foreach (var (g, ts) in del) byName[g].Retract(ts);
            var t2 = Stopwatch.GetTimestamp();
            if (b > 0) { asserts.Add(t1 - t0); retracts.Add(t2 - t1); }   // the first batch warms the code
            if (quads.Count != 100) apart++;
        }
        var after = Loaders.CountOf(st);
        double ms(long t) => t * 1000.0 / Stopwatch.Frequency;
        var a = asserts.Order().ToArray(); var r = retracts.Order().ToArray();
        Console.WriteLine($"  write 100 quads, assert  batches {a.Length}  median {ms(Pct(a, 0.5)):0.000} ms  p95 {ms(Pct(a, 0.95)):0.000} ms");
        Console.WriteLine($"  write 100 quads, retract batches {r.Length}  median {ms(Pct(r, 0.5)):0.000} ms  p95 {ms(Pct(r, 0.95)):0.000} ms");
        Console.WriteLine($"  write count before {before}, after {after}, {(before == after && apart == 0 ? "restored" : "NOT RESTORED")}");
    }
}
