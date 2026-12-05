// SPDX-License-Identifier: MPL-2.0
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;

/// <summary>A dataset that counts the calls the engine makes to it, to show that the engine asks the same questions the graph API answers.</summary>
sealed class CountingDataset(ISparqlDataset inner) : WrapperDataset(inner)
{
    public readonly SortedDictionary<string, int> Calls = new();
    void C(string k) { Calls[k] = Calls.GetValueOrDefault(k) + 1; }
    public override bool ContainsTriple(Triple t) { C("ContainsTriple"); return base.ContainsTriple(t); }
    public override IEnumerable<Triple> Triples { get { C("Triples (full scan)"); return base.Triples; } }
    public override IEnumerable<Triple> GetTriplesWithSubject(INode s) { C("WithSubject"); return base.GetTriplesWithSubject(s); }
    public override IEnumerable<Triple> GetTriplesWithPredicate(INode p) { C("WithPredicate"); return base.GetTriplesWithPredicate(p); }
    public override IEnumerable<Triple> GetTriplesWithObject(INode o) { C("WithObject"); return base.GetTriplesWithObject(o); }
    public override IEnumerable<Triple> GetTriplesWithSubjectPredicate(INode s, INode p) { C("WithSubjectPredicate"); return base.GetTriplesWithSubjectPredicate(s, p); }
    public override IEnumerable<Triple> GetTriplesWithSubjectObject(INode s, INode o) { C("WithSubjectObject"); return base.GetTriplesWithSubjectObject(s, o); }
    public override IEnumerable<Triple> GetTriplesWithPredicateObject(INode p, INode o) { C("WithPredicateObject"); return base.GetTriplesWithPredicateObject(p, o); }
}

static class Calls
{
    public static void Run()
    {
        Rep.P("\n== which dataset methods the engine calls");
        Rep.P("Each query runs on a wrapper that counts the calls made to the dataset. The same methods are the ones IGraph, TripleStore and ISparqlDataset offer to our code.");
        var store = K.StoreFromTrig(Data.ToTrig(Data.Triples(false)));
        var queries = new[]
        {
            "SELECT ?a WHERE { ?a ex:type/skos:broader* ex:Technology }",
            "SELECT ?o WHERE { ex:Postgres skos:broader+ ?o }",
            "SELECT ?o WHERE { ex:Technology ^skos:broader+ ?o }",
            "SELECT ?a ?p WHERE { ?a ex:type ?t . ?t skos:broader ?p }",
            "SELECT ?s WHERE { ?s skos:broader ex:Technology }",
            "SELECT ?p ?o WHERE { ex:Postgres ?p ?o }",
            "SELECT ?s ?o WHERE { ?s skos:broader ?o }",
            "SELECT * WHERE { ?s ?p ?o }",
            "ASK { ex:Postgres skos:broader ex:RelationalDatabase }",
        };
        foreach (var text in queries)
        {
            var ds = new CountingDataset(new InMemoryDataset(store, false));
            var q = new SparqlQueryParser().ParseFromString(Data.SparqlPrefixes + text);
            new LeviathanQueryProcessor(ds).ProcessQuery(q);
            Rep.P($"{text}\n    -> {string.Join(", ", ds.Calls.Select(kv => $"{kv.Key} x{kv.Value}"))}");
        }
    }
}
