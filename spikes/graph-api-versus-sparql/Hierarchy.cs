// SPDX-License-Identifier: MPL-2.0
using VDS.RDF;
using VDS.RDF.Query.Datasets;

/// <summary>One way to read the same data. Kind says what the hand oracle expects to be visible from it.</summary>
record View(string Name, ISrc Src, ISparqlDataset Ds, string Wrap, string Kind);

/// <summary>The SKOS hierarchy cases of the small datasets, over each way of reading them.</summary>
static class Hierarchy
{
    public static List<View> Views(out TripleStore flat, out TripleStore split)
    {
        flat = K.StoreFromTrig(Data.ToTrig(Data.Triples(false)));
        split = K.StoreFromTrig(Data.ToTrig(Data.Triples(true)));
        var dsFlat = new InMemoryDataset(flat, false);
        var dsU = new InMemoryDataset(split, true);
        var dsN = new InMemoryDataset(split, false);
        var scheme = split[new UriNode(new Uri(Data.GScheme))];
        return
        [
            new("FLAT/IGraph", new GraphSrc(K.DefaultGraph(flat)), dsFlat, null, "full"),
            new("SPLIT/TripleStore", new StoreSrc(split), dsU, null, "full+decoy"),
            new("SPLIT/GetQuads", new QuadSrc(split), dsU, null, "full+decoy"),
            new("SPLIT/dataset-union", new DsSrc(dsU, "ISparqlDataset union"), dsU, null, "full+decoy"),
            new("SPLIT/dataset-default-only", new DsSrc(dsN, "ISparqlDataset default"), dsN, null, "decoy-only"),
            new("SPLIT/scheme-graph", new GraphSrc(scheme), dsN, Data.GScheme, "scheme-only"),
        ];
    }

    static Dictionary<string, HashSet<string>> Table(Dictionary<string, string[]> t) =>
        t.ToDictionary(kv => "ex:" + kv.Key, kv => kv.Value.Select(x => "ex:" + x).ToHashSet());

    static Dictionary<string, HashSet<string>> Invert(Dictionary<string, HashSet<string>> t)
    {
        var r = new Dictionary<string, HashSet<string>>();
        foreach (var kv in t) foreach (var o in kv.Value) { if (!r.TryGetValue(o, out var s)) r[o] = s = new(); s.Add(kv.Key); }
        return r;
    }

    // narrower edges as written, narrow to broad. Hand written, two edges.
    static readonly Dictionary<string, HashSet<string>> NarrowUp = new()
    {
        ["ex:Database"] = ["ex:Technology"],
        ["ex:DiaLeft"] = ["ex:DiaTop"],
    };

    static Dictionary<string, HashSet<string>> Anc(string kind)
    {
        var t = Table(Oracle.PlusTable);
        return kind switch
        {
            "full" or "scheme-only" => t,
            "full+decoy" => new(t) { ["ex:Decoy"] = ["ex:Technology"] },
            _ => new() { ["ex:Decoy"] = ["ex:Technology"] },
        };
    }

    static HashSet<string> Get(Dictionary<string, HashSet<string>> t, string k) => t.TryGetValue(k, out var s) ? s : new();

    /// <summary>Assets under X: typed by X or by a concept that has X among its broader ancestors.</summary>
    static HashSet<string> AssetsUnder(string kind, string x)
    {
        var r = new HashSet<string>();
        if (kind != "full" && kind != "full+decoy") return r;
        var anc = Table(Oracle.PlusTable);
        foreach (var (a, t) in Data.TypeOf())
            if (t == x || Get(anc, t).Contains(x)) r.Add(a);
        return r;
    }

    public static void Run(List<View> views)
    {
        var broader = K.N("skos:broader");
        var narrower = K.N("skos:narrower");
        var exType = K.N("ex:type");
        var starts = Data.Concepts.Select(c => "ex:" + c).Concat(["ex:Decoy", "ex:Nowhere"]).ToList();

        foreach (var v in views)
        {
            var anc = Anc(v.Kind);
            var desc = Invert(anc);
            var narrowUp = v.Kind is "full" or "full+decoy" or "scheme-only" ? NarrowUp : new();
            var narrowDown = Invert(narrowUp);
            Func<IEnumerable<string>> Q(string body, string var = "o") => () => K.Sparql(v.Ds, body, [var], v.Wrap);

            foreach (var c in starts)
            {
                var n = K.N(c);
                Rep.Check("anc-broader", v.Name, c, Get(anc, c),
                    () => K.Render(K.Reach(K.Up(v.Src, broader), n)),
                    ("S+", Q($"{c} skos:broader+ ?o")), ("S/*", Q($"{c} skos:broader/skos:broader* ?o")));
                Rep.Check("desc-broader", v.Name, c, Get(desc, c),
                    () => K.Render(K.Reach(K.Down(v.Src, broader), n)),
                    ("S+", Q($"{c} ^skos:broader+ ?o")), ("S/*", Q($"{c} ^skos:broader/^skos:broader* ?o")));
                Rep.Check("anc-narrower", v.Name, c, Get(narrowUp, c),
                    () => K.Render(K.Reach(K.Down(v.Src, narrower), n)),
                    ("S+", Q($"{c} ^skos:narrower+ ?o")));
                Rep.Check("desc-narrower", v.Name, c, Get(narrowDown, c),
                    () => K.Render(K.Reach(K.Up(v.Src, narrower), n)),
                    ("S+", Q($"{c} skos:narrower+ ?o")));
                // the union of both: narrower edges are also broader edges in the data, so the closure equals the broader one
                Rep.Check("anc-union", v.Name, c, Get(anc, c),
                    () => K.Render(K.Reach(m => K.Up(v.Src, broader)(m).Concat(K.Down(v.Src, narrower)(m)), n)),
                    ("S+", Q($"{c} (skos:broader|^skos:narrower)+ ?o")),
                    ("S/*", Q($"{c} (skos:broader|^skos:narrower)/(skos:broader|^skos:narrower)* ?o")));
                Rep.Check("desc-union", v.Name, c, Get(desc, c),
                    () => K.Render(K.Reach(m => K.Down(v.Src, broader)(m).Concat(K.Up(v.Src, narrower)(m)), n)),
                    ("S+", Q($"{c} (^skos:broader|skos:narrower)+ ?o")),
                    ("S/*", Q($"{c} (^skos:broader|skos:narrower)/(^skos:broader|skos:narrower)* ?o")));
                Rep.Check("assets-under", v.Name, c, AssetsUnder(v.Kind, c),
                    () =>
                    {
                        var d = K.Reach(K.Down(v.Src, broader), n); d.Add(n);
                        return K.Render(d.SelectMany(x => v.Src.PO(exType, x)).Select(t => t.Subject));
                    },
                    ("S*", Q($"?a ex:type/skos:broader* {c}", "a")),
                    ("S^", Q($"{c} ^skos:broader*/^ex:type ?a", "a")));
            }
        }
    }
}
