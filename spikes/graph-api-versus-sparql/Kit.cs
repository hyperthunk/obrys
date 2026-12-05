// SPDX-License-Identifier: MPL-2.0
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;

/// <summary>Where a walk reads triples from. Each implementation is one way to ask the library for a triple pattern.</summary>
interface ISrc
{
    string Name { get; }
    IEnumerable<Triple> SP(INode s, INode p);
    IEnumerable<Triple> PO(INode p, INode o);
    IEnumerable<Triple> P(INode p);
}

/// <summary>IGraph.GetTriplesWith...</summary>
sealed class GraphSrc(IGraph g) : ISrc
{
    public string Name => "IGraph";
    public IEnumerable<Triple> SP(INode s, INode p) => g.GetTriplesWithSubjectPredicate(s, p);
    public IEnumerable<Triple> PO(INode p, INode o) => g.GetTriplesWithPredicateObject(p, o);
    public IEnumerable<Triple> P(INode p) => g.GetTriplesWithPredicate(p);
}

/// <summary>TripleStore.GetTriplesWith... over every graph of the store.</summary>
sealed class StoreSrc(TripleStore st) : ISrc
{
    public string Name => "TripleStore";
    public IEnumerable<Triple> SP(INode s, INode p) => st.GetTriplesWithSubjectPredicate(s, p);
    public IEnumerable<Triple> PO(INode p, INode o) => st.GetTriplesWithPredicateObject(p, o);
    public IEnumerable<Triple> P(INode p) => st.GetTriplesWithPredicate(p);
}

/// <summary>ITripleStore.GetQuads(s, p, o), every graph.</summary>
sealed class QuadSrc(ITripleStore st) : ISrc
{
    public string Name => "ITripleStore.GetQuads";
    public IEnumerable<Triple> SP(INode s, INode p) => st.GetQuads(s, p, null).Select(q => q.AsTriple());
    public IEnumerable<Triple> PO(INode p, INode o) => st.GetQuads(null, p, o).Select(q => q.AsTriple());
    public IEnumerable<Triple> P(INode p) => st.GetQuads(null, p, null).Select(q => q.AsTriple());
}

/// <summary>ISparqlDataset.GetTriplesWith..., the calls the engine itself makes.</summary>
sealed class DsSrc(ISparqlDataset ds, string name) : ISrc
{
    public string Name => name;
    public IEnumerable<Triple> SP(INode s, INode p) => ds.GetTriplesWithSubjectPredicate(s, p);
    public IEnumerable<Triple> PO(INode p, INode o) => ds.GetTriplesWithPredicateObject(p, o);
    public IEnumerable<Triple> P(INode p) => ds.GetTriplesWithPredicate(p);
}

static class K
{
    public const string ExNs = "http://example.org/ns#", SkosNs = "http://www.w3.org/2004/02/skos/core#",
        RdfNs = "http://www.w3.org/1999/02/22-rdf-syntax-ns#", RdfsNs = "http://www.w3.org/2000/01/rdf-schema#";

    public static string Expand(string pn)
    {
        if (pn.StartsWith("ex:")) return ExNs + pn[3..];
        if (pn.StartsWith("skos:")) return SkosNs + pn[5..];
        if (pn.StartsWith("rdf:")) return RdfNs + pn[4..];
        if (pn.StartsWith("rdfs:")) return RdfsNs + pn[5..];
        return pn;
    }

    /// <summary>A node made without any graph or factory, from a prefixed name.</summary>
    public static IUriNode N(string pn) => new UriNode(new Uri(Expand(pn)));

    public static string Short(string iri)
    {
        if (iri.StartsWith(ExNs)) return "ex:" + iri[ExNs.Length..];
        if (iri.StartsWith(SkosNs)) return "skos:" + iri[SkosNs.Length..];
        if (iri.StartsWith(RdfNs)) return "rdf:" + iri[RdfNs.Length..];
        if (iri.StartsWith(RdfsNs)) return "rdfs:" + iri[RdfsNs.Length..];
        if (iri.StartsWith("http://www.w3.org/2001/XMLSchema#")) return "xsd:" + iri["http://www.w3.org/2001/XMLSchema#".Length..];
        return "<" + iri + ">";
    }

    public static string F(INode n) => n switch
    {
        null => "",
        IUriNode u => Short(u.Uri.AbsoluteUri),
        IBlankNode b => "_:" + b.InternalID,
        ILiteralNode l => "\"" + l.Value + "\"" + (l.Language != "" ? "@" + l.Language
            : l.DataType == null || l.DataType.AbsoluteUri == "http://www.w3.org/2001/XMLSchema#string" ? "" : "^^" + Short(l.DataType.AbsoluteUri)),
        _ => n.ToString(),
    };

    public static List<string> Render(IEnumerable<INode> ns) => ns.Select(F).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
    public static string J(IEnumerable<string> xs) => "{" + string.Join(" ", xs.OrderBy(x => x, StringComparer.Ordinal)) + "}";

    /// <summary>Nodes reached in one or more steps, breadth first with a visited set. The start is in the result only when a step leads back to it.</summary>
    public static HashSet<INode> Reach(Func<INode, IEnumerable<INode>> step, INode start)
    {
        var seen = new HashSet<INode>();
        var q = new Queue<INode>();
        foreach (var x in step(start).ToList()) if (seen.Add(x)) q.Enqueue(x);
        while (q.Count > 0)
        {
            var n = q.Dequeue();
            foreach (var y in step(n).ToList()) if (seen.Add(y)) q.Enqueue(y);
        }
        return seen;
    }

    public static Func<INode, IEnumerable<INode>> Up(ISrc s, params INode[] preds) =>
        n => preds.SelectMany(p => s.SP(n, p)).Select(t => t.Object);
    public static Func<INode, IEnumerable<INode>> Down(ISrc s, params INode[] preds) =>
        n => preds.SelectMany(p => s.PO(p, n)).Select(t => t.Subject);

    // ------------------------------------------------------------ loading
    public static TripleStore StoreFromTrig(string trig)
    {
        var store = new TripleStore();
        new TriGParser().Load(store, new StringReader(trig));
        return store;
    }

    public static Graph GraphFromTurtle(string ttl, Func<Graph> make = null)
    {
        var g = make != null ? make() : new Graph();
        new TurtleParser().Load(g, new StringReader(ttl));
        return g;
    }

    public static IGraph DefaultGraph(TripleStore st) => st[(IRefNode)null];

    // ------------------------------------------------------------ SPARQL
    public static bool Ask(ISparqlDataset ds, string where)
    {
        var q = new SparqlQueryParser().ParseFromString(Data.SparqlPrefixes + $"ASK {{ {where} }}");
        q.Timeout = 60000;
        return ((SparqlResultSet)new LeviathanQueryProcessor(ds).ProcessQuery(q)).Result;
    }

    public static List<string> Sparql(ISparqlDataset ds, string where, string[] vars, string wrapGraph = null, string prefix = null)
    {
        var body = wrapGraph == null ? where : $"GRAPH <{wrapGraph}> {{ {where} }}";
        var text = (prefix ?? Data.SparqlPrefixes) + $"SELECT DISTINCT {string.Join(" ", vars.Select(v => "?" + v))} WHERE {{ {body} }}";
        var q = new SparqlQueryParser().ParseFromString(text);
        q.Timeout = 60000;
        var rs = (SparqlResultSet)new LeviathanQueryProcessor(ds).ProcessQuery(q);
        var rows = new List<string>();
        foreach (var r in rs.Results)
        {
            var vals = vars.Select(v => r.HasBoundValue(v) ? F(r[v]) : "<unbound>").ToArray();
            rows.Add(vals.Length == 1 ? vals[0] : "(" + string.Join(",", vals) + ")");
        }
        return rows.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
    }
}

/// <summary>The report. Every case line goes to results.txt, the console gets the summaries and the failures.</summary>
static class Rep
{
    public static readonly StringBuilder Log = new();
    public static void P(string s) { Console.WriteLine(s); Log.AppendLine(s); }
    public static void L(string s) { Log.AppendLine(s); }

    /// <summary>group, method label -> passes, total</summary>
    public static readonly SortedDictionary<(string group, string method), (int pass, int total)> Tally = new();
    public static readonly List<string> Fails = new();

    public static void Tick(string group, string method, bool pass)
    {
        var k = (group, method);
        Tally.TryGetValue(k, out var v);
        Tally[k] = (v.pass + (pass ? 1 : 0), v.total + 1);
    }

    static List<string> Safe(Func<IEnumerable<string>> f, out string err)
    {
        err = null;
        try { return f().Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList(); }
        catch (Exception e) { err = e.GetType().Name + ": " + e.Message.Split('\n')[0]; return null; }
    }

    /// <summary>Compare a hand oracle with a graph API walk and some SPARQL forms. A case passes when all agree with the oracle.</summary>
    public static bool Check(string group, string view, string name, IEnumerable<string> expected,
        Func<IEnumerable<string>> walk, params (string label, Func<IEnumerable<string>> run)[] forms)
    {
        var exp = expected.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        var parts = new List<(string label, List<string> got, string err)>();
        var w = Safe(walk, out var werr);
        parts.Add(("walk", w, werr));
        foreach (var (label, run) in forms)
        {
            var g = Safe(run, out var err);
            parts.Add((label, g, err));
        }
        bool all = true;
        var sb = new StringBuilder();
        foreach (var (label, got, err) in parts)
        {
            bool ok = got != null && got.SequenceEqual(exp);
            Tick(group, label, ok);
            all &= ok;
            if (!ok)
                sb.Append($"\n      {label}: " + (err != null ? "ERROR " + err
                    : $"got {J(got)} missing {J(exp.Except(got))} extra {J(got.Except(exp))}"));
        }
        var line = $"{(all ? "PASS" : "FAIL")} [{group}] {view} {name} expected {J(exp)}" + sb;
        L(line);
        if (!all) Fails.Add(line);
        return all;
    }
    static string J(IEnumerable<string> x) => K.J(x);
}
