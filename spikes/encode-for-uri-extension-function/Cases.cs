// SPDX-License-Identifier: MPL-2.0
// Test cases. Expected values are written by hand from fn:encode-for-uri, never produced by the code under test.
record Case(string Id, string Pos, char Kind, string Sparql, string[] Expect, bool SortPipes = false, string Control = null, string Family = null, bool Unreach = false);

static class Cases
{
    public const string H = "PREFIX s: <urn:seed:> PREFIX xsd: <http://www.w3.org/2001/XMLSchema#> ";
    // hand-written expectations
    public const string VA = "a b/c:d", EA = "a%20b%2Fc%3Ad";
    public const string VB = "~bébé?x=1&y=#z", EB = "~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z";
    public const string VC = "Los Angeles", EC = "Los%20Angeles";
    const string XSD = "http://www.w3.org/2001/XMLSchema#";
    public static string L(string v) => "\"" + v + "\"";
    public static string Ll(string v, string lang) => "\"" + v + "\"@" + lang;
    public static string Lt(string v, string dt) => "\"" + v + "\"^^<" + dt + ">";
    public static string I(string iri) => "<" + iri + ">";
    public static string Int(int n) => Lt(n.ToString(), XSD + "integer");
    public static string Bool(bool b) => Lt(b ? "true" : "false", XSD + "boolean");
    public static string Row(params string[] kv)
    {
        var pairs = new List<(string, string)>();
        for (int i = 0; i < kv.Length; i += 2) pairs.Add((kv[i], kv[i + 1]));
        return pairs.Count == 0 ? "{}" : string.Join(", ", pairs.OrderBy(p => p.Item1, StringComparer.Ordinal).Select(p => p.Item1 + "=" + p.Item2));
    }
    public static string Tr(string g, string s, string p, string o) => $"{g}|{I(s)}|{I(p)}|{o}";
    static string S1 = I("urn:s1"), S2 = I("urn:s2"), S3 = I("urn:s3");

    public static List<Case> All()
    {
        var l = new List<Case>();
        void S(string id, string pos, string q, params string[] rows) => l.Add(new Case(id, pos, 'S', H + q, rows));
        void SP(string id, string pos, string q, params string[] rows) => l.Add(new Case(id, pos, 'S', H + q, rows, SortPipes: true));
        void O(string id, string pos, string q, params string[] rows) => l.Add(new Case(id, pos, 'O', H + q, rows));
        void A(string id, string pos, string q, bool exp) => l.Add(new Case(id, pos, 'A', H + q, [exp ? "true" : "false"]));
        void C(string id, string pos, string q, params string[] rows) => l.Add(new Case(id, pos, 'C', H + q, rows));
        void D(string id, string pos, string q, string control) => l.Add(new Case(id, pos, 'D', H + q, [], Control: H + control));
        void U(string id, string pos, string q, params string[] rows) => l.Add(new Case(id, pos, 'U', H + q, rows));
        void UP(string id, string pos, string q, params string[] rows) => l.Add(new Case(id, pos, 'U', H + q, rows, SortPipes: true));

        // ---------------------------------------------------------------- projection, BIND, FILTER
        S("q01", "SELECT projection (expr AS ?e)", "SELECT ?x (ENCODE_FOR_URI(?x) AS ?e) WHERE { <urn:s1> s:label ?x }", Row("e", L(EA), "x", L(VA)));
        S("q01b", "SELECT projection, 3 rows (lang-tagged input)", "SELECT ?s (ENCODE_FOR_URI(?x) AS ?e) WHERE { ?s s:label ?x }", Row("s", S1, "e", L(EA)), Row("s", S2, "e", L(EB)), Row("s", S3, "e", L(EC)));
        S("q01c", "SELECT * with BIND", "SELECT * WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }", Row("e", L(EA), "x", L(VA)));
        S("q02", "BIND top level", "SELECT ?s ?e WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }", Row("s", S1, "e", L(EA)), Row("s", S2, "e", L(EB)), Row("s", S3, "e", L(EC)));
        S("q02b", "BIND constant argument, empty group", "SELECT ?e WHERE { BIND(ENCODE_FOR_URI(\"a b/c\") AS ?e) }", Row("e", L("a%20b%2Fc")));
        S("q02c", "BIND chain (result re-encoded)", "SELECT ?e ?ee WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) BIND(ENCODE_FOR_URI(?e) AS ?ee) }", Row("e", L(EA), "ee", L("a%2520b%252Fc%253Ad")));
        S("q03", "FILTER top level", "SELECT ?s WHERE { ?s s:label ?x . FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") }", Row("s", S1));
        S("q03b", "FILTER over disjoint product (FilteredProduct)", "SELECT ?s ?t WHERE { ?s s:label ?x . ?t s:label ?y . FILTER(STRLEN(ENCODE_FOR_URI(?x)) = STRLEN(ENCODE_FOR_URI(?y))) }",
            Row("s", S1, "t", S1), Row("s", S1, "t", S3), Row("s", S3, "t", S1), Row("s", S3, "t", S3), Row("s", S2, "t", S2));
        S("q03c", "FILTER before the patterns that bind its variable", "SELECT ?s WHERE { FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") ?s s:label ?x }", Row("s", S3));
        S("q03d", "FILTER then BIND then FILTER on the BIND (IdentityFilter)", "SELECT ?s WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) FILTER(?e = \"Los%20Angeles\") }", Row("s", S3));

        // ---------------------------------------------------------------- OPTIONAL / UNION / GRAPH / MINUS / group
        S("q04", "FILTER inside OPTIONAL (inner vars)", "SELECT ?s ?l2 WHERE { ?s s:next ?n . OPTIONAL { ?n s:label ?l2 . FILTER(ENCODE_FOR_URI(?l2) = \"" + EB + "\") } }", Row("s", S1, "l2", L(VB)), Row("s", S2));
        S("q05", "BIND inside OPTIONAL", "SELECT ?s ?e WHERE { ?s s:next ?n . OPTIONAL { ?n s:label ?l2 . BIND(ENCODE_FOR_URI(?l2) AS ?e) } }", Row("s", S1, "e", L(EB)), Row("s", S2, "e", L(EC)));
        S("q06", "OPTIONAL implicit left-join filter using an outer variable", "SELECT ?s ?k WHERE { ?s s:label ?x . OPTIONAL { ?s s:kind ?k . FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") } }", Row("s", S1, "k", L("k1")), Row("s", S2), Row("s", S3));
        S("q07a", "BIND inside UNION branches", "SELECT ?e WHERE { { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } UNION { <urn:s2> s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?e) } }", Row("e", L(EA)), Row("e", L(EB)));
        S("q07b", "FILTER inside UNION branches", "SELECT ?s WHERE { { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") } UNION { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } }", Row("s", S1), Row("s", S3));
        S("q07c", "UNION of three branches, FILTER in the third", "SELECT ?s WHERE { { <urn:s1> s:kind ?k . BIND(<urn:s1> AS ?s) } UNION { <urn:s3> s:kind ?k . BIND(<urn:s3> AS ?s) } UNION { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"" + EB + "\") } }", Row("s", S1), Row("s", S3), Row("s", S2));
        S("q08a", "BIND inside GRAPH ?g", "SELECT ?g ?e WHERE { GRAPH ?g { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } }", Row("g", I("urn:g1"), "e", L(EA)), Row("g", I("urn:g1"), "e", L(EB)), Row("g", I("urn:g2"), "e", L(EC)));
        S("q08b", "FILTER inside GRAPH <iri>", "SELECT ?s WHERE { GRAPH <urn:g1> { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") } }", Row("s", S1));
        S("q08c", "FROM NAMED + GRAPH + BIND", "SELECT ?g ?e FROM NAMED <urn:g2> WHERE { GRAPH ?g { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } }", Row("g", I("urn:g2"), "e", L(EC)));
        S("q08d", "FROM <g2> default graph + FILTER", "SELECT ?s FROM <urn:g2> WHERE { ?s s:label ?x . FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }", Row("s", S3));
        S("q09a", "FILTER inside MINUS", "SELECT ?s WHERE { ?s s:label ?x MINUS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") } }", Row("s", S2), Row("s", S3));
        S("q09b", "BIND inside MINUS", "SELECT ?s WHERE { ?s s:label ?x MINUS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } }", Row("s", S1), Row("s", S2));
        S("q10a", "BIND in nested group, FILTER outside it", "SELECT ?s ?e WHERE { { { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } FILTER(?e = \"Los%20Angeles\") } }", Row("s", S3, "e", L(EC)));
        S("q10b", "FILTER in nested group next to the patterns", "SELECT ?s WHERE { { { ?s s:label ?x . FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } } }", Row("s", S3));
        D("q10c", "deep: GRAPH > OPTIONAL > FILTER NOT EXISTS > BIND (expected = control without ENCODE, engine ignores EXISTS in OPTIONAL)", "SELECT ?g ?s ?k WHERE { GRAPH ?g { ?s s:label ?x . OPTIONAL { ?s s:kind ?k FILTER NOT EXISTS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } } } }", "SELECT ?g ?s ?k WHERE { GRAPH ?g { ?s s:label ?x . OPTIONAL { ?s s:kind ?k FILTER NOT EXISTS { ?s s:label ?y . BIND(STR(?y) AS ?z) FILTER(?z = \"Los Angeles\") } } } }");

        // ---------------------------------------------------------------- EXISTS / NOT EXISTS
        S("q11a", "FILTER EXISTS, BIND+FILTER inside", "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } }", Row("s", S3));
        S("q11b", "FILTER NOT EXISTS, FILTER inside", "SELECT ?s WHERE { ?s s:label ?x FILTER NOT EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } }", Row("s", S1), Row("s", S2));
        S("q11c", "EXISTS inside BIND", "SELECT ?s ?b WHERE { ?s s:label ?x . BIND(EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") } AS ?b) }", Row("s", S1, "b", Bool(true)), Row("s", S2, "b", Bool(false)), Row("s", S3, "b", Bool(false)));
        S("q11d", "NOT EXISTS in projection", "SELECT ?s (NOT EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") } AS ?b) WHERE { ?s s:label ?x }", Row("s", S1, "b", Bool(false)), Row("s", S2, "b", Bool(true)), Row("s", S3, "b", Bool(true)));
        S("q11e", "EXISTS nested in EXISTS", "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { ?s s:next ?n FILTER EXISTS { ?n s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } } }", Row("s", S2));
        S("q11f", "EXISTS in HAVING", "SELECT ?s (COUNT(?x) AS ?c) WHERE { ?s s:label ?x } GROUP BY ?s HAVING (EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") })", Row("s", S3, "c", Int(1)));
        O("q11g", "EXISTS in ORDER BY", "SELECT ?s WHERE { ?s s:label ?x } ORDER BY DESC(EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") }) ?s", Row("s", S3), Row("s", S1), Row("s", S2));
        D("q11h", "EXISTS in OPTIONAL filter (expected = same query with STR(), engine returns k unbound for any EXISTS here)", "SELECT ?s ?k WHERE { ?s s:label ?x . OPTIONAL { ?s s:kind ?k FILTER EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } } }", "SELECT ?s ?k WHERE { ?s s:label ?x . OPTIONAL { ?s s:kind ?k FILTER EXISTS { ?s s:label ?y FILTER(STR(?y) = \"Los Angeles\") } } }");
        S("q11i", "EXISTS in UNION branch", "SELECT ?s WHERE { { ?s s:label ?x FILTER EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") } } UNION { ?s s:next ?n FILTER NOT EXISTS { ?n s:next ?m . ?m s:label ?z FILTER(ENCODE_FOR_URI(?z) = \"Los%20Angeles\") } } }", Row("s", S1), Row("s", S2));
        S("q11j", "EXISTS containing a sub-query", "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { SELECT ?s WHERE { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } } }", Row("s", S3));
        S("q11k", "EXISTS inside GRAPH", "SELECT ?s WHERE { GRAPH <urn:g1> { ?s s:label ?x FILTER EXISTS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"a%20b%2Fc%3Ad\") } } }", Row("s", S1));
        S("q11l", "EXISTS pattern with its own UNION", "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { { ?s s:kind ?k FILTER(ENCODE_FOR_URI(?k) = \"k3\") } UNION { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"" + EB + "\") } } }", Row("s", S3), Row("s", S2));

        // ---------------------------------------------------------------- sub-queries
        S("q12a", "sub-query projection", "SELECT ?s ?e WHERE { { SELECT ?s (ENCODE_FOR_URI(?x) AS ?e) WHERE { ?s s:label ?x } } }", Row("s", S1, "e", L(EA)), Row("s", S2, "e", L(EB)), Row("s", S3, "e", L(EC)));
        S("q12b", "BIND inside sub-query", "SELECT ?s ?e WHERE { { SELECT ?s ?e WHERE { ?s s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) } } }", Row("s", S1, "e", L(EA)), Row("s", S2, "e", L(EB)), Row("s", S3, "e", L(EC)));
        S("q12c", "FILTER inside sub-query", "SELECT ?s WHERE { { SELECT ?s WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } } }", Row("s", S3));
        S("q12d", "outer BIND over sub-query result", "SELECT ?s ?e WHERE { { SELECT ?s ?x WHERE { ?s s:label ?x } } BIND(ENCODE_FOR_URI(?x) AS ?e) }", Row("s", S1, "e", L(EA)), Row("s", S2, "e", L(EB)), Row("s", S3, "e", L(EC)));
        SP("q12e", "sub-query GROUP_CONCAT", "SELECT ?g WHERE { { SELECT (GROUP_CONCAT(ENCODE_FOR_URI(?x); SEPARATOR=\"|\") AS ?g) WHERE { ?s s:label ?x } } }", Row("g", L(string.Join("|", new[] { EA, EB, EC }.OrderBy(x => x, StringComparer.Ordinal)))));
        S("q12f", "sub-query ORDER BY + LIMIT", "SELECT ?s WHERE { { SELECT ?s WHERE { ?s s:label ?x } ORDER BY DESC(ENCODE_FOR_URI(?x)) LIMIT 1 } }", Row("s", S2));
        S("q12g", "sub-query GROUP BY expression", "SELECT ?len ?n WHERE { { SELECT ?len (COUNT(*) AS ?n) WHERE { ?s s:label ?x } GROUP BY (STRLEN(ENCODE_FOR_URI(?x)) AS ?len) } }", Row("len", Int(13), "n", Int(2)), Row("len", Int(34), "n", Int(1)));
        S("q12h", "sub-query inside sub-query", "SELECT ?e WHERE { { SELECT ?e WHERE { { SELECT (ENCODE_FOR_URI(?x) AS ?e) WHERE { <urn:s1> s:label ?x } } } } }", Row("e", L(EA)));
        S("q12i", "sub-query inside OPTIONAL", "SELECT ?s ?e WHERE { ?s s:kind ?k . OPTIONAL { { SELECT ?s (ENCODE_FOR_URI(?x) AS ?e) WHERE { ?s s:label ?x } } } }", Row("s", S1, "e", L(EA)), Row("s", S3, "e", L(EC)));

        // ---------------------------------------------------------------- GROUP BY / HAVING / aggregates / ORDER BY
        S("q13a", "GROUP BY (expr AS ?g)", "SELECT ?g (COUNT(*) AS ?n) WHERE { ?s s:label ?x } GROUP BY (STRLEN(ENCODE_FOR_URI(?x)) AS ?g)", Row("g", Int(13), "n", Int(2)), Row("g", Int(34), "n", Int(1)));
        S("q13b", "GROUP BY expr, no alias", "SELECT (COUNT(*) AS ?n) WHERE { ?s s:label ?x } GROUP BY STRLEN(ENCODE_FOR_URI(?x))", Row("n", Int(2)), Row("n", Int(1)));
        S("q13b2", "GROUP BY expr is the function itself (alias)", "SELECT ?g WHERE { ?s s:label ?x } GROUP BY (ENCODE_FOR_URI(?x) AS ?g)", Row("g", L(EA)), Row("g", L(EB)), Row("g", L(EC)));
        S("q13c", "HAVING with aggregate inside the function", "SELECT ?s WHERE { ?s s:label ?x } GROUP BY ?s HAVING (ENCODE_FOR_URI(SAMPLE(?x)) = \"Los%20Angeles\")", Row("s", S3));
        S("q13d", "HAVING on a grouped variable", "SELECT ?x WHERE { ?s s:label ?x } GROUP BY ?x HAVING (ENCODE_FOR_URI(?x) = \"Los%20Angeles\")", Row("x", Ll(VC, "en")));
        SP("q13e", "GROUP_CONCAT(ENCODE_FOR_URI(?x))", "SELECT (GROUP_CONCAT(ENCODE_FOR_URI(?x); SEPARATOR=\"|\") AS ?g) WHERE { ?s s:label ?x }", Row("g", L(string.Join("|", new[] { EA, EB, EC }.OrderBy(x => x, StringComparer.Ordinal)))));
        S("q13f", "SAMPLE(ENCODE_FOR_URI(?x))", "SELECT (SAMPLE(ENCODE_FOR_URI(?x)) AS ?g) WHERE { <urn:s1> s:label ?x }", Row("g", L(EA)));
        S("q13g", "MIN / MAX of ENCODE_FOR_URI", "SELECT (MIN(ENCODE_FOR_URI(?x)) AS ?lo) (MAX(ENCODE_FOR_URI(?x)) AS ?hi) WHERE { { VALUES ?x { \"b c\" \"b d\" } } }", Row("lo", L("b%20c"), "hi", L("b%20d")));
        S("q13h", "SUM / COUNT DISTINCT over STRLEN(ENCODE_FOR_URI)", "SELECT (SUM(STRLEN(ENCODE_FOR_URI(?x))) AS ?t) (COUNT(DISTINCT STRLEN(ENCODE_FOR_URI(?x))) AS ?d) WHERE { ?s s:label ?x }", Row("t", Int(60), "d", Int(2)));
        S("q13i", "aggregate nested in a projection expression", "SELECT (CONCAT(\"<\", SAMPLE(ENCODE_FOR_URI(?x)), \">\") AS ?c) WHERE { <urn:s1> s:label ?x }", Row("c", L("<" + EA + ">")));
        S("q13j", "COUNT(DISTINCT ENCODE_FOR_URI) with GROUP BY ?", "SELECT ?s (COUNT(DISTINCT ENCODE_FOR_URI(?x)) AS ?n) WHERE { ?s s:label ?x } GROUP BY ?s", Row("s", S1, "n", Int(1)), Row("s", S2, "n", Int(1)), Row("s", S3, "n", Int(1)));
        S("q13l", "aggregate with ENCODE inside HAVING aggregate arg", "SELECT ?s WHERE { ?s s:label ?x } GROUP BY ?s HAVING (MIN(ENCODE_FOR_URI(?x)) = \"Los%20Angeles\")", Row("s", S3));
        O("q14a", "ORDER BY DESC(ENCODE_FOR_URI(?x))", "SELECT ?s WHERE { ?s s:label ?x } ORDER BY DESC(ENCODE_FOR_URI(?x))", Row("s", S2), Row("s", S1), Row("s", S3));
        O("q14b", "ORDER BY ENCODE_FOR_URI(?x)", "SELECT ?s WHERE { ?s s:label ?x } ORDER BY ENCODE_FOR_URI(?x)", Row("s", S3), Row("s", S1), Row("s", S2));
        O("q14c", "ORDER BY two keys, first is f(ENCODE_FOR_URI)", "SELECT ?s WHERE { ?s s:label ?x } ORDER BY STRLEN(ENCODE_FOR_URI(?x)) ?s", Row("s", S1), Row("s", S3), Row("s", S2));
        O("q14d", "ORDER BY a BIND result + LIMIT", "SELECT ?e WHERE { ?s s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) } ORDER BY ?e LIMIT 1", Row("e", L(EC)));
        O("q14e", "ORDER BY with ENCODE_FOR_URI(?x) not selected, DISTINCT", "SELECT DISTINCT ?s WHERE { ?s s:label ?x } ORDER BY DESC(ENCODE_FOR_URI(?x))", Row("s", S2), Row("s", S1), Row("s", S3));
        O("q14f", "ORDER BY after GROUP BY, on aggregate over function", "SELECT ?s (MIN(ENCODE_FOR_URI(?x)) AS ?m) WHERE { ?s s:label ?x } GROUP BY ?s ORDER BY DESC(?m)", Row("s", S2, "m", L(EB)), Row("s", S1, "m", L(EA)), Row("s", S3, "m", L(EC)));

        // ---------------------------------------------------------------- VALUES
        S("q15a", "VALUES + BIND", "SELECT ?x ?e WHERE { { VALUES ?x { \"a b/c:d\" \"q r\" } } BIND(ENCODE_FOR_URI(?x) AS ?e) }", Row("x", L(VA), "e", L(EA)), Row("x", L("q r"), "e", L("q%20r")));
        S("q15z", "engine check, no ENCODE: BIND(STR(?x)) in the same group as VALUES", "SELECT ?x ?e WHERE { VALUES ?x { \"a b\" } BIND(STR(?x) AS ?e) }", Row("x", L("a b"), "e", L("a b")));
        S("q15b", "VALUES + FILTER", "SELECT ?x WHERE { VALUES ?x { \"a b/c:d\" \"q r\" } FILTER(ENCODE_FOR_URI(?x) = \"q%20r\") }", Row("x", L("q r")));
        S("q15c", "VALUES joined with a pattern, BIND after", "SELECT ?s ?e WHERE { VALUES ?x { \"a b/c:d\" } ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }", Row("s", S1, "e", L(EA)));
        S("q15d", "BIND then VALUES", "SELECT ?e ?v WHERE { BIND(ENCODE_FOR_URI(\"a b\") AS ?e) VALUES ?v { 1 2 } }", Row("e", L("a%20b"), "v", Int(1)), Row("e", L("a%20b"), "v", Int(2)));
        S("q15e", "trailing VALUES clause + projection expr", "SELECT ?x (ENCODE_FOR_URI(?x) AS ?e) WHERE { } VALUES ?x { \"a b/c:d\" }", Row("x", L(VA), "e", L(EA)));
        S("q15f", "multi-variable VALUES with UNDEF", "SELECT ?x ?y ?e WHERE { { VALUES (?x ?y) { (\"p q\" 1) (UNDEF 2) } } BIND(ENCODE_FOR_URI(?x) AS ?e) }", Row("x", L("p q"), "y", Int(1), "e", L("p%20q")), Row("y", Int(2)));

        // ---------------------------------------------------------------- property paths in the same group
        S("q17a", "path + BIND", "SELECT ?o ?e WHERE { <urn:s1> s:next+ ?o . ?o s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }", Row("o", S2, "e", L(EB)), Row("o", S3, "e", L(EC)));
        S("q17b", "path + FILTER", "SELECT ?o WHERE { <urn:s1> s:next* ?o . ?o s:label ?x . FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }", Row("o", S3));
        S("q17c", "alternative / inverse path + BIND", "SELECT ?o ?e WHERE { <urn:s3> ^s:next|s:kind ?o . OPTIONAL { ?o s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } }", Row("o", S2, "e", L(EB)), Row("o", L("k3")));
        S("q17d", "path only in OPTIONAL, FILTER in OPTIONAL", "SELECT ?s ?o WHERE { ?s s:kind ?k . OPTIONAL { ?s s:next+ ?o . ?o s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } }", Row("s", S1, "o", S3), Row("s", S3));

        // ---------------------------------------------------------------- ASK / CONSTRUCT / DESCRIBE
        A("q18a", "ASK + FILTER", "ASK { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }", true);
        A("q18b", "ASK + FILTER (no match)", "ASK { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Nope\") }", false);
        A("q18c", "ASK + BIND + FILTER", "ASK { <urn:s1> s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) FILTER(?e = \"a%20b%2Fc%3Ad\") }", true);
        A("q18d", "ASK + EXISTS", "ASK { ?s s:label ?x FILTER EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } }", true);
        A("q18e", "ASK + UNION", "ASK { { ?s s:kind ?k FILTER(ENCODE_FOR_URI(?k) = \"zz\") } UNION { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } }", true);
        A("q18f", "ASK + OPTIONAL with FILTER in it, LHS fails", "ASK { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"nothing\") OPTIONAL { ?s s:kind ?k FILTER(ENCODE_FOR_URI(?k) = \"k3\") } }", false);
        C("q18g", "CONSTRUCT from BIND", "CONSTRUCT { ?s <urn:out> ?e } WHERE { ?s s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) }", $"{S1} {I("urn:out")} {L(EA)}", $"{S2} {I("urn:out")} {L(EB)}", $"{S3} {I("urn:out")} {L(EC)}");
        C("q18h", "CONSTRUCT from FILTER", "CONSTRUCT { ?s <urn:out> ?x } WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }", $"{S3} {I("urn:out")} {Ll(VC, "en")}");
        C("q18i", "CONSTRUCT with IRI minted from the function", "CONSTRUCT { ?s <urn:out> ?u } WHERE { ?s s:label ?x BIND(IRI(CONCAT(\"urn:enc:\", ENCODE_FOR_URI(?x))) AS ?u) }", $"{S1} {I("urn:out")} {I("urn:enc:" + EA)}", $"{S2} {I("urn:out")} {I("urn:enc:" + EB)}", $"{S3} {I("urn:out")} {I("urn:enc:" + EC)}");
        C("q18j", "CONSTRUCT WHERE-less template with ORDER BY LIMIT", "CONSTRUCT { ?s <urn:out> ?e } WHERE { ?s s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) } ORDER BY ?e LIMIT 1", $"{S3} {I("urn:out")} {L(EC)}");
        D("q18k", "DESCRIBE with FILTER", "DESCRIBE ?s WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }", "DESCRIBE ?s WHERE { ?s s:label ?x FILTER(?x = \"Los Angeles\"@en) }");
        D("q18l", "DESCRIBE with BIND", "DESCRIBE ?s WHERE { ?s s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) FILTER(?e = \"Los%20Angeles\") }", "DESCRIBE ?s WHERE { ?s s:label ?x FILTER(?x = \"Los Angeles\"@en) }");

        // ---------------------------------------------------------------- LIMIT / DISTINCT shapes (Lazy*, Ask* operators)
        S("q21a", "LIMIT 1 over BIND (LazyBgp)", "SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } LIMIT 1", Row("e", L(EA)));
        S("q21b", "LIMIT over FILTER (LazyBgp)", "SELECT ?s WHERE { ?s s:label ?x . FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } LIMIT 5", Row("s", S3));
        S("q21c", "DISTINCT over derived value", "SELECT DISTINCT ?l WHERE { ?s s:label ?x BIND(STRLEN(ENCODE_FOR_URI(?x)) AS ?l) }", Row("l", Int(13)), Row("l", Int(34)));
        S("q21d", "REDUCED over derived value", "SELECT REDUCED ?l WHERE { <urn:s1> s:label ?x BIND(STRLEN(ENCODE_FOR_URI(?x)) AS ?l) }", Row("l", Int(13)));
        S("q21e", "LIMIT inside OPTIONAL's union", "SELECT ?e WHERE { { <urn:s1> s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) } UNION { <urn:s2> s:label ?y BIND(ENCODE_FOR_URI(?y) AS ?e) } } LIMIT 5", Row("e", L(EA)), Row("e", L(EB)));
        S("q21f", "OFFSET beyond the single row", "SELECT ?e WHERE { <urn:s1> s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) } OFFSET 1");

        // ---------------------------------------------------------------- XPath-namespace form
        const string XF = "<http://www.w3.org/2005/xpath-functions#encode-for-uri>";
        S("x01", "xpath form: BIND", "SELECT ?s ?e WHERE { ?s s:label ?x . BIND(" + XF + "(?x) AS ?e) }", Row("s", S1, "e", L(EA)), Row("s", S2, "e", L(EB)), Row("s", S3, "e", L(EC)));
        S("x02", "xpath form: FILTER", "SELECT ?s WHERE { ?s s:label ?x . FILTER(" + XF + "(?x) = \"a%20b%2Fc%3Ad\") }", Row("s", S1));
        S("x03", "xpath form: projection", "SELECT ?x (" + XF + "(?x) AS ?e) WHERE { <urn:s2> s:label ?x }", Row("x", L(VB), "e", L(EB)));
        S("x04", "xpath form: inside EXISTS", "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { ?s s:label ?y . BIND(" + XF + "(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } }", Row("s", S3));
        SP("x05", "xpath form: GROUP_CONCAT", "SELECT (GROUP_CONCAT(" + XF + "(?x); SEPARATOR=\"|\") AS ?g) WHERE { ?s s:label ?x }", Row("g", L(string.Join("|", new[] { EA, EB, EC }.OrderBy(x => x, StringComparer.Ordinal)))));
        O("x06", "xpath form: ORDER BY", "SELECT ?s WHERE { ?s s:label ?x } ORDER BY DESC(" + XF + "(?x))", Row("s", S2), Row("s", S1), Row("s", S3));
        S("x07", "xpath form: sub-query", "SELECT ?e WHERE { { SELECT (" + XF + "(?x) AS ?e) WHERE { <urn:s1> s:label ?x } } }", Row("e", L(EA)));
        S("x08", "xpath form: errors (IRI, number, unbound)", "SELECT ?v ?e WHERE { { VALUES ?v { <urn:i> 42 \"ok k\" } } BIND(" + XF + "(?v) AS ?e) }", Row("v", I("urn:i")), Row("v", Int(42)), Row("v", L("ok k"), "e", L("ok%20k")));
        S("x09", "xpath form: HAVING / GROUP BY", "SELECT ?g WHERE { ?s s:label ?x } GROUP BY (" + XF + "(?x) AS ?g) HAVING (?g = \"Los%20Angeles\")", Row("g", L(EC)));
        S("x10", "xpath form inside sparql form inside xpath form", "SELECT ?e WHERE { <urn:s1> s:label ?x BIND(" + XF + "(ENCODE_FOR_URI(" + XF + "(?x))) AS ?e) }", Row("e", L("a%252520b%25252Fc%25253Ad")));

        // ---------------------------------------------------------------- input kinds and characters
        S("k01", "input kinds: plain/lang/xsd:string/IRI/number/bool/other datatype/UNDEF", "SELECT ?v ?e WHERE { { VALUES ?v { \"plain x/y\" \"lang x/y\"@en \"typed x/y\"^^xsd:string <urn:iri/x> 42 true \"x\"^^<urn:dt> UNDEF } } BIND(ENCODE_FOR_URI(?v) AS ?e) }",
            Row("v", L("plain x/y"), "e", L("plain%20x%2Fy")), Row("v", Ll("lang x/y", "en"), "e", L("lang%20x%2Fy")), Row("v", L("typed x/y"), "e", L("typed%20x%2Fy")),
            Row("v", I("urn:iri/x")), Row("v", Int(42)), Row("v", Bool(true)), Row("v", Lt("x", "urn:dt")), Row());
        S("k02", "input kinds in FILTER (errors drop the row)", "SELECT ?v WHERE { VALUES ?v { \"plain x/y\" \"lang x/y\"@en <urn:iri/x> 42 UNDEF } FILTER(ENCODE_FOR_URI(?v) = ENCODE_FOR_URI(?v)) }", Row("v", L("plain x/y")), Row("v", Ll("lang x/y", "en")));
        S("k03", "unbound variable, blank node argument", "SELECT ?e ?f WHERE { BIND(ENCODE_FOR_URI(?nope) AS ?e) BIND(BNODE() AS ?b) BIND(ENCODE_FOR_URI(?b) AS ?f) }", Row());
        S("k04", "characters: reserved, percent, CJK, astral, plus, unreserved, empty", "SELECT ?v ?e WHERE { { VALUES ?v { \"!*'()\" \"%\" \"日本語\" \"😀\" \"a+b\" \"-_.~\" \"\" \"é\" \"\\n\" \";,/?:@&=+$#[]\" } } BIND(ENCODE_FOR_URI(?v) AS ?e) }",
            Row("v", L("!*'()"), "e", L("%21%2A%27%28%29")), Row("v", L("%"), "e", L("%25")), Row("v", L("日本語"), "e", L("%E6%97%A5%E6%9C%AC%E8%AA%9E")), Row("v", L("😀"), "e", L("%F0%9F%98%80")),
            Row("v", L("a+b"), "e", L("a%2Bb")), Row("v", L("-_.~"), "e", L("-_.~")), Row("v", L(""), "e", L("")), Row("v", L("é"), "e", L("%C3%A9")), Row("v", L("\n"), "e", L("%0A")),
            Row("v", L(";,/?:@&=+$#[]"), "e", L("%3B%2C%2F%3F%3A%40%26%3D%2B%24%23%5B%5D")));
        S("k05", "result is a simple literal: LANG, DATATYPE, no language tag from a lang-tagged input", "SELECT ?l ?d WHERE { BIND(ENCODE_FOR_URI(\"Los Angeles\"@en) AS ?e) BIND(LANG(?e) AS ?l) BIND(DATATYPE(?e) AS ?d) }", Row("l", L(""), "d", I(XSD + "string")));

        // ---------------------------------------------------------------- nested in other functions (BIND form and projection form)
        string[] sep = [];
        (string id, string expr, string want)[] nested =
        [
            ("if-bound", "IF(BOUND(?x), ENCODE_FOR_URI(?x), \"none\")", L(EA)),
            ("if-true-branch", "IF(true, ENCODE_FOR_URI(?x), \"n\")", L(EA)),
            ("if-false-branch", "IF(false, \"n\", ENCODE_FOR_URI(?x))", L(EA)),
            ("if-cond", "IF(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\", \"yes\", \"no\")", L("yes")),
            ("if-unbound-guard", "IF(BOUND(?nope), ENCODE_FOR_URI(?nope), \"none\")", L("none")),
            ("if-err-cond", "IF(ENCODE_FOR_URI(<urn:x>), 1, 2)", null),
            ("coalesce-2nd", "COALESCE(ENCODE_FOR_URI(?nope), ENCODE_FOR_URI(?x))", L(EA)),
            ("coalesce-err", "COALESCE(ENCODE_FOR_URI(<urn:iri>), \"err\")", L("err")),
            ("concat-mid", "CONCAT(\"<\", ENCODE_FOR_URI(?x), \">\")", L("<" + EA + ">")),
            ("concat-first", "CONCAT(ENCODE_FOR_URI(?x), \"!\")", L(EA + "!")),
            ("concat-last", "CONCAT(\"!\", ENCODE_FOR_URI(?x))", L("!" + EA)),
            ("iri-concat", "IRI(CONCAT(\"http://example.org/\", ENCODE_FOR_URI(?x)))", I("http://example.org/" + EA)),
            ("uri-concat", "URI(CONCAT(\"http://example.org/\", ENCODE_FOR_URI(?x)))", I("http://example.org/" + EA)),
            ("str-iri-concat", "STR(IRI(CONCAT(\"http://example.org/\", ENCODE_FOR_URI(?x))))", L("http://example.org/" + EA)),
            ("double", "ENCODE_FOR_URI(ENCODE_FOR_URI(?x))", L("a%2520b%252Fc%253Ad")),
            ("of-str", "ENCODE_FOR_URI(STR(<urn:s1>))", L("urn%3As1")),
            ("of-concat", "ENCODE_FOR_URI(CONCAT(?x, \"/\", ?x))", L(EA + "%2F" + EA)),
            ("of-strlang", "ENCODE_FOR_URI(STRLANG(\"a b\", \"en\"))", L("a%20b")),
            ("of-if-exists", "ENCODE_FOR_URI(IF(EXISTS { <urn:s1> s:kind ?k }, ?x, \"n\"))", L(EA)),
            ("strlen", "STRLEN(ENCODE_FOR_URI(?x))", Int(13)),
            ("strlen-lang-input", "STRLEN(ENCODE_FOR_URI(\"Los Angeles\"@en))", Int(13)),
            ("str-of", "STR(ENCODE_FOR_URI(?x))", L(EA)),
            ("ucase", "UCASE(ENCODE_FOR_URI(?x))", L("A%20B%2FC%3AD")),
            ("lcase", "LCASE(ENCODE_FOR_URI(\"A B\"))", L("a%20b")),
            ("substr", "SUBSTR(ENCODE_FOR_URI(?x), 1, 3)", L("a%2")),
            ("strbefore", "STRBEFORE(ENCODE_FOR_URI(?x), \"%2F\")", L("a%20b")),
            ("strafter", "STRAFTER(ENCODE_FOR_URI(?x), \"%2F\")", L("c%3Ad")),
            ("replace", "REPLACE(ENCODE_FOR_URI(?x), \"%\", \"_\")", L("a_20b_2Fc_3Ad")),
            ("contains", "CONTAINS(ENCODE_FOR_URI(?x), \"%2F\")", Bool(true)),
            ("strstarts", "STRSTARTS(ENCODE_FOR_URI(?x), \"a%20\")", Bool(true)),
            ("strends", "STRENDS(ENCODE_FOR_URI(?x), \"%3Ad\")", Bool(true)),
            ("regex", "REGEX(ENCODE_FOR_URI(?x), \"^a%20b\")", Bool(true)),
            ("lang", "LANG(ENCODE_FOR_URI(?x))", L("")),
            ("langmatches", "LANGMATCHES(LANG(ENCODE_FOR_URI(?x)), \"*\")", Bool(false)),
            ("datatype", "DATATYPE(ENCODE_FOR_URI(?x))", I(XSD + "string")),
            ("strlang", "STRLANG(ENCODE_FOR_URI(?x), \"en\")", Ll(EA, "en")),
            ("strdt", "STRDT(ENCODE_FOR_URI(?x), <urn:dt>)", Lt(EA, "urn:dt")),
            ("eq", "ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\"", Bool(true)),
            ("neq", "ENCODE_FOR_URI(?x) != \"a%20b%2Fc%3Ad\"", Bool(false)),
            ("sameterm", "SAMETERM(ENCODE_FOR_URI(?x), \"a%20b%2Fc%3Ad\")", Bool(true)),
            ("isliteral", "isLITERAL(ENCODE_FOR_URI(?x))", Bool(true)),
            ("isiri", "isIRI(ENCODE_FOR_URI(?x))", Bool(false)),
            ("in-left", "ENCODE_FOR_URI(?x) IN (\"zz\", \"a%20b%2Fc%3Ad\")", Bool(true)),
            ("notin-left", "ENCODE_FOR_URI(?x) NOT IN (\"a%20b%2Fc%3Ad\")", Bool(false)),
            ("in-list-member", "\"a%20b%2Fc%3Ad\" IN (\"zz\", ENCODE_FOR_URI(?x))", Bool(true)),
            ("notin-list-member", "\"a%20b%2Fc%3Ad\" NOT IN (\"zz\", ENCODE_FOR_URI(?x))", Bool(false)),
            ("and", "BOUND(?x) && ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\"", Bool(true)),
            ("or", "ENCODE_FOR_URI(?x) = \"bad\" || ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\"", Bool(true)),
            ("not", "!(ENCODE_FOR_URI(?x) != \"a%20b%2Fc%3Ad\")", Bool(true)),
            ("md5", "STRLEN(MD5(ENCODE_FOR_URI(?x)))", Int(32)),
            ("add", "STRLEN(ENCODE_FOR_URI(?x)) + STRLEN(ENCODE_FOR_URI(\"a b\"))", Int(18)),
            ("mul", "STRLEN(ENCODE_FOR_URI(?x)) * 2", Int(26)),
            ("neg", "-STRLEN(ENCODE_FOR_URI(?x))", Int(-13)),
            ("lt", "STRLEN(ENCODE_FOR_URI(?x)) < 20", Bool(true)),
            ("cast-string", "xsd:string(ENCODE_FOR_URI(?x))", L(EA)),
            ("cast-integer", "xsd:integer(STRLEN(ENCODE_FOR_URI(?x)))", Int(13)),
            ("xpath-upper", "<http://www.w3.org/2005/xpath-functions#upper-case>(ENCODE_FOR_URI(?x))", L("A%20B%2FC%3AD")),
            ("exists-in-if", "IF(EXISTS { <urn:s1> s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") }, \"found\", \"nf\")", L("found")),
            ("not-exists-in-coalesce", "COALESCE(IF(NOT EXISTS { <urn:s1> s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") }, 1, ?nope), \"fallback\")", L("fallback")),
            ("xpath-in-concat", "CONCAT(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x), \"|\", ENCODE_FOR_URI(?x))", L(EA + "|" + EA)),
        ];
        foreach (var (id, expr, want) in nested)
        {
            string[] rows = want == null ? [Row()] : [Row("r", want)];
            l.Add(new Case("n-bind-" + id, "nested: " + id + " (BIND)", 'S', H + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(" + expr + " AS ?r) }", rows, Family: "nested-bind"));
            l.Add(new Case("n-proj-" + id, "nested: " + id + " (projection)", 'S', H + "SELECT (" + expr + " AS ?r) WHERE { <urn:s1> s:label ?x }", rows, Family: "nested-proj"));
        }

        // ---------------------------------------------------------------- UPDATE
        string outTr(string s, string o) => Tr("default", s, "urn:out", o);
        U("u01", "INSERT..WHERE BIND (spike case): graph IRI from the function", "INSERT { GRAPH ?g { ?s <urn:out> ?x } } WHERE { ?s s:label ?x BIND(IRI(CONCAT(\"urn:g:\", ENCODE_FOR_URI(?x))) AS ?g) }",
            Tr("urn:g:" + EA, "urn:s1", "urn:out", L(VA)), Tr("urn:g:" + EB, "urn:s2", "urn:out", L(VB)), Tr("urn:g:" + EC, "urn:s3", "urn:out", Ll(VC, "en")));
        U("u02", "INSERT..WHERE FILTER", "INSERT { ?s <urn:out> ?x } WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }", outTr("urn:s3", Ll(VC, "en")));
        U("u03", "INSERT..WHERE BIND value in template", "INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) }", outTr("urn:s1", L(EA)), outTr("urn:s2", L(EB)), outTr("urn:s3", L(EC)));
        U("u04", "DELETE..WHERE FILTER (second command of a set)", "INSERT DATA { <urn:s1> <urn:out> \"a b/c:d\" . <urn:s1> <urn:out> \"zz\" } ; DELETE { ?s <urn:out> ?v } WHERE { ?s <urn:out> ?v FILTER(ENCODE_FOR_URI(?v) = \"a%20b%2Fc%3Ad\") }", outTr("urn:s1", L("zz")));
        U("u05", "DELETE WHERE shorthand (no expression position)", "INSERT DATA { <urn:s1> <urn:out> \"x y\" } ; DELETE WHERE { ?s <urn:out> ?o }");
        U("u06", "DELETE/INSERT WITH <g1>, BIND", "WITH <urn:g1> DELETE { ?s s:label ?x } INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) }", Tr("urn:g1", "urn:s1", "urn:out", L(EA)), Tr("urn:g1", "urn:s2", "urn:out", L(EB)));
        U("u07", "INSERT USING <g2>, BIND", "INSERT { ?s <urn:out> ?e } USING <urn:g2> WHERE { ?s s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) }", outTr("urn:s3", L(EC)));
        U("u08", "INSERT USING NAMED <g1> + GRAPH ?g, BIND", "INSERT { GRAPH ?g { ?s <urn:out> ?e } } USING NAMED <urn:g1> WHERE { GRAPH ?g { ?s s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) } }", Tr("urn:g1", "urn:s1", "urn:out", L(EA)), Tr("urn:g1", "urn:s2", "urn:out", L(EB)));
        U("u09", "DELETE/INSERT USING <g1>, FILTER + BIND + OPTIONAL", "INSERT DATA { <urn:s1> <urn:out> \"old\" } ; DELETE { ?s <urn:out> ?o } INSERT { ?s <urn:out> ?e } USING <urn:g1> WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") BIND(ENCODE_FOR_URI(?x) AS ?e) OPTIONAL { ?s <urn:out> ?o } }", outTr("urn:s1", L("old")), outTr("urn:s1", L(EA)));
        U("u10", "OPTIONAL with FILTER+BIND inside", "INSERT { ?s <urn:out> ?e } WHERE { ?s s:next ?n . OPTIONAL { ?n s:label ?l2 . BIND(ENCODE_FOR_URI(?l2) AS ?e) } }", outTr("urn:s1", L(EB)), outTr("urn:s2", L(EC)));
        U("u11", "OPTIONAL implicit left-join filter", "INSERT { ?s <urn:out> ?k } WHERE { ?s s:label ?x . OPTIONAL { ?s s:kind ?k . FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") } }", outTr("urn:s1", L("k1")));
        U("u12", "UNION branches", "INSERT { ?s <urn:out> ?e } WHERE { { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") BIND(\"A\" AS ?e) } UNION { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") BIND(ENCODE_FOR_URI(?y) AS ?e) } }", outTr("urn:s1", L("A")), outTr("urn:s3", L(EC)));
        U("u13", "MINUS with FILTER and BIND", "INSERT { ?s <urn:out> \"left\" } WHERE { ?s s:label ?x MINUS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } }", outTr("urn:s1", L("left")), outTr("urn:s2", L("left")));
        U("u14", "GRAPH ?g with BIND", "INSERT { ?s <urn:out> ?e } WHERE { GRAPH ?g { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } }", outTr("urn:s1", L(EA)), outTr("urn:s2", L(EB)), outTr("urn:s3", L(EC)));
        U("u15", "nested group", "INSERT { ?s <urn:out> ?e } WHERE { { { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } FILTER(?e = \"Los%20Angeles\") } }", outTr("urn:s3", L(EC)));
        U("u16", "FILTER EXISTS with BIND inside", "INSERT { ?s <urn:out> \"has-LA\" } WHERE { ?s s:label ?x FILTER EXISTS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } }", outTr("urn:s3", L("has-LA")));
        U("u17", "FILTER NOT EXISTS with FILTER inside", "INSERT { ?s <urn:out> \"not-LA\" } WHERE { ?s s:label ?x FILTER NOT EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } }", outTr("urn:s1", L("not-LA")), outTr("urn:s2", L("not-LA")));
        U("u18", "EXISTS inside BIND", "INSERT { ?s <urn:out> ?b } WHERE { ?s s:label ?x BIND(EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") } AS ?b) }", outTr("urn:s1", Bool(true)), outTr("urn:s2", Bool(false)), outTr("urn:s3", Bool(false)));
        U("u19", "sub-query projection", "INSERT { ?s <urn:out> ?e } WHERE { { SELECT ?s (ENCODE_FOR_URI(?x) AS ?e) WHERE { ?s s:label ?x } } }", outTr("urn:s1", L(EA)), outTr("urn:s2", L(EB)), outTr("urn:s3", L(EC)));
        U("u20", "sub-query BIND", "INSERT { ?s <urn:out> ?e } WHERE { { SELECT ?s ?e WHERE { ?s s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) } } }", outTr("urn:s1", L(EA)), outTr("urn:s2", L(EB)), outTr("urn:s3", L(EC)));
        U("u21", "sub-query FILTER", "INSERT { ?s <urn:out> \"la\" } WHERE { { SELECT ?s WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } } }", outTr("urn:s3", L("la")));
        UP("u22", "sub-query GROUP_CONCAT", "INSERT { <urn:agg> <urn:out> ?g } WHERE { { SELECT (GROUP_CONCAT(ENCODE_FOR_URI(?x); SEPARATOR=\"|\") AS ?g) WHERE { ?s s:label ?x } } }", outTr("urn:agg", L(string.Join("|", new[] { EA, EB, EC }.OrderBy(x => x, StringComparer.Ordinal)))));
        U("u23", "sub-query GROUP BY + HAVING", "INSERT { ?s <urn:out> ?c } WHERE { { SELECT ?s (COUNT(?x) AS ?c) WHERE { ?s s:label ?x } GROUP BY ?s HAVING (ENCODE_FOR_URI(SAMPLE(?x)) = \"Los%20Angeles\") } }", outTr("urn:s3", Int(1)));
        U("u24", "sub-query ORDER BY + LIMIT", "INSERT { ?s <urn:out> \"first\" } WHERE { { SELECT ?s WHERE { ?s s:label ?x } ORDER BY DESC(ENCODE_FOR_URI(?x)) LIMIT 1 } }", outTr("urn:s2", L("first")));
        U("u25", "sub-query inside EXISTS", "INSERT { ?s <urn:out> \"ex\" } WHERE { ?s s:label ?x FILTER EXISTS { SELECT ?s WHERE { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } } }", outTr("urn:s3", L("ex")));
        U("u26", "VALUES + BIND", "INSERT { <urn:v> <urn:out> ?e } WHERE { { VALUES ?x { \"a b/c:d\" \"q r\" } } BIND(ENCODE_FOR_URI(?x) AS ?e) }", outTr("urn:v", L(EA)), outTr("urn:v", L("q%20r")));
        U("u27", "nested functions IF/COALESCE/CONCAT/IRI", "INSERT { ?s <urn:out> ?r ; <urn:out2> ?u } WHERE { ?s s:label ?x BIND(IF(BOUND(?x), COALESCE(ENCODE_FOR_URI(?nope), CONCAT(\"<\", ENCODE_FOR_URI(?x), \">\")), \"none\") AS ?r) BIND(IRI(CONCAT(\"urn:enc:\", ENCODE_FOR_URI(?x))) AS ?u) }",
            outTr("urn:s1", L("<" + EA + ">")), Tr("default", "urn:s1", "urn:out2", I("urn:enc:" + EA)), outTr("urn:s2", L("<" + EB + ">")), Tr("default", "urn:s2", "urn:out2", I("urn:enc:" + EB)), outTr("urn:s3", L("<" + EC + ">")), Tr("default", "urn:s3", "urn:out2", I("urn:enc:" + EC)));
        U("u28", "IN / NOT IN in FILTER", "INSERT { ?s <urn:out> \"in\" } WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) IN (\"Los%20Angeles\", \"zz\") && ENCODE_FOR_URI(?x) NOT IN (\"nope\")) }", outTr("urn:s3", L("in")));
        U("u29", "xpath form: BIND and FILTER", "INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x BIND(" + XF + "(?x) AS ?e) FILTER(" + XF + "(?x) = \"Los%20Angeles\") }", outTr("urn:s3", L(EC)));
        U("u30", "property path + BIND", "INSERT { ?o <urn:out> ?e } WHERE { <urn:s1> s:next+ ?o . ?o s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }", outTr("urn:s2", L(EB)), outTr("urn:s3", L(EC)));
        U("u31", "two commands, second reads the first's output", "INSERT { ?s <urn:out> ?x } WHERE { ?s s:label ?x } ; INSERT { ?s <urn:out2> ?e } WHERE { ?s <urn:out> ?x BIND(ENCODE_FOR_URI(?x) AS ?e) }",
            outTr("urn:s1", L(VA)), outTr("urn:s2", L(VB)), outTr("urn:s3", Ll(VC, "en")), Tr("default", "urn:s1", "urn:out2", L(EA)), Tr("default", "urn:s2", "urn:out2", L(EB)), Tr("default", "urn:s3", "urn:out2", L(EC)));
        U("u32", "error in BIND: unbound template variable inserts nothing", "INSERT { ?s <urn:out> ?e } WHERE { ?s s:next ?n BIND(ENCODE_FOR_URI(?n) AS ?e) }");
        U("u33", "FILTER on graph name via STR", "INSERT DATA { GRAPH <urn:g:one/x> { <urn:s1> <urn:out> \"v\" } } ; DELETE { GRAPH ?g { ?s <urn:out> ?v } } WHERE { GRAPH ?g { ?s <urn:out> ?v } FILTER(ENCODE_FOR_URI(STR(?g)) = \"urn%3Ag%3Aone%2Fx\") }");
        U("u34", "sub-query with BIND, ORDER BY, LIMIT", "INSERT { ?s <urn:out> ?e } WHERE { { SELECT ?s ?e WHERE { ?s s:label ?x BIND(ENCODE_FOR_URI(?x) AS ?e) } ORDER BY ?e LIMIT 1 } }", outTr("urn:s3", L(EC)));
        var unreach = new HashSet<string> { "q11f","q12f","q12g","q13a","q13b","q13b2","q13c","q13d","q13l","q14a","q14b","q14c","q14e","u23","u24","q11g","x06","x09" };
        return l.Select(c => c with { Unreach = unreach.Contains(c.Id), Sparql = System.Text.RegularExpressions.Regex.Replace(c.Sparql, @"(?<=[^\.\{\}\s;])\s+BIND\(", " . BIND("), Control = c.Control == null ? null : System.Text.RegularExpressions.Regex.Replace(c.Control, @"(?<=[^\.\{\}\s;])\s+BIND\(", " . BIND(") }).ToList();
    }
}
