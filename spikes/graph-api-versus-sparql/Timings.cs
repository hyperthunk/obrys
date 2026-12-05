// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;

/// <summary>A generated tree of 2,000 concepts to depth 8 and 5,000 assets, the same tree as the property path spike. The times are observations only, never a pass condition.</summary>
static class Timings
{
    sealed record Variant(string Name, Func<Graph> Make, int Runs);

    public static void Run()
    {
        Rep.P("\n== timings, observations only");
        const int nC = 2000, nA = 5000, maxDepth = 8;
        var rnd = new Random(20261205);
        var parent = new int[nC]; var depth = new int[nC];
        parent[0] = -1;
        for (int i = 1; i < nC; i++)
        {
            int p;
            if (i <= maxDepth) p = i - 1;
            else do { p = rnd.Next(i); } while (depth[p] >= maxDepth);
            parent[i] = p; depth[i] = depth[p] + 1;
        }
        var typeOf = new int[nA];
        for (int j = 0; j < nA; j++) typeOf[j] = rnd.Next(nC);
        var children = Enumerable.Range(0, nC).Where(i => i > 0).ToLookup(i => parent[i]);
        var assetsOf = new int[nC]; foreach (var t in typeOf) assetsOf[t]++;
        int Under(int x) { int n = assetsOf[x]; foreach (var c in children[x]) n += Under(c); return n; }
        int Sub(int x) { int n = 1; foreach (var c in children[x]) n += Sub(c); return n; }

        var sb = new StringBuilder(Data.TrigPrefixes);
        for (int i = 0; i < nC; i++) sb.Append(i == 0 ? "ex:K0 a skos:Concept .\n" : $"ex:K{i} a skos:Concept ; skos:broader ex:K{parent[i]} .\n");
        for (int j = 0; j < nA; j++) sb.Append($"ex:s{j} ex:type ex:K{typeOf[j]} .\n");
        var ttl = sb.ToString();

        int big = children[0].OrderByDescending(Sub).First();
        int mid = Enumerable.Range(0, nC).Where(i => depth[i] == 4).OrderByDescending(Sub).First();
        int leaf = Enumerable.Range(0, nC).First(i => !children[i].Any() && depth[i] == maxDepth);
        var targets = new[] { ("root K0", 0), ($"largest child of root K{big}", big), ($"largest at depth 4 K{mid}", mid), ($"leaf at depth 8 K{leaf}", leaf) };
        long pairs = typeOf.Sum(t => (long)depth[t] + 1);
        Rep.P($"{nC} concepts, maximum depth {depth.Max()}, {nA} assets, {ttl.Split('\n').Length - 1} lines of Turtle. Pairs of an asset and an ancestor of its type, the type included: {pairs}");
        Rep.P("Milliseconds, median of the runs after one warm-up run, each answer checked against the count from the arrays.");

        var variants = new Variant[]
        {
            new("full indexing, the default `new Graph()`", () => new Graph(), 5),
            new("subject, predicate and object indexes only, `new TreeIndexedTripleCollection(false)`", () => new Graph(new TreeIndexedTripleCollection(false)), 5),
            new("no index, `NonIndexedGraph`", () => new NonIndexedGraph(), 2),
        };

        foreach (var v in variants)
        {
            var g = v.Make();
            var sw0 = Stopwatch.StartNew();
            new TurtleParser().Load(g, new StringReader(ttl));
            var load = sw0.ElapsedMilliseconds;
            var store = new TripleStore(); store.Add(g);
            var ds = new InMemoryDataset(store, false);
            var src = new GraphSrc(g);
            var broader = K.N("skos:broader"); var exType = K.N("ex:type");
            bool noIndex = v.Name.StartsWith("no index");
            Rep.P($"\n{v.Name}: {g.Triples.Count()} triples, loaded in {load} ms, triple collection {g.Triples.GetType().Name}");
            Rep.P("| question | graph API walk ms | answer | SPARQL ms | answer | SPARQL, other form ms | answer | expected |");
            Rep.P("|---|---|---|---|---|---|---|---|");

            (double ms, string val) Time(Func<string> f)
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    var val = f();
                    if (sw.ElapsedMilliseconds > 60000) return (sw.ElapsedMilliseconds, val + " (one run only)");
                    var ts = new List<double>();
                    for (int k = 0; k < v.Runs; k++) { var s2 = Stopwatch.StartNew(); val = f(); ts.Add(s2.Elapsed.TotalMilliseconds); }
                    ts.Sort(); return (ts[ts.Count / 2], val);
                }
                catch (Exception e) { return (-1, "ERR " + e.GetType().Name); }
            }
            string Cnt(string where)
            {
                var q = new SparqlQueryParser().ParseFromString(Data.SparqlPrefixes + $"SELECT (COUNT(*) AS ?n) WHERE {{ {where} }}");
                q.Timeout = noIndex ? 120000 : 300000;
                var rs = (SparqlResultSet)new LeviathanQueryProcessor(ds).ProcessQuery(q);
                return K.F(rs.Results[0]["n"]).Split('^')[0].Trim('"');
            }
            string Show((double ms, string val) r) => r.ms < 0 ? "-" : r.ms.ToString("0.0");

            // ancestors of every asset's type. Skipped with no index, where a first attempt had not finished the one run after 8 minutes
            if (v.Name.StartsWith("no index")) Rep.P("| ancestors of every asset's type, pairs | not run with no index, an earlier attempt had not finished this row in 8 minutes | | | | | | |");
            else
            {
                var api = Time(() =>
                {
                    long n = 0;
                    for (int j = 0; j < nA; j++)
                    {
                        var t = src.SP(K.N($"ex:s{j}"), exType).First().Object;
                        n += 1 + K.Reach(K.Up(src, broader), t).Count;
                    }
                    return n.ToString();
                });
                var sp = Time(() => Cnt("?a ex:type/skos:broader* ?anc"));
                Rep.P($"| ancestors of every asset's type, pairs | {Show(api)} | {api.val} | {Show(sp)} | {sp.val} | | | {pairs} |");
                Rep.Tick("timings-counts", v.Name, api.val == pairs.ToString() && sp.val == pairs.ToString());
            }
            foreach (var (name, x) in targets)
            {
                var nx = K.N($"ex:K{x}");
                var down = Time(() => (K.Reach(K.Down(src, broader), nx).Count + 1).ToString());
                var sd = Time(() => Cnt($"?c skos:broader* ex:K{x}"));
                var sd2 = Time(() => Cnt($"ex:K{x} ^skos:broader* ?c"));
                Rep.P($"| concepts under {name} | {Show(down)} | {down.val} | {Show(sd)} | {sd.val} | {Show(sd2)} | {sd2.val} | {Sub(x)} |");
                Rep.Tick("timings-counts", v.Name, down.val == Sub(x).ToString() && sd.val == Sub(x).ToString() && sd2.val == Sub(x).ToString());
                if (noIndex && x == 0) { Rep.P($"| assets under {name} | not run with no index, the same row had not finished in 12 minutes in an earlier attempt | | | | | | |"); continue; }
                if (noIndex && x == big) { Rep.P($"| assets under {name} | not run with no index | | | | | | |"); continue; }
                var assets = Time(() =>
                {
                    var d = K.Reach(K.Down(src, broader), nx); d.Add(nx);
                    return d.SelectMany(y => src.PO(exType, y)).Select(t => t.Subject).Distinct().Count().ToString();
                });
                var sa = Time(() => Cnt($"?a ex:type/skos:broader* ex:K{x}"));
                var sa2 = Time(() => Cnt($"ex:K{x} ^skos:broader*/^ex:type ?a"));
                Rep.P($"| assets under {name} | {Show(assets)} | {assets.val} | {Show(sa)} | {sa.val} | {Show(sa2)} | {sa2.val} | {Under(x)} |");
                Rep.Tick("timings-counts", v.Name, assets.val == Under(x).ToString() && sa.val == Under(x).ToString() && sa2.val == Under(x).ToString());
            }
        }
    }
}
