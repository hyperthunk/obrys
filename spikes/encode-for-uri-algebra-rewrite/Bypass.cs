// SPDX-License-Identifier: MPL-2.0
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Query.Optimisation;
using VDS.RDF.Storage;
using VDS.RDF.Update;

/// <summary>
/// Paths that may skip the optimiser, each run for a few representative cases. A cell is PASS (correct result), FAIL (wrong result),
/// REFUS (the verifier refused, correct for unreachable positions), or EXC. "ours" = defaults + EncodeFix + EncodeVerifier.
/// </summary>
static class Bypass
{
    static IAlgebraOptimiser[] Ours() => [.. LeviathanOptimiser.AlgebraOptimisers, new EncodeFix(), new EncodeVerifier()];
    static IAlgebraOptimiser[] OursLocal() => [new EncodeFix(), new EncodeVerifier()];

    public static void Run(List<Case> cases)
    {
        Console.WriteLine(); Console.WriteLine("=== BYPASS EXPERIMENTS ===");
        Case G(string id) => cases.First(c => c.Id == id);
        var qs = new[] { "q01", "q02", "q11a", "q12a", "q13e", "q14b" }.Select(G).ToArray();
        var us = new[] { "u01", "u19", "u25", "u23" }.Select(G).ToArray();

        void Q(string name, Func<Case, Outcome> run)
        {
            var cells = qs.Select(c => { var o = run(c); return c.Id + "=" + Harness.Judge(c, o) + (o.Rows == null ? "(" + Trim(o.Error) + ")" : ""); });
            Console.WriteLine($"  {name,-62} {string.Join("  ", cells)}");
        }
        void U(string name, Func<Case, Outcome> run)
        {
            var cells = us.Select(c => { var o = run(c); return c.Id + "=" + Harness.Judge(c, o) + (o.Rows == null ? "(" + Trim(o.Error) + ")" : ""); });
            Console.WriteLine($"  {name,-62} {string.Join("  ", cells)}");
        }

        Console.WriteLine("queries (cases " + string.Join(" ", qs.Select(c => c.Id)) + "; q14b is an unreachable position, REFUS is the right answer there)");
        Q("B0 control: options.AlgebraOptimisers = ours", c => Harness.RunQ(c, (st, ds, t, q) => new LeviathanQueryProcessor(ds, o => o.AlgebraOptimisers = Ours()).ProcessQuery(q)));
        Q("B1 options.AlgebraOptimisation = false, ours set", c => Harness.RunQ(c, (st, ds, t, q) => new LeviathanQueryProcessor(ds, o => { o.AlgebraOptimisers = Ours(); o.AlgebraOptimisation = false; }).ProcessQuery(q)));
        Q("B2 options.AlgebraOptimisers = null", c => Harness.RunQ(c, (st, ds, t, q) => new LeviathanQueryProcessor(ds, o => o.AlgebraOptimisers = null).ProcessQuery(q)));
        Q("B3 processor with default options", c => Harness.RunQ(c, (st, ds, t, q) => new LeviathanQueryProcessor(ds).ProcessQuery(q)));
        Q("B4 default options + query.AlgebraOptimisers = [fix, verifier]", c => Harness.RunQ(c, (st, ds, t, q) => { q.AlgebraOptimisers = OursLocal(); return new LeviathanQueryProcessor(ds).ProcessQuery(q); }));
        Q("B5 ProcessQuery(rdfHandler, resultsHandler, q), ours set", c => Harness.RunQ(c, (st, ds, t, q) =>
        {
            var p = new LeviathanQueryProcessor(ds, o => o.AlgebraOptimisers = Ours());
            var rs = new SparqlResultSet(); var g = new Graph();
            p.ProcessQuery(new VDS.RDF.Parsing.Handlers.GraphHandler(g), new VDS.RDF.Parsing.Handlers.ResultSetHandler(rs), q);
            return q.QueryType == SparqlQueryType.Construct || q.QueryType == SparqlQueryType.Describe ? g : rs;
        }));
        Q("B6 ProcessQueryAsync(q), ours set", c => Harness.RunQ(c, (st, ds, t, q) => new LeviathanQueryProcessor(ds, o => o.AlgebraOptimisers = Ours()).ProcessQueryAsync(q).GetAwaiter().GetResult()));
        Q("B7 ExplainQueryProcessor(ds), default options", c => Harness.RunQ(c, (st, ds, t, q) => new ExplainQueryProcessor(ds).ProcessQuery(q)));
        Q("B8 InMemoryManager(ds).Query(text), default", c => Harness.RunQ(c, (st, ds, t, q) => new InMemoryManager(ds).Query(t)));
        Q("B9 query parsed with QueryOptimisation=false, ours set (control for raw)", c => Harness.RunQ(c, (st, ds, t, q) =>
            new LeviathanQueryProcessor(ds, o => o.AlgebraOptimisers = Ours()).ProcessQuery(new SparqlQueryParser { QueryOptimisation = false }.ParseFromString(t))));
        Q("B10 one processor reused for the same parsed query twice (2nd run shown)", c => Harness.RunQ(c, (st, ds, t, q) =>
        {
            var p = new LeviathanQueryProcessor(ds, o => o.AlgebraOptimisers = Ours());
            p.ProcessQuery(q); return p.ProcessQuery(q);
        }));
        // global registration, then removal
        var gf = new EncodeFix(); var gv = new EncodeVerifier();
        LeviathanOptimiser.AddOptimiser(gf); LeviathanOptimiser.AddOptimiser(gv);
        try
        {
            Q("B11 global LeviathanOptimiser.AddOptimiser(fix, verifier), default processor", c => Harness.RunQ(c, (st, ds, t, q) => new LeviathanQueryProcessor(ds).ProcessQuery(q)));
            Q("B12 same global, ExplainQueryProcessor", c => Harness.RunQ(c, (st, ds, t, q) => new ExplainQueryProcessor(ds).ProcessQuery(q)));
            Q("B13 same global, InMemoryManager.Query", c => Harness.RunQ(c, (st, ds, t, q) => new InMemoryManager(ds).Query(t)));
            Q("B14 same global, options.AlgebraOptimisation = false", c => Harness.RunQ(c, (st, ds, t, q) => new LeviathanQueryProcessor(ds, o => o.AlgebraOptimisation = false).ProcessQuery(q)));
        }
        finally { LeviathanOptimiser.RemoveOptimiser(gf); LeviathanOptimiser.RemoveOptimiser(gv); }
        Console.WriteLine("  graph extension (IGraph.ExecuteQuery(text)) over one graph, BIND case, default wiring:");
        {
            var g = new Graph(); g.Assert(new Triple(g.CreateUriNode(new Uri("urn:s1")), g.CreateUriNode(new Uri("urn:seed:label")), g.CreateLiteralNode("a b/c:d")));
            var res = (SparqlResultSet)g.ExecuteQuery("SELECT ?e WHERE { <urn:s1> <urn:seed:label> ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }");
            var e = res.First()["e"];
            Console.WriteLine($"    result {Harness.Fmt(e)}   expected \"a%20b%2Fc%3Ad\"   {(e is ILiteralNode l && l.Value == Cases.EA && string.IsNullOrEmpty(l.Language) ? "PASS" : "FAIL")}");
        }

        Console.WriteLine("  pre-flight Guard.CheckQuery(q, optimisers, algebraOptimisation) residual counts for the wirings above (the caller supplies the wiring, it is not read from a processor):");
        foreach (var c in qs.Take(5))
        {
            // a fresh parse per measurement, because the fix rewrites EXISTS patterns in place on the query object
            SparqlQuery P() => new SparqlQueryParser().ParseFromString(c.Sparql);
            int B0 = Guard.CheckQuery(P(), Ours()).Count, B1 = Guard.CheckQuery(P(), Ours(), false).Count, B2 = Guard.CheckQuery(P(), null).Count, B3 = Guard.CheckQuery(P(), LeviathanOptimiser.AlgebraOptimisers.ToArray()).Count;
            Console.WriteLine($"    {c.Id,-5} ours={B0}  ours but AlgebraOptimisation=false={B1}  optimisers=null={B2}  default wiring={B3}");
        }

        Console.WriteLine();
        Console.WriteLine("updates (cases " + string.Join(" ", us.Select(c => c.Id)) + "; u23 is an unreachable position, REFUS is the right answer there)");
        void Upd(SparqlUpdateCommandSet cmds, LeviathanUpdateProcessor p) => p.ProcessCommandSet(cmds);
        U("U0 control: cmds.AlgebraOptimisers + options.AlgebraOptimisers", c => Harness.RunU(c, (st, ds, t, cmds) => { cmds.AlgebraOptimisers = OursLocal(); Upd(cmds, new LeviathanUpdateProcessor(ds, o => o.AlgebraOptimisers = Ours())); }));
        U("U1 only cmds.AlgebraOptimisers (options default)", c => Harness.RunU(c, (st, ds, t, cmds) => { cmds.AlgebraOptimisers = OursLocal(); Upd(cmds, new LeviathanUpdateProcessor(ds)); }));
        U("U2 only options.AlgebraOptimisers (cmds default)", c => Harness.RunU(c, (st, ds, t, cmds) => Upd(cmds, new LeviathanUpdateProcessor(ds, o => o.AlgebraOptimisers = Ours()))));
        U("U3 neither (default processor, default cmds)", c => Harness.RunU(c, (st, ds, t, cmds) => Upd(cmds, new LeviathanUpdateProcessor(ds))));
        U("U4 ProcessCommand(cmd) per command, both set", c => Harness.RunU(c, (st, ds, t, cmds) =>
        {
            cmds.AlgebraOptimisers = OursLocal(); var p = new LeviathanUpdateProcessor(ds, o => o.AlgebraOptimisers = Ours());
            for (int i = 0; i < cmds.CommandCount; i++) p.ProcessCommand(cmds[i]);
        }));
        U("U5 TripleStore.ExecuteUpdate(commandSet), cmds.AlgebraOptimisers set", c => Harness.RunU(c, (st, ds, t, cmds) => { cmds.AlgebraOptimisers = OursLocal(); st.ExecuteUpdate(cmds); }));
        U("U6 TripleStore.ExecuteUpdate(text)", c => Harness.RunU(c, (st, ds, t, cmds) => st.ExecuteUpdate(t)));
        U("U7 InMemoryManager(ds).Update(text)", c => Harness.RunU(c, (st, ds, t, cmds) => new InMemoryManager(ds).Update(t)));
        U("U8 ProcessCommandSet with options.AlgebraOptimisation = false, both set", c => Harness.RunU(c, (st, ds, t, cmds) => { cmds.AlgebraOptimisers = OursLocal(); Upd(cmds, new LeviathanUpdateProcessor(ds, o => { o.AlgebraOptimisers = Ours(); o.AlgebraOptimisation = false; })); }));
        U("U9 ProcessCommandSet, cmds.AlgebraOptimisers = null, options ours", c => Harness.RunU(c, (st, ds, t, cmds) => { cmds.AlgebraOptimisers = null; Upd(cmds, new LeviathanUpdateProcessor(ds, o => o.AlgebraOptimisers = Ours())); }));
        var sf = new EncodeFix(); var sv = new EncodeVerifier(); var lf = new EncodeFix(); var lv = new EncodeVerifier();
        SparqlOptimiser.Default.AddOptimiser(sf); SparqlOptimiser.Default.AddOptimiser(sv); LeviathanOptimiser.AddOptimiser(lf); LeviathanOptimiser.AddOptimiser(lv);
        try
        {
            U("U10 globals SparqlOptimiser.Default + LeviathanOptimiser, default processor", c => Harness.RunU(c, (st, ds, t, cmds) => Upd(cmds, new LeviathanUpdateProcessor(ds))));
            U("U11 same globals, TripleStore.ExecuteUpdate(text)", c => Harness.RunU(c, (st, ds, t, cmds) => st.ExecuteUpdate(t)));
            U("U12 same globals, InMemoryManager.Update(text)", c => Harness.RunU(c, (st, ds, t, cmds) => new InMemoryManager(ds).Update(t)));
        }
        finally { SparqlOptimiser.Default.RemoveOptimiser(sf); SparqlOptimiser.Default.RemoveOptimiser(sv); LeviathanOptimiser.RemoveOptimiser(lf); LeviathanOptimiser.RemoveOptimiser(lv); }
        Console.WriteLine();
        Console.WriteLine("globals removed again. Only this process was affected, nothing persisted.");
    }

    static string Trim(string s) => s.Length > 90 ? s[..90] + "..." : s;
}
