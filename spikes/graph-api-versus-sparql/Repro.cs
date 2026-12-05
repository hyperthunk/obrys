// SPDX-License-Identifier: MPL-2.0
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;

/// <summary>The minimal reproduction of what the SPARQL side did differently from the oracle, run in the four modes of the property path spike.</summary>
static class Repro
{
    sealed record Mode(string Name, bool ParseOpt, bool AlgOpt);
    static readonly Mode[] Modes = [new("default", true, true), new("no-query-opt", false, true), new("no-algebra-opt", true, false), new("both-off", false, false)];

    static string Run(InMemoryDataset ds, string text, Mode m)
    {
        try
        {
            var q = new SparqlQueryParser { QueryOptimisation = m.ParseOpt }.ParseFromString(Data.SparqlPrefixes + text);
            var rs = (SparqlResultSet)new LeviathanQueryProcessor(ds, o => o.AlgebraOptimisation = m.AlgOpt).ProcessQuery(q);
            if (q.QueryType == SparqlQueryType.Ask) return rs.Result ? "true" : "false";
            var rows = rs.Results.Select(r => string.Join(",", q.Variables.Where(v => v.IsResultVariable).Select(v => r.HasBoundValue(v.Name) ? K.F(r[v.Name]) : "<unbound>")));
            var l = rows.OrderBy(x => x, StringComparer.Ordinal).ToList();
            return l.Count == 0 ? "no row" : string.Join(" ", l.Select(x => "(" + x + ")"));
        }
        catch (Exception e) { return "ERR " + e.GetType().Name; }
    }

    public static void Run()
    {
        Rep.P("\n== reproduction of the inverse one-or-more path with a constant start and no match");
        var store = K.StoreFromTrig(Data.TrigPrefixes + "ex:a skos:broader ex:b .\nex:b skos:broader ex:c .\n");
        var ds = new InMemoryDataset(store, false);
        var cases = new (string text, string expected)[]
        {
            ("SELECT ?o WHERE { ex:a ^skos:broader+ ?o }", "no row"),
            ("SELECT ?o WHERE { ex:b ^skos:broader+ ?o }", "(ex:a)"),
            ("SELECT ?o WHERE { ex:c ^skos:broader+ ?o }", "(ex:a) (ex:b)"),
            ("SELECT ?o WHERE { ex:a ^skos:broader/^skos:broader* ?o }", "no row"),
            ("SELECT ?o WHERE { ?o skos:broader+ ex:a }", "no row"),
            ("SELECT ?o WHERE { ex:a ^skos:broader* ?o }", "(ex:a)"),
            ("SELECT ?o WHERE { ex:a ^skos:broader? ?o }", "(ex:a)"),
            ("SELECT ?s ?o WHERE { ?s ^skos:broader+ ?o }", "(ex:b,ex:a) (ex:c,ex:a) (ex:c,ex:b)"),
            ("ASK { ex:a ^skos:broader+ ex:b }", "false"),
            ("SELECT ?o WHERE { ex:a skos:broader+ ?o }", "(ex:b) (ex:c)"),
            ("SELECT ?o WHERE { ex:c skos:broader+ ?o }", "no row"),
            ("SELECT ?o WHERE { ex:a ^skos:narrower+ ?o }", "no row"),
            ("SELECT (COUNT(*) AS ?n) WHERE { ?o skos:broader+ ex:a }", "(\"0\"^^xsd:integer)"),
            ("SELECT (COUNT(?o) AS ?n) WHERE { ?o skos:broader+ ex:a }", "(\"0\"^^xsd:integer)"),
            ("ASK { FILTER NOT EXISTS { ?o skos:broader+ ex:a } }", "true"),
            ("ASK { FILTER EXISTS { ?o skos:broader+ ex:a } }", "false"),
            ("ASK { FILTER NOT EXISTS { ex:a ^skos:broader+ ?o } }", "true"),
            ("ASK { FILTER NOT EXISTS { ?o skos:broader+ ex:b } }", "false"),
            ("ASK { FILTER NOT EXISTS { ?o skos:broader/skos:broader* ex:a } }", "true"),
            ("ASK { FILTER NOT EXISTS { ex:a ^skos:broader/^skos:broader* ?o } }", "true"),
            ("SELECT ?x WHERE { VALUES ?x { ex:a ex:b ex:c } FILTER NOT EXISTS { ?o skos:broader+ ?x } }", "(ex:a)"),
            ("SELECT ?x WHERE { VALUES ?x { ex:a ex:b ex:c } FILTER NOT EXISTS { ?o skos:broader+ ?x . FILTER(BOUND(?o)) } }", "(ex:a)"),
        };
        foreach (var (text, expected) in cases)
        {
            var results = Modes.Select(m => (m, r: Run(ds, text, m))).ToList();
            bool same = results.All(x => x.r == results[0].r);
            Rep.P($"{text}\n    expected {expected}   " + (same ? $"engine, all four modes: {results[0].r}" : string.Join("   ", results.Select(x => $"{x.m.Name}: {x.r}"))) +
                $"   {(results[0].r == expected && same ? "PASS" : "FAIL")}");
        }
    }
}
