// SPDX-License-Identifier: MPL-2.0
using Rel = System.Collections.Generic.Dictionary<(string s, string o), int>;
using static Engine;

/// <summary>
/// A case. Kind is S (select), A (ask) or U (update). Rows holds the expected rows of a select, in no order unless Ordered.
/// Ask holds the expected answer, Upd the expected ex:out triples as subject>object.
/// </summary>
sealed class Case
{
    public string Id, Group, Form, Pos, Dataset = "FLAT", Sparql;
    public char Kind = 'S';
    public List<string> Rows;
    public bool Ask;
    public List<string> Upd;
    public bool Ordered;
    public string Note;
}

static class Cases
{
    static readonly string[] SConsts = ["Postgres", "CycC", "Self", "Loner", "Ch0", "DiaBottom", "Technology", "Sub1", "DeployedPostgres", "a09", "a42", "a40", "Nowhere"];
    static readonly string[] OConsts = ["Technology", "CycA", "Self", "DiaTop", "Ch6", "Postgres", "a09", "Nowhere"];
    static readonly (string s, string o)[] Pairs =
    [
        ("Postgres", "Technology"), ("Technology", "Postgres"), ("CycA", "CycA"), ("CycA", "CycB"), ("Self", "Self"),
        ("Postgres", "Postgres"), ("Ch0", "Ch6"), ("DiaBottom", "DiaTop"), ("a09", "Technology"), ("Technology", "Technology"),
        ("Nowhere", "Nowhere"), ("Nowhere", "Technology"),
    ];
    static readonly string[] Vals = ["Postgres", "CycC", "Self", "Nowhere", "Loner", "a09"];

    static string E(string x) => "ex:" + x;

    // ================================================================= the matrix of path forms by position, on the flat dataset
    public static IEnumerable<Case> Matrix()
    {
        var flat = Data.Triples(false);
        var N = Data.Nodes(flat);
        foreach (var f in Oracle.Forms)
        {
            Rel R(params string[] extras) => f.R(new Ctx(new HashSet<string>(N.Concat(extras)), flat));
            string P = f.Path;
            Case C(string pos, string id, string q, char kind = 'S') => new() { Id = $"{f.Id}/{id}", Group = "matrix", Form = f.Id, Pos = pos, Sparql = q, Kind = kind };

            // both ends variables
            var c = C("vv", "vv", $"SELECT ?s ?o WHERE {{ ?s {P} ?o }}");
            c.Rows = R().SelectMany(kv => Rep(Row(("s", kv.Key.s), ("o", kv.Key.o)), kv.Value)).ToList();
            yield return c;

            // subject bound by VALUES. The path is joined with the table, so a constant not in the graph gets no zero-length row
            c = C("values", "values", $"SELECT ?s ?o WHERE {{ VALUES ?s {{ {string.Join(' ', Vals.Select(E))} }} ?s {P} ?o }}");
            c.Rows = R().Where(kv => Vals.Contains(kv.Key.s[3..])).SelectMany(kv => Rep(Row(("s", kv.Key.s), ("o", kv.Key.o)), kv.Value)).ToList();
            yield return c;

            foreach (var k in SConsts)
            {
                c = C(k == "Nowhere" ? "zero" : "s-const", $"s-const/{k}", $"SELECT ?o WHERE {{ ex:{k} {P} ?o }}");
                c.Rows = R(E(k)).Where(kv => kv.Key.s == E(k)).SelectMany(kv => Rep(Row(("o", kv.Key.o)), kv.Value)).ToList();
                yield return c;
            }
            foreach (var k in OConsts)
            {
                c = C(k == "Nowhere" ? "zero" : "o-const", $"o-const/{k}", $"SELECT ?s WHERE {{ ?s {P} ex:{k} }}");
                c.Rows = R(E(k)).Where(kv => kv.Key.o == E(k)).SelectMany(kv => Rep(Row(("s", kv.Key.s)), kv.Value)).ToList();
                yield return c;
            }
            foreach (var (s, o) in Pairs)
            {
                bool zero = s == "Nowhere" || o == "Nowhere";
                int n = R(E(s), E(o)).GetValueOrDefault((E(s), E(o)));
                c = C(zero ? "zero" : "both", $"both/{s}-{o}", $"SELECT * WHERE {{ ex:{s} {P} ex:{o} }}");
                c.Rows = Rep("", n).ToList();
                yield return c;
                c = C(zero ? "zero" : "count", $"count/{s}-{o}", $"SELECT (COUNT(*) AS ?n) WHERE {{ ex:{s} {P} ex:{o} }}");
                c.Rows = [Row(("n", n.ToString()))];
                yield return c;
                c = C(zero ? "zero" : "ask", $"ask/{s}-{o}", $"ASK {{ ex:{s} {P} ex:{o} }}", 'A');
                c.Ask = n > 0;
                yield return c;
            }

            // join order. The start (subject end) or the end (object end) of the path is bound by the typing pattern, written before or after it
            var types = Data.TypeOf();
            var rel = R();
            string[] Join(bool startEnd) => types.SelectMany(t => rel.Where(kv => startEnd ? kv.Key.s == t.Value : kv.Key.o == t.Value)
                .SelectMany(kv => Rep(Row(("a", t.Key), ("x", startEnd ? kv.Key.o : kv.Key.s)), kv.Value))).ToArray();
            foreach (var (pos, id, q, st) in new[]
            {
                ("join-s-early", "join-start-early", $"SELECT ?a ?x WHERE {{ ?a ex:type ?t . ?t {P} ?x }}", true),
                ("join-s-late", "join-start-late", $"SELECT ?a ?x WHERE {{ ?t {P} ?x . ?a ex:type ?t }}", true),
                ("join-e-early", "join-end-early", $"SELECT ?a ?x WHERE {{ ?a ex:type ?t . ?x {P} ?t }}", false),
                ("join-e-late", "join-end-late", $"SELECT ?a ?x WHERE {{ ?x {P} ?t . ?a ex:type ?t }}", false),
            })
            {
                c = C(pos, id, q);
                c.Rows = Join(st).ToList();
                yield return c;
            }

            // updates. Every variable bound by the path is inserted as an ex:out triple, which is a set
            c = C("update", "update/vv", $"INSERT {{ ?s ex:out ?o }} WHERE {{ ?s {P} ?o }}", 'U');
            c.Upd = R().Keys.Select(k => k.s + ">" + k.o).Distinct().ToList();
            yield return c;
            foreach (var k in new[] { "Postgres", "CycC", "Nowhere" })
            {
                c = C(k == "Nowhere" ? "zero" : "update", $"update/s-const/{k}", $"INSERT {{ ex:{k} ex:out ?o }} WHERE {{ ex:{k} {P} ?o }}", 'U');
                c.Upd = R(E(k)).Keys.Where(x => x.s == E(k)).Select(x => x.s + ">" + x.o).Distinct().ToList();
                yield return c;
            }
            foreach (var k in new[] { "Technology", "CycA", "Nowhere" })
            {
                c = C(k == "Nowhere" ? "zero" : "update", $"update/o-const/{k}", $"INSERT {{ ?s ex:out ex:{k} }} WHERE {{ ?s {P} ex:{k} }}", 'U');
                c.Upd = R(E(k)).Keys.Where(x => x.o == E(k)).Select(x => x.s + ">" + x.o).Distinct().ToList();
                yield return c;
            }
        }
    }

    static IEnumerable<string> Rep(string s, int n) { for (int i = 0; i < n; i++) yield return s; }

    // ================================================================= hand-written cases with their own expected rows
    static List<string> Col(string v, params string[] xs) => xs.Select(x => Row((v, x))).ToList();
    static string[] Ex(params string[] xs) => xs.Select(E).ToArray();
    static readonly string[] Under = Ex("Database", "Messaging", "RelationalDatabase", "GraphDatabase", "Postgres", "MySql", "Neo4j", "Kafka");
    static readonly string[] NonDesc = Ex("Ch0", "Ch1", "Ch2", "Ch3", "Ch4", "Ch5", "Ch6", "DiaBottom", "DiaLeft", "DiaRight", "DiaTop", "CycA", "CycB", "CycC", "Self", "Loner", "Sub1", "DeployedPostgres", "DeployedKafka", "Orphan");
    static string[] Assets(int from, int to) => Enumerable.Range(from, to - from + 1).Select(Data.Asset).ToArray();

    static Case H(string id, string group, string sparql, List<string> rows, string ds = "FLAT", bool ordered = false, string note = null) =>
        new() { Id = id, Group = group, Form = "-", Pos = group, Dataset = ds, Sparql = sparql, Rows = rows, Ordered = ordered, Note = note };
    static Case HA(string id, string group, string sparql, bool ask, string ds = "FLAT") =>
        new() { Id = id, Group = group, Form = "-", Pos = group, Dataset = ds, Sparql = sparql, Kind = 'A', Ask = ask };
    static Case HU(string id, string group, string sparql, IEnumerable<string> upd, string ds = "FLAT") =>
        new() { Id = id, Group = group, Form = "-", Pos = group, Dataset = ds, Sparql = sparql, Kind = 'U', Upd = upd.ToList() };

    public static IEnumerable<Case> Hand()
    {
        var concepts = Data.Concepts.Select(E).ToArray();

        // ---------------------------------------------------------- a pattern with no variable, which has one empty solution when it holds
        yield return H("empty/count-plain-triple", "empty-solution", "SELECT (COUNT(*) AS ?n) WHERE { ex:Postgres skos:broader ex:RelationalDatabase }", [Row(("n", "1"))]);
        yield return H("empty/star-plain-triple", "empty-solution", "SELECT * WHERE { ex:Postgres skos:broader ex:RelationalDatabase }", [""]);
        yield return H("empty/count-plus", "empty-solution", "SELECT (COUNT(*) AS ?n) WHERE { ex:Postgres skos:broader+ ex:Technology }", [Row(("n", "1"))]);
        yield return H("empty/star-plus", "empty-solution", "SELECT * WHERE { ex:Postgres skos:broader+ ex:Technology }", [""]);
        yield return H("empty/count-two-patterns", "empty-solution", "SELECT (COUNT(*) AS ?n) WHERE { ex:Postgres skos:broader ex:RelationalDatabase . ex:Postgres skos:inScheme ex:Scheme }", [Row(("n", "1"))]);
        yield return H("empty/count-with-variable-pattern", "empty-solution", "SELECT (COUNT(*) AS ?n) WHERE { ex:Postgres skos:broader ex:RelationalDatabase . ?x skos:broader ex:Technology }", [Row(("n", "2"))]);
        yield return H("empty/count-union", "empty-solution", "SELECT (COUNT(*) AS ?n) WHERE { { ex:Postgres skos:broader+ ex:Technology } UNION { ex:Kafka skos:broader+ ex:Technology } }", [Row(("n", "2"))]);
        yield return H("empty/count-false", "empty-solution", "SELECT (COUNT(*) AS ?n) WHERE { ex:Postgres skos:broader+ ex:Kafka }", [Row(("n", "0"))]);
        yield return H("empty/count-bind", "empty-solution", "SELECT (COUNT(*) AS ?n) WHERE { ex:Postgres skos:broader+ ex:Technology . BIND(1 AS ?one) }", [Row(("n", "1"))]);
        yield return H("empty/count-values", "empty-solution", "SELECT (COUNT(*) AS ?n) WHERE { ex:Postgres skos:broader+ ex:Technology VALUES ?one { 1 } }", [Row(("n", "1"))]);
        yield return H("empty/count-seq-diamond", "empty-solution", "SELECT (COUNT(*) AS ?n) WHERE { ex:DiaBottom skos:broader/skos:broader ex:DiaTop }", [Row(("n", "2"))]);

        // ---------------------------------------------------------- inside FILTER EXISTS, NOT EXISTS, OPTIONAL, MINUS, sub-query
        yield return H("in/exists-plus", "inside", "SELECT ?c WHERE { ?c a skos:Concept . FILTER EXISTS { ?c skos:broader+ ex:Technology } }", Col("c", Under));
        yield return H("in/not-exists-star", "inside", "SELECT ?c WHERE { ?c a skos:Concept . FILTER NOT EXISTS { ?c skos:broader* ex:Technology } }", Col("c", NonDesc));
        yield return H("in/not-exists-start-const", "inside", "SELECT ?c WHERE { ?c a skos:Concept . FILTER NOT EXISTS { ex:Technology ^skos:broader* ?c } }", Col("c", NonDesc));
        yield return H("in/not-exists-cycle-member", "inside", "SELECT ?c WHERE { ?c a skos:Concept . FILTER NOT EXISTS { ?c skos:broader+ ?c } }", Col("c", concepts.Except(Ex("CycA", "CycB", "Self")).ToArray()));
        yield return H("in/exists-both-vars-bound", "inside", "SELECT ?a WHERE { ?a ex:type ?t . FILTER EXISTS { ?t skos:broader* ex:Database } }", Col("a", Assets(2, 21)));
        yield return H("in/optional-plus", "inside", "SELECT ?a ?anc WHERE { VALUES ?a { ex:Postgres ex:Loner ex:Orphan } OPTIONAL { ?a skos:broader+ ?anc } }",
            [Row(("a", "ex:Postgres"), ("anc", "ex:RelationalDatabase")), Row(("a", "ex:Postgres"), ("anc", "ex:Database")), Row(("a", "ex:Postgres"), ("anc", "ex:Technology")), Row(("a", "ex:Loner")), Row(("a", "ex:Orphan"))]);
        yield return H("in/optional-zero-or-one", "inside", "SELECT ?c ?up WHERE { VALUES ?c { ex:Postgres ex:Technology ex:Orphan ex:Nowhere } OPTIONAL { ?c skos:broader? ?up } }",
            [Row(("c", "ex:Postgres"), ("up", "ex:Postgres")), Row(("c", "ex:Postgres"), ("up", "ex:RelationalDatabase")), Row(("c", "ex:Technology"), ("up", "ex:Technology")), Row(("c", "ex:Orphan"), ("up", "ex:Orphan")), Row(("c", "ex:Nowhere"))]);
        yield return H("in/minus-star", "inside", "SELECT ?c WHERE { ?c a skos:Concept MINUS { ?c skos:broader* ex:Technology } }", Col("c", NonDesc));
        yield return H("in/subquery-star", "inside", "SELECT ?a WHERE { ?a ex:type ?t . { SELECT ?t WHERE { ?t skos:broader* ex:Database } } }", Col("a", Assets(2, 21)));
        yield return H("in/subquery-order-limit", "inside", "SELECT ?anc WHERE { { SELECT ?anc WHERE { ex:Postgres skos:broader+ ?anc } ORDER BY ?anc LIMIT 2 } }", Col("anc", Ex("Database", "RelationalDatabase")));
        yield return H("in/union-of-paths", "inside", "SELECT ?x WHERE { { ex:Ch0 skos:broader+ ?x } UNION { ex:Postgres skos:broader+ ?x } }",
            Col("x", Ex("Ch1", "Ch2", "Ch3", "Ch4", "Ch5", "Ch6", "RelationalDatabase", "Database", "Technology")));

        // ---------------------------------------------------------- BIND before and after the path
        yield return H("bind/before-subject", "bind", "SELECT ?a ?anc WHERE { BIND(ex:Postgres AS ?a) ?a skos:broader+ ?anc }",
            [Row(("a", "ex:Postgres"), ("anc", "ex:RelationalDatabase")), Row(("a", "ex:Postgres"), ("anc", "ex:Database")), Row(("a", "ex:Postgres"), ("anc", "ex:Technology"))]);
        yield return H("bind/before-object", "bind", "SELECT ?x WHERE { BIND(ex:Technology AS ?top) ?x skos:broader+ ?top }", Col("x", Under));
        yield return H("bind/after", "bind", "SELECT ?anc ?pos WHERE { ex:Postgres skos:broader+ ?anc . BIND(IF(?anc = ex:Technology, \"top\", \"mid\") AS ?pos) }",
            [Row(("anc", "ex:RelationalDatabase"), ("pos", "\"mid\"")), Row(("anc", "ex:Database"), ("pos", "\"mid\"")), Row(("anc", "ex:Technology"), ("pos", "\"top\""))]);
        yield return H("bind/after-string", "bind", "SELECT ?local WHERE { ex:Postgres skos:broader+ ?anc . BIND(STRAFTER(STR(?anc), \"#\") AS ?local) }", Col("local", "\"RelationalDatabase\"", "\"Database\"", "\"Technology\""));
        yield return H("bind/between-patterns", "bind", "SELECT ?a ?anc WHERE { ?a ex:type ?t . BIND(?t AS ?start) ?start skos:broader+ ?anc FILTER(?a = ex:a09) }",
            [Row(("a", "ex:a09"), ("anc", "ex:RelationalDatabase")), Row(("a", "ex:a09"), ("anc", "ex:Database")), Row(("a", "ex:a09"), ("anc", "ex:Technology"))]);

        // ---------------------------------------------------------- aggregates, ORDER BY, LIMIT
        yield return H("agg/count-distinct-star", "aggregate", "SELECT (COUNT(DISTINCT ?anc) AS ?n) WHERE { ex:Postgres skos:broader* ?anc }", [Row(("n", "4"))]);
        yield return H("agg/count-star-no-dups", "aggregate", "SELECT (COUNT(?anc) AS ?n) WHERE { ex:Postgres skos:broader* ?anc }", [Row(("n", "4"))]);
        yield return H("agg/count-seq-dups", "aggregate", "SELECT (COUNT(?anc) AS ?n) WHERE { ex:DiaBottom skos:broader/skos:broader ?anc }", [Row(("n", "2"))]);
        yield return H("agg/count-distinct-seq", "aggregate", "SELECT (COUNT(DISTINCT ?anc) AS ?n) WHERE { ex:DiaBottom skos:broader/skos:broader ?anc }", [Row(("n", "1"))]);
        yield return H("agg/count-plus-diamond", "aggregate", "SELECT (COUNT(?anc) AS ?n) WHERE { ex:DiaBottom skos:broader+ ?anc }", [Row(("n", "3"))]);
        yield return H("agg/group-by-start", "aggregate", "SELECT ?a (COUNT(DISTINCT ?anc) AS ?n) WHERE { VALUES ?a { ex:Ch0 ex:Ch3 ex:CycA ex:Loner } ?a skos:broader+ ?anc } GROUP BY ?a ORDER BY ?a",
            [Row(("a", "ex:Ch0"), ("n", "6")), Row(("a", "ex:Ch3"), ("n", "3")), Row(("a", "ex:CycA"), ("n", "2"))], ordered: true);
        yield return H("agg/group-by-type", "aggregate", "SELECT ?t (COUNT(DISTINCT ?a) AS ?n) WHERE { ?a ex:type ?t . ?t skos:broader* ex:Database } GROUP BY ?t ORDER BY ?t",
            [Row(("t", "ex:Database"), ("n", "2")), Row(("t", "ex:GraphDatabase"), ("n", "2")), Row(("t", "ex:MySql"), ("n", "4")), Row(("t", "ex:Neo4j"), ("n", "3")), Row(("t", "ex:Postgres"), ("n", "6")), Row(("t", "ex:RelationalDatabase"), ("n", "3"))], ordered: true);
        yield return H("agg/count-assets-under", "aggregate", "SELECT (COUNT(DISTINCT ?a) AS ?n) WHERE { ?a ex:type/skos:broader* ex:Technology }", [Row(("n", "27"))]);
        yield return H("agg/count-star-assets-under", "aggregate", "SELECT (COUNT(*) AS ?n) WHERE { ?a ex:type/skos:broader* ex:Technology }", [Row(("n", "27"))]);
        yield return H("agg/having", "aggregate", "SELECT ?t (COUNT(?a) AS ?n) WHERE { ?a ex:type ?t . ?t skos:broader* ex:RelationalDatabase } GROUP BY ?t HAVING (COUNT(?a) > 3) ORDER BY ?t",
            [Row(("t", "ex:MySql"), ("n", "4")), Row(("t", "ex:Postgres"), ("n", "6"))], ordered: true);
        yield return H("agg/order-limit", "aggregate", "SELECT ?anc WHERE { ex:Postgres skos:broader* ?anc } ORDER BY ?anc LIMIT 2", Col("anc", Ex("Database", "Postgres")), ordered: true);
        yield return H("agg/order-desc-limit", "aggregate", "SELECT ?anc WHERE { ex:Postgres skos:broader* ?anc } ORDER BY DESC(?anc) LIMIT 1", Col("anc", Ex("Technology")), ordered: true);
        yield return H("agg/order-offset-limit", "aggregate", "SELECT ?anc WHERE { ex:Postgres skos:broader* ?anc } ORDER BY ?anc OFFSET 1 LIMIT 1", Col("anc", Ex("Postgres")), ordered: true);
        yield return H("agg/order-two-vars-limit", "aggregate", "SELECT ?s ?o WHERE { ?s skos:broader+ ?o } ORDER BY ?s ?o LIMIT 3",
            [Row(("s", "ex:Ch0"), ("o", "ex:Ch1")), Row(("s", "ex:Ch0"), ("o", "ex:Ch2")), Row(("s", "ex:Ch0"), ("o", "ex:Ch3"))], ordered: true);
        yield return H("agg/distinct-seq", "aggregate", "SELECT DISTINCT ?anc WHERE { ex:DiaBottom skos:broader/skos:broader ?anc }", Col("anc", Ex("DiaTop")));

        // ---------------------------------------------------------- duplicates on the diamond
        yield return H("dup/star", "duplicates", "SELECT ?o WHERE { ex:DiaBottom skos:broader* ?o }", Col("o", Ex("DiaBottom", "DiaLeft", "DiaRight", "DiaTop")));
        yield return H("dup/plus", "duplicates", "SELECT ?o WHERE { ex:DiaBottom skos:broader+ ?o }", Col("o", Ex("DiaLeft", "DiaRight", "DiaTop")));
        yield return H("dup/optional-step", "duplicates", "SELECT ?o WHERE { ex:Self skos:broader? ?o }", Col("o", Ex("Self")));
        yield return H("dup/seq", "duplicates", "SELECT ?o WHERE { ex:DiaBottom skos:broader/skos:broader ?o }", Col("o", Ex("DiaTop", "DiaTop")));
        yield return H("dup/alt-both-asserted", "duplicates", "SELECT ?o WHERE { ex:DiaLeft (skos:broader|^skos:narrower) ?o }", Col("o", Ex("DiaTop", "DiaTop")));
        yield return H("dup/alt-one-asserted", "duplicates", "SELECT ?o WHERE { ex:DiaRight (skos:broader|^skos:narrower) ?o }", Col("o", Ex("DiaTop")));
        yield return H("dup/alt-same-twice", "duplicates", "SELECT ?o WHERE { ex:DiaBottom (skos:broader|skos:broader) ?o }", Col("o", Ex("DiaLeft", "DiaLeft", "DiaRight", "DiaRight")));
        yield return H("dup/alt-then-plus", "duplicates", "SELECT ?o WHERE { ex:DiaBottom (skos:broader|skos:broader)+ ?o }", Col("o", Ex("DiaLeft", "DiaRight", "DiaTop")));
        yield return H("dup/seq-star", "duplicates", "SELECT ?o WHERE { ex:DiaBottom skos:broader/skos:broader* ?o }", Col("o", Ex("DiaLeft", "DiaTop", "DiaRight", "DiaTop")));
        yield return H("dup/star-seq-star", "duplicates", "SELECT ?o WHERE { ex:DiaBottom skos:broader*/skos:broader* ?o }",
            Col("o", Ex("DiaBottom", "DiaLeft", "DiaLeft", "DiaRight", "DiaRight", "DiaTop", "DiaTop", "DiaTop", "DiaTop")));
        yield return H("dup/inverse-star-diamond", "duplicates", "SELECT ?o WHERE { ex:DiaTop ^skos:broader* ?o }", Col("o", Ex("DiaTop", "DiaLeft", "DiaRight", "DiaBottom")));

        // ---------------------------------------------------------- termination on the cycle and the self-loop, with the closure over a longer step
        yield return H("cycle/star-from-a", "cycle", "SELECT ?o WHERE { ex:CycA skos:broader* ?o }", Col("o", Ex("CycA", "CycB")));
        yield return H("cycle/plus-from-a", "cycle", "SELECT ?o WHERE { ex:CycA skos:broader+ ?o }", Col("o", Ex("CycA", "CycB")));
        yield return H("cycle/plus-from-c", "cycle", "SELECT ?o WHERE { ex:CycC skos:broader+ ?o }", Col("o", Ex("CycA", "CycB")));
        yield return H("cycle/inverse-star", "cycle", "SELECT ?o WHERE { ex:CycB ^skos:broader* ?o }", Col("o", Ex("CycA", "CycB", "CycC")));
        yield return H("cycle/alt-inverse-star", "cycle", "SELECT ?o WHERE { ex:CycA (skos:broader|^skos:narrower)* ?o }", Col("o", Ex("CycA", "CycB")));
        yield return H("cycle/two-step-star-a", "cycle", "SELECT ?o WHERE { ex:CycA (skos:broader/skos:broader)* ?o }", Col("o", Ex("CycA")));
        yield return H("cycle/two-step-star-c", "cycle", "SELECT ?o WHERE { ex:CycC (skos:broader/skos:broader)* ?o }", Col("o", Ex("CycC", "CycB")));
        yield return H("cycle/two-step-plus-a", "cycle", "SELECT ?o WHERE { ex:CycA (skos:broader/skos:broader)+ ?o }", Col("o", Ex("CycA")));
        yield return H("cycle/nested-star", "cycle", "SELECT ?o WHERE { ex:CycC (skos:broader*)* ?o }", Col("o", Ex("CycC", "CycA", "CycB")));
        yield return H("cycle/nested-plus", "cycle", "SELECT ?o WHERE { ex:CycC (skos:broader+)+ ?o }", Col("o", Ex("CycA", "CycB")));
        yield return H("cycle/same-var-plus", "cycle", "SELECT ?s WHERE { ?s skos:broader+ ?s }", Col("s", Ex("CycA", "CycB", "Self")));
        yield return H("cycle/self-loop-plus", "cycle", "SELECT ?o WHERE { ex:Self skos:broader+ ?o }", Col("o", Ex("Self")));
        yield return H("cycle/self-loop-star", "cycle", "SELECT ?o WHERE { ex:Self skos:broader* ?o }", Col("o", Ex("Self")));
        yield return HA("cycle/ask-self-plus", "cycle", "ASK { ex:Self skos:broader+ ex:Self }", true);
        yield return HA("cycle/ask-ch0-plus-ch0", "cycle", "ASK { ex:Ch0 skos:broader+ ex:Ch0 }", false);

        // ---------------------------------------------------------- the chain, and the shape of finding TSD-90
        yield return H("chain/plus", "chain", "SELECT ?o WHERE { ex:Ch0 skos:broader+ ?o }", Col("o", Ex("Ch1", "Ch2", "Ch3", "Ch4", "Ch5", "Ch6")));
        yield return H("chain/two-step-plus", "chain", "SELECT ?o WHERE { ex:Ch0 (skos:broader/skos:broader)+ ?o }", Col("o", Ex("Ch2", "Ch4", "Ch6")));
        yield return H("chain/six-steps", "chain", "SELECT ?o WHERE { ex:Ch0 skos:broader/skos:broader/skos:broader/skos:broader/skos:broader/skos:broader ?o }", Col("o", Ex("Ch6")));
        yield return H("chain/seven-steps", "chain", "SELECT ?o WHERE { ex:Ch0 skos:broader/skos:broader/skos:broader/skos:broader/skos:broader/skos:broader/skos:broader ?o }", []);
        yield return H("chain/three-then-optional", "chain", "SELECT ?o WHERE { ex:Ch0 skos:broader/skos:broader/skos:broader? ?o }", Col("o", Ex("Ch2", "Ch3")));
        yield return H("chain/three-then-optional-values", "chain", "SELECT ?o WHERE { VALUES ?o { ex:Ch1 } ex:Ch0 skos:broader/skos:broader/skos:broader? ?o }", []);
        yield return H("chain/three-then-optional-filter", "chain", "SELECT ?o WHERE { ex:Ch0 skos:broader/skos:broader/skos:broader? ?o FILTER(?o = ex:Ch1) }", []);
        yield return H("chain/three-then-star-values", "chain", "SELECT ?o WHERE { VALUES ?o { ex:Ch1 } ex:Ch0 skos:broader/skos:broader/skos:broader* ?o }", []);
        yield return H("chain/three-then-star-filter", "chain", "SELECT ?o WHERE { ex:Ch0 skos:broader/skos:broader/skos:broader* ?o FILTER(?o = ex:Ch1) }", []);
        yield return H("chain/three-then-star-values-hit", "chain", "SELECT ?o WHERE { VALUES ?o { ex:Ch4 } ex:Ch0 skos:broader/skos:broader/skos:broader* ?o }", Col("o", Ex("Ch4")));
        yield return H("chain/guard-not-exists-concept", "chain", "SELECT ?s WHERE { VALUES ?s { ex:Ch1 ex:Ch2 } FILTER NOT EXISTS { ex:Ch0 skos:broader/skos:broader/skos:broader? ?s } }", Col("s", Ex("Ch1")));
        yield return H("chain/guard-minus-concept", "chain", "SELECT ?s WHERE { VALUES ?s { ex:Ch1 ex:Ch2 } MINUS { ex:Ch0 skos:broader/skos:broader/skos:broader? ?s } }", Col("s", Ex("Ch1")));

        // ---------------------------------------------------------- a sub-property, with no inference
        yield return H("subprop/star", "subproperty", "SELECT ?o WHERE { ex:Sub1 skos:broader* ?o }", Col("o", Ex("Sub1")), note: "the path does not follow ex:broaderPartitive, so only the zero-length step");
        yield return H("subprop/plus", "subproperty", "SELECT ?o WHERE { ex:Sub1 skos:broader+ ?o }", []);
        yield return HA("subprop/ask-plus", "subproperty", "ASK { ex:Sub1 skos:broader+ ex:Technology }", false);
        yield return H("subprop/direct-property", "subproperty", "SELECT ?o WHERE { ex:Sub1 skos:broader ?o }", []);
        yield return H("subprop/seq-through", "subproperty", "SELECT ?o WHERE { ex:Sub1 ex:broaderPartitive/skos:broader* ?o }", Col("o", Ex("Technology")));
        yield return H("subprop/alt-both", "subproperty", "SELECT ?o WHERE { ex:Sub1 (skos:broader|ex:broaderPartitive)* ?o }", Col("o", Ex("Sub1", "Technology")));
        yield return H("subprop/under-technology", "subproperty", "SELECT ?c WHERE { ?c skos:broader+ ex:Technology }", Col("c", Under), note: "Sub1 is not among them");
        yield return H("subprop/asset-type-star", "subproperty", "SELECT ?o WHERE { ex:a37 ex:type/skos:broader* ?o }", Col("o", Ex("Sub1")));

        // ---------------------------------------------------------- the deployment links
        yield return H("match/postgres", "match-links", "SELECT ?o WHERE { ex:DeployedPostgres (skos:broader|skos:broadMatch|skos:exactMatch)* ?o }", Col("o", Ex("DeployedPostgres", "Postgres", "RelationalDatabase", "Database", "Technology")));
        yield return H("match/kafka", "match-links", "SELECT ?o WHERE { ex:DeployedKafka (skos:broader|skos:broadMatch|skos:exactMatch)* ?o }", Col("o", Ex("DeployedKafka", "Messaging", "Technology")));
        yield return H("match/broader-alone", "match-links", "SELECT ?o WHERE { ex:DeployedPostgres skos:broader* ?o }", Col("o", Ex("DeployedPostgres")));
        yield return H("match/descendants-through-links", "match-links", "SELECT ?d WHERE { ?d (skos:broader|skos:broadMatch|skos:exactMatch)* ex:Database }",
            Col("d", Ex("Database", "RelationalDatabase", "GraphDatabase", "Postgres", "MySql", "Neo4j", "DeployedPostgres")));
        yield return H("match/assets-through-links", "match-links", "SELECT (COUNT(DISTINCT ?a) AS ?n) WHERE { ?a ex:type ?t . ?t (skos:broader|skos:broadMatch|skos:exactMatch)* ex:Database }", [Row(("n", "21"))]);
        yield return H("match/zero-length-unrelated", "match-links", "SELECT ?o WHERE { ex:Loner (skos:broader|skos:broadMatch|skos:exactMatch)* ?o }", Col("o", Ex("Loner")));

        // ---------------------------------------------------------- named graphs, FROM and FROM NAMED, on the split dataset
        var split = Data.Triples(true);
        var rows = new List<string>();
        foreach (var g in new[] { Data.GScheme, Data.GAssets })
        {
            var tr = split.Where(t => t.G == g).ToList();
            // the assets graph holds no skos:broader triple, so only the zero-length rows of its own nodes
            var rel0 = g == Data.GScheme ? Oracle.Forms[0].R(new Ctx(Data.Nodes(tr), tr)) : Data.Nodes(tr).ToDictionary(n => (s: n, o: n), n => 1);
            foreach (var kv in rel0) rows.Add(Row(("g", "<" + g + ">"), ("s", kv.Key.s), ("o", kv.Key.o)));
        }
        yield return H("graph/var-g-star-var-var", "graph", "SELECT ?g ?s ?o WHERE { GRAPH ?g { ?s skos:broader* ?o } }", rows, "SPLIT", note: "zero-length rows only for the nodes of each graph");
        yield return H("graph/iri-plus-const", "graph", "SELECT ?s WHERE { GRAPH <urn:g:scheme> { ?s skos:broader+ ex:Technology } }", Col("s", Under), "SPLIT");
        yield return H("graph/iri-assets-subject-const-star", "graph", "SELECT ?o WHERE { GRAPH <urn:g:assets> { ex:Postgres skos:broader* ?o } }", Col("o", Ex("Postgres")), "SPLIT");
        yield return H("graph/iri-assets-object-const-star", "graph", "SELECT ?s WHERE { GRAPH <urn:g:assets> { ?s skos:broader* ex:Neo4j } }", Col("s", Ex("Neo4j")), "SPLIT");
        yield return H("graph/iri-assets-plus", "graph", "SELECT ?s ?o WHERE { GRAPH <urn:g:assets> { ?s skos:broader+ ?o } }", [], "SPLIT");
        yield return H("graph/iri-assets-var-var-nodes", "graph", "SELECT ?s WHERE { GRAPH <urn:g:assets> { ?s skos:broader* ?s } }",
            Col("s", Data.Nodes(split.Where(t => t.G == Data.GAssets).ToList()).ToArray()), "SPLIT", note: "the nodes of the assets graph only");
        yield return H("graph/var-g-seq-across-graphs", "graph", "SELECT ?g ?o WHERE { GRAPH ?g { ex:a09 ex:type/skos:broader* ?o } }", [Row(("g", "<urn:g:assets>"), ("o", "ex:Postgres"))], "SPLIT");
        yield return H("graph/var-g-term-nowhere", "graph", "SELECT ?g ?o WHERE { GRAPH ?g { ex:Nowhere skos:broader* ?o } }",
            [Row(("g", "<urn:g:scheme>"), ("o", "ex:Nowhere")), Row(("g", "<urn:g:assets>"), ("o", "ex:Nowhere"))], "SPLIT");
        yield return H("graph/default-only-decoy", "graph", "SELECT ?s WHERE { ?s skos:broader* ex:Technology }", Col("s", Ex("Technology", "Decoy")), "SPLIT");
        yield return H("graph/default-var-var", "graph", "SELECT ?s ?o WHERE { ?s skos:broader* ?o }",
            [Row(("s", "ex:Decoy"), ("o", "ex:Decoy")), Row(("s", "ex:Technology"), ("o", "ex:Technology")), Row(("s", "ex:Decoy"), ("o", "ex:Technology"))], "SPLIT");
        yield return H("graph/from-scheme", "graph", "SELECT ?s FROM <urn:g:scheme> WHERE { ?s skos:broader+ ex:Technology }", Col("s", Under), "SPLIT");
        yield return H("graph/from-named", "graph", "SELECT ?g ?o FROM NAMED <urn:g:scheme> WHERE { GRAPH ?g { ex:Postgres skos:broader+ ?o } }",
            [Row(("g", "<urn:g:scheme>"), ("o", "ex:RelationalDatabase")), Row(("g", "<urn:g:scheme>"), ("o", "ex:Database")), Row(("g", "<urn:g:scheme>"), ("o", "ex:Technology"))], "SPLIT");
        yield return H("graph/from-named-assets-only", "graph", "SELECT ?g ?o FROM NAMED <urn:g:assets> WHERE { GRAPH ?g { ex:Postgres skos:broader+ ?o } }", [], "SPLIT");
        yield return H("graph/union-default-plus", "graph", "SELECT ?s WHERE { ?s skos:broader+ ex:Technology }", Col("s", Under.Append("ex:Decoy").ToArray()), "SPLITU");
        yield return H("graph/union-default-seq", "graph", "SELECT ?o WHERE { ex:a09 ex:type/skos:broader* ?o }", Col("o", Ex("Postgres", "RelationalDatabase", "Database", "Technology")), "SPLITU");
        yield return H("graph/split-default-seq-empty", "graph", "SELECT ?o WHERE { ex:a09 ex:type/skos:broader* ?o }", [], "SPLIT");
        yield return HU("graph/update-from-graph", "graph", "INSERT { ?s ex:out ex:Database } WHERE { GRAPH <urn:g:scheme> { ?s skos:broader+ ex:Database } }",
            Ex("RelationalDatabase", "GraphDatabase", "Postgres", "MySql", "Neo4j").Select(x => x + ">ex:Database"), "SPLIT");
        yield return HU("graph/update-seq-from-flat", "graph", "INSERT { ?a ex:out ex:Database } WHERE { ?a ex:type/skos:broader* ex:Database }", Assets(2, 21).Select(a => a + ">ex:Database"));

        // ---------------------------------------------------------- the three-valued classification of the 50 assets
        var cls = new List<string>();
        for (int i = 1; i <= 50; i++)
            cls.Add(Row(("a", Data.Asset(i)), ("class", i is >= 2 and <= 21 ? "\"matching\"" : i is 1 or (>= 22 and <= 39) ? "\"not-matching\"" : "\"undetermined\"")));
        yield return H("three/if-exists", "three-valued",
            "SELECT ?a ?class WHERE { ?a a ex:Asset OPTIONAL { ?a ex:type ?t } " +
            "BIND(IF(!BOUND(?t), \"undetermined\", IF(EXISTS { ?t skos:broader* ex:Database }, \"matching\", IF(EXISTS { ?t skos:inScheme ex:Scheme }, \"not-matching\", \"undetermined\"))) AS ?class) }", cls);
        yield return H("three/optional-bound", "three-valued",
            "SELECT ?a ?class WHERE { ?a a ex:Asset " +
            "OPTIONAL { ?a ex:type ?t1 . ?t1 skos:broader* ex:Database . BIND(true AS ?under) } " +
            "OPTIONAL { ?a ex:type ?t2 . ?t2 skos:inScheme ex:Scheme . BIND(true AS ?known) } " +
            "BIND(IF(BOUND(?under), \"matching\", IF(BOUND(?known), \"not-matching\", \"undetermined\")) AS ?class) }", cls);
        yield return H("three/union-exists-not-exists", "three-valued",
            "SELECT ?a ?class WHERE { " +
            "{ ?a ex:type ?t . FILTER EXISTS { ?t skos:broader* ex:Database } BIND(\"matching\" AS ?class) } UNION " +
            "{ ?a ex:type ?t . FILTER NOT EXISTS { ?t skos:broader* ex:Database } FILTER EXISTS { ?t skos:inScheme ex:Scheme } BIND(\"not-matching\" AS ?class) } UNION " +
            "{ ?a a ex:Asset . FILTER NOT EXISTS { ?a ex:type ?t2 . ?t2 skos:inScheme ex:Scheme } BIND(\"undetermined\" AS ?class) } }", cls);
        yield return H("three/minus", "three-valued",
            "SELECT ?a WHERE { ?a a ex:Asset MINUS { ?a ex:type ?t . ?t skos:broader* ex:Database } MINUS { ?a ex:type ?t2 . ?t2 skos:inScheme ex:Scheme } }",
            Col("a", Assets(40, 50)), note: "undetermined alone");
    }
}
