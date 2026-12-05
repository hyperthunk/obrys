// SPDX-License-Identifier: MPL-2.0
using VDS.RDF;
using VDS.RDF.Query;
using VDS.RDF.Query.Aggregates;
using VDS.RDF.Query.Aggregates.XPath;
using VDS.RDF.Query.Algebra;
using VDS.RDF.Query.Expressions;
using VDS.RDF.Query.Expressions.Functions.Sparql.Boolean;
using VDS.RDF.Query.Expressions.Primary;
using VDS.RDF.Query.Filters;
using VDS.RDF.Query.Grouping;
using VDS.RDF.Query.Optimisation;
using VDS.RDF.Query.Ordering;
using VDS.RDF.Query.Patterns;
using VDS.RDF.Update;
using VDS.RDF.Update.Commands;
using Sp = VDS.RDF.Query.Expressions.Functions.Sparql.String;
using XP = VDS.RDF.Query.Expressions.Functions.XPath.String;

/// <summary>
/// Finds every ENCODE_FOR_URI object (either class) that is not one of our fixed subclasses.
/// Subqueries are followed only when an optimiser list is given, by asking the subquery for its own algebra the way the engine will.
/// </summary>
static class Guard
{
    public static bool Has(ISparqlExpression e) { var h = new List<string>(); new Walk(h, null).Expr(e, ""); return h.Count > 0; }
    public static bool Has(ISparqlAggregate a) { var h = new List<string>(); new Walk(h, null).Agg(a, ""); return h.Count > 0; }

    /// <summary>Residuals in an algebra as the engine will evaluate it. Pass the optimiser list to follow subqueries.</summary>
    public static List<string> Find(ISparqlAlgebra a, IEnumerable<IAlgebraOptimiser> subqueryOptimisers = null, bool subqueryOptimise = true)
    {
        var h = new List<string>(); new Walk(h, subqueryOptimisers, subqueryOptimise).Alg(a, "algebra"); return h;
    }

    /// <summary>Pre-flight for a query: compute the algebra exactly as LeviathanQueryProcessor does, then walk it.</summary>
    public static List<string> CheckQuery(SparqlQuery q, IEnumerable<IAlgebraOptimiser> optimisers, bool algebraOptimisation = true)
    {
        // the processor passes its option list as it is and ToAlgebra substitutes the default list for null
        var h = Find(q.ToAlgebra(algebraOptimisation, optimisers), optimisers ?? SparqlOptimiser.Default.AlgebraOptimisers, algebraOptimisation);
        h.AddRange(QueryClauses(q));
        return h;
    }

    /// <summary>
    /// GROUP BY, HAVING and ORDER BY as the engine evaluates them. LeviathanQueryProcessor.ProcessGroupBy/ProcessHaving/ProcessOrderBy
    /// take them from the SparqlQuery object whenever a query is set on the context, never from the algebra node,
    /// so no algebra optimiser can change them.
    /// </summary>
    public static List<string> QueryClauses(SparqlQuery q)
    {
        var h = new List<string>(); var w = new Walk(h, null);
        for (var gb = q.GroupBy; gb != null; gb = gb.Child) w.Expr(gb.Expression, "query.GROUP BY");
        if (q.Having != null) w.Expr(q.Having.Expression, "query.HAVING");
        for (var ob = q.OrderBy; ob != null; ob = ob.Child) w.Expr(ob.Expression, "query.ORDER BY");
        return h;
    }

    [ThreadStatic] public static List<string> Pending;

    /// <summary>Pre-flight for an update: compute each WHERE algebra exactly as LeviathanUpdateProcessor does, then walk it.</summary>
    public static List<string> CheckUpdate(SparqlUpdateCommandSet cmds, IEnumerable<IAlgebraOptimiser> queryOptimisers)
    {
        var all = new List<string>(); int i = 0;
        foreach (var c in cmds.Commands)
        {
            GraphPattern wp = c switch { InsertCommand x => x.WherePattern, DeleteCommand x => x.WherePattern, ModifyCommand x => x.WherePattern, _ => null };
            if (wp != null) all.AddRange(Find(cmds.ApplyAlgebraOptimisers(wp.ToAlgebra()), queryOptimisers).Select(s => $"cmd{i}: {s}"));
            i++;
        }
        return all;
    }

    sealed class Walk
    {
        readonly List<string> _hits; readonly IEnumerable<IAlgebraOptimiser> _sub; readonly bool _optimise;
        public Walk(List<string> hits, IEnumerable<IAlgebraOptimiser> sub, bool optimise = true) { _hits = hits; _sub = sub; _optimise = optimise; }

        public void Expr(ISparqlExpression e, string path)
        {
            switch (e)
            {
                case null: return;
                case FixedEncodeForUri f: Expr(f.InnerExpression, path + "/enc"); return;
                case FixedXPathEncodeForUri f: Expr(f.InnerExpression, path + "/xenc"); return;
                case Sp.EncodeForUriFunction: _hits.Add($"unfixed ENCODE_FOR_URI at {path}"); return;
                case XP.EncodeForUriFunction: _hits.Add($"unfixed xpath encode-for-uri at {path}"); return;
                case GraphPatternTerm g: Pat(g.Pattern, path + "/graphpattern"); return;
                case ExistsFunction x: Pat(x.Pattern, path + (x.MustExist ? "/EXISTS" : "/NOT EXISTS")); return;
                case AggregateTerm at: Agg(at.Aggregate, path + "/aggregate"); return;
            }
            foreach (var arg in e.Arguments) Expr(arg, path + "/" + e.GetType().Name);
        }

        public void Agg(ISparqlAggregate a, string path)
        {
            if (a == null) return;
            Expr(a.Expression, path + "/" + a.GetType().Name);
            if (a is StringJoinAggregate sj) Expr(sj.SeparatorExpression, path + "/separator");
            foreach (var arg in a.Arguments) Expr(arg, path + "/" + a.GetType().Name + ".arg");
        }

        public void Flt(ISparqlFilter f, string path) { if (f != null) Expr(f.Expression, path); }

        void Pats(IEnumerable<ITriplePattern> ps, string path)
        {
            foreach (var p in ps)
                switch (p)
                {
                    case BindPattern b: Expr(b.InnerExpression, path + "/BIND"); break;
                    case LetPattern l: Expr(l.AssignExpression, path + "/LET"); break;
                    case FilterPattern f: Flt(f.Filter, path + "/FILTER"); break;
                    case SubQueryPattern sq: Sub(sq.SubQuery, path + "/subquery"); break;
                }
        }

        void Sub(SparqlQuery q, string path)
        {
            if (_sub == null) return; // the engine optimises the subquery with the same list when it evaluates it
            foreach (var x in QueryClauses(q)) _hits.Add(x + " (in " + path + ")");
            Alg(q.ToAlgebra(_optimise, _sub), path);
        }

        public void Pat(GraphPattern gp, string path)
        {
            Pats(gp.TriplePatterns, path);
            foreach (var a in gp.UnplacedAssignments) Expr(a.AssignExpression, path + "/BIND(unplaced)");
            Flt(gp.Filter, path + "/FILTER(unplaced)");
            foreach (var c in gp.ChildGraphPatterns) Pat(c, path + "/{}");
        }

        public void Alg(ISparqlAlgebra a, string path)
        {
            switch (a)
            {
                case null: return;
                case RefusedAlgebra r: _hits.Add($"refused at {path}: {r.Reason}"); return;
                case IBgp b: Pats(b.TriplePatterns, path + "/" + a.GetType().Name); return;
                case Extend e: Expr(e.AssignExpression, path + "/Extend(?" + e.VariableName + ")"); Alg(e.InnerAlgebra, path + "/Extend"); return;
                case Filter f: Flt(f.SparqlFilter, path + "/Filter"); Alg(f.InnerAlgebra, path + "/Filter"); return;
                case LeftJoin lj: Flt(lj.Filter, path + "/LeftJoin.filter"); Alg(lj.Lhs, path + "/LeftJoin.L"); Alg(lj.Rhs, path + "/LeftJoin.R"); return;
                case FilteredProduct fp: Expr(fp.FilterExpression, path + "/FilteredProduct"); Alg(fp.Lhs, path + "/FilteredProduct.L"); Alg(fp.Rhs, path + "/FilteredProduct.R"); return;
                case GroupBy g:
                    for (var gb = g.Grouping; gb != null; gb = gb.Child) Expr(gb.Expression, path + "/GroupBy");
                    foreach (var v in g.Aggregates) Agg(v.Aggregate, path + "/GroupBy.agg(?" + v.Name + ")");
                    Alg(g.InnerAlgebra, path + "/GroupBy"); return;
                case Having h: Flt(h.HavingClause, path + "/Having"); Alg(h.InnerAlgebra, path + "/Having"); return;
                case OrderBy o:
                    for (var ob = o.Ordering; ob != null; ob = ob.Child) Expr(ob.Expression, path + "/OrderBy");
                    Alg(o.InnerAlgebra, path + "/OrderBy"); return;
                case Select s: Alg(s.InnerAlgebra, path + "/Select"); return; // Select only names variables, it evaluates nothing
                case SubQuery sq: Sub(sq.Query, path + "/SubQuery"); return;
                case Service: return; // out of scope
                case IAbstractJoin j: Alg(j.Lhs, path + "/" + a.GetType().Name + ".L"); Alg(j.Rhs, path + "/" + a.GetType().Name + ".R"); return;
                case IUnaryOperator u: Alg(u.InnerAlgebra, path + "/" + a.GetType().Name); return;
                default: return;
            }
        }
    }
}

/// <summary>Runs last in a pipeline. If any residual remains it replaces the algebra with one that fails when evaluated.</summary>
sealed class EncodeVerifier : IAlgebraOptimiser
{
    public bool UnsafeOptimisation { get; set; }
    public bool IsApplicable(SparqlQuery q) { Guard.Pending = Guard.QueryClauses(q); return true; }
    public bool IsApplicable(SparqlUpdateCommandSet cmds) { Guard.Pending = null; return true; }
    public ISparqlAlgebra Optimise(ISparqlAlgebra algebra)
    {
        if (algebra is RefusedAlgebra) return algebra;
        List<string> hits;
        try { hits = Guard.Find(algebra); if (Guard.Pending != null) hits.AddRange(Guard.Pending); }
        catch (Exception e) { return new RefusedAlgebra("verifier failed: " + e.Message); }
        return hits.Count == 0 ? algebra : new RefusedAlgebra(string.Join("; ", hits));
    }
}
