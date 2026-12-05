// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Reflection;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Query.Inference;

/// <summary>What a question is, how the oracle answers it and the four ways of asking it once the data holds inferred triples.</summary>
sealed record Domain(string Name, string Trig, string[] Items, Func<string, IEnumerable<string>> Expected,
    Func<ISrc, string, IEnumerable<string>> Api1, Func<ISrc, string, IEnumerable<string>> Walk,
    string Sparql1, string SparqlPath, string Var,
    Func<IInferenceEngine> Auto, Func<IInferenceEngine> Static);

static class Reasoners
{
    static readonly string[] Cyclic = ["ex:CycA", "ex:CycB", "ex:CycC", "ex:Self"];
    static readonly string[] SkosItems = ["Technology", "Database", "RelationalDatabase", "GraphDatabase", "Messaging", "DiaLeft", "DiaRight", "DiaTop", "Ch3"];

    /// <summary>The small SKOS data without the cycle and the self-loop, so that the SKOS reasoner can be applied in this process.</summary>
    public static string AcyclicTrig() =>
        Data.ToTrig(Data.Triples(false).Where(t => !(t.P == "skos:broader" && Cyclic.Contains(t.S))).ToList());

    static HashSet<string> SkosAssetsUnder(string x)
    {
        var r = new HashSet<string>();
        var anc = Oracle.PlusTable.Where(kv => !Cyclic.Contains("ex:" + kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var (a, t) in Data.TypeOf())
            if (t == "ex:" + x || (anc.TryGetValue(t[3..], out var an) && an.Contains(x))) r.Add(a);
        return r;
    }

    public static Domain Skos() => new("SKOS assets under a concept", AcyclicTrig(), SkosItems,
        x => SkosAssetsUnder(x),
        (s, x) => K.Render(s.PO(K.N("ex:type"), K.N("ex:" + x)).Select(t => t.Subject)),
        (s, x) =>
        {
            var n = K.N("ex:" + x);
            var d = K.Reach(K.Down(s, K.N("skos:broader")), n); d.Add(n);
            return K.Render(d.SelectMany(y => s.PO(K.N("ex:type"), y)).Select(t => t.Subject));
        },
        "?a ex:type ex:{0}", "?a ex:type/skos:broader* ex:{0}", "a",
        () => new SkosReasoner(), () => new StaticSkosReasoner());

    public static Domain RdfsInstances() => new("RDFS instances of a class", Rdfs.Ttl, Rdfs.Classes,
        c => Rdfs.InstancesOf(c),
        (s, c) => K.Render(s.PO(K.N("rdf:type"), K.N("ex:" + c)).Select(t => t.Subject)),
        (s, c) =>
        {
            var n = K.N("ex:" + c);
            var d = K.Reach(K.Down(s, K.N("rdfs:subClassOf")), n); d.Add(n);
            return K.Render(d.SelectMany(y => s.PO(K.N("rdf:type"), y)).Select(t => t.Subject));
        },
        "?i rdf:type ex:{0}", "?i rdf:type/rdfs:subClassOf* ex:{0}", "i",
        () => new RdfsReasoner(), () => new StaticRdfsReasoner());

    sealed record Setup(string Name, Func<Domain, (TripleStore store, string note)> Build);

    static TripleStore Plain(string trig) => K.StoreFromTrig(trig);

    static List<Setup> Setups() =>
    [
        new("none", d => (Plain(d.Trig), "")),
        new("Auto.Apply(g) after load", d => { var s = Plain(d.Trig); d.Auto().Apply(K.DefaultGraph(s)); return (s, ""); }),
        new("Static.Apply(g), no Initialise", d => { var s = Plain(d.Trig); d.Static().Apply(K.DefaultGraph(s)); return (s, ""); }),
        new("Static.Initialise(g) then Apply(g)", d => { var s = Plain(d.Trig); var e = d.Static(); e.Initialise(K.DefaultGraph(s)); e.Apply(K.DefaultGraph(s)); return (s, ""); }),
        new("InferencingTripleStore, Auto added before load", d =>
        {
            var s = new InferencingTripleStore(); s.AddInferenceEngine(d.Auto());
            new TriGParser().Load(s, new StringReader(d.Trig)); return (s, "");
        }),
        new("InferencingTripleStore, Auto added after load", d =>
        {
            var s = new InferencingTripleStore(); new TriGParser().Load(s, new StringReader(d.Trig));
            s.AddInferenceEngine(d.Auto()); return (s, "");
        }),
        new("InferencingTripleStore, Static added before load", d =>
        {
            var s = new InferencingTripleStore(); s.AddInferenceEngine(d.Static());
            new TriGParser().Load(s, new StringReader(d.Trig)); return (s, "");
        }),
        new("InferencingTripleStore, Static added after load", d =>
        {
            var s = new InferencingTripleStore(); new TriGParser().Load(s, new StringReader(d.Trig));
            s.AddInferenceEngine(d.Static()); return (s, "");
        }),
        new("InferencingTripleStore, graph built then store.Add(g)", d =>
        {
            var s = new InferencingTripleStore(); s.AddInferenceEngine(d.Auto());
            var g = K.GraphFromTurtle(Data.TrigPrefixes + ToTurtleBody(d.Trig)); s.Add(g); return (s, "");
        }),
    ];

    /// <summary>The TriG of these domains has no GRAPH blocks, so the body of the default graph is everything after the prefixes.</summary>
    static string ToTurtleBody(string trig) => trig;

    sealed class Counts { public int Api1, Walk, Sp1, SpPath, N; public List<string> Api1Bad = new(), WalkBad = new(), Sp1Bad = new(), PathBad = new(); public List<string> Disagree = new(); }

    static Counts Measure(Domain d, ISrc src, ISparqlDataset ds)
    {
        var c = new Counts();
        foreach (var item in d.Items)
        {
            c.N++;
            var exp = d.Expected(item).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            bool Eq(IEnumerable<string> g) => g.Distinct().OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(exp);
            var a = d.Api1(src, item).ToList();
            var w = d.Walk(src, item).ToList();
            var s1 = K.Sparql(ds, string.Format(d.Sparql1, item), [d.Var]);
            var sp = K.Sparql(ds, string.Format(d.SparqlPath, item), [d.Var]);
            if (Eq(a)) c.Api1++; else c.Api1Bad.Add(item);
            if (Eq(w)) c.Walk++; else c.WalkBad.Add(item);
            if (Eq(s1)) c.Sp1++; else c.Sp1Bad.Add(item);
            if (Eq(sp)) c.SpPath++; else c.PathBad.Add(item);
            if (!a.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(s1.OrderBy(x => x, StringComparer.Ordinal))) c.Disagree.Add(item);
        }
        return c;
    }

    static string Row(string label, Counts c) =>
        $"{label,-58} api1 {c.Api1}/{c.N}  walk {c.Walk}/{c.N}  sparql1 {c.Sp1}/{c.N}  sparql-path {c.SpPath}/{c.N}  api1!=sparql1 on {(c.Disagree.Count == 0 ? "none" : string.Join(",", c.Disagree))}";

    static string TripleKey(Triple t) => K.F(t.Subject) + " " + K.F(t.Predicate) + " " + K.F(t.Object);

    public static void Run(Domain d)
    {
        Rep.P($"\n== reasoners, {d.Name}");
        Rep.P("api1 is the one-step graph API lookup, walk our own breadth-first walk over the triples present, sparql1 a plain pattern, sparql-path the pattern with the path. Each count is the number of items whose answer equals the hand oracle.");
        foreach (var setup in Setups())
        {
            try
            {
                var before = Plain(d.Trig);
                var n0 = before.Triples.Count();
                var keys0 = before.Triples.Select(TripleKey).ToHashSet();
                var (store, _) = setup.Build(d);
                var g = K.DefaultGraph(store);
                var all = store.Triples.Select(TripleKey).ToList();
                var added = all.Where(k => !keys0.Contains(k)).ToList();
                var ds = new InMemoryDataset(store, false);
                var c = Measure(d, new GraphSrc(g), ds);
                Rep.P(Row($"{setup.Name} [{n0} -> {all.Count} triples]", c));
                if (c.Api1Bad.Count > 0) Rep.P($"      api1 wrong on {string.Join(",", c.Api1Bad)}");
                if (c.WalkBad.Count > 0) Rep.P($"      walk wrong on {string.Join(",", c.WalkBad)}");
                if (added.Count > 0)
                {
                    var byPred = added.GroupBy(k => k.Split(' ')[1]).OrderByDescending(x => x.Count()).Select(x => $"{x.Key} {x.Count()}");
                    Rep.P($"      inferred by predicate: {string.Join(", ", byPred)}");
                }
            }
            catch (Exception e) { Rep.P($"{setup.Name}: EXCEPTION {e.GetType().Name}: {e.Message.Split('\n')[0]}"); }
        }

        // output to a separate named graph
        {
            var store = Plain(d.Trig);
            var inferred = new Graph(new UriNode(new Uri("urn:g:inferred")));
            store.Add(inferred);
            var g = K.DefaultGraph(store);
            d.Auto().Apply(g, inferred);
            Rep.P($"Auto.Apply(g, inferredGraph): {g.Triples.Count()} triples left in g, {inferred.Triples.Count()} in the named graph");
            var views = new (string name, ISrc src, ISparqlDataset ds)[]
            {
                ("graph API on g", new GraphSrc(g), new InMemoryDataset(store, false)),
                ("TripleStore methods, every graph", new StoreSrc(store), new InMemoryDataset(store, true)),
                ("dataset without union default graph", new DsSrc(new InMemoryDataset(store, false), "ds"), new InMemoryDataset(store, false)),
                ("dataset with union default graph", new DsSrc(new InMemoryDataset(store, true), "ds"), new InMemoryDataset(store, true)),
            };
            foreach (var (name, src, ds) in views)
                Rep.P(Row("  output to a separate graph, read by " + name, Measure(d, src, ds)));
        }
    }

    /// <summary>A triple asserted after the reasoner ran, a reasoner kept on a hierarchy that has since changed, and the inferred triples that stay.</summary>
    public static void LaterAndStale()
    {
        Rep.P("\n== reasoners, asserted later and stale");
        // SKOS
        {
            var s = new InferencingTripleStore(); new TriGParser().Load(s, new StringReader(AcyclicTrig()));
            s.AddInferenceEngine(new SkosReasoner());
            var g = K.DefaultGraph(s);
            var ds = new InMemoryDataset(s, false);
            var src = new GraphSrc(g);
            Rep.P($"SKOS, InferencingTripleStore with SkosReasoner added after load. a30 (typed ex:Ch0) is typed ex:Ch6 by inference: {src.PO(K.N("ex:type"), K.N("ex:Ch6")).Any(t => K.F(t.Subject) == "ex:a30")}");
            g.Assert(new Triple(K.N("ex:a99"), K.N("ex:type"), K.N("ex:Postgres")));
            Rep.P($"  then a99 typed ex:Postgres is asserted. a99 typed ex:Technology (graph API): {src.PO(K.N("ex:type"), K.N("ex:Technology")).Any(t => K.F(t.Subject) == "ex:a99")}, (SPARQL plain pattern): {K.Sparql(ds, "?a ex:type ex:Technology", ["a"]).Contains("ex:a99")}, (SPARQL path): {K.Sparql(ds, "?a ex:type/skos:broader* ex:Technology", ["a"]).Contains("ex:a99")}, (our walk): {SkosWalkHas(src, "ex:a99")}");
            s.ApplyInference(g);
            Rep.P($"  after store.ApplyInference(g) a99 typed ex:Technology (graph API): {src.PO(K.N("ex:type"), K.N("ex:Technology")).Any(t => K.F(t.Subject) == "ex:a99")}");
        }
        // RDFS
        {
            var s = new InferencingTripleStore(); new TriGParser().Load(s, new StringReader(Rdfs.Ttl));
            s.AddInferenceEngine(new RdfsReasoner());
            var g = K.DefaultGraph(s);
            var src = new GraphSrc(g);
            var ds = new InMemoryDataset(s, false);
            g.Assert(new Triple(K.N("ex:i8"), K.N("rdf:type"), K.N("ex:LinuxServer")));
            Rep.P($"RDFS, RdfsReasoner added to the store, then i8 typed ex:LinuxServer asserted. i8 typed ex:Asset (graph API): {src.PO(K.N("rdf:type"), K.N("ex:Asset")).Any(t => K.F(t.Subject) == "ex:i8")}, (SPARQL plain): {K.Sparql(ds, "?i rdf:type ex:Asset", ["i"]).Contains("ex:i8")}, (SPARQL path): {K.Sparql(ds, "?i rdf:type/rdfs:subClassOf* ex:Asset", ["i"]).Contains("ex:i8")}");
        }
        // stale RDFS
        {
            var s = Plain(Rdfs.Ttl); var g = K.DefaultGraph(s); var src = new GraphSrc(g);
            var ds = new InMemoryDataset(s, false);
            var r = new RdfsReasoner();
            r.Apply(g);
            Rep.P($"stale RDFS, first Apply. i4 (typed ex:Hybrid, a subclass of ex:Device) typed ex:Device: {src.PO(K.N("rdf:type"), K.N("ex:Device")).Any(t => K.F(t.Subject) == "ex:i4")}");
            g.Retract(new Triple(K.N("ex:Hybrid"), K.N("rdfs:subClassOf"), K.N("ex:Device")));
            r.Apply(g);
            var plain = src.PO(K.N("rdf:type"), K.N("ex:Device")).Select(t => K.F(t.Subject)).OrderBy(x => x).ToList();
            var path = K.Sparql(ds, "?i rdf:type/rdfs:subClassOf* ex:Device", ["i"]);
            Rep.P($"  the edge ex:Hybrid subClassOf ex:Device is retracted and the same reasoner applied again. Instances of ex:Device by the graph API {K.J(plain)}, by the SPARQL path {K.J(path)}, by hand now {{ex:i3}}");
            var fresh = new RdfsReasoner(); fresh.Apply(g);
            Rep.P($"  a fresh RdfsReasoner applied to the same graph. i4 still typed ex:Device: {src.PO(K.N("rdf:type"), K.N("ex:Device")).Any(t => K.F(t.Subject) == "ex:i4")}");
        }
        // stale Static
        {
            var s = Plain(Rdfs.Ttl); var g = K.DefaultGraph(s); var src = new GraphSrc(g);
            var st = new StaticRdfsReasoner();
            st.Initialise(g);
            g.Assert(new Triple(K.N("ex:Tiny"), K.N("rdfs:subClassOf"), K.N("ex:LinuxServer")));
            g.Assert(new Triple(K.N("ex:i9"), K.N("rdf:type"), K.N("ex:Tiny")));
            st.Apply(g);
            Rep.P($"StaticRdfsReasoner initialised, then ex:Tiny subClassOf ex:LinuxServer and i9 typed ex:Tiny asserted, then Apply. i9 typed ex:Server: {src.PO(K.N("rdf:type"), K.N("ex:Server")).Any(t => K.F(t.Subject) == "ex:i9")}");
            new RdfsReasoner().Apply(g);
            Rep.P($"  an RdfsReasoner applied afterwards. i9 typed ex:Server: {src.PO(K.N("rdf:type"), K.N("ex:Server")).Any(t => K.F(t.Subject) == "ex:i9")}");
        }
        // SKOS inference of non-hierarchical links
        {
            var s = Plain(AcyclicTrig()); var g = K.DefaultGraph(s);
            new SkosReasoner().Apply(g);
            var mine = g.Triples.Where(t => t.Predicate.ToString().EndsWith("exactMatch") || t.Predicate.ToString().EndsWith("broadMatch")).Select(TripleKey).OrderBy(x => x);
            Rep.P("SKOS, the match links after SkosReasoner.Apply: " + string.Join(" | ", mine));
        }
    }

    static bool SkosWalkHas(ISrc src, string asset)
    {
        var tech = K.N("ex:Technology");
        var d = K.Reach(K.Down(src, K.N("skos:broader")), tech); d.Add(tech);
        return d.SelectMany(y => src.PO(K.N("ex:type"), y)).Any(t => K.F(t.Subject) == asset);
    }

    // ------------------------------------------------------------------ child process probes
    public static int ProbeDiamond()
    {
        var s = Plain(AcyclicTrig()); var g = K.DefaultGraph(s);
        new SkosReasoner().Apply(g);
        var src = new GraphSrc(g);
        var l = src.PO(K.N("ex:type"), K.N("ex:DiaLeft")).Any(t => K.F(t.Subject) == "ex:a28");
        var r = src.PO(K.N("ex:type"), K.N("ex:DiaRight")).Any(t => K.F(t.Subject) == "ex:a28");
        Console.WriteLine($"a28 typed DiaLeft={l} DiaRight={r}");
        return 0;
    }

    public static int ProbeCycle()
    {
        var s = Plain(Data.ToTrig(Data.Triples(false))); var g = K.DefaultGraph(s);
        try { new SkosReasoner().Apply(g); Console.WriteLine("Apply returned"); }
        catch (Exception e) { Console.WriteLine("EXCEPTION " + e.GetType().Name); }
        return 0;
    }

    static (int exit, bool timedOut, string output, long ms) Child(string arg, int timeoutMs, string heapLimitHex)
    {
        var psi = new ProcessStartInfo(Environment.ProcessPath!)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        psi.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
        psi.ArgumentList.Add(arg);
        if (heapLimitHex != null) psi.Environment["DOTNET_GCHeapHardLimit"] = heapLimitHex;
        var sw = Stopwatch.StartNew();
        using var p = Process.Start(psi)!;
        var outT = p.StandardOutput.ReadToEndAsync(); var errT = p.StandardError.ReadToEndAsync();
        bool done = p.WaitForExit(timeoutMs);
        if (!done) { try { p.Kill(true); } catch { } p.WaitForExit(); }
        var text = (outT.Result + errT.Result).Trim();
        return (done ? p.ExitCode : -1, !done, string.Join(" / ", text.Split('\n').Take(3).Select(x => x.Trim())), sw.ElapsedMilliseconds);
    }

    public static void Probes()
    {
        Rep.P("\n== order of assertion and child processes");
        foreach (var leftFirst in new[] { true, false })
        {
            var g = new Graph();
            var b = K.N("skos:broader"); var bottom = K.N("ex:DiaBottom");
            var tl = new Triple(bottom, b, K.N("ex:DiaLeft")); var tr = new Triple(bottom, b, K.N("ex:DiaRight"));
            g.Assert(new Triple(bottom, K.N("rdf:type"), K.N("skos:Concept")));
            g.Assert(new Triple(K.N("ex:DiaLeft"), K.N("rdf:type"), K.N("skos:Concept")));
            g.Assert(new Triple(K.N("ex:DiaRight"), K.N("rdf:type"), K.N("skos:Concept")));
            g.Assert(new Triple(K.N("ex:a28"), K.N("ex:type"), bottom));
            if (leftFirst) { g.Assert(tl); g.Assert(tr); } else { g.Assert(tr); g.Assert(tl); }
            new SkosReasoner().Apply(g);
            var src = new GraphSrc(g);
            Rep.P($"SkosReasoner on a diamond with {(leftFirst ? "DiaLeft" : "DiaRight")} asserted first: a28 typed DiaLeft={src.PO(K.N("ex:type"), K.N("ex:DiaLeft")).Any()}, DiaRight={src.PO(K.N("ex:type"), K.N("ex:DiaRight")).Any()}");
        }
        var outcomes = new SortedDictionary<string, int>();
        for (int i = 0; i < 16; i++)
        {
            var (exit, to, output, _) = Child("--probe-diamond", 60000, null);
            var k = to ? "timeout" : output;
            outcomes[k] = outcomes.GetValueOrDefault(k) + 1;
        }
        Rep.P("SkosReasoner on the diamond (ex:DiaBottom has two skos:broader), 16 fresh processes: " + string.Join("; ", outcomes.Select(kv => $"{kv.Key} x{kv.Value}")));
        var (exit2, to2, out2, ms2) = Child("--probe-cycle", 30000, "0x10000000");
        Rep.P($"SkosReasoner on the data with the cycle ex:CycA <-> ex:CycB and the self-loop, 256 MB heap limit, 30 s limit: exit {exit2}, timed out {to2}, {ms2} ms, output: {out2}");
    }
}
