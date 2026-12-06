// SPDX-License-Identifier: MPL-2.0
using Microsoft.FSharp.Collections;
using Obrys.Eligibility;
using VDS.RDF;
using VDS.RDF.Nodes;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Update;
using ETerm = Obrys.Eligibility.Term;

/// <summary>
/// The dataset under the lock, in the shape <c>SparqlEngine</c> gives it. A <see cref="TripleStore"/> wrapped by an <see cref="InMemoryDataset"/> with no union default graph. A read is a SPARQL query through the engine's query processor or a lookup of the graph indexes, under the read lock. A write is a SPARQL update through the engine's update processor with its flush, or a merge of a graph through <c>TripleStore.Add(graph, true)</c> with the flush, under the write lock.
/// Readers see only the graphs the control graph lists as live, which is what lets stage then publish make an import live with one triple. The store's own readers read the union of every graph, so this is part of the copy and not of the store.
/// </summary>
sealed class World
{
    public const string Ns = Model.Ns;
    public static readonly UriNode Control = U(Model.Ex + "graph/control"), Import = U(Model.Ex + "graph/import"), DatasetNode = U(Model.Ex + "dataset"),
        Live = U(Ns + "live"), VocabularyVersion = U(Ns + "vocabularyVersion"), Vocabulary = U(Model.Ex + "graph/vocabulary"),
        Status = U(Ns + "status"), ClassifiedAs = U(Ns + "classifiedAs"), Site = U(Ns + "site"), Label = U(Ns + "label");

    public static UriNode U(string iri) => new(new Uri(iri));
    static string Strip(string t) => t[1..^1];

    public readonly Model M;
    public readonly TripleStore Store = new();
    public readonly InMemoryDataset Engine;
    public readonly Gate Gate = new();
    public readonly Eligible Elig;
    public readonly long[] BaseBySite;

    World(Model m, Eligible elig)
    {
        M = m;
        Elig = elig;
        Engine = new InMemoryDataset(Store, false);
        BaseBySite = new long[Model.Sites];
    }

    /// <summary>Loads the model, the condition and the control graph, which lists every graph as live and holds the vocabulary's version, 0.</summary>
    public static World Load(Model m)
    {
        var w = new World(m, Eligible.ForModel(m));
        var cache = new NodeCache();
        var graphs = new Dictionary<string, IGraph>();
        IGraph G(string name)
        {
            if (!graphs.TryGetValue(name, out var g)) { g = new Graph(U(Strip(name))); graphs[name] = g; }
            return g;
        }
        foreach (var q in m.Quads()) G(q.G).Assert(Terms.T(q, cache));
        for (long i = 0; i < m.Assets; i++) w.BaseBySite[(int)(m.H(i, 15) % Model.Sites)]++;
        var vocabulary = G(Model.GVocabulary);
        foreach (var t in w.Elig.ConditionTriples()) vocabulary.Assert(t);
        var control = new Graph(Control);
        foreach (var g in graphs.Values) control.Assert(new Triple(DatasetNode, Live, g.Name));
        control.Assert(new Triple(DatasetNode, VocabularyVersion, new LongNode(0)));
        foreach (var g in graphs.Values) w.Store.Add(g);
        w.Store.Add(control);
        return w;
    }

    /// <summary>A scheme of members alone, for the plan step, in the vocabulary graph with the condition, and the control graph.</summary>
    public static World ForScheme(int members)
    {
        var scheme = Model.Ex + "scheme/members";
        var w = new World(null, Eligible.ForScheme(members, scheme));
        var vocabulary = new Graph(Vocabulary);
        INode S = U(scheme), InScheme = U(Model.Skos + "inScheme"), Broader = U(Model.Skos + "broader"), Type = U(Model.Rdf + "type"), Concept = U(Model.Skos + "Concept");
        for (var k = 0; k < members; k++)
        {
            var c = U(Model.Ex + "concept/" + k);
            vocabulary.Assert(new Triple(c, Type, Concept));
            vocabulary.Assert(new Triple(c, InScheme, S));
            if (k > 0) vocabulary.Assert(new Triple(c, Broader, U(Model.Ex + "concept/" + ((k - 1) / 6))));
        }
        foreach (var t in w.Elig.ConditionTriples()) vocabulary.Assert(t);
        var notes = new Graph(Notes);
        var control = new Graph(Control);
        control.Assert(new Triple(DatasetNode, Live, Vocabulary));
        control.Assert(new Triple(DatasetNode, Live, Notes));
        control.Assert(new Triple(DatasetNode, VocabularyVersion, new LongNode(0)));
        w.Store.Add(vocabulary); w.Store.Add(notes); w.Store.Add(control);
        return w;
    }

    public static readonly UriNode Notes = U(Model.Ex + "graph/notes");

    /// <summary>A member's broader link, a lookup of the plan step's reader.</summary>
    public int LookupBroader(int member, out Gate.Timing timing)
    {
        var c = U(Model.Ex + "concept/" + member);
        var broader = U(Model.Skos + "broader");
        return Gate.Read(() => Store[Vocabulary].GetTriplesWithSubjectPredicate(c, broader).ToList().Count, out timing);
    }

    /// <summary>A small write of one triple, merged as <c>addTriples</c> merges.</summary>
    public void Note(int n, out Gate.Timing timing)
    {
        var g = new Graph(Notes);
        g.Assert(new Triple(U(Model.Ex + "note/" + n), Label, new LiteralNode("note " + n)));
        Merge(g, list: false, out timing);
    }

    public long TotalTriples() => Store.Graphs.Sum(g => (long)g.Triples.Count);

    // ---- what a reader does inside the read lock

    /// <summary>The graphs the control graph lists as live. Called under the read lock.</summary>
    public List<IGraph> LiveGraphs()
    {
        var control = Store[Control];
        var list = new List<IGraph>();
        foreach (var t in control.GetTriplesWithSubjectPredicate(DatasetNode, Live).ToList())
            if (Store.HasGraph((IRefNode)t.Object)) list.Add(Store[(IRefNode)t.Object]);
        return list;
    }

    public long VersionUnderLock() =>
        Store[Control].GetTriplesWithSubjectPredicate(DatasetNode, VocabularyVersion).Select(t => long.Parse(((ILiteralNode)t.Object).Value)).Single();

    /// <summary>A lookup of an asset's status and class across the live graphs, copied inside the lock as the store's index reader copies.</summary>
    public (int Statuses, List<INode> Classes) Lookup(long asset, out Gate.Timing timing)
    {
        var s = U(Strip(Model.AssetIri(asset)));
        return Gate.Read(() =>
        {
            var statuses = 0;
            var classes = new List<INode>();
            foreach (var g in LiveGraphs())
            {
                statuses += g.GetTriplesWithSubjectPredicate(s, Status).ToList().Count;
                classes.AddRange(g.GetTriplesWithSubjectPredicate(s, ClassifiedAs).Select(t => t.Object).ToList());
            }
            return (statuses, classes);
        }, out timing);
    }

    /// <summary>The triples of the import graph a reader sees, 0 while it is not live.</summary>
    public int ImportVisible(out Gate.Timing timing) => Gate.Read(() =>
    {
        foreach (var g in LiveGraphs()) if (g.Name.Equals(Import)) return g.Triples.Count;
        return 0;
    }, out timing);

    const string SiteText = "SELECT (COUNT(?a) AS ?n) WHERE { GRAPH <http://example.org/graph/control> { <http://example.org/dataset> <http://example.org/ns/live> ?g } GRAPH ?g { ?a <http://example.org/ns/site> @site } }";
    const string AssetText = "SELECT ?p ?o WHERE { GRAPH <http://example.org/graph/control> { <http://example.org/dataset> <http://example.org/ns/live> ?g } GRAPH ?g { @asset ?p ?o } }";
    static readonly SparqlQueryParser QueryParser = new(SparqlQuerySyntax.Sparql_1_1);
    static readonly SparqlUpdateParser UpdateParser = new(SparqlQuerySyntax.Sparql_1_1);

    /// <summary>A SPARQL query run as <c>runQuery</c> runs one, parsed outside the lock and evaluated inside it.</summary>
    SparqlResultSet Query(SparqlParameterizedString text, out Gate.Timing timing)
    {
        var parsed = QueryParser.ParseFromString(text);
        return Gate.Read(() =>
        {
            var processor = new LeviathanQueryProcessor(Engine);
            return (SparqlResultSet)processor.ProcessQuery(parsed);
        }, out timing);
    }

    public long SiteCount(int site, out Gate.Timing timing)
    {
        var text = new SparqlParameterizedString(SiteText);
        text.SetUri("site", new Uri(Model.Ex + "site/" + site));
        var set = Query(text, out timing);
        return long.Parse(((ILiteralNode)set[0]["n"]).Value);
    }

    public int AssetRows(long asset, out Gate.Timing timing)
    {
        var text = new SparqlParameterizedString(AssetText);
        text.SetUri("asset", new Uri(Strip(Model.AssetIri(asset))));
        return Query(text, out timing).Count;
    }

    /// <summary>The plan for the condition, built under the read lock as <c>eligibilityPlan</c> builds it, with the vocabulary's version read in the same hold.</summary>
    public (long Version, Plan Plan) BuildPlan(out Gate.Timing timing) => Gate.Read(() =>
    {
        var version = VersionUnderLock();
        var result = Evaluation.plan(new IndexReader(LiveGraphs()), Elig.Context, Elig.Condition);
        if (result.IsError) throw new InvalidOperationException("the plan was refused: " + result.ErrorValue);
        return (version, result.ResultValue);
    }, out timing);

    /// <summary>An asset's candidate read under the read lock, then decided from a plan outside it, as a caller of <c>decide</c> does.</summary>
    public Decision Evaluate(Plan plan, long asset, out Gate.Timing timing)
    {
        var subject = ETerm.NewIri(Strip(Model.AssetIri(asset)));
        var classified = ETerm.NewIri(Ns + "classifiedAs");
        var candidates = Gate.Read(() => new IndexReader(LiveGraphs()).Objects(subject, classified), out timing);
        var facts = ListModule.OfSeq(candidates.Select(c => new Fact(subject, Eligible.CandidateConcept, c)));
        return Evaluation.decide(plan, facts);
    }

    // ---- what a writer does inside the write lock

    const string StatusText = "DELETE { GRAPH @g { @a <http://example.org/ns/status> ?old } } INSERT { GRAPH @g { @a <http://example.org/ns/status> @new } } WHERE { GRAPH @g { @a <http://example.org/ns/status> ?old } }";
    const string EditText = "DELETE { GRAPH <http://example.org/graph/vocabulary> { @x <http://www.w3.org/2004/02/skos/core#broader> ?old } } INSERT { GRAPH <http://example.org/graph/vocabulary> { @x <http://www.w3.org/2004/02/skos/core#broader> @parent } } WHERE { GRAPH <http://example.org/graph/vocabulary> { @x <http://www.w3.org/2004/02/skos/core#broader> ?old } } ;\n"
        + "DELETE { GRAPH <http://example.org/graph/control> { <http://example.org/dataset> <http://example.org/ns/vocabularyVersion> ?v } } INSERT { GRAPH <http://example.org/graph/control> { <http://example.org/dataset> <http://example.org/ns/vocabularyVersion> @version } } WHERE { GRAPH <http://example.org/graph/control> { <http://example.org/dataset> <http://example.org/ns/vocabularyVersion> ?v } }";

    /// <summary>An update run as <c>runUpdate</c> runs one, parsed outside the lock, processed and flushed inside it.</summary>
    void Update(SparqlParameterizedString text, out Gate.Timing timing)
    {
        var parsed = UpdateParser.ParseFromString(text);
        Gate.Write(() =>
        {
            new LeviathanUpdateProcessor(Engine).ProcessCommandSet(parsed);
            Engine.Flush();
            return 0;
        }, out timing);
    }

    const string DeleteStatusText = "DELETE WHERE { GRAPH @g { @a <http://example.org/ns/status> ?old } }";
    const string InsertStatusText = "INSERT DATA { GRAPH @g { @a <http://example.org/ns/status> @new } }";

    /// <summary>Changes an asset's status in one update. Split, the seeded fault, deletes in one write and inserts in a second, with the lock released between.</summary>
    public void SetStatus(long asset, int status, out Gate.Timing timing, bool split = false)
    {
        SparqlParameterizedString Text(string t)
        {
            var text = new SparqlParameterizedString(t);
            text.SetUri("g", new Uri(Strip(M.AssetGraph(asset))));
            text.SetUri("a", new Uri(Strip(Model.AssetIri(asset))));
            if (t.Contains("@new")) text.SetUri("new", new Uri(Model.Ex + "status/" + status));
            return text;
        }
        if (!split) { Update(Text(StatusText), out timing); return; }
        Update(Text(DeleteStatusText), out var first);
        Update(Text(InsertStatusText), out var second);
        timing = new Gate.Timing(first.Wait + second.Wait, first.Hold + second.Hold);
    }

    /// <summary>Moves the edited concept under the parent of the state given and sets the vocabulary's version, in one update.</summary>
    public void EditVocabulary(long version, out Gate.Timing timing)
    {
        var text = new SparqlParameterizedString(EditText);
        text.SetUri("x", new Uri(Strip(Model.ConceptIri(Elig.Moved))));
        text.SetUri("parent", new Uri(Strip(Model.ConceptIri(Elig.ParentIn(version)))));
        text.SetLiteral("version", version);
        Update(text, out timing);
    }

    /// <summary>Merges a graph into the graph of its name as <c>addTriples</c> and <c>loadTurtle</c> merge, with the flush, and lists the graph as live in the same write when asked.</summary>
    public void Merge(IGraph graph, bool list, out Gate.Timing timing) => Gate.Write(() =>
    {
        // listed first, so a reader that takes no lock, the seeded fault, can see the merge half done. Under the lock the order makes no difference.
        if (list) Store[Control].Assert(new Triple(DatasetNode, Live, graph.Name));
        Store.Add(graph, true);
        Engine.Flush();
        return 0;
    }, out timing);

    /// <summary>Lists a graph as live, the one small write that publishes a staged import.</summary>
    public void Publish(IRefNode name, out Gate.Timing timing) => Gate.Write(() =>
    {
        Store[Control].Assert(new Triple(DatasetNode, Live, name));
        Engine.Flush();
        return 0;
    }, out timing);

    /// <summary>Removes the import and its listing, outside any measurement, so the next variant starts from the base.</summary>
    public void DropImport()
    {
        Gate.Write(() =>
        {
            Store[Control].Retract(new Triple(DatasetNode, Live, Import));
            if (Store.HasGraph(Import)) Store.Remove(Import);
            Engine.Flush();
            return 0;
        }, out _);
    }

    /// <summary>The import's triples, new assets numbered after the last one, all in the import graph.</summary>
    public IGraph BuildImport(long firstAsset, long assets)
    {
        var g = new Graph(Import);
        var cache = new NodeCache();
        for (var i = firstAsset; i < firstAsset + assets; i++)
            foreach (var q in M.AssetQuads(i)) g.Assert(Terms.T(q, cache));
        return g;
    }

    public long[] ImportBySite(long firstAsset, long assets)
    {
        var by = new long[Model.Sites];
        for (var i = firstAsset; i < firstAsset + assets; i++) by[(int)(M.H(i, 15) % Model.Sites)]++;
        return by;
    }
}

/// <summary>The graph reader eligibility reads through, a copy of the store's <c>IndexReader</c>. Each lookup is copied at once, kept only where its terms equal the ones asked for, given once and sorted.</summary>
sealed class IndexReader(List<IGraph> graphs) : IGraphReader
{
    const string XsdString = "http://www.w3.org/2001/XMLSchema#string";

    static ETerm ToTerm(INode n) => n switch
    {
        IUriNode u => ETerm.NewIri(u.Uri.OriginalString),
        ILiteralNode l when !string.IsNullOrEmpty(l.Language) => ETerm.NewLiteral(l.Value, Microsoft.FSharp.Core.FSharpOption<string>.Some(l.Language), null),
        ILiteralNode l when l.DataType != null && l.DataType.OriginalString != XsdString => ETerm.NewLiteral(l.Value, null, Microsoft.FSharp.Core.FSharpOption<string>.Some(l.DataType.OriginalString)),
        ILiteralNode l => ETerm.NewLiteral(l.Value, null, null),
        IBlankNode b => ETerm.NewBlank(b.InternalID),
        _ => throw new InvalidOperationException("a node with no term: " + n),
    };

    /// <summary>The plan looks up IRIs alone, so any other term finds nothing.</summary>
    static INode ToNode(ETerm t) => t is ETerm.Iri iri && Uri.TryCreate(iri.Item, UriKind.Absolute, out var u) ? new UriNode(u) : null;

    FSharpList<ETerm> Find(ETerm first, ETerm second, Func<IGraph, INode, INode, IEnumerable<Triple>> lookup, Func<ETerm, ETerm, ETerm, bool> matches, Func<ETerm, ETerm, ETerm, ETerm> pick)
    {
        var a = ToNode(first);
        var b = ToNode(second);
        if (a == null || b == null) return FSharpList<ETerm>.Empty;
        var found = new List<ETerm>();
        foreach (var g in graphs)
            foreach (var t in lookup(g, a, b).ToList())
            {
                ETerm s = ToTerm(t.Subject), p = ToTerm(t.Predicate), o = ToTerm(t.Object);
                if (matches(s, p, o)) found.Add(pick(s, p, o));
            }
        return ListModule.Sort(ListModule.Distinct(ListModule.OfSeq(found)));
    }

    public FSharpList<ETerm> Objects(ETerm subject, ETerm property) =>
        Find(subject, property, (g, s, p) => g.GetTriplesWithSubjectPredicate(s, p), (s, p, _) => s.Equals(subject) && p.Equals(property), (_, _, o) => o);

    public FSharpList<ETerm> Subjects(ETerm property, ETerm value) =>
        Find(property, value, (g, p, o) => g.GetTriplesWithPredicateObject(p, o), (_, p, o) => p.Equals(property) && o.Equals(value), (s, _, _) => s);
}
