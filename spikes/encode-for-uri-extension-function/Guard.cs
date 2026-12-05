// SPDX-License-Identifier: MPL-2.0
using VDS.RDF.Query;
using VDS.RDF.Query.Aggregates;
using VDS.RDF.Query.Expressions;
using VDS.RDF.Query.Expressions.Functions;
using VDS.RDF.Query.Expressions.Functions.Sparql;
using VDS.RDF.Query.Expressions.Functions.Sparql.Boolean;
using VDS.RDF.Query.Expressions.Primary;
using VDS.RDF.Query.Patterns;
using VDS.RDF.Update;
using VDS.RDF.Update.Commands;
using Sp = VDS.RDF.Query.Expressions.Functions.Sparql.String;
using XP = VDS.RDF.Query.Expressions.Functions.XPath.String;

/// <summary>
/// Refusal check on the PARSED object, public API only. It reports every built-in ENCODE_FOR_URI node (either class) and every UnknownFunction
/// (what an unregistered extension IRI parses to, which evaluates to unbound without error) and every CALL (a function chosen at run time, cannot be checked).
/// It reads the query object, which is what the engine evaluates from, so it does not depend on optimiser lists or processor options.
/// </summary>
static class Guard
{
    public const string Builtin = "built-in ENCODE_FOR_URI", XPathBuiltin = "built-in xpath encode-for-uri", Unknown = "UnknownFunction", Call = "CALL (dynamic)", CallBuiltin = "CALL of built-in IRI";

    public static List<string> CheckQuery(SparqlQuery q) { var h = new List<string>(); new Walk(h).Query(q, "query"); return h; }

    public static List<string> CheckUpdate(SparqlUpdateCommandSet cmds)
    {
        var h = new List<string>(); var w = new Walk(h); int i = 0;
        foreach (var c in cmds.Commands)
        {
            GraphPattern wp = c switch { InsertCommand x => x.WherePattern, DeleteCommand x => x.WherePattern, ModifyCommand x => x.WherePattern, _ => null };
            if (wp != null) w.Pat(wp, $"cmd{i}");
            i++;
        }
        return h;
    }

    public static bool Has(ISparqlExpression e) { var h = new List<string>(); new Walk(h).Expr(e, ""); return h.Any(x => x.StartsWith(Builtin) || x.StartsWith(XPathBuiltin) || x.StartsWith(CallBuiltin)); }

    /// <summary>Every hit refuses the run. A CALL whose function IRI is not a constant is refused because the check cannot see what it will call.</summary>
    public static bool Unsafe(List<string> hits) => hits.Count > 0;

    sealed class Walk
    {
        readonly List<string> _h;
        public Walk(List<string> h) { _h = h; }

        public void Query(SparqlQuery q, string path)
        {
            foreach (var v in q.Variables) { if (v.IsAggregate) Agg(v.Aggregate, path + "/proj(?" + v.Name + ")"); else if (v.IsProjection) Expr(v.Projection, path + "/proj(?" + v.Name + ")"); }
            if (q.RootGraphPattern != null) Pat(q.RootGraphPattern, path + "/WHERE");
            for (var gb = q.GroupBy; gb != null; gb = gb.Child) Expr(gb.Expression, path + "/GROUP BY");
            if (q.Having != null) Expr(q.Having.Expression, path + "/HAVING");
            for (var ob = q.OrderBy; ob != null; ob = ob.Child) Expr(ob.Expression, path + "/ORDER BY");
        }

        public void Expr(ISparqlExpression e, string path)
        {
            switch (e)
            {
                case null: return;
                case Sp.EncodeForUriFunction: _h.Add($"{Builtin} at {path}"); break; // keep walking the argument
                case XP.EncodeForUriFunction: _h.Add($"{XPathBuiltin} at {path}"); break;
                case UnknownFunction u: _h.Add($"{Unknown} <{u.Functor}> at {path}"); break;
                case CallFunction cf:
                    // CALL names its function at run time. A constant IRI can be checked, anything else cannot.
                    if (cf.Arguments.FirstOrDefault() is ConstantTerm { Node: VDS.RDF.IUriNode cu })
                    {
                        if (cu.Uri.AbsoluteUri == Fn.XPathIri || string.Equals(cu.Uri.AbsoluteUri, Fn.SparqlNsIri, StringComparison.OrdinalIgnoreCase)) _h.Add($"{CallBuiltin} at {path}");
                    }
                    else _h.Add($"{Call} at {path}");
                    break;
                case GraphPatternTerm g: Pat(g.Pattern, path + "/graphpattern"); return;
                case ExistsFunction x: Pat(x.Pattern, path + (x.MustExist ? "/EXISTS" : "/NOT EXISTS")); return;
                case AggregateTerm at: Agg(at.Aggregate, path + "/aggregate"); return;
            }
            foreach (var arg in e.Arguments) Expr(arg, path + "/" + e.GetType().Name);
        }

        void Agg(ISparqlAggregate a, string path)
        {
            if (a == null) return;
            Expr(a.Expression, path + "/" + a.GetType().Name);
            foreach (var arg in a.Arguments) Expr(arg, path + "/" + a.GetType().Name + ".arg");
        }

        public void Pat(GraphPattern gp, string path)
        {
            foreach (var p in gp.TriplePatterns)
                switch (p)
                {
                    case BindPattern b: Expr(b.AssignExpression, path + "/BIND"); break;
                    case LetPattern l: Expr(l.AssignExpression, path + "/LET"); break;
                    case FilterPattern f: Expr(f.Filter?.Expression, path + "/FILTER"); break;
                    case SubQueryPattern sq: Query(sq.SubQuery, path + "/subquery"); break;
                }
            foreach (var a in gp.UnplacedAssignments) Expr(a.AssignExpression, path + "/BIND(unplaced)");
            Expr(gp.Filter?.Expression, path + "/FILTER(pattern-level)");
            foreach (var c in gp.ChildGraphPatterns) Pat(c, path + "/{}");
        }
    }
}
