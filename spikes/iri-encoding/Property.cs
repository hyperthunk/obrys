// SPDX-License-Identifier: MPL-2.0
using System.Text;

/// A seeded generator of legal IRIs of every awkward kind, and their spellings in text.
static class Gen
{
    static readonly string[] Schemes = ["http", "https", "HTTP", "Https", "urn", "mailto", "tag", "foo+bar"];
    static readonly string[] Hosts = ["example.org", "EXAMPLE.org", "Example.Org", "café.example.org", "xn--caf-dma.example.org", "[::1]", "127.0.0.1", "example.org."];
    static readonly string[] Ports = ["", "", "", ":80", ":443", ":8080", ":99999", ":", ":09"];
    static readonly string[] Users = ["", "", "", "u@", "User@", "a:b@"];
    static readonly string[] Segments = ["a", "A", "b", "..", ".", "café", "%7E", "%7e", "%c3%a9", "%C3%A9", "%2F", "%2f", "%20", "~", "😀", "", "�", "é", "z", "as-written", "a;b=c", "!$&'()*+,", "%41"];
    static readonly string[] Queries = ["", "", "", "?q=été", "?", "?a=%2F&b", "?Q"];
    static readonly string[] Fragments = ["", "", "", "#x", "#é", "#", "#%C3%A9", "#Part"];

    static string Pick(Random r, string[] xs) => xs[r.Next(xs.Length)];

    /// One legal IRI. A few start with the codec's prefix, as an IRI written by someone else might.
    public static string Iri(Random r)
    {
        var scheme = Pick(r, Schemes);
        string iri = scheme.ToLowerInvariant() switch
        {
            "urn" => scheme + ":example:" + Pick(r, Segments) + Pick(r, Segments),
            "mailto" => scheme + ":someone@" + Pick(r, Hosts),
            "tag" => scheme + ":example.org,2026:" + Pick(r, Segments),
            "foo+bar" => scheme + ":" + Pick(r, Segments),
            _ => scheme + "://" + Pick(r, Users) + Pick(r, Hosts) + Pick(r, Ports) + Path(r) + Pick(r, Queries) + Pick(r, Fragments),
        };
        if (r.Next(20) == 0) iri = Codec.Prefix + (r.Next(2) == 0 ? Convert.ToHexStringLower(Encoding.UTF8.GetBytes(iri)) : Pick(r, Segments));
        return iri;
    }

    static string Path(Random r)
    {
        int n = r.Next(4);
        var sb = new StringBuilder();
        for (int i = 0; i < n; i++) sb.Append('/').Append(Pick(r, Segments));
        if (n > 0 && r.Next(4) == 0) sb.Append('/');
        return sb.ToString();
    }

    /// The IRI as written in Turtle, SPARQL or N-Quads, with some characters written as \u or \U escapes, which read as the same IRI.
    public static string Escaped(Random r, string iri)
    {
        var sb = new StringBuilder();
        foreach (var rune in iri.EnumerateRunes())
        {
            bool escape = rune.Value > 127 ? r.Next(2) == 0 : r.Next(40) == 0;
            if (!escape) sb.Append(rune.ToString());
            else if (rune.Value > 0xFFFF || r.Next(4) == 0) sb.Append($"\\U{rune.Value:X8}");
            else sb.Append($"\\u{rune.Value:X4}");
        }
        return "<" + sb + ">";
    }

    /// The IRI as a prefix declaration and a prefixed name, where its local part can be written as one, with an escape where the grammar needs one.
    public static (string decl, string name)? Prefixed(string iri, bool sparql)
    {
        int cut = iri.LastIndexOfAny(['/', '#', ':']);
        if (cut < 0 || cut == iri.Length - 1) return null;
        var (ns, local) = (iri[..(cut + 1)], iri[(cut + 1)..]);
        if (local[0] is '-' or '.' || local[^1] == '.') return null;
        var sb = new StringBuilder();
        for (int i = 0; i < local.Length; i++)
        {
            char c = local[i];
            if (char.IsAsciiLetterOrDigit(c) || c is '_' or '-' || c > 127 && char.IsLetter(c)) sb.Append(c);
            else if (c == '%' && i + 2 < local.Length) { sb.Append(local, i, 3); i += 2; }
            else if ("~.!$&'()*+,;=".Contains(c)) sb.Append('\\').Append(c);
            else return null;
        }
        return (sparql ? $"PREFIX ex: <{ns}>" : $"@prefix ex: <{ns}> .", "ex:" + sb);
    }
}

/// Part 1, question 7. Generated IRIs through every door under (a)+(b): each comes back as written, two spellings stay two IRIs, and a seeded fault is caught.
static class Property
{
    const string P = "<http://example.org/p>";

    public static void Run(int count, int seed, string setting = null)
    {
        Fn.Register();
        Rep.P($"\n== 7. Property: {count} generated IRIs from seed {seed}, through every door under (a)+(b){(setting == null ? "" : ", " + setting)}");
        var failures = new Dictionary<string, (int n, string first)>();
        var refusals = new Dictionary<string, (int n, string first)>();
        int checks = 0;
        void Expect(string door, int i, string iri, bool ok, string got)
        {
            checks++;
            if (ok) return;
            // A refusal before anything is held or answered is loud. Anything else that differs from the oracle is a silent wrong answer.
            var into = got.StartsWith("refused") || got.StartsWith("raised RdfParseException") ? refusals : failures;
            into.TryGetValue(door, out var f);
            into[door] = (f.n + 1, f.first ?? $"case {i}, {Rep.Show(iri)}, got {Rep.Show(got ?? "")}");
        }

        for (int i = 0; i < count; i++)
        {
            var r = new Random(seed + i);
            var iri = Gen.Iri(r);
            var term = "<" + iri + ">";
            string Subject(Store st) => st.Quads() is [var q] ? q[..q.IndexOf(' ')] : string.Join(" | ", st.Quads());
            Store Loaded(string text, Lang lang) { var st = new Store(Mode.AB); st.Load(text, lang); return st; }
            Store Held() { var st = new Store(Mode.AB); st.Add([(iri, "http://example.org/p", "http://example.org/o")]); return st; }
            string Rows(Store st, string q) => string.Join(" | ", st.Lines(st.Query(q)));
            void Door(string name, Func<string> got, string expected) { var g = Rep.Cell(got); Expect(name, i, iri, g == expected, g); }

            Door("graph API in, quads out", () => Subject(Held()), term);
            Door("Turtle", () => Subject(Loaded($"{Gen.Escaped(r, iri)} {P} <http://example.org/o> .", Lang.Turtle)), term);
            Door("TriG, as a graph name", () => Loaded($"{Gen.Escaped(r, iri)} {{ <http://example.org/s> {P} <http://example.org/o> }}", Lang.TriG).Quads().Single().Split(' ')[^1], term);
            Door("N-Quads", () => Subject(Loaded($"{Gen.Escaped(r, iri)} {P} <http://example.org/o> {Gen.Escaped(r, iri)} .", Lang.NQuads)), term);
            if (Gen.Prefixed(iri, false) is var (decl, name))
                Door("Turtle, prefixed name", () => Subject(Loaded($"{decl}\n{name} {P} <http://example.org/o> .", Lang.Turtle)), term);
            if (Gen.Prefixed(iri, true) is var (sdecl, sname))
                Door("SPARQL, prefixed name", () => Rows(Held(), $"{sdecl}\nSELECT ?o WHERE {{ {sname} {P} ?o }}"), "o=<http://example.org/o>");
            Door("INSERT DATA", () => { var st = new Store(Mode.AB); st.Update($"INSERT DATA {{ {Gen.Escaped(r, iri)} {P} <http://example.org/o> }}"); return Subject(st); }, term);
            Door("DELETE DATA", () => { var st = Held(); st.Update($"DELETE DATA {{ {Gen.Escaped(r, iri)} {P} <http://example.org/o> }}"); return st.Quads().Count.ToString(); }, "0");
            Door("SELECT constant", () => Rows(Held(), $"SELECT ?o WHERE {{ {Gen.Escaped(r, iri)} {P} ?o }}"), "o=<http://example.org/o>");
            Door("VALUES", () => Rows(Held(), $"SELECT ?s WHERE {{ VALUES ?s {{ {Gen.Escaped(r, iri)} }} ?s {P} ?o }}"), "s=" + term);
            Door("SELECT binding", () => Rows(Held(), $"SELECT ?s WHERE {{ ?s {P} ?o }}"), "s=" + term);
            Door("CONSTRUCT", () => Rows(Held(), $"CONSTRUCT {{ ?s {P} {Gen.Escaped(r, iri)} }} WHERE {{ ?s {P} ?o }}"), $"{term} {P} {term}");
            Door("STR()", () => Rows(Held(), $"SELECT ?x WHERE {{ ?s {P} ?o . BIND(STR(?s) AS ?x) }}"), "x=\"" + iri + "\"");
            Door("IRI() of the text", () => Rows(Held(), $"SELECT ?s WHERE {{ ?s {P} ?o FILTER(?s = IRI(\"{iri}\")) }}"), "s=" + term);
            Door("IRI(STR(?s)) = ?s", () => Rows(Held(), $"SELECT ?s WHERE {{ ?s {P} ?o FILTER(IRI(STR(?s)) = ?s) }}"), "s=" + term);
            Door("GRAPH ?g", () => { var st = new Store(Mode.AB); st.Update($"INSERT DATA {{ GRAPH {Gen.Escaped(r, iri)} {{ <http://example.org/s> {P} <http://example.org/o> }} }}"); return Rows(st, "SELECT ?g WHERE { GRAPH ?g { ?s ?p ?o } }"); }, "g=" + term);

            // A second spelling of the same IRI by System.Uri's rules, where it is another IRI by RDF 1.1's.
            if (Uri.TryCreate(iri, UriKind.Absolute, out var u) && u.AbsoluteUri != iri && Codec.IsIri(u.AbsoluteUri))
            {
                var other = u.AbsoluteUri;
                Door("two spellings, two triples", () => { var st = Held(); st.Update($"INSERT DATA {{ <{other}> {P} <http://example.org/o> }}"); return st.Quads().Count.ToString(); }, "2");
                Door("two spellings, a constant finds its own", () => { var st = Held(); st.Update($"INSERT DATA {{ <{other}> {P} <http://example.org/o2> }}"); return Rows(st, $"SELECT ?o WHERE {{ <{other}> {P} ?o }}"); }, "o=<http://example.org/o2>");
            }
        }

        Rep.P($"checks {checks}, silently wrong {failures.Values.Sum(f => f.n)}, refused loudly {refusals.Values.Sum(f => f.n)}");
        foreach (var (door, (n, first)) in failures.OrderBy(f => f.Key)) Rep.P($"- silently wrong at {door}: {n}, first {first}");
        foreach (var (door, (n, first)) in refusals.OrderBy(f => f.Key)) Rep.P($"- refused at {door}: {n}, first {first}");
        Rep.Check(failures.Count == 0, $"property{(setting == null ? "" : ", " + setting)}: no generated IRI is silently wrong at any door ({failures.Values.Sum(f => f.n)} of {checks})");
        // The one refusal expected is the engine's tokeniser refusing a percent-encoding in a local name, which the grammar allows.
        Rep.Check(refusals.Keys.All(k => k.Contains("prefixed name")), $"property{(setting == null ? "" : ", " + setting)}: the only refusals are of a percent-encoding in a local name");
    }
}
