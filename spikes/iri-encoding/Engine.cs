// SPDX-License-Identifier: MPL-2.0
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Update;

/// How text reaches the engine. Ships is the engine as it ships, with no boundary. A is the encoding alone, option (a). AB adds our functions, option (b).
enum Mode { Ships, A, AB }

/// A dataset made as Obrys.Store makes one, with the boundary of the mode in front of it.
sealed class Store(Mode mode)
{
    public readonly Mode Mode = mode;
    public readonly TripleStore Triples = new();
    InMemoryDataset engine;
    InMemoryDataset Engine => engine ??= new InMemoryDataset(Triples, false);

    public string In(string text, Lang lang)
    {
        if (Mode == Mode.Ships) return text;
        Rewrite.Functions = Mode == Mode.AB;
        return Rewrite.Text(text, lang);
    }

    public void Load(string text, Lang lang)
    {
        var t = In(text, lang);
        var s = new TripleStore();
        IStoreReader reader = lang == Lang.NQuads ? new NQuadsParser(NQuadsSyntax.Rdf11) : new TriGParser(TriGSyntax.Rdf11);
        if (lang == Lang.Turtle)
        {
            var g = new Graph();
            new TurtleParser(TurtleSyntax.W3C, false).Load(g, new StringReader(t));
            s.Add(g);
        }
        else reader.Load(s, new StringReader(t));
        foreach (var g in s.Graphs) Triples.Add(g, true);
        engine?.Flush();
    }

    /// The graph API door, as the store's addTriples, which makes each IRI with new Uri(text).
    public void Add(IEnumerable<(string s, string p, string o)> triples, string graph = null)
    {
        var g = new Graph(graph == null ? null : Node(graph));
        foreach (var (s, p, o) in triples) g.Assert(new Triple(Node(s), Node(p), Node(o)));
        Triples.Add(g, true);
        engine?.Flush();
    }

    public IUriNode Node(string written) => new UriNode(new Uri(Mode == Mode.Ships ? written : Codec.Encode(written)));

    public void Update(string text)
    {
        var commands = new SparqlUpdateParser(SparqlQuerySyntax.Sparql_1_1).ParseFromString(In(text, Lang.Sparql));
        new LeviathanUpdateProcessor(Engine).ProcessCommandSet(commands);
        Engine.Flush();
    }

    public object Query(string text)
    {
        var q = new SparqlQueryParser(SparqlQuerySyntax.Sparql_1_1).ParseFromString(In(text, Lang.Sparql));
        return new LeviathanQueryProcessor(Engine).ProcessQuery(q);
    }

    /// A node as a term in N-Triples form, read as the store's toTerm reads it, OriginalString, and decoded unless the engine runs as it ships.
    public string Term(INode n) => n switch
    {
        null => "UNDEF",
        IUriNode u => "<" + Out(u.Uri) + ">",
        ILiteralNode l when l.Language != "" => "\"" + l.Value + "\"@" + l.Language,
        ILiteralNode l when l.DataType == null || l.DataType.AbsoluteUri == Rewrite.Xsd => "\"" + l.Value + "\"",
        ILiteralNode l => "\"" + l.Value + "\"^^<" + Out(l.DataType) + ">",
        IBlankNode => "_:b",
        _ => n.ToString(),
    };

    string Out(Uri u) => Mode == Mode.Ships ? u.OriginalString : Codec.Decode(u.OriginalString);

    /// A result as lines: one per row, triple or boolean.
    public List<string> Lines(object result) => result switch
    {
        SparqlResultSet r when r.ResultsType == SparqlResultsType.Boolean => [r.Result ? "true" : "false"],
        SparqlResultSet r => r.Results.Select(row => string.Join(" ", r.Variables.Select(v => v + "=" + Term(row.HasValue(v) ? row[v] : null)))).ToList(),
        IGraph g => g.Triples.Select(t => $"{Term(t.Subject)} {Term(t.Predicate)} {Term(t.Object)}").ToList(),
        _ => [result?.ToString() ?? "null"],
    };

    /// Every quad held, as "s p o g" with an empty g for the default graph.
    public List<string> Quads() => Triples.Graphs
        .SelectMany(g => g.Triples.Select(t => $"{Term(t.Subject)} {Term(t.Predicate)} {Term(t.Object)} {(g.Name == null ? "" : Term(g.Name))}".TrimEnd()))
        .OrderBy(x => x, StringComparer.Ordinal).ToList();
}

/// The report, written to the console and to results.txt.
static class Rep
{
    public static readonly StringBuilder Log = new();
    public static void P(string line = "") { Console.WriteLine(line); Log.AppendLine(line); }
    public static readonly List<string> Failed = [];
    public static int Checks;
    public static void Check(bool ok, string what) { Checks++; if (!ok) Failed.Add(what); }

    /// Runs a cell and gives its text, or the exception's type and message where it raised. A refusal of the boundary is told from a fault of the engine.
    public static string Cell(Func<string> f)
    {
        try { return f(); }
        catch (NotSupportedException e) { return "refused: " + e.Message.Split('\n')[0]; }
        catch (InvalidOperationException e) { return "refused, span: " + e.Message.Split('\n')[0]; }
        catch (Exception e) { return "raised " + e.GetType().Name + ": " + e.Message.Split('\n')[0]; }
    }

    /// Escapes characters outside ASCII so a cell shows which spelling it holds.
    public static string Show(string s) => Rewrite.Show(s);

    /// The free memory of the machine, from /proc/meminfo, in bytes. Zero where it cannot be read.
    public static long Available()
    {
        try
        {
            var line = File.ReadLines("/proc/meminfo").First(l => l.StartsWith("MemAvailable:"));
            return long.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]) * 1024;
        }
        catch (Exception) { return 0; }
    }
}
