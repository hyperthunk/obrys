// SPDX-License-Identifier: MPL-2.0

/// Part 1, question 4. The inputs the probe refused: a base and relative IRIs, \u escapes in IRIs, escapes in local names, prefixed names whose expansion needs encoding, and text in comments and strings that looks like an IRI.
static class Inputs
{
    const string P = "<http://example.org/p>";

    /// RFC 3986 section 5.4, the normal and abnormal examples, against the base it gives.
    static readonly (string reference, string expected)[] Rfc3986 =
    [
        ("g:h", "g:h"), ("g", "http://a/b/c/g"), ("./g", "http://a/b/c/g"), ("g/", "http://a/b/c/g/"), ("/g", "http://a/g"), ("//g", "http://g"),
        ("?y", "http://a/b/c/d;p?y"), ("g?y", "http://a/b/c/g?y"), ("#s", "http://a/b/c/d;p?q#s"), ("g#s", "http://a/b/c/g#s"), ("g?y#s", "http://a/b/c/g?y#s"),
        (";x", "http://a/b/c/;x"), ("g;x", "http://a/b/c/g;x"), ("g;x?y#s", "http://a/b/c/g;x?y#s"), ("", "http://a/b/c/d;p?q"), (".", "http://a/b/c/"),
        ("./", "http://a/b/c/"), ("..", "http://a/b/"), ("../", "http://a/b/"), ("../g", "http://a/b/g"), ("../..", "http://a/"), ("../../", "http://a/"),
        ("../../g", "http://a/g"), ("../../../g", "http://a/g"), ("../../../../g", "http://a/g"), ("/./g", "http://a/g"), ("/../g", "http://a/g"),
        ("g.", "http://a/b/c/g."), (".g", "http://a/b/c/.g"), ("g..", "http://a/b/c/g.."), ("..g", "http://a/b/c/..g"), ("./../g", "http://a/b/g"),
        ("./g/.", "http://a/b/c/g/"), ("g/./h", "http://a/b/c/g/h"), ("g/../h", "http://a/b/c/h"), ("g;x=1/./y", "http://a/b/c/g;x=1/y"),
        ("g;x=1/../y", "http://a/b/c/y"), ("g?y/./x", "http://a/b/c/g?y/./x"), ("g?y/../x", "http://a/b/c/g?y/../x"), ("g#s/./x", "http://a/b/c/g#s/./x"),
        ("g#s/../x", "http://a/b/c/g#s/../x"), ("http:g", "http:g"),
    ];

    record Doc(string Name, Lang Lang, string Text, string[] Expect);

    static readonly Doc[] Docs =
    [
        new("Turtle, a base outside ASCII, a relative base, a base in SPARQL form", Lang.Turtle,
            "@base <http://example.org/é/> .\n<a> " + P + " \"v\" .\n@base <sub/> .\n<b> " + P + " \"v\" .\nBASE <http://EXAMPLE.org/>\n<c> " + P + " \"v\" .\n<#f> " + P + " \"v\" .",
            ["<http://example.org/é/a>", "<http://example.org/é/sub/b>", "<http://EXAMPLE.org/c>", "<http://EXAMPLE.org/#f>"]),
        new("Turtle, a relative namespace", Lang.Turtle, "@base <http://example.org/é/> .\n@prefix ex: <ns/> .\nex:a " + P + " \"v\" .", ["<http://example.org/é/ns/a>"]),
        new("Turtle, \\u, \\U and an escaped ASCII character in IRIs", Lang.Turtle,
            "<http://example.org/caf\\u00E9> " + P + " \"v\" .\n<http://example.org/\\U0001F600> " + P + " \"v\" .\n<\\u0068ttp://example.org/x> " + P + " \"v\" .",
            ["<http://example.org/café>", "<http://example.org/😀>", "<http://example.org/x>"]),
        new("Turtle, \\u that makes a space", Lang.Turtle, "<http://example.org/a\\u0020b> " + P + " \"v\" .", ["refused"]),
        new("Turtle, \\u that makes a >", Lang.Turtle, "<http://example.org/a\\u003Eb> " + P + " \"v\" .", ["refused"]),
        new("N-Quads, \\u in a subject and a graph name", Lang.NQuads, "<http://example.org/caf\\u00E9> " + P + " \"v\" <http://example.org/g/\\u00E9> .", ["<http://example.org/café>"]),
        new("Turtle, escapes in local names", Lang.Turtle, "@prefix ex: <http://example.org/> .\nex:a\\-b " + P + " \"v\" .\nex:a\\~b " + P + " \"v\" .\nex:\\#x " + P + " \"v\" .\nex:a\\.b " + P + " \"v\" .",
            ["<http://example.org/a-b>", "<http://example.org/a~b>", "<http://example.org/#x>", "<http://example.org/a.b>"]),
        new("Turtle, a percent-encoding in a local name, upper hex", Lang.Turtle, "@prefix ex: <http://example.org/> .\nex:caf%C3%A9 " + P + " \"v\" .", ["<http://example.org/caf%C3%A9>"]),
        new("Turtle, a percent-encoding in a local name, lower hex", Lang.Turtle, "@prefix ex: <http://example.org/> .\nex:a%7e " + P + " \"v\" .", ["<http://example.org/a%7e>"]),
        new("Turtle, prefixed names whose expansion the engine rewrites", Lang.Turtle,
            "@prefix ex: <http://EXAMPLE.org/> .\n@prefix e2: <http://example.org/> .\n@prefix e3: <http://example.org> .\n@prefix : <http://example.org/é/> .\nex:a " + P + " \"v\" .\ne2:café " + P + " \"v\" .\ne3:a " + P + " \"v\" .\n:x " + P + " \"v\" .\nex: " + P + " \"v\" .",
            ["<http://EXAMPLE.org/a>", "<http://example.org/café>", "<http://example.orga>", "<http://example.org/é/x>", "<http://EXAMPLE.org/>"]),
        new("Turtle, IRI-like text in comments and strings, CRLF, tabs, an astral character before an IRI", Lang.Turtle,
            "# <http://EXAMPLE.org/no> ex:no\r\n@prefix ex: <http://EXAMPLE.org/> .\r\n<http://example.org/é#frag>\t" + P + "\t\"<http://EXAMPLE.org/no>\" .\r\n" +
            "<http://example.org/s2> " + P + " '''x\n<http://EXAMPLE.org/no>\n''' , 'ex:no' , \"a\\\"<http://EXAMPLE.org/no>\" .\n" +
            "<http://example.org/s3> " + P + " \"😀😀\" . <http://example.org/é3> " + P + " \"😀 # not a comment\" . # <http://EXAMPLE.org/no>\nex:yes " + P + " \"\"\"<x>\"\"\" .",
            ["<http://example.org/é#frag>", "<http://example.org/s2>", "<http://example.org/s3>", "<http://example.org/é3>", "<http://EXAMPLE.org/yes>"]),
    ];

    record Query(string Name, string Text, string Expect);

    static readonly Query[] Queries =
    [
        new("SPARQL, \\u in an IRI", "SELECT ?o WHERE { <http://example.org/caf\\u00E9> " + P + " ?o }", "o=\"v\""),
        new("SPARQL, an escape in a local name", "PREFIX ex: <http://example.org/> SELECT ?x WHERE { BIND(STR(ex:a\\~b) AS ?x) }", "x=\"http://example.org/a~b\""),
        new("SPARQL, a \\u in a local name, which section 19.2 reads before parsing", "PREFIX ex: <http://example.org/> SELECT ?o WHERE { ex:caf\\u00E9 " + P + " ?o }", "o=\"v\""),
        new("SPARQL, a percent-encoding in a local name", "PREFIX ex: <http://example.org/> SELECT ?s WHERE { ?s " + P + " ?o FILTER(?s = ex:caf%C3%A9) }", "no rows"),
        new("SPARQL, STR in a comment, a string and a variable name", "SELECT ?str WHERE { <http://example.org/café> " + P + " ?o . BIND(\"STR(?s) IRI(x)\" AS ?str) # STR( IRI( <http://EXAMPLE.org/no>\n}", "str=\"STR(?s) IRI(x)\""),
        new("SPARQL, a code point escape outside a string or IRI, which section 19.2 reads before parsing", "SELECT ?x WHERE { <http://example.org/café> " + P + " ?o . BIND(\\u0053TR(<http://example.org/café>) AS ?x) }", "x=\"http://example.org/café\""),
    ];

    public static void Run()
    {
        Fn.Register();
        Rep.P("\n== 4. The inputs the probe refused");

        int right = Rfc3986.Count(x => Rep.Cell(() => Resolve.Against("http://a/b/c/d;p?q", x.reference)) == x.expected);
        Rep.P($"RFC 3986 section 5.4, our resolution: {right} of {Rfc3986.Length} examples right");
        Rep.Check(right == Rfc3986.Length, "our resolution meets RFC 3986's examples");
        var shipsWrong = new List<string>();
        int abRight = 0;
        foreach (var (reference, expected) in Rfc3986)
        {
            var text = $"@base <http://a/b/c/d;p?q> .\n<{reference}> {P} \"v\" .";
            string Subject(Mode m) => Rep.Cell(() => { var st = new Store(m); st.Load(text, Lang.Turtle); return st.Quads().Single().Split(' ')[0][1..^1]; });
            var s = Subject(Mode.Ships);
            if (s != expected) shipsWrong.Add($"<{reference}> gave {s}");
            if (Subject(Mode.AB) == expected) abRight++;
        }
        Rep.P($"The same examples through a Turtle load with @base: (a)+(b) {abRight} of {Rfc3986.Length} right, the engine as it ships {Rfc3986.Length - shipsWrong.Count}");
        foreach (var w in shipsWrong) Rep.P("  engine: " + Rep.Show(w));
        Rep.Check(abRight == Rfc3986.Length, "RFC 3986's examples load right through the boundary");
        Rep.P($"- an absolute IRI with dot segments, <http://example.org/a/../b>, is held {Rep.Show(Resolve.Against("http://a/", "http://example.org/a/../b"))}. RFC 3986 section 5.2.2 would give http://example.org/b");

        Rep.P("\n| Input | expected | engine as it ships | (a)+(b) |");
        Rep.P("|---|---|---|---|");
        foreach (var d in Docs)
        {
            var expect = d.Expect.OrderBy(x => x, StringComparer.Ordinal).ToList();
            string Run(Mode m) => Rep.Cell(() =>
            {
                var st = new Store(m);
                st.Load(d.Text, d.Lang);
                var got = st.Quads().Select(q => q.Split(' ')[0]).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                return got.SequenceEqual(expect) ? "right" : "wrong: " + Rep.Show(string.Join(" ", got));
            });
            var (s, ab) = (Run(Mode.Ships), Run(Mode.AB));
            if (d.Expect is ["refused"]) ab = ab.StartsWith("refused") ? "right, refused: " + ab["refused: ".Length..] : ab;
            Rep.P($"| {d.Name} | {Rep.Show(string.Join(" ", d.Expect))} | {s} | {ab} |");
        }
        Rep.P("\n| Query, over café held as written | expected | engine as it ships | (a)+(b) |");
        Rep.P("|---|---|---|---|");
        foreach (var q in Queries)
        {
            string Run(Mode m) => Rep.Cell(() =>
            {
                var st = new Store(m);
                st.Load($"<http://example.org/café> {P} \"v\" .", Lang.Turtle);
                var lines = st.Lines(st.Query(q.Text));
                return Rep.Show(string.Join(" | ", lines.DefaultIfEmpty("no rows")));
            });
            Rep.P($"| {q.Name} | {Rep.Show(q.Expect)} | {Run(Mode.Ships)} | {Run(Mode.AB)} |");
        }
    }
}
