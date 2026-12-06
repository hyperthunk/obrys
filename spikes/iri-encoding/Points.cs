// SPDX-License-Identifier: MPL-2.0
using System.Security.Cryptography;
using System.Text;

/// Part 1, question 1. Every place SPARQL 1.1 lets a query or an update observe or make an IRI's text, run on the engine as it ships, through option (a), and through (a) with (b), against an oracle written by hand from the specification for the IRIs as written.
static class Points
{
    public const string PL = "<http://example.org/plain>", CA = "<http://example.org/café>", UP = "<http://EXAMPLE.org/Up>", CP = "<http://example.org/caf%C3%A9>";
    public const string P = "<http://example.org/p>", Q = "<http://example.org/q>", PE = "<http://example.org/pé>", T = "<http://example.org/t>", DT = "<http://example.org/dt/é>";
    public const string G1 = "<http://example.org/g/é>", G2 = "<http://example.org/g/plain>", GN = "<http://example.org/g/neu-é>";

    /// The data, loaded through the TriG door. CA and CP are two IRIs in RDF 1.1, and one node on the engine as it ships.
    public static readonly string[] Data =
    [
        $"{PL} {P} \"v\"", $"{CA} {P} \"v\"", $"{UP} {P} \"v\"", $"{CP} {Q} \"w\"",
        $"{PL} {PE} {CA}", $"{CA} {PE} {UP}", $"{PL} {T} \"1\"^^{DT}",
        $"{CA} {P} \"g\" {G1}", $"{PL} {P} \"g\" {G2}",
    ];

    public static string TriG(IEnumerable<string> quads)
    {
        var sb = new StringBuilder();
        foreach (var q in quads)
        {
            var parts = Split(q);
            sb.Append(parts.Count == 4 ? $"{parts[3]} {{ {parts[0]} {parts[1]} {parts[2]} . }}\n" : $"{parts[0]} {parts[1]} {parts[2]} .\n");
        }
        return sb.ToString();
    }

    /// Splits a quad line into its terms. A literal holds no space in this data.
    static List<string> Split(string q) => q.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

    static string Lit(string s) => "\"" + s + "\"";
    static string Md5(string s) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(s)));

    record Case(string Name, string Text, string[] Expect, bool Ordered = false, string Note = null);
    record UCase(string Name, string Text, string[] Added, string[] Removed);

    static readonly Case[] Cases =
    [
        new("STR", $"SELECT ?x WHERE {{ ?s {P} \"v\" . BIND(STR(?s) AS ?x) }}", ["x=" + Lit("http://example.org/plain"), "x=" + Lit("http://example.org/café"), "x=" + Lit("http://EXAMPLE.org/Up")]),
        new("IRI() of a string", $"SELECT ?s WHERE {{ ?s ?p ?o FILTER(?s = IRI(\"http://example.org/café\")) }}", ["s=" + CA, "s=" + CA]),
        new("URI() of a string", $"SELECT ?s WHERE {{ ?s ?p ?o FILTER(?s = URI(\"http://EXAMPLE.org/Up\")) }}", ["s=" + UP]),
        new("IRI() of the URI form is another IRI", $"SELECT ?s WHERE {{ ?s ?p ?o FILTER(?s = IRI(\"http://example.org/caf%C3%A9\")) }}", ["s=" + CP]),
        new("IRI() of a relative string, with BASE", $"BASE <http://example.org/> SELECT ?s WHERE {{ ?s {P} \"v\" FILTER(?s = IRI(\"café\")) }}", ["s=" + CA]),
        new("IRI() of an IRI", $"SELECT ?s WHERE {{ ?s {P} \"v\" FILTER(IRI(?s) = {CA}) }}", ["s=" + CA]),
        new("IRI(STR(?s)) = ?s", $"SELECT DISTINCT ?s WHERE {{ ?s ?p ?o FILTER(IRI(STR(?s)) = ?s) }}", ["s=" + PL, "s=" + CA, "s=" + UP, "s=" + CP]),
        new("STRSTARTS over STR", $"SELECT ?s WHERE {{ ?s {P} \"v\" FILTER(STRSTARTS(STR(?s), \"http://example.org/\")) }}", ["s=" + PL, "s=" + CA]),
        new("STRENDS over STR", $"SELECT ?s WHERE {{ ?s {P} \"v\" FILTER(STRENDS(STR(?s), \"é\")) }}", ["s=" + CA]),
        new("CONTAINS over STR", $"SELECT ?s WHERE {{ ?s {P} \"v\" FILTER(CONTAINS(STR(?s), \"EXAMPLE\")) }}", ["s=" + UP]),
        new("REGEX over STR", $"SELECT ?s WHERE {{ ?s {P} \"v\" FILTER(REGEX(STR(?s), \"^http://example[.]org/caf\")) }}", ["s=" + CA]),
        new("REPLACE over STR", $"SELECT ?x WHERE {{ {CA} {P} \"v\" . BIND(REPLACE(STR({CA}), \"http://\", \"\") AS ?x) }}", ["x=" + Lit("example.org/café")]),
        new("SUBSTR over STR", $"SELECT ?x WHERE {{ BIND(SUBSTR(STR({CA}), 20) AS ?x) }}", ["x=" + Lit("café")]),
        new("STRLEN over STR", $"SELECT ?x WHERE {{ BIND(STRLEN(STR({CA})) AS ?x) }}", ["x=\"23\"^^<http://www.w3.org/2001/XMLSchema#integer>"]),
        new("UCASE over STR", $"SELECT ?x WHERE {{ BIND(UCASE(STR({CA})) AS ?x) }}", ["x=" + Lit("HTTP://EXAMPLE.ORG/CAFÉ")]),
        new("LCASE over STR", $"SELECT ?x WHERE {{ BIND(LCASE(STR({UP})) AS ?x) }}", ["x=" + Lit("http://example.org/up")]),
        new("STRBEFORE over STR", $"SELECT ?x WHERE {{ BIND(STRBEFORE(STR({UP}), \"/Up\") AS ?x) }}", ["x=" + Lit("http://EXAMPLE.org")]),
        new("STRAFTER over STR", $"SELECT ?x WHERE {{ BIND(STRAFTER(STR({CA}), \"org/\") AS ?x) }}", ["x=" + Lit("café")]),
        new("CONCAT over STR", $"SELECT ?x WHERE {{ BIND(CONCAT(STR({CA}), \"#x\") AS ?x) }}", ["x=" + Lit("http://example.org/café#x")]),
        new("MD5 over STR", $"SELECT ?x WHERE {{ BIND(MD5(STR({CA})) AS ?x) }}", ["x=" + Lit(Md5("http://example.org/café"))]),
        new("ENCODE_FOR_URI over STR", $"SELECT ?x WHERE {{ BIND(ENCODE_FOR_URI(STR({CA})) AS ?x) }}", ["x=" + Lit("http%3A%2F%2Fexample.org%2Fcaf%C3%A9")]),
        new("xsd:string cast of an IRI", $"PREFIX xsd: <http://www.w3.org/2001/XMLSchema#> SELECT ?x WHERE {{ BIND(xsd:string({CA}) AS ?x) }}", ["x=" + Lit("http://example.org/café")]),
        new("DATATYPE", $"SELECT ?d WHERE {{ ?s {T} ?o . BIND(DATATYPE(?o) AS ?d) }}", ["d=" + DT]),
        new("STR(DATATYPE)", $"SELECT ?d WHERE {{ ?s {T} ?o . BIND(STR(DATATYPE(?o)) AS ?d) }}", ["d=" + Lit("http://example.org/dt/é")]),
        new("DATATYPE = a constant", $"SELECT ?s WHERE {{ ?s {T} ?o FILTER(DATATYPE(?o) = {DT}) }}", ["s=" + PL]),
        new("STRDT with a constant", $"SELECT ?x WHERE {{ BIND(STRDT(\"2\", {DT}) AS ?x) }}", ["x=\"2\"^^" + DT]),
        new("STRDT with IRI()", $"SELECT ?s WHERE {{ ?s {T} ?o FILTER(sameTerm(?o, STRDT(\"1\", IRI(\"http://example.org/dt/é\")))) }}", ["s=" + PL]),
        new("isIRI", $"SELECT ?x WHERE {{ BIND(isIRI({CA}) AS ?x) }}", ["x=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>"]),
        new("sameTerm", $"SELECT DISTINCT ?s WHERE {{ ?s ?p ?o FILTER(sameTerm(?s, {CA})) }}", ["s=" + CA]),
        new("= on two spellings", $"SELECT DISTINCT ?s WHERE {{ ?s ?p ?o FILTER(?s = {CP}) }}", ["s=" + CP]),
        new("!=", $"SELECT ?s WHERE {{ ?s {P} \"v\" FILTER(?s != {CA}) }}", ["s=" + PL, "s=" + UP]),
        new("IN", $"SELECT DISTINCT ?s WHERE {{ ?s ?p ?o FILTER(?s IN ({CA}, {UP})) }}", ["s=" + CA, "s=" + UP]),
        new("< on IRIs, a type error", $"SELECT ?s WHERE {{ ?s {P} \"v\" FILTER(?s < <http://example.org/z>) }}", []),
        new("ORDER BY ?s", $"SELECT DISTINCT ?s WHERE {{ ?s ?p ?o }} ORDER BY ?s", ["s=" + UP, "s=" + CP, "s=" + CA, "s=" + PL], true),
        new("ORDER BY over rdf:type and another IRI", $"SELECT ?x WHERE {{ VALUES ?x {{ <http://www.w3.org/1999/02/22-rdf-syntax-ns#type> {P} }} }} ORDER BY ?x", ["x=" + P, "x=<http://www.w3.org/1999/02/22-rdf-syntax-ns#type>"], true),
        new("ORDER BY STR(?s)", $"SELECT DISTINCT ?s WHERE {{ ?s ?p ?o }} ORDER BY STR(?s)", ["s=" + UP, "s=" + CP, "s=" + CA, "s=" + PL], true),
        new("MIN", $"SELECT (MIN(?s) AS ?m) WHERE {{ ?s ?p ?o }}", ["m=" + UP]),
        new("MAX", $"SELECT (MAX(?s) AS ?m) WHERE {{ ?s ?p ?o }}", ["m=" + PL]),
        new("GROUP_CONCAT over STR", $"SELECT (GROUP_CONCAT(STR(?s)) AS ?x) WHERE {{ ?s {P} \"v\" FILTER(?s = {CA}) }}", ["x=" + Lit("http://example.org/café")]),
        new("GROUP_CONCAT of an IRI", $"SELECT (GROUP_CONCAT(?s) AS ?x) WHERE {{ ?s {P} \"v\" FILTER(?s = {CA}) }}", ["x=" + Lit("http://example.org/café")], Note: "oracle is our reading, that the aggregate takes each value's string form"),
        new("SAMPLE", $"SELECT (SAMPLE(?s) AS ?x) WHERE {{ ?s {P} \"v\" FILTER(?s = {CA}) }}", ["x=" + CA]),
        new("COUNT DISTINCT", $"SELECT (COUNT(DISTINCT ?s) AS ?n) WHERE {{ ?s ?p ?o }}", ["n=\"4\"^^<http://www.w3.org/2001/XMLSchema#integer>"]),
        new("GROUP BY ?s", $"SELECT ?s (COUNT(*) AS ?n) WHERE {{ ?s ?p ?o }} GROUP BY ?s", ["s=" + PL + " n=\"3\"^^<http://www.w3.org/2001/XMLSchema#integer>", "s=" + CA + " n=\"2\"^^<http://www.w3.org/2001/XMLSchema#integer>", "s=" + UP + " n=\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>", "s=" + CP + " n=\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>"]),
        new("BIND of a constant", $"SELECT ?o WHERE {{ BIND({CA} AS ?x) ?x {P} ?o }}", ["o=" + Lit("v")]),
        new("IF and COALESCE with a constant", $"SELECT ?x WHERE {{ ?s {P} \"v\" . BIND(IF(?s = {CA}, COALESCE(?u, {UP}), \"n\") AS ?x) FILTER(?s = {CA}) }}", ["x=" + UP]),
        new("VALUES", $"SELECT ?s WHERE {{ VALUES ?s {{ {CA} {UP} }} ?s {P} \"v\" }}", ["s=" + CA, "s=" + UP]),
        new("EXISTS", $"SELECT ?s WHERE {{ ?s {P} \"v\" FILTER EXISTS {{ ?s {PE} {UP} }} }}", ["s=" + CA]),
        new("property path, sequence", $"SELECT ?x WHERE {{ {PL} {PE}/{PE} ?x }}", ["x=" + UP]),
        new("property path, inverse", $"SELECT ?x WHERE {{ {UP} ^{PE} ?x }}", ["x=" + CA]),
        new("property path, one or more", $"SELECT ?x WHERE {{ {PL} {PE}+ ?x }}", ["x=" + CA, "x=" + UP]),
        new("GRAPH ?g", $"SELECT ?g ?s WHERE {{ GRAPH ?g {{ ?s {P} \"g\" }} }}", ["g=" + G1 + " s=" + CA, "g=" + G2 + " s=" + PL]),
        new("GRAPH <g>", $"SELECT ?s WHERE {{ GRAPH {G1} {{ ?s ?p ?o }} }}", ["s=" + CA]),
        new("FROM", $"SELECT ?s FROM {G1} WHERE {{ ?s ?p ?o }}", ["s=" + CA]),
        new("FROM NAMED", $"SELECT ?g ?s FROM NAMED {G1} WHERE {{ GRAPH ?g {{ ?s ?p ?o }} }}", ["g=" + G1 + " s=" + CA]),
        new("PREFIX whose namespace the engine rewrites", $"PREFIX ex: <http://EXAMPLE.org/> SELECT ?o WHERE {{ ex:Up {P} ?o }}", ["o=" + Lit("v")]),
        new("BASE and a relative IRI", $"BASE <http://example.org/> SELECT ?o WHERE {{ <café> <p> ?o }}", ["o=" + Lit("v")]),
        new("\\u escape in an IRI", $"SELECT ?o WHERE {{ <http://example.org/caf\\u00E9> {P} ?o }}", ["o=" + Lit("v")]),
        new("an IRI in a string literal", $"SELECT ?x WHERE {{ BIND(\"{CA}\" AS ?x) }}", ["x=" + Lit(CA)]),
        new("STR in a projection, GROUP BY and HAVING", $"SELECT (STR(?k) AS ?x) WHERE {{ ?s {P} \"v\" }} GROUP BY (IRI(STR(?s)) AS ?k) HAVING(STRENDS(STR(?k), \"é\"))", ["x=" + Lit("http://example.org/café")]),
        new("STR inside EXISTS inside FILTER", $"SELECT ?s WHERE {{ ?s {P} \"v\" FILTER EXISTS {{ ?s ?p ?o FILTER(STRENDS(STR(?s), \"é\")) }} }}", ["s=" + CA]),
        new("STR in a sub-query", $"SELECT ?x WHERE {{ {{ SELECT (STR(?s) AS ?x) WHERE {{ ?s {P} \"v\" FILTER(?s = {UP}) }} }} }}", ["x=" + Lit("http://EXAMPLE.org/Up")]),
        new("STR, an IRI and a keyword split by a comment", $"SELECT ?x WHERE {{ BIND(STR # <{CA}> STR(\n ( {CA} ) AS ?x) }}", ["x=" + Lit("http://example.org/café")]),
        new("STRLEN of an IRI, a type error", $"SELECT ?x WHERE {{ BIND(STRLEN({CA}) AS ?x) }}", ["x=UNDEF"]),
        new("CONCAT of an IRI, a type error", $"SELECT ?x WHERE {{ BIND(CONCAT({CA}) AS ?x) }}", ["x=UNDEF"]),
        new("REGEX of an IRI, a type error", $"SELECT ?s WHERE {{ ?s {P} \"v\" FILTER(REGEX(?s, \"caf\")) }}", []),
        new("ENCODE_FOR_URI of an IRI, a type error", $"SELECT ?x WHERE {{ BIND(ENCODE_FOR_URI({CA}) AS ?x) }}", ["x=UNDEF"]),
        new("UUID", $"SELECT ?x WHERE {{ BIND(STRSTARTS(STR(UUID()), \"urn:uuid:\") AS ?x) }}", ["x=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>"]),
        new("a typed literal written in text, compared as a number", $"SELECT ?x WHERE {{ BIND(\"5\"^^<http://www.w3.org/2001/XMLSchema#integer> AS ?n) BIND(?n > 3 AS ?x) }}", ["x=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>"]),
        new("a cast by its IRI", $"PREFIX xsd: <http://www.w3.org/2001/XMLSchema#> SELECT ?x WHERE {{ BIND(xsd:integer(\"5\") + 1 AS ?x) }}", ["x=\"6\"^^<http://www.w3.org/2001/XMLSchema#integer>"]),
        new("DATATYPE of a computed literal = xsd:integer", $"PREFIX xsd: <http://www.w3.org/2001/XMLSchema#> SELECT ?x WHERE {{ BIND(DATATYPE(1 + 1) = xsd:integer AS ?x) }}", ["x=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>"]),
        new("ASK", $"ASK {{ {CP} {P} \"v\" }}", ["false"]),
        new("CONSTRUCT template", $"CONSTRUCT {{ ?s <http://example.org/r/é> ?o }} WHERE {{ ?s {PE} ?o }}", [$"{PL} <http://example.org/r/é> {CA}", $"{CA} <http://example.org/r/é> {UP}"]),
        new("DESCRIBE", $"DESCRIBE {CA}", [$"{CA} {P} \"v\"", $"{CA} {PE} {UP}"], Note: "oracle is the engine's default description, the triples with the IRI as subject"),
    ];

    static readonly UCase[] Updates =
    [
        new("INSERT DATA", $"INSERT DATA {{ {CA} {Q} \"x\" }}", [$"{CA} {Q} \"x\""], []),
        new("DELETE DATA, one spelling of two", $"DELETE DATA {{ {CP} {Q} \"w\" }}", [], [$"{CP} {Q} \"w\""]),
        new("DELETE WHERE", $"DELETE WHERE {{ {CA} {PE} ?o }}", [], [$"{CA} {PE} {UP}"]),
        new("DELETE INSERT WHERE", $"DELETE {{ ?s {P} \"v\" }} INSERT {{ ?s {P} \"v2\" }} WHERE {{ ?s {P} \"v\" FILTER(?s = {CA}) }}", [$"{CA} {P} \"v2\""], [$"{CA} {P} \"v\""]),
        new("WITH", $"WITH {G1} DELETE {{ ?s {P} \"g\" }} INSERT {{ ?s {P} \"g2\" }} WHERE {{ ?s {P} \"g\" }}", [$"{CA} {P} \"g2\" {G1}"], [$"{CA} {P} \"g\" {G1}"]),
        new("USING and a GRAPH template", $"INSERT {{ GRAPH {GN} {{ ?s {P} ?o }} }} USING {G1} WHERE {{ ?s {P} ?o }}", [$"{CA} {P} \"g\" {GN}"], []),
        new("CLEAR GRAPH", $"CLEAR GRAPH {G1}", [], [$"{CA} {P} \"g\" {G1}"]),
        new("DROP GRAPH", $"DROP GRAPH {G1}", [], [$"{CA} {P} \"g\" {G1}"]),
        new("CREATE GRAPH then INSERT DATA", $"CREATE GRAPH {GN} ; INSERT DATA {{ GRAPH {GN} {{ {PL} {P} \"n\" }} }}", [$"{PL} {P} \"n\" {GN}"], []),
        new("COPY", $"COPY {G1} TO {G2}", [$"{CA} {P} \"g\" {G2}"], [$"{PL} {P} \"g\" {G2}"]),
        new("MOVE", $"MOVE {G1} TO {G2}", [$"{CA} {P} \"g\" {G2}"], [$"{PL} {P} \"g\" {G2}", $"{CA} {P} \"g\" {G1}"]),
        new("ADD", $"ADD {G1} TO {G2}", [$"{CA} {P} \"g\" {G2}"], []),
        new("STR in an update's WHERE", $"INSERT {{ ?s {Q} ?x }} WHERE {{ ?s {P} \"v\" FILTER(?s = {CA}) BIND(STR(?s) AS ?x) }}", [$"{CA} {Q} \"http://example.org/café\""], []),
        new("IRI() in an update's WHERE", $"INSERT {{ ?y {Q} \"made\" }} WHERE {{ BIND(IRI(\"http://EXAMPLE.org/New\") AS ?y) }}", [$"<http://EXAMPLE.org/New> {Q} \"made\""], []),
        new("BASE in an update", $"BASE <http://example.org/> INSERT DATA {{ <café> <q> \"b\" }}", [$"{CA} {Q} \"b\""], []),
    ];

    public static void Run(string setting = null)
    {
        Fn.Register();
        Rep.P("\n== 1. Every place SPARQL 1.1 observes or makes an IRI's text" + (setting == null ? "" : ", " + setting));
        Rep.P("Data, loaded through the TriG door of each mode:");
        foreach (var q in Data) Rep.P("    " + Rep.Show(q));
        Rep.P("\n| Point | expected | engine as it ships | (a) | (a)+(b) |");
        Rep.P("|---|---|---|---|---|");
        var verdicts = new Dictionary<string, (string a, string ab)>();
        foreach (var c in Cases)
        {
            var expect = c.Ordered ? c.Expect.ToList() : c.Expect.OrderBy(x => x, StringComparer.Ordinal).ToList();
            string Run(Mode m) => Rep.Cell(() =>
            {
                var st = new Store(m);
                st.Load(TriG(Data), Lang.TriG);
                var got = st.Lines(st.Query(c.Text));
                if (!c.Ordered) got = got.OrderBy(x => x, StringComparer.Ordinal).ToList();
                return got.SequenceEqual(expect) ? "right" : "wrong: " + Rep.Show(string.Join(" | ", got.DefaultIfEmpty("no rows")));
            });
            var (s, a, ab) = (Run(Mode.Ships), Run(Mode.A), Run(Mode.AB));
            verdicts[c.Name] = (a, ab);
            Rep.P($"| {c.Name}{(c.Note == null ? "" : " (" + c.Note + ")")} | {Rep.Show(string.Join(" \\| ", expect.DefaultIfEmpty("no rows")))} | {s} | {a} | {ab} |");
        }

        Rep.P("\n| Update | engine as it ships | (a) | (a)+(b) |");
        Rep.P("|---|---|---|---|");
        foreach (var u in Updates)
        {
            var baseline = new Store(Mode.A);
            baseline.Load(TriG(Data), Lang.TriG);
            var expect = baseline.Quads().Except(u.Removed).Concat(u.Added).OrderBy(x => x, StringComparer.Ordinal).ToList();
            string Run(Mode m) => Rep.Cell(() =>
            {
                var st = new Store(m);
                st.Load(TriG(Data), Lang.TriG);
                st.Update(u.Text);
                var got = st.Quads();
                if (got.SequenceEqual(expect)) return "right";
                var (missing, extra) = (expect.Except(got).ToList(), got.Except(expect).ToList());
                if (missing.Count + extra.Count > 2) return $"wrong: {missing.Count} quads missing and {extra.Count} extra";
                return "wrong: missing " + Rep.Show(string.Join(" | ", missing.DefaultIfEmpty("none"))) + ", extra " + Rep.Show(string.Join(" | ", extra.DefaultIfEmpty("none")));
            });
            var (s, a, ab) = (Run(Mode.Ships), Run(Mode.A), Run(Mode.AB));
            verdicts["update: " + u.Name] = (a, ab);
            Rep.P($"| {u.Name} | {s} | {a} | {ab} |");
        }

        Rep.P("\nWhat leaves the store for another party, read from the rewritten text:");
        void Leak(string name, string text) => Rep.P($"- {name}: {Rep.Cell(() => { Rewrite.Functions = true; return Rep.Show(Rewrite.Text(text, Lang.Sparql)); })}");
        Leak("SERVICE, the text a remote endpoint would be sent", $"SELECT ?o WHERE {{ SERVICE <http://example.org/sparql> {{ {CA} {P} ?o }} }}");
        Leak("SERVICE to an endpoint the engine would rewrite", $"SELECT ?o WHERE {{ SERVICE <http://EXAMPLE.org/sparql> {{ ?s ?p ?o }} }}");
        Leak("LOAD, the IRI that would be fetched", $"LOAD <http://example.org/data/é.ttl> INTO GRAPH {G1}");

        // The checks of the run: (a)+(b) is right at every point but those the README names as residue.
        // Encoded where needed, ordering is the residue. With every IRI encoded, the residue is the order of an IRI the engine reads, held as written, against the others.
        string[] residue = setting == null ? ["ORDER BY ?s", "MIN", "MAX"] : ["ORDER BY over rdf:type and another IRI"];
        foreach (var (name, (a, ab)) in verdicts)
            if (!residue.Contains(name)) Rep.Check(ab == "right", $"(a)+(b){(setting == null ? "" : ", " + setting + ",")} right at {name}");
        if (setting != null) return;
        Rep.Check(verdicts["STR"].a != "right" && verdicts["IRI() of a string"].a != "right", "(a) alone shows through at STR and IRI()");
    }
}
