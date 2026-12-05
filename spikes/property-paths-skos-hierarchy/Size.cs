// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Text;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;

/// <summary>A generated tree of 2,000 concepts to depth 8 and 5,000 assets. The times are observations only, never a pass condition.</summary>
static class Size
{
    public static void Run(Action<string> P)
    {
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
        for (int i = 0; i < nC; i++) sb.Append(i == 0 ? $"ex:K0 a skos:Concept .\n" : $"ex:K{i} a skos:Concept ; skos:broader ex:K{parent[i]} .\n");
        for (int j = 0; j < nA; j++) sb.Append($"ex:s{j} ex:type ex:K{typeOf[j]} .\n");
        var trig = sb.ToString();

        // the targets: the root, the largest child of the root, one at depth 4, a leaf
        int big = children[0].OrderByDescending(Sub).First();
        int mid = Enumerable.Range(0, nC).Where(i => depth[i] == 4).OrderByDescending(Sub).First();
        int leaf = Enumerable.Range(0, nC).First(i => !children[i].Any() && depth[i] == maxDepth);
        var targets = new[] { ("root", 0), ("largest child of root", big), ("largest at depth 4", mid), ("leaf at depth 8", leaf) };
        int maxD = depth.Max();
        P($"generated {nC} concepts, maximum depth {maxD}, {nA} assets, {trig.Split('\n').Length - 1} lines of TriG");
        P("concept K0 is the root. Times are milliseconds for one run after one warm-up run, median of 5. An observation, never a pass condition.");

        var store = new VDS.RDF.TripleStore();
        new TriGParser().Load(store, new StringReader(trig));
        var ds = new InMemoryDataset(store, false);

        (long ms, string val, string err) Time(string sparql, Mode m)
        {
            var q = new SparqlQueryParser { QueryOptimisation = m.ParseOpt }.ParseFromString(Data.SparqlPrefixes + sparql);
            q.Timeout = 120000;
            var proc = new LeviathanQueryProcessor(ds, o => o.AlgebraOptimisation = m.AlgOpt);
            string once() { var rs = (SparqlResultSet)proc.ProcessQuery(q); return Engine.Fmt(rs.Results[0]["n"]); }
            string v = null; var times = new List<long>();
            try
            {
                v = once();
                for (int k = 0; k < 5; k++) { var sw = Stopwatch.StartNew(); v = once(); times.Add(sw.ElapsedMilliseconds); }
            }
            catch (Exception e) { return (0, null, e.GetType().Name + ": " + e.Message.Split('\n')[0]); }
            times.Sort(); return (times[2], v, null);
        }

        int ok = 0, bad = 0;
        P("| target (subtree size, assets under it) | query form | mode | ms | count | expected | result |");
        P("|---|---|---|---|---|---|---|");
        foreach (var (name, x) in targets)
        {
            int want = Under(x);
            var forms = new (string name, string q)[]
            {
                ("object end constant, `?a ex:type/skos:broader* K`", $"SELECT (COUNT(*) AS ?n) WHERE {{ ?a ex:type/skos:broader* ex:K{x} }}"),
                ("subject end constant, `K ^skos:broader*/^ex:type ?a`", $"SELECT (COUNT(*) AS ?n) WHERE {{ ex:K{x} ^skos:broader*/^ex:type ?a }}"),
                ("join, type then path", $"SELECT (COUNT(*) AS ?n) WHERE {{ ?a ex:type ?t . ?t skos:broader* ex:K{x} }}"),
                ("join, path then type", $"SELECT (COUNT(*) AS ?n) WHERE {{ ?t skos:broader* ex:K{x} . ?a ex:type ?t }}"),
            };
            foreach (var (fname, q) in forms)
                foreach (var m in new[] { Engine.Modes[0], Engine.Modes[3] })
                {
                    var (ms, val, err) = Time(q, m);
                    bool pass = err == null && val == want.ToString();
                    if (pass) ok++; else bad++;
                    P($"| {name} (K{x}, {Sub(x)}, {want}) | {fname} | {m.Name} | {(err == null ? ms.ToString() : "-")} | {val ?? err} | {want} | {(pass ? "PASS" : "FAIL")} |");
                }
        }
        // all pairs
        long pairs = depth.Sum(d => (long)d);
        foreach (var m in new[] { Engine.Modes[0], Engine.Modes[3] })
        {
            var (ms, val, err) = Time("SELECT (COUNT(*) AS ?n) WHERE { ?t skos:broader+ ?anc }", m);
            bool pass = err == null && val == pairs.ToString();
            if (pass) ok++; else bad++;
            P($"| all pairs | `?t skos:broader+ ?anc`, both ends variable | {m.Name} | {(err == null ? ms.ToString() : "-")} | {val ?? err} | {pairs} | {(pass ? "PASS" : "FAIL")} |");
        }
        P($"size checks: {ok} PASS, {bad} FAIL");
    }
}
