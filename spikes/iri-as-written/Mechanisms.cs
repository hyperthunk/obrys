// SPDX-License-Identifier: MPL-2.0
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Parsing.Handlers;
using VDS.RDF.Parsing.Tokens;
using static Nodes;

/// A factory that records each string the engine asks it for, and makes the URI with the options given.
sealed class RecordingFactory(UriCreationOptions options) : IUriFactory
{
    public readonly List<string> Asked = [];
    public bool InternUris { get; set; }
    public Uri Create(string uri) { Asked.Add(uri); return new Uri(uri, options); }
    public Uri Create(Uri baseUri, string relativeUri) { Asked.Add(relativeUri); return new Uri(baseUri, relativeUri); }
    public bool TryGetUri(string uri, out Uri value) { value = null; return false; }
    public void Clear() { }
}

/// A handler that records the IRI each triple's subject reaches it with.
sealed class RecordingHandler(IGraph g) : GraphHandler(g)
{
    public readonly List<string> Subjects = [];
    protected override bool HandleTripleInternal(Triple t)
    {
        Subjects.Add(Spelling(t.Subject));
        return base.HandleTripleInternal(t);
    }
}

/// A URI node that compares, hashes and orders by the text as written.
sealed class OrdinalUriNode(Uri u) : UriNode(u)
{
    string Text => Uri.OriginalString;
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Text);
    public override bool Equals(object obj) => obj is INode n && Equals(n);
    public override bool Equals(INode other) => other is IUriNode u && string.Equals(Text, u.Uri.OriginalString, StringComparison.Ordinal);
    public override bool Equals(IRefNode other) => Equals((INode)other);
    public override bool Equals(IUriNode other) => Equals((INode)other);
    public override int CompareTo(INode other) => other is IUriNode u ? string.CompareOrdinal(Text, u.Uri.OriginalString) : base.CompareTo(other);
    public override int CompareTo(IRefNode other) => CompareTo((INode)other);
    public override int CompareTo(IUriNode other) => CompareTo((INode)other);
}

static class Mechanisms
{
    public static void Run()
    {
        Factory();
        Dangerous();
        Handler();
        Subclass();
    }

    /// Swaps the engine's root factory for one of ours, runs a door, and puts the root back.
    static T WithRoot<T>(IUriFactory f, Func<T> body)
    {
        var root = UriFactory.Root;
        UriFactory.Root = f;
        try { return body(); }
        finally { UriFactory.Root = root; }
    }

    static void Factory()
    {
        Rep.P("\n== M1. A factory of our own as UriFactory.Root and as the graph's factory, and interning off");
        Rep.P("| IRI | Turtle: factory asked for | Turtle: held | INSERT DATA: factory asked for | SELECT constant: factory asked for | Turtle, interning off: held |");
        Rep.P("|---|---|---|---|---|---|");
        foreach (var (label, s) in Iris.All)
        {
            string Asked(RecordingFactory f) => f.Asked.Contains(s) ? "as written" : f.Asked.Contains(Iris.UriForm(s)) ? "URI form" : "neither: " + string.Join(" ", f.Asked.Select(Iris.Show));
            var ttl = Rep.Cell(() =>
            {
                var f = new RecordingFactory(new UriCreationOptions());
                var g = new Graph { UriFactory = f };
                WithRoot(f, () => { new TurtleParser().Load(g, new StringReader($"<{s}> <{Iris.P}> \"v\" .")); return 0; });
                return Asked(f) + " | " + Doors.Mark(s, Spelling(g.Triples.Single().Subject));
            });
            var ins = Rep.Cell(() =>
            {
                var f = new RecordingFactory(new UriCreationOptions());
                WithRoot(f, () => { new Store().Update($"INSERT DATA {{ <{s}> <{Iris.P}> \"v\" }}"); return 0; });
                return Asked(f);
            });
            var sel = Rep.Cell(() =>
            {
                var f = new RecordingFactory(new UriCreationOptions());
                WithRoot(f, () => new VDS.RDF.Parsing.SparqlQueryParser().ParseFromString($"SELECT ?o WHERE {{ <{s}> <{Iris.P}> ?o }}"));
                return Asked(f);
            });
            var intern = Rep.Cell(() =>
            {
                var root = UriFactory.Root; var was = root.InternUris; root.InternUris = false;
                try { var st = new Store(); st.LoadTurtle($"<{s}> <{Iris.P}> \"v\" ."); return Doors.Mark(s, Spelling(st.All()[0].Subject)); }
                finally { root.InternUris = was; }
            });
            Rep.P($"| {label} | {ttl} | {ins} | {sel} | {intern} |");
        }
    }

    static void Dangerous()
    {
        Rep.P("\n== M2. DangerousDisablePathAndQueryCanonicalization, in the factory the parsers call and on nodes the graph API makes");
        Rep.P("| IRI | Turtle through a factory with the option: held | graph API node with the option against one without, both as written: Equals | as written against URI form, both with the option: Equals, same hash, triples held | SELECT constant as written finds a node made with the option |");
        Rep.P("|---|---|---|---|---|");
        var opt = new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true };
        foreach (var (label, s) in Iris.All)
        {
            var abs = Iris.UriForm(s);
            var ttl = Rep.Cell(() =>
            {
                var f = new RecordingFactory(opt);
                var g = new Graph { UriFactory = f };
                WithRoot(f, () => { new TurtleParser().Load(g, new StringReader($"<{s}> <{Iris.P}> \"v\" .")); return 0; });
                return Doors.Mark(s, Spelling(g.Triples.Single().Subject));
            });
            var mixed = Rep.Cell(() => new UriNode(new Uri(s, opt)).Equals(Iri(s)).ToString());
            var pair = abs == s ? "one spelling" : Rep.Cell(() =>
            {
                var a = new UriNode(new Uri(s, opt)); var b = new UriNode(new Uri(abs, opt));
                var g = new Graph();
                g.Assert(new Triple(a, Iri(Iris.P), Lit("v"))); g.Assert(new Triple(b, Iri(Iris.P), Lit("v")));
                return $"{a.Equals(b)}, {a.GetHashCode() == b.GetHashCode()}, {g.Triples.Count}";
            });
            var find = Rep.Cell(() =>
            {
                var st = new Store(); st.Add(new Triple(new UriNode(new Uri(s, opt)), Iri(Iris.P), Lit("v")));
                return Rows(st.Query($"SELECT ?o WHERE {{ <{s}> <{Iris.P}> ?o }}")).Count.ToString();
            });
            Rep.P($"| {label} | {ttl} | {mixed} | {pair} | {find} |");
        }
    }

    static void Handler()
    {
        Rep.P("\n== M3. A handler of our own under the Turtle parser, and the Turtle tokeniser's token text");
        Rep.P("| IRI | the handler receives | the tokeniser's URI token holds |");
        Rep.P("|---|---|---|");
        foreach (var (label, s) in Iris.All)
        {
            var text = $"<{s}> <{Iris.P}> \"v\" .";
            var handled = Rep.Cell(() =>
            {
                var h = new RecordingHandler(new Graph());
                new TurtleParser().Load(h, new StringReader(text));
                return Doors.Mark(s, h.Subjects.Single());
            });
            var token = Rep.Cell(() =>
            {
                var tk = new TurtleTokeniser(new StringReader(text), TurtleSyntax.W3C);
                IToken t;
                do { t = tk.GetNextToken(); } while (t.TokenType != Token.URI && t.TokenType != Token.EOF);
                return Doors.Mark(s, t.Value);
            });
            Rep.P($"| {label} | {handled} | {token} |");
        }
    }

    static void Subclass()
    {
        Rep.P("\n== M4. A subclass of UriNode that compares by the text as written");
        Rep.P("| IRI | two spellings, ours: triples held | lookup, ours as written | lookup, the engine's node as written | lookup, the engine's node in URI form | SELECT constant as written, rows | ours.CompareTo(engine's, URI form) | engine's.CompareTo(ours) | ours.Equals(engine's) | engine's.Equals(ours) |");
        Rep.P("|---|---|---|---|---|---|---|---|---|---|");
        foreach (var (label, s) in Iris.All)
        {
            var abs = Iris.UriForm(s);
            if (abs == s || abs.StartsWith("refused")) continue;
            var row = Rep.Cell(() =>
            {
                var ours = new OrdinalUriNode(new Uri(s)); var oursAbs = new OrdinalUriNode(new Uri(abs));
                var p = new OrdinalUriNode(new Uri(Iris.P));
                var g = new Graph();
                g.Assert(new Triple(ours, p, Lit("written"))); g.Assert(new Triple(oursAbs, p, Lit("uri form")));
                string Look(INode n) => string.Join("+", g.GetTriplesWithSubject(n).Select(t => Spelling(t.Object)).DefaultIfEmpty("none"));
                var st = new Store(); st.Add(new Triple(ours, p, Lit("written")), new Triple(oursAbs, p, Lit("uri form")));
                var rows = string.Join("+", Rows(st.Query($"SELECT ?o WHERE {{ <{s}> <{Iris.P}> ?o }}")).Select(r => Spelling(r["o"])).DefaultIfEmpty("none"));
                var engines = Iri(abs);
                return $"{g.Triples.Count} | {Look(ours)} | {Look(Iri(s))} | {Look(Iri(abs))} | {rows} | {ours.CompareTo(engines)} | {engines.CompareTo(ours)} | {ours.Equals(engines)} | {engines.Equals(ours)}";
            });
            Rep.P($"| {label} | {row} |");
        }
    }
}
