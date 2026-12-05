// SPDX-License-Identifier: MPL-2.0
using VDS.RDF;
using VDS.RDF.Query.Datasets;

/// <summary>The RDFS data, the SKOS sub-property case and the cases that read them with no reasoner.</summary>
static class Rdfs
{
    public const string Ttl = """
        @prefix ex: <http://example.org/ns#> .
        @prefix rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#> .
        @prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .
        ex:Asset a rdfs:Class .
        ex:Server rdfs:subClassOf ex:Asset .
        ex:LinuxServer rdfs:subClassOf ex:Server .
        ex:Device rdfs:subClassOf ex:Asset .
        ex:Hybrid rdfs:subClassOf ex:Server, ex:Device .
        ex:C1 rdfs:subClassOf ex:C2 .
        ex:C2 rdfs:subClassOf ex:C1 .
        ex:S rdfs:subClassOf ex:S .
        ex:i1 a ex:LinuxServer .
        ex:i2 a ex:Server .
        ex:i3 a ex:Device .
        ex:i4 a ex:Hybrid .
        ex:i5 a ex:C1 .
        ex:i6 a ex:Asset .
        ex:i7 a ex:S .
        ex:p1 rdfs:subPropertyOf ex:p2 .
        ex:p2 rdfs:subPropertyOf ex:p3 .
        ex:x ex:p1 ex:y .
        ex:x ex:p2 ex:z .
        """;

    public static readonly string[] Classes = ["Asset", "Server", "LinuxServer", "Device", "Hybrid", "C1", "C2", "S"];

    // subClassOf+ as written in the data, by hand. The diamond reaches Asset twice but a set holds it once.
    public static readonly Dictionary<string, string[]> SubClassPlus = new()
    {
        ["Server"] = ["Asset"],
        ["LinuxServer"] = ["Server", "Asset"],
        ["Device"] = ["Asset"],
        ["Hybrid"] = ["Server", "Device", "Asset"],
        ["C1"] = ["C2", "C1"],
        ["C2"] = ["C1", "C2"],
        ["S"] = ["S"],
    };

    // instances of the class or of any class below it, by hand from the typing in the data
    public static readonly Dictionary<string, string[]> Instances = new()
    {
        ["Asset"] = ["i1", "i2", "i3", "i4", "i6"],
        ["Server"] = ["i1", "i2", "i4"],
        ["LinuxServer"] = ["i1"],
        ["Device"] = ["i3", "i4"],
        ["Hybrid"] = ["i4"],
        ["C1"] = ["i5"],
        ["C2"] = ["i5"],
        ["S"] = ["i7"],
    };

    // the pairs entailed for each property, by hand. p1 is below p2 and p2 below p3.
    public static readonly Dictionary<string, string[]> Entailed = new()
    {
        ["p1"] = ["(ex:x,ex:y)"],
        ["p2"] = ["(ex:x,ex:y)", "(ex:x,ex:z)"],
        ["p3"] = ["(ex:x,ex:y)", "(ex:x,ex:z)"],
    };

    public static HashSet<string> InstancesOf(string c) => Instances.TryGetValue(c, out var v) ? v.Select(x => "ex:" + x).ToHashSet() : new();

    public static TripleStore Load()
    {
        var store = new TripleStore();
        var g = K.GraphFromTurtle(Ttl);
        store.Add(g);
        return store;
    }

    static HashSet<INode> SubProps(ISrc s, INode p)
    {
        var subOf = K.N("rdfs:subPropertyOf");
        var r = K.Reach(K.Down(s, subOf), p);
        r.Add(p);
        return r;
    }

    public static void Run()
    {
        var store = Load();
        var ds = new InMemoryDataset(store, false);
        var src = new GraphSrc(K.DefaultGraph(store));
        var sub = K.N("rdfs:subClassOf");
        var type = K.N("rdf:type");
        const string v = "RDFS/IGraph";
        Func<IEnumerable<string>> Q(string body, string var = "o") => () => K.Sparql(ds, body, [var]);

        foreach (var c in Classes)
        {
            var n = K.N("ex:" + c);
            var anc = SubClassPlus.TryGetValue(c, out var a) ? a.Select(x => "ex:" + x) : [];
            Rep.Check("anc-subclass", v, "ex:" + c, anc,
                () => K.Render(K.Reach(K.Up(src, sub), n)),
                ("S+", Q($"ex:{c} rdfs:subClassOf+ ?o")), ("S/*", Q($"ex:{c} rdfs:subClassOf/rdfs:subClassOf* ?o")));
            Rep.Check("instances-of", v, "ex:" + c, InstancesOf(c),
                () =>
                {
                    var d = K.Reach(K.Down(src, sub), n); d.Add(n);
                    return K.Render(d.SelectMany(x => src.PO(type, x)).Select(t => t.Subject));
                },
                ("S*", Q($"?i rdf:type/rdfs:subClassOf* ex:{c}", "i")),
                ("S^", Q($"ex:{c} ^rdfs:subClassOf*/^rdf:type ?i", "i")));
            // the direct lookup a caller makes when they trust inference to have been done
            Rep.Check("instances-direct", v, "ex:" + c, InstancesOf(c),
                () => K.Render(src.PO(type, n).Select(t => t.Subject)),
                ("S1", Q($"?i rdf:type ex:{c}", "i")));
        }

        foreach (var p in new[] { "p1", "p2", "p3" })
        {
            var pn = K.N("ex:" + p);
            Rep.Check("subproperty", v, "ex:" + p, Entailed[p],
                () => src.P(pn).Select(t => $"({K.F(t.Subject)},{K.F(t.Object)})"),
                ("S1", () => K.Sparql(ds, $"?s ex:{p} ?o", ["s", "o"])));
        }
        foreach (var p in new[] { "p1", "p2", "p3" })
        {
            var pn = K.N("ex:" + p);
            Rep.Check("subproperty-followed", v, "ex:" + p, Entailed[p],
                () => SubProps(src, pn).SelectMany(q => src.P(q)).Select(t => $"({K.F(t.Subject)},{K.F(t.Object)})"),
                ("Sexpand", () => K.Sparql(ds, $"?s ?q ?o . ?q rdfs:subPropertyOf* ex:{p}", ["s", "o"])));
        }
    }

    /// <summary>ex:broaderPartitive is declared a sub-property of skos:broader. ex:Sub1 uses it to reach ex:Technology.</summary>
    public static void RunSkosSubProperty(TripleStore flat)
    {
        var ds = new InMemoryDataset(flat, false);
        var src = new GraphSrc(K.DefaultGraph(flat));
        var broader = K.N("skos:broader");
        var sub1 = K.N("ex:Sub1");
        var exType = K.N("ex:type");
        const string v = "FLAT/IGraph";
        Func<IEnumerable<string>> Q(string body, string var = "o") => () => K.Sparql(ds, body, [var]);

        Rep.Check("skos-subprop", v, "ancestors of ex:Sub1, sub-property not followed (expected empty)", [],
            () => K.Render(K.Reach(K.Up(src, broader), sub1)),
            ("S+", Q("ex:Sub1 skos:broader+ ?o")));
        Rep.Check("skos-subprop", v, "ancestors of ex:Sub1, sub-property followed", ["ex:Technology"],
            () => K.Render(K.Reach(K.Up(src, SubProps(src, broader).ToArray()), sub1)),
            ("Spath", Q("ex:Sub1 (skos:broader|ex:broaderPartitive)+ ?o")));

        // assets under ex:Technology, with and without the sub-property: asset 37 is typed by ex:Sub1
        var typed = Data.TypeOf();
        var plain = new HashSet<string>();
        foreach (var (a, t) in typed)
            if (t == "ex:Technology" || (Oracle.PlusTable.TryGetValue(t[3..], out var an) && an.Contains("Technology"))) plain.Add(a);
        var withSub = new HashSet<string>(plain) { "ex:a37" };
        var tech = K.N("ex:Technology");
        Rep.Check("skos-subprop", v, "assets under ex:Technology, sub-property not followed", plain,
            () =>
            {
                var d = K.Reach(K.Down(src, broader), tech); d.Add(tech);
                return K.Render(d.SelectMany(x => src.PO(exType, x)).Select(t => t.Subject));
            },
            ("S*", Q("?a ex:type/skos:broader* ex:Technology", "a")));
        Rep.Check("skos-subprop", v, "assets under ex:Technology, sub-property followed", withSub,
            () =>
            {
                var props = SubProps(src, broader).ToArray();
                var d = K.Reach(K.Down(src, props), tech); d.Add(tech);
                return K.Render(d.SelectMany(x => src.PO(exType, x)).Select(t => t.Subject));
            },
            ("Spath", Q("?a ex:type/(skos:broader|ex:broaderPartitive)* ex:Technology", "a")));
    }
}
