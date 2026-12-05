// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using VDS.RDF;
using VDS.RDF.Query.Datasets;

/// <summary>Changing the graph between walks, changing it during an enumeration, and reading it from several threads.</summary>
static class Mutation
{
    static string Try(Func<string> f)
    {
        try { return f(); } catch (Exception e) { return "EXCEPTION " + e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
    }

    public static void Run()
    {
        Rep.P("\n== mutation");
        var store = K.StoreFromTrig(Data.ToTrig(Data.Triples(false)));
        var g = K.DefaultGraph(store);
        var ds = new InMemoryDataset(store, false);
        var src = new GraphSrc(g);
        var broader = K.N("skos:broader");
        var ch0 = K.N("ex:Ch0");
        var chain = Enumerable.Range(1, 6).Select(i => "ex:Ch" + i).ToList();
        var link = new Triple(K.N("ex:Ch6"), broader, K.N("ex:Technology"));

        void Step(string name, IEnumerable<string> expected)
            => Rep.Check("mutation", "FLAT/IGraph", name, expected,
                () => K.Render(K.Reach(K.Up(src, broader), ch0)),
                ("S+", () => K.Sparql(ds, "ex:Ch0 skos:broader+ ?o", ["o"])));

        Step("before", chain);
        // a query object parsed once and run before and after, to see whether the processor keeps anything
        var parsed = new VDS.RDF.Parsing.SparqlQueryParser().ParseFromString(Data.SparqlPrefixes + "SELECT ?o WHERE { ex:Ch0 skos:broader+ ?o }");
        var proc = new VDS.RDF.Query.LeviathanQueryProcessor(ds);
        int Run1() => ((VDS.RDF.Query.SparqlResultSet)proc.ProcessQuery(parsed)).Results.Count;
        var r0 = Run1();
        Rep.P($"one parsed query and one processor, run before the change: {r0} rows");
        Rep.P("assert Ch6 broader Technology returned " + g.Assert(link));
        Step("after adding Ch6 broader Technology", chain.Append("ex:Technology"));
        var r1 = Run1();
        Rep.P("assert the same triple again returned " + g.Assert(link));
        Rep.P("retract it returned " + g.Retract(link));
        Step("after removing it", chain);
        var r2 = Run1();
        Rep.P($"the same parsed query and processor, run after adding and after removing: {r1} rows then {r2} rows (before: {r0})");
        Rep.Tick("mutation", "processor-reuse", r0 == 6 && r1 == 7 && r2 == 6);

        // what the lookup returns
        var res = g.GetTriplesWithSubjectPredicate(ch0, broader);
        Rep.P("runtime type of GetTriplesWithSubjectPredicate: " + res.GetType().FullName);
        var cnt0 = res.Count();
        g.Assert(new Triple(ch0, broader, K.N("ex:Technology")));
        var cnt1 = res.Count();
        g.Retract(new Triple(ch0, broader, K.N("ex:Technology")));
        Rep.P($"count held in the returned object, before adding a second broader for Ch0: {cnt0}, after: {cnt1}. It is a live view and not a snapshot");
        var wp = g.GetTriplesWithPredicate(broader);
        Rep.P("runtime type of GetTriplesWithPredicate: " + wp.GetType().FullName);
        Rep.P("runtime type of g.Triples: " + g.Triples.GetType().FullName);

        // enumeration with mutation
        Rep.P("retract each triple of GetTriplesWithSubject(Ch1) while enumerating it: " + Try(() =>
        { int n = 0; foreach (var t in g.GetTriplesWithSubject(K.N("ex:Ch1"))) { g.Retract(t); n++; } return $"no exception, {n} retracted"; }));
        g.Assert(new Triple(K.N("ex:Ch1"), broader, K.N("ex:Ch2"))); g.Assert(new Triple(K.N("ex:Ch1"), K.N("rdf:type"), K.N("skos:Concept")));
        Rep.P("the same through ToList(): " + Try(() =>
        { int n = 0; foreach (var t in g.GetTriplesWithSubject(K.N("ex:Ch1")).ToList()) { g.Retract(t); n++; } return $"no exception, {n} retracted"; }));
        g.Assert(new Triple(K.N("ex:Ch1"), broader, K.N("ex:Ch2"))); g.Assert(new Triple(K.N("ex:Ch1"), K.N("rdf:type"), K.N("skos:Concept")));
        Rep.P("retract every triple while enumerating g.Triples: " + Try(() =>
        { var total = g.Triples.Count(); int n = 0; foreach (var t in g.Triples) { g.Retract(t); n++; } return $"no exception, {n} visited of {total}, {g.Triples.Count()} left"; }));
        // put the data back for the cases below
        new VDS.RDF.Parsing.TriGParser().Load(store, new StringReader(Data.ToTrig(Data.Triples(false))));
        Rep.P("assert a new broader triple while enumerating GetTriplesWithPredicate(broader): " + Try(() =>
        { int n = 0; foreach (var t in g.GetTriplesWithPredicate(broader)) { g.Assert(new Triple(K.N("ex:Extra" + n), broader, K.N("ex:Technology"))); if (++n > 3) break; } return $"no exception, {n} asserted"; }));
        Rep.P("assert while enumerating the SPARQL result of a path: " + Try(() =>
        {
            var rs = (VDS.RDF.Query.SparqlResultSet)new VDS.RDF.Query.LeviathanQueryProcessor(ds).ProcessQuery(new VDS.RDF.Parsing.SparqlQueryParser().ParseFromString(Data.SparqlPrefixes + "SELECT ?s WHERE { ?s skos:broader ?o }"));
            int n = 0; foreach (var r in rs) { g.Assert(new Triple(K.N("ex:More" + n), broader, K.N("ex:Technology"))); n++; }
            return $"no exception, {n} asserted while reading {rs.Count} rows";
        }));
    }

    public static void Threads()
    {
        Rep.P("\n== concurrent readers, no writer");
        var store = K.StoreFromTrig(Data.ToTrig(Data.Triples(false)));
        var g = K.DefaultGraph(store);
        var ds = new InMemoryDataset(store, false);
        var src = new GraphSrc(g);
        var broader = K.N("skos:broader");
        var expected = Oracle.PlusTable.ToDictionary(kv => "ex:" + kv.Key, kv => string.Join(" ", kv.Value.Select(x => "ex:" + x).OrderBy(x => x, StringComparer.Ordinal)));
        var concepts = Data.Concepts.Select(c => "ex:" + c).ToArray();
        const int threads = 8, rounds = 300;
        long mismatches = 0, exceptions = 0, walks = 0;
        var sw = Stopwatch.StartNew();
        var ts = Enumerable.Range(0, threads).Select(_ => new Thread(() =>
        {
            for (int r = 0; r < rounds; r++)
                foreach (var c in concepts)
                {
                    try
                    {
                        var got = string.Join(" ", K.Render(K.Reach(K.Up(src, broader), K.N(c))));
                        Interlocked.Increment(ref walks);
                        if (got != (expected.TryGetValue(c, out var e) ? e : "")) Interlocked.Increment(ref mismatches);
                    }
                    catch { Interlocked.Increment(ref exceptions); }
                }
        })).ToList();
        ts.ForEach(t => t.Start()); ts.ForEach(t => t.Join());
        Rep.P($"graph API walks: {threads} threads x {rounds} rounds x {concepts.Length} concepts = {walks} walks in {sw.ElapsedMilliseconds} ms, {mismatches} differ from the oracle, {exceptions} exceptions");
        Rep.Tick("threads", "graph walk", mismatches == 0 && exceptions == 0);

        long sm = 0, se = 0, sq = 0;
        sw.Restart();
        var qs = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
        {
            for (int r = 0; r < 20; r++)
                foreach (var c in new[] { "ex:Postgres", "ex:Ch0", "ex:DiaBottom", "ex:Kafka" })
                {
                    try
                    {
                        var got = string.Join(" ", K.Sparql(ds, $"{c} skos:broader/skos:broader* ?o", ["o"]));
                        Interlocked.Increment(ref sq);
                        if (got != (expected.TryGetValue(c, out var e) ? e : "")) Interlocked.Increment(ref sm);
                    }
                    catch { Interlocked.Increment(ref se); }
                }
        })).ToList();
        qs.ForEach(t => t.Start()); qs.ForEach(t => t.Join());
        Rep.P($"SPARQL, a new processor per query over one shared dataset: 4 threads, {sq} queries in {sw.ElapsedMilliseconds} ms, {sm} differ from the oracle, {se} exceptions");
        Rep.Tick("threads", "sparql", sm == 0 && se == 0);
    }
}
