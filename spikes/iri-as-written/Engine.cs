// SPDX-License-Identifier: MPL-2.0
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Update;
using VDS.RDF.Writing;

/// The awkward IRIs, each as written.
static class Iris
{
    public const string P = "http://example.org/p";
    public const string X = "http://example.org/x";

    public static readonly (string Label, string Written)[] All =
    [
        ("plain ASCII, the control", "http://example.org/plain"),
        ("non-ASCII path", "http://example.org/café"),
        ("non-ASCII query", "http://example.org/find?q=été"),
        ("non-ASCII fragment", "http://example.org/a#é"),
        ("upper-case host", "http://EXAMPLE.org/a"),
        ("upper-case scheme", "HTTP://example.org/a"),
        ("http and :80", "http://example.org:80/a"),
        ("https and :443", "https://example.org:443/a"),
        ("/a/../b", "http://example.org/a/../b"),
        ("/./", "http://example.org/./a"),
        ("percent, lower hex", "http://example.org/caf%c3%a9"),
        ("percent, upper hex", "http://example.org/caf%C3%A9"),
        ("percent, unreserved ~", "http://example.org/%7Eme"),
        ("empty path", "http://example.org"),
        ("fragment", "http://example.org/a#Part"),
        ("space percent-encoded", "http://example.org/a%20b"),
        ("urn, upper case", "urn:example:Thing"),
        ("urn, non-ASCII", "urn:example:café"),
        ("mailto, upper-case host", "mailto:someone@EXAMPLE.org"),
    ];

    /// The form System.Uri gives, or the reason it refuses the text.
    public static string UriForm(string s)
    {
        try { return new Uri(s).AbsoluteUri; }
        catch (Exception e) { return "refused: " + e.GetType().Name; }
    }

    /// Escapes characters outside ASCII so a table cell shows which spelling it holds.
    public static string Show(string s)
    {
        if (s == null) return "(none)";
        var b = new StringBuilder();
        foreach (var c in s) b.Append(c < 128 ? c.ToString() : $"\\u{(int)c:X4}");
        return b.ToString();
    }
}

/// A dataset made as Obrys.Store makes one, and the operations it runs, with no replacement and no check.
sealed class Store
{
    public readonly TripleStore Triples = new();
    public readonly InMemoryDataset Engine;

    public Store() { Engine = new InMemoryDataset(Triples, false); }

    /// As the store's addTriples, which makes each IRI with `new Uri(text)`.
    public void Add(params Triple[] triples)
    {
        var g = new Graph();
        foreach (var t in triples) g.Assert(t);
        Triples.Add(g, true);
        Engine.Flush();
    }

    public void LoadTurtle(string text)
    {
        var g = new Graph();
        new TurtleParser().Load(g, new StringReader(text));
        Triples.Add(g, true);
        Engine.Flush();
    }

    public void Update(string text)
    {
        var commands = new SparqlUpdateParser(SparqlQuerySyntax.Sparql_1_1).ParseFromString(text);
        new LeviathanUpdateProcessor(Engine).ProcessCommandSet(commands);
        Engine.Flush();
    }

    public object Query(string text)
    {
        var q = new SparqlQueryParser(SparqlQuerySyntax.Sparql_1_1).ParseFromString(text);
        return new LeviathanQueryProcessor(Engine).ProcessQuery(q);
    }

    public List<Triple> All() => Triples.Graphs.SelectMany(g => g.Triples).ToList();

    public string NTriples()
    {
        var w = new System.IO.StringWriter();
        var g = new Graph();
        g.Assert(All());
        new NTriplesWriter().Save(g, w);
        return w.ToString();
    }
}

static class Nodes
{
    public static IUriNode Iri(string s) => new UriNode(new Uri(s));
    public static ILiteralNode Lit(string s) => new LiteralNode(s, false);
    public static Triple T(string s) => new(Iri(s), Iri(Iris.P), Lit("v"));

    /// The spelling the store gives back for a node, as Obrys.Store's toTerm reads it.
    public static string Spelling(INode n) => n switch
    {
        IUriNode u => u.Uri.OriginalString,
        ILiteralNode l => l.Value,
        null => null,
        _ => n.ToString(),
    };

    public static List<ISparqlResult> Rows(object result) => ((SparqlResultSet)result).Results.ToList();
}

/// The report, written to the console and to results.txt.
static class Rep
{
    public static readonly StringBuilder Log = new();
    public static void P(string line = "") { Console.WriteLine(line); Log.AppendLine(line); }

    /// The checks the run makes of the boundary. A failed one is named at the end and the run exits non-zero.
    public static readonly List<string> Failed = [];
    public static int Checks;
    public static void Check(bool ok, string what) { Checks++; if (!ok) Failed.Add(what); }

    /// Runs a cell and gives its text, or the exception's type and message where it raised.
    public static string Cell(Func<string> f)
    {
        try { return f(); }
        catch (Exception e) { return "raised " + e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
    }
}
