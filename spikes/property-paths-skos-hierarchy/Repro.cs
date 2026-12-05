// SPDX-License-Identifier: MPL-2.0
using static Engine;

/// <summary>Minimal reproductions of each defect the cases showed, each with the rewrites tried against it.</summary>
static class Repro
{
    sealed record Q(string Id, string Sparql, string[] Rows, string Note = null, char Kind = 'S', bool Ask = false);
    sealed record D(string Id, string Title, string Spec, string Data, Q[] Queries);

    static string[] R(params string[] r) => r;
    static string[] Col(string v, params string[] xs) => xs.Select(x => Row((v, x))).ToArray();

    const string Chain = "ex:n0 skos:broader ex:n1 . ex:n1 skos:broader ex:n2 . ex:n2 skos:broader ex:n3 . ex:n3 skos:broader ex:n4 .";

    static readonly D[] Defects =
    [
        new("D1", "`+` does not return the start node when a cycle or a self-loop leads back to it",
            "SPARQL 1.1 section 18.4, evaluation of OneOrMorePath: the nodes are those of ALP applied to each node one step away, so the start node is in the result when a path of one or more steps returns to it.",
            "ex:a skos:broader ex:b . ex:b skos:broader ex:a . ex:s skos:broader ex:s .",
            [
                new("D1.1", "SELECT ?o WHERE { ex:a skos:broader+ ?o }", Col("o", "ex:a", "ex:b")),
                new("D1.2", "SELECT ?o WHERE { ex:s skos:broader+ ?o }", Col("o", "ex:s")),
                new("D1.3", "ASK { ex:s skos:broader+ ex:s }", null, Kind: 'A', Ask: true),
                new("D1.4", "SELECT ?s WHERE { ?s skos:broader+ ?s }", Col("s", "ex:a", "ex:b", "ex:s")),
                new("D1.5", "SELECT ?o WHERE { ex:a (skos:broader/skos:broader)+ ?o }", Col("o", "ex:a"), "a step of two"),
                new("D1.R1", "SELECT DISTINCT ?o WHERE { ex:a skos:broader/skos:broader* ?o }", Col("o", "ex:a", "ex:b"), "rewrite: one step then `*`, with DISTINCT"),
                new("D1.R2", "SELECT DISTINCT ?o WHERE { ex:s skos:broader/skos:broader* ?o }", Col("o", "ex:s"), "rewrite"),
                new("D1.R3", "SELECT DISTINCT ?s WHERE { ?s skos:broader/skos:broader* ?s }", Col("s", "ex:a", "ex:b", "ex:s"), "rewrite"),
                new("D1.R4", "ASK { ex:s skos:broader/skos:broader* ex:s }", null, "rewrite", 'A', true),
            ]),
        new("D2", "a negated property set ignores a constant start or end",
            "SPARQL 1.1 section 18.4, evaluation of NegatedPropertySet: x and y are the terms or the variables as written, so a constant restricts the triples.",
            "ex:a ex:p ex:b . ex:c ex:p ex:d . ex:a ex:q ex:e . ex:z ex:r ex:a . ex:z2 ex:r ex:a .",
            [
                new("D2.1", "SELECT ?o WHERE { ex:a !(ex:q) ?o }", Col("o", "ex:b")),
                new("D2.2", "SELECT ?s WHERE { ?s !(ex:q) ex:d }", Col("s", "ex:c")),
                new("D2.3", "ASK { ex:a !(ex:q) ex:d }", null, Kind: 'A', Ask: false),
                new("D2.4", "SELECT ?s ?o WHERE { ?s ex:p ?x . ?s !(ex:q) ?o }", R(Row(("o", "ex:b"), ("s", "ex:a")), Row(("o", "ex:d"), ("s", "ex:c"))), "start bound by an earlier pattern, which happens to agree here"),
                new("D2.5", "SELECT ?x ?o WHERE { ?x ex:r ?s . ?s !(ex:q) ?o }", R(Row(("o", "ex:b"), ("x", "ex:z")), Row(("o", "ex:b"), ("x", "ex:z2"))), "two left rows with the same start"),
                new("D2.6", "SELECT ?x ?o WHERE { ?s !(ex:q) ?o . ?x ex:r ?s }", R(Row(("o", "ex:b"), ("x", "ex:z")), Row(("o", "ex:b"), ("x", "ex:z2"))), "the path first"),
                new("D2.7", "SELECT ?x ?o WHERE { ?x ex:r ?s . ?s ex:p ?o }", R(Row(("o", "ex:b"), ("x", "ex:z")), Row(("o", "ex:b"), ("x", "ex:z2"))), "control with a plain predicate"),
                new("D2.R1", "SELECT ?o WHERE { ?s !(ex:q) ?o . FILTER(?s = ex:a) }", Col("o", "ex:b"), "rewrite: filter after the path"),
                new("D2.R2", "SELECT ?o WHERE { VALUES ?s { ex:a } ?s !(ex:q) ?o }", Col("o", "ex:b"), "rewrite: VALUES"),
                new("D2.R3", "SELECT ?o WHERE { ex:a ?p ?o . FILTER(?p != ex:q) }", Col("o", "ex:b"), "rewrite: a variable predicate and a filter"),
            ]),
        new("D3", "a start bound by VALUES to a term that is not in the graph gets a zero-length row",
            "SPARQL 1.1 section 18.4, evaluation of ZeroOrMorePath and ZeroOrOnePath with both ends variables: the pairs are over nodes(G). Section 18.5 and 10.2: VALUES is joined with the pattern, so a term outside nodes(G) has no partner. A constant written in the pattern is another case, where the term is its own zero-length match even outside the graph.",
            "ex:a ex:p ex:b .",
            [
                new("D3.1", "SELECT ?s ?o WHERE { VALUES ?s { ex:z } ?s ex:p* ?o }", R()),
                new("D3.2", "SELECT ?s ?o WHERE { VALUES ?s { ex:z } ?s ex:p? ?o }", R()),
                new("D3.3", "SELECT ?o WHERE { ex:z ex:p* ?o }", Col("o", "ex:z"), "a constant in the pattern, which the specification does match"),
                new("D3.R1", "SELECT ?s ?o WHERE { { SELECT ?s ?o WHERE { ?s ex:p* ?o } } VALUES ?s { ex:z } }", R(), "rewrite: the path in a sub-select, joined with VALUES"),
                new("D3.R2", "SELECT ?s ?o WHERE { ?s ex:p* ?o . FILTER(?s IN (ex:z)) }", R(), "rewrite: a filter after the path"),
            ]),
        new("D4", "`COUNT(*)` counts no solution whose variables are all unbound",
            "SPARQL 1.1 section 18.5, Count(*) over a multiset that holds one empty solution is 1. Not specific to property paths.",
            "ex:a ex:p ex:b .",
            [
                new("D4.1", "SELECT (COUNT(*) AS ?n) WHERE { ex:a ex:p ex:b }", Col("n", "1")),
                new("D4.2", "SELECT (COUNT(*) AS ?n) WHERE { ex:a ex:p+ ex:b }", Col("n", "1")),
                new("D4.R1", "SELECT (COUNT(*) AS ?n) WHERE { ex:a ex:p+ ex:b . VALUES ?one { 1 } }", Col("n", "1"), "rewrite: a variable in the group"),
                new("D4.R2", "SELECT * WHERE { ex:a ex:p+ ex:b }", R(""), "rewrite: SELECT *, which gives one row with no binding"),
            ]),
        new("D5", "`?` and `|` give wrong multiplicities when the start is bound by an earlier pattern",
            "SPARQL 1.1 section 18.4. ZeroOrOnePath is a set, so the self-loop gives one pair. Alternative is a UNION, so a pair found by both branches is found twice, and a join does not change that.",
            "ex:a ex:type ex:s . ex:s skos:broader ex:s . ex:b ex:type ex:d . ex:d skos:broader ex:t . ex:t skos:narrower ex:d .",
            [
                new("D5.1", "SELECT ?a ?x WHERE { ?a ex:type ?t . ?t skos:broader? ?x }", R(Row(("a", "ex:a"), ("x", "ex:s")), Row(("a", "ex:b"), ("x", "ex:d")), Row(("a", "ex:b"), ("x", "ex:t")))),
                new("D5.2", "SELECT ?a ?x WHERE { ?a ex:type ?t . ?t (skos:broader|^skos:narrower) ?x }", R(Row(("a", "ex:a"), ("x", "ex:s")), Row(("a", "ex:b"), ("x", "ex:t")), Row(("a", "ex:b"), ("x", "ex:t")))),
                new("D5.R1", "SELECT ?a ?x WHERE { { SELECT ?t ?x WHERE { ?t (skos:broader|^skos:narrower) ?x } } ?a ex:type ?t }", R(Row(("a", "ex:a"), ("x", "ex:s")), Row(("a", "ex:b"), ("x", "ex:t")), Row(("a", "ex:b"), ("x", "ex:t"))), "rewrite: the path in a sub-select"),
                new("D5.R2", "SELECT ?a ?x WHERE { ?a ex:type ?t . { ?t skos:broader ?x } UNION { ?x skos:narrower ?t } }", R(Row(("a", "ex:a"), ("x", "ex:s")), Row(("a", "ex:b"), ("x", "ex:t")), Row(("a", "ex:b"), ("x", "ex:t"))), "rewrite: an explicit UNION"),
                new("D5.R3", "SELECT ?a ?x WHERE { { SELECT ?t ?x WHERE { ?t skos:broader? ?x } } ?a ex:type ?t }", R(Row(("a", "ex:a"), ("x", "ex:s")), Row(("a", "ex:b"), ("x", "ex:d")), Row(("a", "ex:b"), ("x", "ex:t"))), "rewrite: the path in a sub-select"),
            ]),
        new("D6", "a sequence of three steps or more that ends in `?` or `*` matches nodes it should not, and more than once, when the end is bound (TSD-90)",
            "SPARQL 1.1 section 18.4, evaluation of a sequence path and of ZeroOrOnePath. n0 reaches n2 and n3 by `b/b/b?`, never n1, and a node is reached once.",
            Chain,
            [
                new("D6.1", "SELECT ?o WHERE { VALUES ?o { ex:n1 } ex:n0 skos:broader/skos:broader/skos:broader? ?o }", R()),
                new("D6.2", "SELECT ?o WHERE { VALUES ?o { ex:n3 } ex:n0 skos:broader/skos:broader/skos:broader? ?o }", Col("o", "ex:n3")),
                new("D6.3", "SELECT ?o WHERE { VALUES ?o { ex:n1 } ex:n0 skos:broader/skos:broader/skos:broader* ?o }", R()),
                new("D6.4", "SELECT ?o WHERE { VALUES ?o { ex:n4 } ex:n0 skos:broader/skos:broader/skos:broader* ?o }", Col("o", "ex:n4")),
                new("D6.5", "SELECT ?o WHERE { ex:n0 skos:broader/skos:broader/skos:broader? ?o . FILTER(?o = ex:n1) }", R(), "a filter, which the algebra optimiser moves into the pattern"),
                new("D6.6", "SELECT ?o WHERE { VALUES ?o { ex:n1 } ex:n0 skos:broader/skos:broader ?m . ?m skos:broader? ?o }", R(), "splitting the path at the optional step does not avoid it"),
                new("D6.R1", "SELECT ?o WHERE { { SELECT ?o WHERE { ex:n0 skos:broader/skos:broader/skos:broader? ?o } } VALUES ?o { ex:n1 } }", R(), "rewrite: the path in a sub-select, joined with VALUES"),
                new("D6.R2", "SELECT ?o WHERE { { SELECT ?o WHERE { ex:n0 skos:broader/skos:broader/skos:broader* ?o } } VALUES ?o { ex:n4 } }", Col("o", "ex:n4"), "rewrite: the path in a sub-select"),
                new("D6.R3", "SELECT ?o WHERE { ex:n0 skos:broader/skos:broader ?m . ?m skos:broader* ?o . VALUES ?o { ex:n4 } }", Col("o", "ex:n4"), "rewrite: split the path at the star"),
                new("D6.7", "SELECT ?s WHERE { VALUES ?s { ex:n1 ex:n2 } FILTER NOT EXISTS { ex:n0 skos:broader/skos:broader/skos:broader? ?s } }", Col("s", "ex:n1"), "the guard of TSD-90, as FILTER NOT EXISTS, which stays wrong"),
                new("D6.R4", "SELECT ?s WHERE { VALUES ?s { ex:n1 ex:n2 } MINUS { ex:n0 skos:broader/skos:broader/skos:broader? ?s } }", Col("s", "ex:n1"), "rewrite: MINUS"),
            ]),
        new("D7", "a sub-select that holds a path multiplies its rows when the algebra optimiser is off",
            "SPARQL 1.1 section 18.5, Project and Join. The sub-select returns the types at or under c, and the join keeps each asset once for its type.",
            "ex:x1 ex:type ex:c . ex:x2 ex:type ex:c . ex:y ex:type ex:o . ex:c skos:broader ex:top . ex:o skos:broader ex:other .",
            [
                new("D7.1", "SELECT ?a WHERE { ?a ex:type ?t . { SELECT ?t WHERE { ?t skos:broader* ex:c } } }", Col("a", "ex:x1", "ex:x2")),
                new("D7.2", "SELECT ?a WHERE { ?a ex:type ?t . { SELECT ?t WHERE { ?t skos:broader+ ex:top } } }", Col("a", "ex:x1", "ex:x2")),
                new("D7.3", "SELECT ?a WHERE { ?a ex:type ?t . { SELECT ?t WHERE { ?t skos:broader ex:top } } }", Col("a", "ex:x1", "ex:x2"), "a plain triple pattern in the sub-select, which is not affected"),
                new("D7.R1", "SELECT ?a WHERE { { SELECT ?t WHERE { ?t skos:broader* ex:c } } ?a ex:type ?t }", Col("a", "ex:x1", "ex:x2"), "rewrite: the sub-select first"),
                new("D7.R2", "SELECT ?a WHERE { ?a ex:type ?t . FILTER EXISTS { ?t skos:broader* ex:c } }", Col("a", "ex:x1", "ex:x2"), "rewrite: FILTER EXISTS"),
                new("D7.R3", "SELECT ?a WHERE { ?a ex:type ?t . ?t skos:broader* ex:c }", Col("a", "ex:x1", "ex:x2"), "rewrite: no sub-select"),
            ]),
        new("D8", "a BIND of IF over BOUND after an OPTIONAL is unbound when the parser's optimisation is off",
            "SPARQL 1.1 section 18.5, Extend. Not specific to property paths.",
            "ex:x a ex:Asset . ex:x ex:type ex:c . ex:y a ex:Asset .",
            [
                new("D8.1", "SELECT ?a ?c WHERE { ?a a ex:Asset . OPTIONAL { ?a ex:type ?t } BIND(IF(BOUND(?t), \"typed\", \"untyped\") AS ?c) }", R(Row(("a", "ex:x"), ("c", "\"typed\"")), Row(("a", "ex:y"), ("c", "\"untyped\"")))),
                new("D8.2", "SELECT ?a ?c WHERE { ?a a ex:Asset . OPTIONAL { ?a ex:type ?t } . BIND(IF(BOUND(?t), \"typed\", \"untyped\") AS ?c) }", R(Row(("a", "ex:x"), ("c", "\"typed\"")), Row(("a", "ex:y"), ("c", "\"untyped\""))), "a full stop after the OPTIONAL"),
                new("D8.3", "SELECT ?a ?c WHERE { { ?a a ex:Asset . OPTIONAL { ?a ex:type ?t } } BIND(IF(BOUND(?t), \"typed\", \"untyped\") AS ?c) }", R(Row(("a", "ex:x"), ("c", "\"typed\"")), Row(("a", "ex:y"), ("c", "\"untyped\""))), "rewrite: the OPTIONAL in a group of its own"),
                new("D8.4", "SELECT ?a ?c WHERE { ?a a ex:Asset . OPTIONAL { ?a ex:type ?t } } ", R(Row(("a", "ex:x")), Row(("a", "ex:y"))), "control, project ?a alone, no BIND"),
            ]),
    ];

    static string Show(Outcome o, bool ordered) => o.Err != null ? "ERROR " + o.Err : o.Ask != null ? o.Ask.ToString().ToLower() : o.Rows != null ? "[" + string.Join(" | ", o.Rows.Select(r => r == "" ? "(empty row)" : r)) + "]" : "?";

    public static void Run(Action<string> P)
    {
        P("== minimal reproductions ==");
        P("Each runs in the default mode and with both optimisations off. A query named R is a rewrite we tried against the defect above it.");
        foreach (var d in Defects)
        {
            P("");
            P($"-- {d.Id}: {d.Title}");
            P("   spec: " + d.Spec);
            P("   data: " + d.Data);
            foreach (var q in d.Queries)
            {
                var want = new Outcome { Rows = q.Rows?.ToList(), Ask = q.Kind == 'A' ? q.Ask : null };
                string wk = want.Key(false);
                var o = Modes.Select(m => Exec(q.Kind, q.Sparql, d.Data == "FLAT" ? "FLAT" : "TRIG:" + d.Data, m)).ToArray();
                bool all = o.All(x => x.Key(false) == wk);
                P($"   {(all ? "PASS" : "FAIL")} {q.Id}{(q.Note != null ? " (" + q.Note + ")" : "")}  {q.Sparql}");
                if (!all)
                {
                    P($"        expected {Show(want, false)}");
                    if (o.All(x => x.Key(false) == o[0].Key(false))) P($"        all four modes {Show(o[0], false)}");
                    else for (int i = 0; i < Modes.Length; i++) P($"        {Modes[i].Name,-15} {(o[i].Key(false) == wk ? "same" : Show(o[i], false))}");
                }
            }
        }
        PrintRepro(P);
    }

    static void PrintRepro(Action<string> P)
    {
        P("");
        P("-- D9: the engine's own text for a grouped path reads back as another path");
        P("   spec: SPARQL 1.1 section 19.8, grammar rules Path, PathSequence, PathEltOrInverse and PathPrimary. A group in parentheses keeps its modifier and its inverse.");
        string data = Chain + " ex:n0 ex:r ex:y .";
        P("   data: " + data);
        foreach (var (path, start, note) in new[]
        {
            ("(skos:broader/skos:broader)*", "ex:n0", "modifier on a group"),
            ("(skos:broader/skos:broader)+", "ex:n0", "modifier on a group"),
            ("^(skos:broader/skos:broader)", "ex:n2", "inverse of a group"),
            ("(skos:broader*)*", "ex:n0", "modifier on a modified step"),
            ("!(skos:broader|^ex:r)", "ex:n0", "negated set with an inverse"),
        })
        {
            string text = Data.SparqlPrefixes + $"SELECT ?o WHERE {{ {start} {path} ?o }}";
            var orig = Exec('S', text, "TRIG:" + data, Modes[0], raw: true);
            string printed = orig.Printed;
            var back = printed == null ? null : Exec('S', printed, "TRIG:" + data, Modes[0], raw: true);
            string pp = printed == null ? "-" : System.Text.RegularExpressions.Regex.Match(printed, @"WHERE\s*\{\s*(.*?)\s*\.?\s*\}", System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
            bool same = back != null && back.Key(false) == orig.Key(false);
            P($"   {(same ? "PASS" : "FAIL")} {path} ({note}), ToString gives `{System.Text.RegularExpressions.Regex.Replace(pp, @"\s+", " ")}`");
            if (!same) { P($"        as written {Show(orig, false)}"); P($"        read back  {(back == null ? "-" : Show(back, false))}"); }
        }
    }
}
