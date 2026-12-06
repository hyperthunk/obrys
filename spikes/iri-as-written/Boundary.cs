// SPDX-License-Identifier: MPL-2.0
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Parsing.Tokens;
using static Nodes;

/// M5. A reversible encoding at the store's boundary. An IRI that System.Uri gives back unchanged is left as it is. Any other IRI, and any IRI that starts with the encoding's own prefix, is held as the prefix and the lower-case hex of its UTF-8 bytes, which System.Uri leaves alone. Text is rewritten on the way in at the spans the engine's tokeniser reports, and every IRI is decoded on the way out.
static class Codec
{
    public const string Prefix = "https://example.org/as-written/";

    /// The seeded fault: the encoding is turned off, so every IRI reaches the engine as written.
    public static bool Off;

    public static bool Stable(string s) => Uri.TryCreate(s, UriKind.Absolute, out var u) && u.AbsoluteUri == s;

    public static string Encode(string s) => Off || Stable(s) && !s.StartsWith(Prefix, StringComparison.Ordinal)
        ? s
        : Prefix + Convert.ToHexStringLower(Encoding.UTF8.GetBytes(s));

    public static string Decode(string s) => s.StartsWith(Prefix, StringComparison.Ordinal)
        ? Encoding.UTF8.GetString(Convert.FromHexString(s[Prefix.Length..]))
        : s;

    public static IUriNode Node(string written) => Iri(Encode(written));

    /// The spelling given back, decoded.
    public static string Out(INode n) => n is IUriNode u ? Decode(u.Uri.OriginalString) : Spelling(n);
}

/// Rewrites the IRIs in Turtle or SPARQL text to their held form, at the spans the engine's tokeniser reports. It refuses what this probe does not handle, a base or a relative IRI, and a prefixed name with an escape in its local part.
static class Rewrite
{
    public static string Turtle(string text) => Apply(text, new TurtleTokeniser(new StringReader(text), TurtleSyntax.W3C));
    public static string Sparql(string text) => Apply(text, new SparqlTokeniser(new StringReader(text), SparqlQuerySyntax.Sparql_1_1));

    static string Apply(string text, ITokeniser tk)
    {
        var lineStart = new List<int> { 0, 0 };
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n') lineStart.Add(i + 1);
        int Off(int line, int pos) => lineStart[line] + pos - 1;

        var spans = new List<(int from, int to, string with)>();
        var prefixes = new Dictionary<string, string>();
        string pendingPrefix = null;
        bool afterPrefixDirective = false;
        IToken t;
        do
        {
            t = tk.GetNextToken();
            switch (t.TokenType)
            {
                case Token.BASEDIRECTIVE:
                    throw new NotSupportedException("a base IRI is refused by this probe");
                case Token.PREFIXDIRECTIVE:
                    afterPrefixDirective = true;
                    break;
                case Token.PREFIX when afterPrefixDirective:
                    pendingPrefix = t.Value;
                    break;
                case Token.URI when pendingPrefix != null:
                    // A namespace is left as written. Every prefixed name that uses it is replaced below where its expansion would be rewritten.
                    prefixes[pendingPrefix] = t.Value;
                    pendingPrefix = null; afterPrefixDirective = false;
                    break;
                case Token.URI:
                    if (!Uri.TryCreate(t.Value, UriKind.Absolute, out _) && !t.Value.Contains(':'))
                        throw new NotSupportedException("a relative IRI is refused by this probe: " + t.Value);
                    var held = Codec.Encode(t.Value);
                    if (held != t.Value) spans.Add(IriSpan(text, Off(t.StartLine, t.StartPosition), Off(t.EndLine, t.EndPosition), t.Value, held));
                    break;
                case Token.DATATYPE when t.Value.StartsWith('<'):
                    var dt = t.Value[1..^1];
                    var dtHeld = Codec.Encode(dt);
                    if (dtHeld != dt) spans.Add(IriSpan(text, Off(t.StartLine, t.StartPosition), Off(t.EndLine, t.EndPosition), dt, dtHeld));
                    break;
                case Token.QNAME or Token.DATATYPE:
                    int c = t.Value.IndexOf(':');
                    if (c < 0 || !prefixes.TryGetValue(t.Value[..(c + 1)], out var ns)) break;
                    if (t.Value.Contains('\\')) throw new NotSupportedException("an escape in a local name is refused by this probe");
                    var full = ns + t.Value[(c + 1)..];
                    if (Codec.Stable(ns) && Codec.Encode(full) == full) break;
                    var (f, e) = (Off(t.StartLine, t.StartPosition), Off(t.EndLine, t.EndPosition));
                    if (text[f..e] != t.Value) throw new InvalidOperationException($"prefixed name span [{f},{e}) holds {text[f..e]}");
                    spans.Add((f, e, "<" + Codec.Encode(full) + ">"));
                    break;
            }
        } while (t.TokenType != Token.EOF);

        var sb = new StringBuilder(text.Length); int at = 0;
        foreach (var (from, to, with) in spans.OrderBy(s => s.from)) { sb.Append(text, at, from - at).Append(with); at = to; }
        sb.Append(text, at, text.Length - at);
        return sb.ToString();
    }

    /// The span of an IRI with its angle brackets. The tokenisers report the span of the text between them, and the check refuses anything else.
    /// The tokenisers do not agree on whether a reported span includes the brackets, so the bracketed IRI is looked for where the span starts, one or two characters either side, and the check refuses anything else.
    static (int, int, string) IriSpan(string text, int from, int to, string value, string held)
    {
        var bracketed = "<" + value + ">";
        foreach (var start in new[] { from - 1, from, from - 2, from + 1 })
            if (start >= 0 && start + bracketed.Length <= text.Length && string.CompareOrdinal(text, start, bracketed, 0, bracketed.Length) == 0)
                return (start, start + bracketed.Length, "<" + held + ">");
        throw new InvalidOperationException($"IRI span [{from},{to}) does not hold {bracketed}");
    }
}

static class Boundary
{
    sealed class Bstore
    {
        public readonly Store S = new();
        public void Add(string written) => S.Add(new Triple(Codec.Node(written), Iri(Iris.P), Lit("v")));
        public void Turtle(string text) => S.LoadTurtle(Rewrite.Turtle(text));
        public void Update(string text) => S.Update(Rewrite.Sparql(text));
        public object Query(string text) => S.Query(Rewrite.Sparql(text));
    }

    public static void Run()
    {
        Rep.P("\n== M5a. The encoding is stable under System.Uri, and every held form is a node apart");
        var held = Iris.All.SelectMany(i => new[] { i.Written, Iris.UriForm(i.Written) }).Where(s => !s.StartsWith("refused")).Distinct().ToList();
        var unstable = held.Select(Codec.Encode).Where(e => !Codec.Stable(e)).ToList();
        Rep.P($"held forms {held.Count}, distinct texts. An encoded form System.Uri rewrites: {(unstable.Count == 0 ? "none" : string.Join(" ", unstable))}");
        int pairs = 0, equal = 0;
        foreach (var a in held) foreach (var b in held)
        {
            if (string.CompareOrdinal(a, b) >= 0) continue;
            pairs++;
            if (Codec.Node(a).Equals(Codec.Node(b))) { equal++; Rep.P($"  equal as nodes: {Iris.Show(a)} and {Iris.Show(b)}"); }
        }
        Rep.P($"pairs of distinct texts {pairs}, equal as nodes {equal}");
        var roundTrip = held.Count(s => Codec.Decode(Codec.Encode(s)) == s);
        Rep.P($"decode(encode(s)) = s for {roundTrip} of {held.Count}");
        Rep.Check(unstable.Count == 0, "an encoded form is stable under System.Uri");
        Rep.Check(equal == 0, "every held form is a node apart");
        Rep.Check(roundTrip == held.Count, "decode(encode(s)) = s");

        Rep.P("\n== M5b. Each door through the boundary");
        Rep.P("| IRI | Turtle load | INSERT DATA | CONSTRUCT template | SELECT constant as written, rows | SELECT constant in URI form, rows | SELECT binding | STR() | DELETE DATA as written, left | DELETE DATA in URI form, left | two spellings held |");
        Rep.P("|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var (label, s) in Iris.All)
        {
            var abs = Iris.UriForm(s);
            Bstore Held() { var b = new Bstore(); b.Add(s); return b; }
            string M(string got) => Doors.Mark(s, got);
            var ttl = Rep.Cell(() => { var b = new Bstore(); b.Turtle($"<{s}> <{Iris.P}> \"v\" ."); return M(Codec.Out(b.S.All().Single().Subject)); });
            var ins = Rep.Cell(() => { var b = new Bstore(); b.Update($"INSERT DATA {{ <{s}> <{Iris.P}> \"v\" }}"); return M(Codec.Out(b.S.All().Single().Subject)); });
            var con = Rep.Cell(() =>
            {
                var b = new Bstore(); b.Add(Iris.X);
                var g = (IGraph)b.Query($"CONSTRUCT {{ <{s}> <{Iris.P}> ?o }} WHERE {{ ?x <{Iris.P}> ?o }}");
                return M(Codec.Out(g.Triples.Single().Subject));
            });
            var constant = Rep.Cell(() => Rows(Held().Query($"SELECT ?o WHERE {{ <{s}> <{Iris.P}> ?o }}")).Count.ToString());
            var constantAbs = abs == s ? "same text" : Rep.Cell(() => Rows(Held().Query($"SELECT ?o WHERE {{ <{abs}> <{Iris.P}> ?o }}")).Count.ToString());
            var binding = Rep.Cell(() => M(Codec.Out(Rows(Held().Query($"SELECT ?s WHERE {{ ?s <{Iris.P}> ?o }}"))[0]["s"])));
            var str = Rep.Cell(() => { var v = Spelling(Rows(Held().Query($"SELECT (STR(?s) AS ?t) WHERE {{ ?s <{Iris.P}> ?o }}"))[0]["t"]); return v.StartsWith(Codec.Prefix) ? "encoded" : M(v); });
            var del = Rep.Cell(() => { var b = Held(); b.Update($"DELETE DATA {{ <{s}> <{Iris.P}> \"v\" }}"); return b.S.All().Count.ToString(); });
            var delAbs = abs == s ? "same text" : Rep.Cell(() => { var b = Held(); b.Update($"DELETE DATA {{ <{abs}> <{Iris.P}> \"v\" }}"); return b.S.All().Count.ToString(); });
            var both = abs == s ? "one spelling" : Rep.Cell(() => { var b = Held(); b.Add(abs); return b.S.All().Count.ToString(); });
            Rep.P($"| {label} | {ttl} | {ins} | {con} | {constant} | {constantAbs} | {binding} | {str} | {del} | {delAbs} | {both} |");
            var differs = abs != s;
            Rep.Check(ttl == "as written" && ins == "as written" && con == "as written" && binding == "as written", $"{label}: every door gives the IRI as written");
            Rep.Check(constant == "1" && del == "0", $"{label}: a constant as written finds it and DELETE DATA as written removes it");
            Rep.Check(!differs || (constantAbs == "0" && delAbs == "1" && both == "2"), $"{label}: the URI form is another IRI");
        }

        Rep.P("\n== M5c. Prefixed names, datatypes, and where the encoding shows through, with café and plain held through the boundary");
        const string cafe = "http://example.org/café";
        const string plain = "http://example.org/plain";
        Bstore Two() { var b = new Bstore(); b.Add(cafe); b.Add(plain); return b; }
        string Subjects(object r, string v = "s") => string.Join(", ", Rows(r).Select(x => Iris.Show(Codec.Out(x[v]))).DefaultIfEmpty("none"));
        void Case(string name, Func<string> f) => Rep.P($"- {name}: {Rep.Cell(f)}");

        Case("Turtle, prefix with an upper-case host, ex:a", () => { var b = new Bstore(); b.Turtle($"@prefix ex: <http://EXAMPLE.org/> . ex:a <{Iris.P}> \"v\" ."); return Iris.Show(Codec.Out(b.S.All().Single().Subject)); });
        Case("SPARQL, PREFIX with a non-ASCII namespace, ex:x in INSERT DATA", () => { var b = new Bstore(); b.Update($"PREFIX ex: <http://example.org/café/> INSERT DATA {{ ex:x <{Iris.P}> \"v\" }}"); return Iris.Show(Codec.Out(b.S.All().Single().Subject)); });
        Case("Turtle, a datatype IRI outside ASCII, the datatype given back", () => { var b = new Bstore(); b.Turtle($"<{plain}> <{Iris.P}> \"1\"^^<http://example.org/dt/é> ."); return Iris.Show(Codec.Decode(((ILiteralNode)b.S.All().Single().Object).DataType.OriginalString)); });
        Case("SPARQL INSERT DATA, a datatype IRI outside ASCII, the datatype given back", () => { var b = new Bstore(); b.Update($"INSERT DATA {{ <{plain}> <{Iris.P}> \"1\"^^<http://example.org/dt/\u00E9> }}"); return Iris.Show(Codec.Decode(((ILiteralNode)b.S.All().Single().Object).DataType.OriginalString)); });
        Case("SPARQL, DATATYPE(?o) of that literal, as the engine gives it", () => { var b = new Bstore(); b.Update($"INSERT DATA {{ <{plain}> <{Iris.P}> \"1\"^^<http://example.org/dt/\u00E9> }}"); var n = Rows(b.Query($"SELECT (DATATYPE(?o) AS ?d) WHERE {{ ?s <{Iris.P}> ?o }}"))[0]["d"]; return Iris.Show(Spelling(n)) + ", decoded " + Iris.Show(Codec.Out(n)); });
        Case("INSERT DATA into GRAPH <café>, the graph name given back", () => { var b = new Bstore(); b.Update($"INSERT DATA {{ GRAPH <{cafe}> {{ <{plain}> <{Iris.P}> \"v\" }} }}"); return string.Join(", ", b.S.Triples.Graphs.Where(g => g.Name != null).Select(g => Iris.Show(Codec.Out(g.Name)))); });
        Case("VALUES ?s { <café> }", () => Subjects(Two().Query($"SELECT ?s WHERE {{ VALUES ?s {{ <{cafe}> }} ?s <{Iris.P}> ?o }}")));
        Case("an IRI written with a \\u escape in SPARQL", () => Subjects(Two().Query($"SELECT ?s WHERE {{ VALUES ?s {{ <http://example.org/caf\\u00E9> }} ?s <{Iris.P}> ?o }}")));
        Case("an IRI inside a string literal is left alone", () => Rewrite.Sparql($"SELECT * WHERE {{ ?s ?p \"<{cafe}>\" }}") == $"SELECT * WHERE {{ ?s ?p \"<{cafe}>\" }}" ? "left alone" : "rewritten");
        Case("a base IRI", () => Rewrite.Turtle("@base <http://example.org/> . <a> <b> <c> ."));
        Case("FILTER(STRSTARTS(STR(?s), \"http://example.org/\"))", () => Subjects(Two().Query($"SELECT ?s WHERE {{ ?s <{Iris.P}> ?o FILTER(STRSTARTS(STR(?s), \"http://example.org/\")) }}")));
        Case("FILTER(REGEX(STR(?s), \"caf\"))", () => Subjects(Two().Query($"SELECT ?s WHERE {{ ?s <{Iris.P}> ?o FILTER(REGEX(STR(?s), \"caf\")) }}")));
        Case("FILTER(?s = IRI(\"http://example.org/café\"))", () => Subjects(Two().Query($"SELECT ?s WHERE {{ ?s <{Iris.P}> ?o FILTER(?s = IRI(\"{cafe}\")) }}")));
        Case("FILTER(?s = <http://example.org/café>), the constant rewritten", () => Subjects(Two().Query($"SELECT ?s WHERE {{ ?s <{Iris.P}> ?o FILTER(?s = <{cafe}>) }}")));
        Case("STRLEN(STR(?s)) for café", () => Spelling(Rows(Two().Query($"SELECT (STRLEN(STR(?s)) AS ?n) WHERE {{ ?s <{Iris.P}> ?o FILTER(?s = <{cafe}>) }}"))[0]["n"]));
        Case("isIRI(?s) for café", () => Spelling(Rows(Two().Query($"SELECT (isIRI(?s) AS ?n) WHERE {{ ?s <{Iris.P}> ?o FILTER(?s = <{cafe}>) }}"))[0]["n"]));
        Case("ORDER BY ?s, with http://example.org/zz also held", () => { var b = Two(); b.Add("http://example.org/zz"); return Subjects(b.Query($"SELECT ?s WHERE {{ ?s <{Iris.P}> ?o }} ORDER BY ?s")); });
        Case("the same ORDER BY on the engine as it ships, graph API", () => { var st = new Store(); st.Add(T(cafe), T(plain), T("http://example.org/zz")); return string.Join(", ", Rows(st.Query($"SELECT ?s WHERE {{ ?s <{Iris.P}> ?o }} ORDER BY ?s")).Select(r => Iris.Show(Spelling(r["s"])))); });
    }
}
