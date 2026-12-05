// SPDX-License-Identifier: MPL-2.0
using System.Text;
using System.Text.RegularExpressions;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Query.Expressions;
using VDS.RDF.Update;
using VDS.RDF.Writing.Formatting;

record Outcome(List<string> Rows, string Error, bool Refused = false, List<string> Hits = null, int Replaced = 0, List<string> Unreach = null);

/// <summary>How a case's text becomes a parsed object that is run on a default-configured engine.</summary>
sealed record Method(string Name,
    Func<string, string> Prep = null,        // text to text, before parsing
    string Factories = "ext",                // parser-local factories: none | ext | hijack (hijack + ext)
    string Post = "none",                    // none | walk (method b) | format (method d)
    bool Raw = false, bool AllowUnknown = true, bool UseGuard = true, bool Extended = false);

static class H
{
    public static bool Plinq;

    // -------------------------------------------------------------------- data (same seed as the algebra-rewrite spike)
    const string Seed = """
        INSERT DATA {
          <urn:s1> <urn:seed:label> "a b/c:d" ; <urn:seed:kind> "k1" ; <urn:seed:next> <urn:s2> .
          <urn:s2> <urn:seed:label> "~bébé?x=1&y=#z" ; <urn:seed:next> <urn:s3> .
          <urn:s3> <urn:seed:label> "Los Angeles"@en ; <urn:seed:kind> "k3" .
          GRAPH <urn:g1> { <urn:s1> <urn:seed:label> "a b/c:d" ; <urn:seed:kind> "k1" . <urn:s2> <urn:seed:label> "~bébé?x=1&y=#z" ; <urn:seed:kind> "k2" . }
          GRAPH <urn:g2> { <urn:s3> <urn:seed:label> "Los Angeles"@en ; <urn:seed:kind> "k3" . }
        }
        """;

    public static (TripleStore store, InMemoryDataset ds) NewStore()
    {
        var store = new TripleStore();
        var ds = new InMemoryDataset(store, false);
        new LeviathanUpdateProcessor(ds).ProcessCommandSet(new SparqlUpdateParser().ParseFromString(Seed));
        ds.Flush();
        return (store, ds);
    }

    // -------------------------------------------------------------------- text substitution used only for the BASELINE (authoring the extension IRI directly)
    public static string AuthorExt(string text)
    {
        text = Regex.Replace(text, "ENCODE_FOR_URI(?=\\s*\\()", "<" + Fn.Iri + ">", RegexOptions.IgnoreCase);
        return text.Replace("<" + Fn.XPathIri + ">", "<" + Fn.Iri + ">");
    }

    public static ISparqlCustomExpressionFactory[] Facs(string kind) => kind switch
    {
        "none" => [],
        "ext" => [new ExtFactory()],
        "hijack" => [new HijackFactory(), new ExtFactory()],
        _ => throw new ArgumentException(kind),
    };

    public static SparqlQueryParser QP(Method m, bool withFactories = true) => new(m.Extended ? SparqlQuerySyntax.Extended : SparqlQuerySyntax.Sparql_1_1) { QueryOptimisation = !m.Raw, AllowUnknownFunctions = m.AllowUnknown, ExpressionFactories = withFactories ? Facs(m.Factories) : [] };
    public static SparqlUpdateParser UP(Method m) => new(m.Extended ? SparqlQuerySyntax.Extended : SparqlQuerySyntax.Sparql_1_1) { QueryOptimisation = !m.Raw, AllowUnknownFunctions = m.AllowUnknown, ExpressionFactories = Facs(m.Factories) };

    // -------------------------------------------------------------------- formatting of results
    const string XSD = "http://www.w3.org/2001/XMLSchema#";
    public static string Fmt(INode n) => n switch
    {
        null => "UNBOUND",
        ILiteralNode l when !string.IsNullOrEmpty(l.Language) => "\"" + l.Value + "\"@" + l.Language,
        ILiteralNode l when l.DataType == null || l.DataType.AbsoluteUri == XSD + "string" => "\"" + l.Value + "\"",
        ILiteralNode l => "\"" + l.Value + "\"^^<" + l.DataType.OriginalString + ">",
        IUriNode u => "<" + u.Uri.OriginalString + ">",
        IBlankNode b => "_:" + b.InternalID,
        _ => n.ToString(),
    };

    public static List<string> Canon(object res)
    {
        switch (res)
        {
            case SparqlResultSet rs when rs.ResultsType == SparqlResultsType.Boolean: return [rs.Result ? "true" : "false"];
            case SparqlResultSet rs:
                var rows = new List<string>();
                foreach (var r in rs)
                {
                    var kv = new List<string>();
                    foreach (var v in r.Variables) if (r.HasBoundValue(v)) { kv.Add(v); kv.Add(Fmt(r[v])); }
                    rows.Add(Cases.Row(kv.ToArray()));
                }
                return rows;
            case IGraph g: return g.Triples.Select(t => Fmt(t.Subject) + " " + Fmt(t.Predicate) + " " + Fmt(t.Object)).ToList();
            default: throw new InvalidOperationException("unexpected result " + res?.GetType());
        }
    }

    public static List<string> Dump(TripleStore store)
    {
        var lines = new List<string>();
        foreach (var g in store.Graphs)
        {
            string name = g.Name == null ? "default" : (g.Name is IUriNode u ? u.Uri.OriginalString : g.Name.ToString());
            foreach (var t in g.Triples)
            {
                if (t.Predicate is IUriNode p && p.Uri.OriginalString.StartsWith("urn:seed:")) continue;
                lines.Add(name + "|" + Fmt(t.Subject) + "|" + Fmt(t.Predicate) + "|" + Fmt(t.Object));
            }
        }
        return lines;
    }

    public static string Short(Exception e)
    {
        while (e is AggregateException || (e.InnerException != null && e.GetType() == typeof(Exception))) e = e.InnerException ?? e;
        return e.GetType().Name + ": " + e.Message.Split('\n')[0];
    }

    public static List<string> Norm(List<string> rows, Case c)
    {
        if (!c.SortPipes) return rows;
        return rows.Select(r => Regex.Replace(r, "\"([^\"]*\\|[^\"]*)\"", mm => "\"" + string.Join("|", mm.Groups[1].Value.Split('|').OrderBy(x => x, StringComparer.Ordinal)) + "\"")).ToList();
    }

    // -------------------------------------------------------------------- run one case through one method
    public static Outcome Run(Case c, Method m)
    {
        try
        {
            string text = (m.Prep ?? (s => s))(c.Sparql);
            var hits = new List<string>(); int replaced = 0; List<string> unreach = null;
            if (c.Kind == 'U')
            {
                var (store, ds) = NewStore();
                var cmds = UP(m).ParseFromString(text);
                if (m.Post == "format") return new Outcome(null, "n/a: SparqlFormatter has no update support");
                if (m.Post == "walk") { var w = new ObjectWalk(); w.Update(cmds); replaced = w.Replaced; unreach = w.Unreachable; }
                if (m.UseGuard) { hits = Guard.CheckUpdate(cmds); if (Guard.Unsafe(hits)) return new Outcome(null, "refused", true, hits, replaced, unreach); }
                new LeviathanUpdateProcessor(ds, o => o.UsePLinqEvaluation = Plinq).ProcessCommandSet(cmds);
                ds.Flush();
                return new Outcome(Norm(Dump(store), c), null, false, hits, replaced, unreach);
            }
            else
            {
                var (store, ds) = NewStore();
                var q = QP(m).ParseFromString(text);
                if (m.Post == "format") { string t2 = new ExtFormatter().Format(q); q = QP(m).ParseFromString(t2); }
                if (m.Post == "walk") { var w = new ObjectWalk(); w.Query(q); replaced = w.Replaced; unreach = w.Unreachable; }
                if (m.UseGuard) { hits = Guard.CheckQuery(q); if (Guard.Unsafe(hits)) return new Outcome(null, "refused", true, hits, replaced, unreach); }
                var proc = new LeviathanQueryProcessor(ds, o => o.UsePLinqEvaluation = Plinq);
                return new Outcome(Norm(Canon(proc.ProcessQuery(q)), c), null, false, hits, replaced, unreach);
            }
        }
        catch (Exception e) { return new Outcome(null, Short(e)); }
    }

    public static List<string> Expected(Case c)
    {
        if (c.Kind == 'D')
        {
            var ctrl = Run(c with { Kind = 'C', Sparql = c.Control }, new Method("control", Factories: "none", UseGuard: false));
            return ctrl.Rows ?? [ctrl.Error];
        }
        return Norm(c.Expect.ToList(), c);
    }

    static bool Same(Case c, List<string> want, Outcome o)
    {
        if (o.Rows == null) return false;
        if (c.Kind == 'O') return o.Rows.SequenceEqual(want);
        return o.Rows.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(want.OrderBy(x => x, StringComparer.Ordinal));
    }

    public static string Cell(Case c, List<string> want, Outcome o) => o.Refused ? "REFUS" : o.Rows == null ? (o.Error.StartsWith("n/a") ? "N/A" : "EXC") : Same(c, want, o) ? "PASS" : "FAIL";
    public static string Show(Outcome o) => o.Rows == null ? "!! " + o.Error : "[" + string.Join(" ; ", o.Rows.Select(r => r.Length > 120 ? r[..120] + "..." : r)) + "]";

    public static string Group(Case c)
    {
        string id = c.Id;
        if (id.StartsWith("n-bind")) return "nested functions (BIND)";
        if (id.StartsWith("n-proj")) return "nested functions (projection)";
        if (id.StartsWith("x")) return "XPath IRI form";
        if (id.StartsWith("k")) return "input kinds and characters";
        if (id.StartsWith("u")) return "update";
        string n = id[1..]; int num = int.Parse(Regex.Match(n, "^\\d+").Value);
        return num switch
        {
            <= 3 => "projection / BIND / FILTER",
            <= 10 => "OPTIONAL / UNION / GRAPH / MINUS / groups",
            11 => "EXISTS / NOT EXISTS",
            12 => "sub-query",
            13 => "GROUP BY / HAVING / aggregates",
            14 => "ORDER BY",
            15 => "VALUES",
            17 => "property paths",
            18 => "ASK / CONSTRUCT / DESCRIBE",
            _ => "LIMIT / DISTINCT / OFFSET",
        };
    }

    public static readonly HashSet<string> Refused18 = new() { "q11f", "q11g", "q12f", "q12g", "q13a", "q13b", "q13b2", "q13c", "q13d", "q13l", "q14a", "q14b", "q14c", "q14e", "u23", "u24", "x06", "x09" };

    public sealed record Res(Case C, List<string> Want, Outcome O, string Cell);

    public static List<Res> RunAll(List<Case> cases, Method m)
    {
        var l = new List<Res>();
        foreach (var c in cases) { var want = Expected(c); var o = Run(c, m); l.Add(new Res(c, want, o, Cell(c, want, o))); }
        return l;
    }

    public static void Summary(string title, List<Res> rs, bool detail = true, bool showEighteen = false, bool compact = false)
    {
        Console.WriteLine();
        Console.WriteLine($"--- {title}: PASS {rs.Count(r => r.Cell == "PASS")}/{rs.Count}   FAIL {rs.Count(r => r.Cell == "FAIL")}  EXC {rs.Count(r => r.Cell == "EXC")}  REFUS {rs.Count(r => r.Cell == "REFUS")}  N/A {rs.Count(r => r.Cell == "N/A")}");
        if (!compact) Console.WriteLine($"    {"group",-44}{"n",4}{"PASS",6}{"FAIL",6}{"EXC",5}{"REFUS",7}{"N/A",5}");
        if (!compact) foreach (var g in rs.GroupBy(r => Group(r.C)))
            Console.WriteLine($"    {g.Key,-44}{g.Count(),4}{g.Count(r => r.Cell == "PASS"),6}{g.Count(r => r.Cell == "FAIL"),6}{g.Count(r => r.Cell == "EXC"),5}{g.Count(r => r.Cell == "REFUS"),7}{g.Count(r => r.Cell == "N/A"),5}");
        if (showEighteen)
        {
            Console.WriteLine("    the 18 positions the algebra rewrite had to refuse:");
            foreach (var r in rs.Where(r => Refused18.Contains(r.C.Id))) Console.WriteLine($"      {r.C.Id,-6}{r.Cell,-6}{r.C.Pos}");
        }
        if (detail)
        {
            var bad = rs.Where(r => r.Cell != "PASS").ToList();
            if (bad.Count > 0) Console.WriteLine("    not PASS: " + string.Join(" ", bad.Select(r => r.C.Id + "(" + r.Cell + ")")));
        }
    }
}
