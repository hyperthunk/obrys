// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.Text;
using VDS.RDF;
using VDS.RDF.Nodes;
using VDS.RDF.Query;
using VDS.RDF.Query.Aggregates;
using VDS.RDF.Query.Aggregates.Leviathan;
using VDS.RDF.Query.Aggregates.Sparql;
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
using Sp = VDS.RDF.Query.Expressions.Functions.Sparql.String;
using XP = VDS.RDF.Query.Expressions.Functions.XPath.String;

/// <summary>fn:encode-for-uri over a string: UTF-8, every byte outside A-Z a-z 0-9 - _ . ~ as %XX (upper-case hex).</summary>
static class Rfc3986
{
    public static string Encode(string s)
    {
        var sb = new StringBuilder(s.Length * 3);
        foreach (byte b in new UTF8Encoding(false, false).GetBytes(s))
        {
            if ((b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z') || (b >= '0' && b <= '9') || b == '-' || b == '_' || b == '.' || b == '~') sb.Append((char)b);
            else sb.Append('%').Append(b.ToString("X2"));
        }
        return sb.ToString();
    }

    /// <summary>The argument rules of fn:encode-for-uri. Anything else is a type error, which the engine reports as RdfQueryException (BIND leaves the variable unbound, FILTER drops the row).</summary>
    public static string ArgumentString(object inner)
    {
        if (inner is ILiteralNode lit)
        {
            string dt = lit.DataType?.AbsoluteUri;
            if (dt == null || dt == "http://www.w3.org/2001/XMLSchema#string" || dt == "http://www.w3.org/1999/02/22-rdf-syntax-ns#langString") return lit.Value;
            throw new RdfQueryException("ENCODE_FOR_URI needs a string literal, got datatype " + dt);
        }
        if (inner == null) throw new RdfQueryException("ENCODE_FOR_URI of an unbound value");
        throw new RdfQueryException("ENCODE_FOR_URI needs a literal");
    }
}

sealed class FixedEncodeForUri : Sp.EncodeForUriFunction
{
    public FixedEncodeForUri(ISparqlExpression inner) : base(inner) { }
    public override TResult Accept<TResult, TContext, TBinding>(ISparqlExpressionProcessor<TResult, TContext, TBinding> processor, TContext context, TBinding binding)
    {
        if (!typeof(TResult).IsAssignableFrom(typeof(StringNode))) return base.Accept(processor, context, binding);
        object inner = InnerExpression.Accept(processor, context, binding);
        return (TResult)(object)new StringNode(Rfc3986.Encode(Rfc3986.ArgumentString(inner)));
    }
    public override ISparqlExpression Transform(IExpressionTransformer transformer) => new FixedEncodeForUri(transformer.Transform(InnerExpression));
}

sealed class FixedXPathEncodeForUri : XP.EncodeForUriFunction
{
    public FixedXPathEncodeForUri(ISparqlExpression inner) : base(inner) { }
    public override TResult Accept<TResult, TContext, TBinding>(ISparqlExpressionProcessor<TResult, TContext, TBinding> processor, TContext context, TBinding binding)
    {
        if (!typeof(TResult).IsAssignableFrom(typeof(StringNode))) return base.Accept(processor, context, binding);
        object inner = InnerExpression.Accept(processor, context, binding);
        return (TResult)(object)new StringNode(Rfc3986.Encode(Rfc3986.ArgumentString(inner)));
    }
    public override ISparqlExpression Transform(IExpressionTransformer transformer) => new FixedXPathEncodeForUri(transformer.Transform(InnerExpression));
}

/// <summary>An algebra node that fails when evaluated. Returned instead of throwing from an optimiser, because the engine swallows optimiser exceptions.</summary>
sealed class RefusedAlgebra : ISparqlAlgebra
{
    public string Reason { get; }
    public RefusedAlgebra(string reason) { Reason = reason; }
    public IEnumerable<string> Variables => [];
    public IEnumerable<string> FloatingVariables => [];
    public IEnumerable<string> FixedVariables => [];
    public SparqlQuery ToQuery() => throw new EncodeRefusedException(Reason);
    public GraphPattern ToGraphPattern() => throw new EncodeRefusedException(Reason);
    public T Accept<T>(ISparqlAlgebraVisitor<T> visitor) => throw new EncodeRefusedException(Reason);
    public TResult Accept<TResult, TContext>(ISparqlQueryAlgebraProcessor<TResult, TContext> processor, TContext context) => throw new EncodeRefusedException(Reason);
    public override string ToString() => "Refused(" + Reason + ")";
}

/// <summary>Not an RdfQueryException on purpose, so no engine catch block treats it as a row-level evaluation error.</summary>
sealed class EncodeRefusedException : Exception { public EncodeRefusedException(string m) : base(m) { } }

sealed class EncodeFix : IAlgebraOptimiser, IExpressionTransformer
{
    public static readonly ConcurrentQueue<string> Failures = new();
    public bool UnsafeOptimisation { get; set; }
    public bool IsApplicable(SparqlQuery q) { Guard.Pending = Guard.QueryClauses(q); return true; }
    public bool IsApplicable(SparqlUpdateCommandSet cmds) { Guard.Pending = null; return true; }

    public ISparqlAlgebra Optimise(ISparqlAlgebra algebra)
    {
        // GROUP BY, HAVING and ORDER BY are evaluated from the SparqlQuery object (see Guard.QueryClauses), which an optimiser cannot change.
        if (Guard.Pending is { Count: > 0 } p) return new RefusedAlgebra("cannot rewrite: " + string.Join("; ", p));
        try { return Rw(algebra); }
        catch (Exception e)
        {
            Failures.Enqueue(e.GetType().Name + ": " + e.Message);
            return new RefusedAlgebra("EncodeFix could not rewrite " + algebra.GetType().Name + ": " + e.Message);
        }
    }

    // ---- algebra -------------------------------------------------------------------------------------------
    ISparqlAlgebra Rw(ISparqlAlgebra a)
    {
        switch (a)
        {
            case RefusedAlgebra: return a;
            case LazyBgp lb: { var ps = Pats(lb.TriplePatterns, out bool ch); return ch ? new LazyBgp(ps, lb.RequiredResults) : a; }
            case AskBgp ab: { var ps = Pats(ab.TriplePatterns, out bool ch); return ch ? new AskBgp(ps) : a; }
            case Bgp b when b.GetType() == typeof(Bgp): { var ps = Pats(b.TriplePatterns, out bool ch); return ch ? new Bgp(ps) : a; }
            case IBgp: throw new NotSupportedException("unknown IBgp implementation " + a.GetType().FullName);
            case Extend e: return new Extend(Rw(e.InnerAlgebra), Transform(e.AssignExpression), e.VariableName);
            case Filter f: return new Filter(Rw(f.InnerAlgebra), Flt(f.SparqlFilter));
            case LeftJoin lj: return new LeftJoin(Rw(lj.Lhs), Rw(lj.Rhs), Flt(lj.Filter));
            case FilteredProduct fp: return new FilteredProduct(Rw(fp.Lhs), Rw(fp.Rhs), Transform(fp.FilterExpression));
            case GroupBy g: return new GroupBy(Rw(g.InnerAlgebra), RwGroup(g.Grouping), g.Aggregates.Select(RwVar).ToList());
            case Having h: return new Having(Rw(h.InnerAlgebra), Flt(h.HavingClause));
            case OrderBy o: return new OrderBy(Rw(o.InnerAlgebra), RwOrder(o.Ordering));
            case Select s: return new Select(Rw(s.InnerAlgebra), s.IsSelectAll, s.SparqlVariables);
            case Service: return a; // out of scope: the text is sent to a remote endpoint
            case IAbstractJoin j: return j.Transform(this);
            case IUnaryOperator u: return u.Transform(this); // Graph, Minus-free unary ops, Distinct, Reduced, Slice, Ask, PropertyFunction, Identity/SameTermFilter
            default: return a; // terminal operators with no expression: Bindings, Table, paths, NullOperator, SelectDistinctGraphs, AskAnyTriples, SubQuery
        }
    }

    List<ITriplePattern> Pats(IEnumerable<ITriplePattern> ps, out bool changed)
    {
        var list = new List<ITriplePattern>(); changed = false;
        foreach (var p in ps) { var q = Pat(p); if (!ReferenceEquals(p, q)) changed = true; list.Add(q); }
        return list;
    }

    ITriplePattern Pat(ITriplePattern p) => p switch
    {
        BindPattern b when Guard.Has(b.InnerExpression) => new BindPattern(b.VariableName, Transform(b.InnerExpression)),
        LetPattern l when Guard.Has(l.AssignExpression) => new LetPattern(l.VariableName, Transform(l.AssignExpression)),
        FilterPattern f when Guard.Has(f.Filter.Expression) => new FilterPattern(new UnaryExpressionFilter(Transform(f.Filter.Expression))),
        _ => p, // SubQueryPattern: its query is optimised with the same optimiser list when evaluated
    };

    ISparqlFilter Flt(ISparqlFilter f) => f != null && Guard.Has(f.Expression) ? new UnaryExpressionFilter(Transform(f.Expression)) : f;

    ISparqlGroupBy RwGroup(ISparqlGroupBy g)
    {
        if (g == null) return null;
        ISparqlGroupBy child = RwGroup(g.Child);
        ISparqlGroupBy self = g;
        if (g is GroupByExpression ge && Guard.Has(ge.Expression)) self = new GroupByExpression(Transform(ge.Expression)) { AssignVariable = g.AssignVariable };
        else if (!ReferenceEquals(child, g.Child)) self = g is GroupByVariable gv ? new GroupByVariable(gv.Variables.First(), g.AssignVariable) : throw new NotSupportedException("group by class " + g.GetType().Name);
        if (!ReferenceEquals(self, g) || !ReferenceEquals(child, g.Child)) self.Child = child;
        return self;
    }

    ISparqlOrderBy RwOrder(ISparqlOrderBy o)
    {
        if (o == null) return null;
        ISparqlOrderBy child = RwOrder(o.Child);
        ISparqlOrderBy self = o;
        if (o is OrderByExpression oe && Guard.Has(oe.Expression)) self = new OrderByExpression(Transform(oe.Expression)) { Descending = o.Descending };
        else if (!ReferenceEquals(child, o.Child)) self = o is OrderByVariable ov ? new OrderByVariable(ov.Variables.First()) { Descending = o.Descending } : throw new NotSupportedException("order by class " + o.GetType().Name);
        if (!ReferenceEquals(self, o) || !ReferenceEquals(child, o.Child)) self.Child = child;
        return self;
    }

    SparqlVariable RwVar(SparqlVariable v) => v.IsAggregate && Guard.Has(v.Aggregate) ? new SparqlVariable(v.Name, RwAgg(v.Aggregate)) : v;

    ISparqlAggregate RwAgg(ISparqlAggregate a)
    {
        if (!Guard.Has(a)) return a;
        ISparqlExpression e = Transform(a.Expression);
        bool d = (a as BaseAggregate)?.Distinct ?? false;
        switch (a)
        {
            case GroupConcatAggregate gc: return new GroupConcatAggregate(e, Transform(gc.SeparatorExpression), d);
            case StringJoinAggregate sj: return new StringJoinAggregate(e, Transform(sj.SeparatorExpression));
            case AverageAggregate: return new AverageAggregate(e, d);
            case SumAggregate: return new SumAggregate(e, d);
            case MaxAggregate: return new MaxAggregate(e, d);
            case MinAggregate: return new MinAggregate(e, d);
            case SampleAggregate: return new SampleAggregate(e);
            case CountDistinctAggregate: return new CountDistinctAggregate(e);
            case CountAggregate: return new CountAggregate(e);
            case AllAggregate: return new AllAggregate(e, d);
            case AnyAggregate: return new AnyAggregate(e, d);
            case NoneAggregate: return new NoneAggregate(e, d);
            case MedianAggregate: return new MedianAggregate(e, d);
            case ModeAggregate: return new ModeAggregate(e, d);
            case NumericMaxAggregate: return new NumericMaxAggregate(e, d);
            case NumericMinAggregate: return new NumericMinAggregate(e, d);
            default: throw new NotSupportedException("aggregate class " + a.GetType().FullName);
        }
    }

    // ---- expressions ---------------------------------------------------------------------------------------
    public ISparqlExpression Transform(ISparqlExpression expr)
    {
        switch (expr)
        {
            case null: return null;
            case FixedEncodeForUri or FixedXPathEncodeForUri: return expr;
            case Sp.EncodeForUriFunction f: return new FixedEncodeForUri(Transform(f.InnerExpression));
            case XP.EncodeForUriFunction f: return new FixedXPathEncodeForUri(Transform(f.InnerExpression));
            case GraphPatternTerm g: RwPatternInPlace(g.Pattern); return g;
            case ExistsFunction x: RwPatternInPlace(x.Pattern); return x;
            case AggregateTerm at: return new AggregateTerm(RwAgg(at.Aggregate));
            default: return expr.Type == SparqlExpressionType.Primary ? expr : expr.Transform(this);
        }
    }

    /// <summary>
    /// The engine evaluates EXISTS / NOT EXISTS with <c>exists.Pattern.ToAlgebra()</c> at run time and applies no optimiser
    /// (LeviathanExpressionProcessor.EvaluateExistsPattern, "REQ: Optimise the algebra here"), and a GraphPattern cannot be copied
    /// (internal copy constructor, internal flag setters). So the pattern is rewritten in place.
    /// </summary>
    void RwPatternInPlace(GraphPattern gp)
    {
        var tps = gp.TriplePatterns;
        for (int i = 0; i < tps.Count; i++) tps[i] = Pat(tps[i]);
        foreach (var child in gp.ChildGraphPatterns) RwPatternInPlace(child);
        if (gp.UnplacedFilters is List<ISparqlFilter> uf) { for (int i = 0; i < uf.Count; i++) uf[i] = Flt(uf[i]); }
        else if (gp.UnplacedFilters.Any(f => Guard.Has(f.Expression))) throw new NotSupportedException("GraphPattern.UnplacedFilters is not a List");
        if (gp.UnplacedAssignments is List<IAssignmentPattern> ua)
        {
            for (int i = 0; i < ua.Count; i++)
                ua[i] = ua[i] switch
                {
                    BindPattern b when Guard.Has(b.InnerExpression) => new BindPattern(b.VariableName, Transform(b.InnerExpression)),
                    LetPattern l when Guard.Has(l.AssignExpression) => new LetPattern(l.VariableName, Transform(l.AssignExpression)),
                    var other => other,
                };
        }
        else if (gp.UnplacedAssignments.Any(a => Guard.Has(a.AssignExpression))) throw new NotSupportedException("GraphPattern.UnplacedAssignments is not a List");
    }
}
