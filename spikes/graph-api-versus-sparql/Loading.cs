// SPDX-License-Identifier: MPL-2.0
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query.Datasets;

/// <summary>The same data loaded and addressed in different ways, and what counts as the same node.</summary>
static class Loading
{
    const string Prefixes = "@prefix ex: <http://example.org/ns#> .\n@prefix skos: <http://www.w3.org/2004/02/skos/core#> .\n@prefix xsd: <http://www.w3.org/2001/XMLSchema#> .\n";
    const string Chain = Prefixes + "ex:m1 skos:broader ex:m2 .\nex:m2 skos:broader ex:m3 .\n";

    static (TripleStore store, Graph g, InMemoryDataset ds) Wrap(Graph g)
    {
        var st = new TripleStore();
        st.Add(g);
        return (st, g, new InMemoryDataset(st, false));
    }

    static INode QName(Graph g)
    {
        g.NamespaceMap.AddNamespace("ex", new Uri(K.ExNs));
        return g.CreateUriNode("ex:m1");
    }

    static string Try(Func<string> f)
    {
        try { return f(); } catch (Exception e) { return "EXCEPTION " + e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
    }

    public static void Run()
    {
        Rep.P("\n== loading, node creation and equality");
        var broader = K.N("skos:broader");
        var expected = new[] { "ex:m2", "ex:m3" };

        // ---------------------------------------------------------------- start nodes of every origin
        {
            var (st, g, ds) = Wrap(K.GraphFromTurtle(Chain));
            var other = new Graph();
            var nf = new NodeFactory();
            var uf = new CachingUriFactory();
            var uri = new Uri(K.Expand("ex:m1"));
            var starts = new (string name, INode node)[]
            {
                ("from the loaded graph's own factory", g.CreateUriNode(uri)),
                ("from another graph's factory", other.CreateUriNode(uri)),
                ("from a standalone NodeFactory", nf.CreateUriNode(uri)),
                ("new UriNode(uri)", new UriNode(uri)),
                ("UriNode from a separate UriFactory", new UriNode(uf.Create(K.Expand("ex:m1")))),
                ("from a qname through the graph's namespace map", QName(g)),
                ("found with g.GetUriNode(uri)", g.GetUriNode(uri)),
            };
            foreach (var (name, node) in starts)
                Rep.Check("start-node", "Turtle->Graph", name, expected,
                    () => K.Render(K.Reach(K.Up(new GraphSrc(g), broader), node)),
                    ("S+", () => K.Sparql(ds, "ex:m1 skos:broader+ ?o", ["o"])));
        }

        // ---------------------------------------------------------------- asserted with nodes of another origin
        {
            var origins = new (string name, Func<string, INode> make)[]
            {
                ("nodes of another Graph's factory", ((Func<string, INode>)(s => new Graph().CreateUriNode(new Uri(K.Expand(s)))))),
                ("nodes of a standalone NodeFactory", s => new NodeFactory().CreateUriNode(new Uri(K.Expand(s)))),
                ("new UriNode", s => new UriNode(new Uri(K.Expand(s)))),
                ("nodes of a second UriFactory", s => new UriNode(new CachingUriFactory().Create(K.Expand(s)))),
            };
            foreach (var (name, make) in origins)
            {
                var g = new Graph();
                g.Assert(new Triple(make("ex:m1"), make("skos:broader"), make("ex:m2")));
                g.Assert(new Triple(make("ex:m2"), make("skos:broader"), make("ex:m3")));
                var st = new TripleStore(); st.Add(g);
                var ds = new InMemoryDataset(st, false);
                Rep.Check("asserted-with", "API->Graph", name, expected,
                    () => K.Render(K.Reach(K.Up(new GraphSrc(g), broader), K.N("ex:m1"))),
                    ("S+", () => K.Sparql(ds, "ex:m1 skos:broader+ ?o", ["o"])));
            }
        }

        IriSpellings();
        RelativeIris();
        BlankNodes();
        LiteralAsConcept();
        LiteralEquality();
    }

    // ------------------------------------------------------------------ IRI spellings
    static void IriSpellings()
    {
        Rep.P("\nIRI spellings. Two triples ex:s broader <A> and <B> broader ex:t. Equals and Hash are of the two nodes made from A and B. idx is the count the index returns for subject A, scan the count of a full scan with Equals. walk and sparql say whether ex:t is reached from ex:s.");
        Rep.P($"{"case",-30} {"Equals",-6} {"sameHash",-8} {"idx",-3} {"scan",-4} {"walk",-5} {"sparql",-6} {"sparql-const",-12} note");
        var pairs = new (string name, string a, string b)[]
        {
            ("host case", "http://EXAMPLE.org/p/x", "http://example.org/p/x"),
            ("scheme case", "HTTP://example.org/p/x", "http://example.org/p/x"),
            ("path case", "http://example.org/p/X", "http://example.org/p/x"),
            ("fragment case", "http://example.org/p#X", "http://example.org/p#x"),
            ("percent hex case", "http://example.org/p/%c3%a9", "http://example.org/p/%C3%A9"),
            ("encoded unreserved ~", "http://example.org/p/%7Ex", "http://example.org/p/~x"),
            ("encoded letter", "http://example.org/p/%78", "http://example.org/p/x"),
            ("raw non-ascii vs encoded", "http://example.org/p/é", "http://example.org/p/%C3%A9"),
            ("trailing slash", "http://example.org/p/x/", "http://example.org/p/x"),
            ("empty fragment", "http://example.org/p/x#", "http://example.org/p/x"),
            ("default port", "http://example.org:80/p/x", "http://example.org/p/x"),
            ("dot segments", "http://example.org/p/../p/x", "http://example.org/p/x"),
            ("identical", "http://example.org/p/x", "http://example.org/p/x"),
        };
        foreach (var (name, a, b) in pairs)
        {
            try
            {
                var ttl = Prefixes + $"ex:s skos:broader <{a}> .\n<{b}> skos:broader ex:t .\n";
                var (st, g, ds) = Wrap(K.GraphFromTurtle(ttl));
                var na = new UriNode(new Uri(a)); var nb = new UriNode(new Uri(b));
                var eq = na.Equals(nb); var hash = na.GetHashCode() == nb.GetHashCode();
                var idx = g.GetTriplesWithSubject(na).Count();
                var scan = g.Triples.Count(t => t.Subject.Equals(na));
                var walk = K.Reach(K.Up(new GraphSrc(g), broader()), K.N("ex:s")).Any(n => K.F(n) == "ex:t");
                var sp = K.Sparql(ds, "ex:s skos:broader+ ?o", ["o"]).Contains("ex:t");
                var spc = K.Sparql(ds, $"<{a}> skos:broader ?o", ["o"]).Contains("ex:t");
                var note = new List<string>();
                if (eq && idx != scan) note.Add("index disagrees with Equals");
                if (eq && !hash) note.Add("Equals true, hash differs");
                if (walk != sp) note.Add("walk and SPARQL disagree");
                if (idx != (spc ? 1 : 0)) note.Add("API lookup and SPARQL constant disagree");
                Rep.P($"{name,-30} {eq,-6} {hash,-8} {idx,-3} {scan,-4} {walk,-5} {sp,-6} {spc,-12} {string.Join("; ", note)}");
                Rep.Tick("iri-spelling", "walk=sparql", walk == sp);
                Rep.Tick("iri-spelling", "index=scan", idx == scan);
                Rep.Tick("iri-spelling", "api=sparql-const", idx == (spc ? 1 : 0));
            }
            catch (Exception e) { Rep.P($"{name,-30} EXCEPTION {e.GetType().Name}: {e.Message.Split('\n')[0]}"); }
        }
        static INode broader() => K.N("skos:broader");
    }

    // ------------------------------------------------------------------ relative IRIs
    static void RelativeIris()
    {
        Rep.P("\nRelative IRIs");
        var ttl = "@base <http://example.org/base/> .\n@prefix skos: <http://www.w3.org/2004/02/skos/core#> .\n<r1> skos:broader <r2> .\n<r2> skos:broader <r3> .\n";
        var (st, g, ds) = Wrap(K.GraphFromTurtle(ttl));
        var broader = K.N("skos:broader");
        var abs = new UriNode(new Uri("http://example.org/base/r1"));
        Rep.Check("relative-iri", "Turtle @base", "walk from the absolute node", ["<http://example.org/base/r2>", "<http://example.org/base/r3>"],
            () => K.Render(K.Reach(K.Up(new GraphSrc(g), broader), abs)),
            ("S+ with BASE", () => K.Sparql(ds, "<r1> skos:broader+ ?o", ["o"], null, "BASE <http://example.org/base/>\nPREFIX skos: <http://www.w3.org/2004/02/skos/core#>\n")));
        Rep.P("graph BaseUri after the parse: " + (g.BaseUri?.AbsoluteUri ?? "null"));
        Rep.P("g.CreateUriNode(relative) with the graph's BaseUri: " + Try(() => K.F(g.CreateUriNode(new Uri("r1", UriKind.Relative)))));
        Rep.P("g.GetTriplesWithSubject(relative Uri): " + Try(() => g.GetTriplesWithSubject(new Uri("r1", UriKind.Relative)).Count().ToString() + " triples"));
        Rep.P("new Graph().CreateUriNode(relative) with no base: " + Try(() => K.F(new Graph().CreateUriNode(new Uri("r1", UriKind.Relative)))));
        Rep.P("Turtle with a relative IRI and no base: " + Try(() => K.GraphFromTurtle("@prefix skos: <http://www.w3.org/2004/02/skos/core#> .\n<r1> skos:broader <r2> .\n").Triples.Count() + " triples"));
        Rep.P("SPARQL with a relative IRI and no BASE: " + Try(() => string.Join(",", K.Sparql(ds, "<r1> skos:broader+ ?o", ["o"]))));
    }

    // ------------------------------------------------------------------ blank nodes
    static void BlankNodes()
    {
        Rep.P("\nBlank nodes");
        var broader = K.N("skos:broader");
        var ttl = Prefixes + "_:c1 skos:broader _:c2 .\n_:c2 skos:broader ex:T .\n";
        var (st, g, ds) = Wrap(K.GraphFromTurtle(ttl));
        var src = new GraphSrc(g);
        var below = K.Render(K.Reach(K.Down(src, broader), K.N("ex:T")));
        var sp = K.Sparql(ds, "?x skos:broader+ ex:T", ["x"]);
        bool ok = below.SequenceEqual(sp) && below.Count == 2 && below.All(x => x.StartsWith("_:"));
        Rep.P($"descendants of ex:T, walk {K.J(below)}, SPARQL {K.J(sp)} -> {(ok ? "PASS" : "FAIL")}");
        Rep.Tick("blank", "walk=sparql", ok);
        var c1 = g.Triples.Select(t => t.Subject).OfType<IBlankNode>().First();
        var up = K.Reach(K.Up(src, broader), c1);
        Rep.P($"ancestors of the first blank node by the walk: {K.J(K.Render(up))} (ancestor chain of {up.Count} nodes)");

        var g1 = new Graph(); var g2 = new Graph();
        var n1 = g1.CreateBlankNode("x"); var n2 = g2.CreateBlankNode("x");
        Rep.P($"CreateBlankNode(\"x\") on two graphs: Equals {n1.Equals(n2)}, same hash {n1.GetHashCode() == n2.GetHashCode()}");
        var a1 = g1.CreateBlankNode(); var a2 = g2.CreateBlankNode();
        Rep.P($"auto-numbered blank nodes of two graphs: ids {a1.InternalID} and {a2.InternalID}, Equals {a1.Equals(a2)}");
        var f1 = new NodeFactory(); var f2 = new NodeFactory();
        var b1 = f1.CreateBlankNode(); var b2 = f2.CreateBlankNode();
        Rep.P($"auto-numbered blank nodes of two NodeFactory instances: ids {b1.InternalID} and {b2.InternalID}, Equals {b1.Equals(b2)}");

        // two documents with the same label loaded into one graph
        var gg = new Graph();
        new TurtleParser().Load(gg, new StringReader(Prefixes + "_:a skos:broader ex:T1 .\n"));
        new TurtleParser().Load(gg, new StringReader(Prefixes + "_:a skos:broader ex:T2 .\n"));
        var subjects = gg.Triples.Select(t => t.Subject).Distinct().Count();
        Rep.P($"two Turtle documents each with _:a, loaded into one graph: {subjects} distinct subject node(s)");
        var gm = new Graph(); var gn = new Graph();
        new TurtleParser().Load(gm, new StringReader(Prefixes + "_:a skos:broader ex:T1 .\n"));
        new TurtleParser().Load(gn, new StringReader(Prefixes + "_:a skos:broader ex:T2 .\n"));
        gm.Merge(gn);
        Rep.P($"the same two documents in two graphs, then gm.Merge(gn): {gm.Triples.Select(t => t.Subject).Distinct().Count()} distinct subject node(s)");
        var ga = new Graph(); var gb = new Graph();
        ga.Assert(new Triple(ga.CreateBlankNode(), broader, K.N("ex:T1")));
        gb.Assert(new Triple(gb.CreateBlankNode(), broader, K.N("ex:T2")));
        ga.Assert(gb.Triples);
        Rep.P($"two graphs each with a fresh auto-numbered blank subject, triples of the second asserted into the first: {ga.Triples.Select(t => t.Subject).Distinct().Count()} distinct subject node(s)");
    }

    // ------------------------------------------------------------------ literal where a concept is expected
    static void LiteralAsConcept()
    {
        Rep.P("\nA literal object where a concept is expected");
        var ttl = Prefixes + "ex:l1 skos:broader \"l2\" , ex:l3 .\nex:l3 skos:broader \"l4\" .\n";
        var (st, g, ds) = Wrap(K.GraphFromTurtle(ttl));
        var broader = K.N("skos:broader");
        Rep.Check("literal-object", "Turtle->Graph", "ancestors of ex:l1 including literals", ["\"l2\"", "\"l4\"", "ex:l3"],
            () => K.Render(K.Reach(K.Up(new GraphSrc(g), broader), K.N("ex:l1"))),
            ("S+", () => K.Sparql(ds, "ex:l1 skos:broader+ ?o", ["o"])));
        Rep.Check("literal-object", "Turtle->Graph", "the same keeping IRIs only", ["ex:l3"],
            () => K.Render(K.Reach(K.Up(new GraphSrc(g), broader), K.N("ex:l1")).OfType<IUriNode>()),
            ("S+ FILTER isIRI", () => K.Sparql(ds, "ex:l1 skos:broader+ ?o . FILTER(isIRI(?o))", ["o"])));
        var lit = g.Triples.Select(t => t.Object).OfType<ILiteralNode>().First();
        Rep.P("asserting a triple with a literal subject: " + Try(() => g.Assert(new Triple(lit, broader, K.N("ex:l3"))).ToString()));
        Rep.P("an IRI-looking literal equals the IRI node: " + g.CreateLiteralNode("http://example.org/ns#l3").Equals(K.N("ex:l3")));
    }

    // ------------------------------------------------------------------ literal equality
    sealed record Lit(string Name, string Lexical, string Datatype, string Lang, string Sparql);

    static void LiteralEquality()
    {
        Rep.P("\nLiteral equality. Each row asks whether a lookup term finds a stored literal. Columns are the index lookup GetTriplesWithPredicateObject, a full scan with Equals, ContainsTriple, a SPARQL constant in the pattern and SPARQL FILTER(?o = term). Left to right Strict mode, then the same four graph API and SPARQL columns again under Loose mode.");
        const string xsd = "http://www.w3.org/2001/XMLSchema#";
        var ttl = Prefixes + "ex:a ex:pInt \"1\"^^xsd:integer .\nex:a ex:pStr \"x\" .\nex:a ex:pLang \"x\"@en .\nex:a ex:pDec \"1.0\"^^xsd:decimal .\n";
        var (st, g, ds) = Wrap(K.GraphFromTurtle(ttl));
        var subj = K.N("ex:a");
        var rows = new (string pred, Lit term)[]
        {
            ("ex:pInt", new("\"1\"^^integer (same)", "1", xsd + "integer", null, "\"1\"^^<" + xsd + "integer>")),
            ("ex:pInt", new("\"01\"^^integer", "01", xsd + "integer", null, "\"01\"^^<" + xsd + "integer>")),
            ("ex:pInt", new("\"+1\"^^integer", "+1", xsd + "integer", null, "\"+1\"^^<" + xsd + "integer>")),
            ("ex:pInt", new("\"1.0\"^^decimal", "1.0", xsd + "decimal", null, "\"1.0\"^^<" + xsd + "decimal>")),
            ("ex:pInt", new("\"1\" plain", "1", null, null, "\"1\"")),
            ("ex:pDec", new("\"1.0\"^^decimal (same)", "1.0", xsd + "decimal", null, "\"1.0\"^^<" + xsd + "decimal>")),
            ("ex:pDec", new("\"1.00\"^^decimal", "1.00", xsd + "decimal", null, "\"1.00\"^^<" + xsd + "decimal>")),
            ("ex:pStr", new("\"x\" plain (same)", "x", null, null, "\"x\"")),
            ("ex:pStr", new("\"x\"^^xsd:string", "x", xsd + "string", null, "\"x\"^^<" + xsd + "string>")),
            ("ex:pStr", new("\"x\"@en", "x", null, "en", "\"x\"@en")),
            ("ex:pLang", new("\"x\"@en (same)", "x", null, "en", "\"x\"@en")),
            ("ex:pLang", new("\"x\"@EN", "x", null, "EN", "\"x\"@EN")),
            ("ex:pLang", new("\"x\" plain", "x", null, null, "\"x\"")),
        };
        Rep.P($"{"stored, lookup",-34} | {"idx",-5} {"scan",-5} {"contains",-8} {"spq-const",-9} {"spq-filter",-10} | LOOSE: {"idx",-5} {"scan",-5} {"contains",-8} {"spq-const",-9} {"spq-filter",-10}");
        var previous = EqualityHelper.LiteralEqualityMode;
        try
        {
            foreach (var (pred, term) in rows)
            {
                var pn = K.N(pred);
                ILiteralNode node = term.Lang != null ? g.CreateLiteralNode(term.Lexical, term.Lang)
                    : term.Datatype != null ? g.CreateLiteralNode(term.Lexical, new Uri(term.Datatype))
                    : g.CreateLiteralNode(term.Lexical);
                string One(LiteralEqualityMode mode)
                {
                    EqualityHelper.LiteralEqualityMode = mode;
                    var idx = g.GetTriplesWithPredicateObject(pn, node).Any();
                    var scan = g.Triples.Any(t => t.Predicate.Equals(pn) && t.Object.Equals(node));
                    var cont = g.ContainsTriple(new Triple(subj, pn, node));
                    var c = K.Ask(ds, $"ex:a {pred} {term.Sparql}");
                    var f = K.Sparql(ds, $"ex:a {pred} ?o . FILTER(?o = {term.Sparql})", ["o"]).Count > 0;
                    return $"{Y(idx),-5} {Y(scan),-5} {Y(cont),-8} {Y(c),-9} {Y(f),-10}";
                }
                var strict = Try(() => One(LiteralEqualityMode.Strict));
                var loose = Try(() => One(LiteralEqualityMode.Loose));
                Rep.P($"{pred + " " + term.Name,-34} | {strict} | LOOSE: {loose}");
            }
        }
        finally { EqualityHelper.LiteralEqualityMode = previous; }
        static string Y(bool b) => b ? "yes" : "no";
    }
}
