// SPDX-License-Identifier: MPL-2.0
using System.Text;
using VDS.RDF.Parsing;
using VDS.RDF.Parsing.Tokens;
using VDS.RDF.Query;
using VDS.RDF.Query.Aggregates;
using VDS.RDF.Query.Expressions;
using VDS.RDF.Query.Expressions.Functions.Sparql.Boolean;
using VDS.RDF.Query.Expressions.Primary;
using VDS.RDF.Query.Filters;
using VDS.RDF.Query.Patterns;
using VDS.RDF.Update;
using VDS.RDF.Update.Commands;
using VDS.RDF.Writing.Formatting;
using Sp = VDS.RDF.Query.Expressions.Functions.Sparql.String;
using XP = VDS.RDF.Query.Expressions.Functions.XPath.String;

// ============================================================================ method e: the engine's own tokeniser locates the spans, text is cut only there
static class TokenSubst
{
    public static string Apply(string text, out int count, bool extended = false)
    {
        var tk = new SparqlTokeniser(new StringReader(text), extended ? SparqlQuerySyntax.Extended : SparqlQuerySyntax.Sparql_1_1);
        var lineStart = new List<int> { 0, 0 }; // 1-based lines
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n') lineStart.Add(i + 1);
        int Off(int line, int pos) => lineStart[line] + pos - 1;

        var spans = new List<(int from, int to)>();
        var prefixes = new Dictionary<string, string>();
        string pendingPrefix = null;
        IToken t;
        do
        {
            t = tk.GetNextToken();
            switch (t.TokenType)
            {
                case Token.PREFIX: pendingPrefix = t.Value; break;           // "fn:"
                case Token.URI when pendingPrefix != null: prefixes[pendingPrefix] = t.Value; pendingPrefix = null; break;
                case Token.ENCODEFORURI:
                    spans.Add(Checked(text, Off(t.StartLine, t.StartPosition), Off(t.EndLine, t.EndPosition), s => s.Equals("ENCODE_FOR_URI", StringComparison.OrdinalIgnoreCase)));
                    break;
                case Token.URI when t.Value == Fn.XPathIri || string.Equals(t.Value, Fn.SparqlNsIri, StringComparison.OrdinalIgnoreCase):
                    // the token positions cover the IRI text without the angle brackets
                    var (f, e) = Checked(text, Off(t.StartLine, t.StartPosition), Off(t.EndLine, t.EndPosition), s => s == t.Value);
                    if (text[f - 1] != '<' || text[e] != '>') throw new InvalidOperationException("IRI token not enclosed in <>");
                    spans.Add((f - 1, e + 1));
                    break;
                case Token.QNAME:
                    int c = t.Value.IndexOf(':');
                    if (c >= 0 && prefixes.TryGetValue(t.Value[..(c + 1)], out var ns))
                    {
                        string full = ns + t.Value[(c + 1)..];
                        if (full == Fn.XPathIri || string.Equals(full, Fn.SparqlNsIri, StringComparison.OrdinalIgnoreCase))
                            spans.Add(Checked(text, Off(t.StartLine, t.StartPosition), Off(t.EndLine, t.EndPosition), s => s == t.Value));
                    }
                    break;
            }
        } while (t.TokenType != Token.EOF);

        count = spans.Count;
        var sb = new StringBuilder(text.Length + spans.Count * 20); int at = 0;
        foreach (var (from, to) in spans.OrderBy(s => s.from)) { sb.Append(text, at, from - at).Append('<').Append(Fn.Iri).Append('>'); at = to; }
        sb.Append(text, at, text.Length - at);
        return sb.ToString();
    }

    static (int, int) Checked(string text, int from, int to, Func<string, bool> ok)
    {
        if (from < 0 || to > text.Length || from >= to || !ok(text[from..to])) throw new InvalidOperationException($"token span [{from},{to}) does not hold the expected text");
        return (from, to);
    }
}

// ============================================================================ method d: parse, print with a formatter that prints our function, parse again
sealed class ExtFormatter : SparqlFormatter
{
    protected override string FormatExpression(ISparqlExpression expr)
        => expr is Sp.EncodeForUriFunction or XP.EncodeForUriFunction
            ? "<" + Fn.Iri + ">(" + FormatExpression(expr.Arguments.Single()) + ")"
            : base.FormatExpression(expr);
}

// ============================================================================ method b: walk the parsed object and replace through public API only
sealed class ObjectWalk : IExpressionTransformer
{
    public int Replaced;
    public readonly List<string> Unreachable = [];

    public ISparqlExpression Transform(ISparqlExpression e)
    {
        switch (e)
        {
            case Sp.EncodeForUriFunction f: Replaced++; return new ExtEncodeForUri(Transform(f.InnerExpression));
            case XP.EncodeForUriFunction f: Replaced++; return new ExtEncodeForUri(Transform(f.InnerExpression));
            case ExistsFunction x: Pat(x.Pattern); return x;           // the pattern object is shared, its lists are public and mutable
            case GraphPatternTerm g: Pat(g.Pattern); return g;
        }
        return e.Type == SparqlExpressionType.Primary ? e : e.Transform(this);   // AggregateTerm.Transform returns this
    }

    public void Query(SparqlQuery q, string where = "query")
    {
        // read-only through the public API: the expression objects have no setters and these four properties have internal setters
        foreach (var v in q.Variables) if (Guard.Has(v.IsAggregate ? new AggregateTerm(v.Aggregate) : v.Projection)) Unreachable.Add(where + ".projection ?" + v.Name);
        for (var gb = q.GroupBy; gb != null; gb = gb.Child) if (Guard.Has(gb.Expression)) Unreachable.Add(where + ".GROUP BY");
        if (q.Having != null && Guard.Has(q.Having.Expression)) Unreachable.Add(where + ".HAVING");
        for (var ob = q.OrderBy; ob != null; ob = ob.Child) if (Guard.Has(ob.Expression)) Unreachable.Add(where + ".ORDER BY");
        if (q.RootGraphPattern != null) Pat(q.RootGraphPattern);
    }

    public void Update(SparqlUpdateCommandSet cmds)
    {
        foreach (var c in cmds.Commands)
        {
            GraphPattern wp = c switch { InsertCommand x => x.WherePattern, DeleteCommand x => x.WherePattern, ModifyCommand x => x.WherePattern, _ => null };
            if (wp != null) Pat(wp);
        }
    }

    public void Pat(GraphPattern gp)
    {
        for (int i = 0; i < gp.TriplePatterns.Count; i++)
        {
            switch (gp.TriplePatterns[i])
            {
                case BindPattern b when Guard.Has(b.AssignExpression): gp.TriplePatterns[i] = new BindPattern(b.VariableName, Transform(b.AssignExpression)); break;
                case LetPattern l when Guard.Has(l.AssignExpression): gp.TriplePatterns[i] = new LetPattern(l.VariableName, Transform(l.AssignExpression)); break;
                case FilterPattern f when Guard.Has(f.Filter.Expression): gp.TriplePatterns[i] = new FilterPattern(new UnaryExpressionFilter(Transform(f.Filter.Expression))); break;
                case SubQueryPattern sq: Query(sq.SubQuery, "subquery"); break;
            }
        }
        foreach (var a in gp.UnplacedAssignments) if (Guard.Has(a.AssignExpression)) Unreachable.Add("unplaced BIND");
        if (gp.Filter != null && Guard.Has(gp.Filter.Expression)) Unreachable.Add("pattern-level/unplaced FILTER");
        foreach (var c in gp.ChildGraphPatterns) Pat(c);
    }
}
