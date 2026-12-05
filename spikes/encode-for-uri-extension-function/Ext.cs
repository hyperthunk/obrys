// SPDX-License-Identifier: MPL-2.0
using System.Text;
using VDS.RDF;
using VDS.RDF.Nodes;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Expressions;
using VDS.RDF.Query.Expressions.Functions;

/// <summary>Constants for the extension function and the two built-in IRIs it replaces.</summary>
static class Fn
{
    public const string Iri = "urn:example:fn:encode-for-uri";
    public const string XPathIri = "http://www.w3.org/2005/xpath-functions#encode-for-uri";
    public const string SparqlNsIri = "http://www.w3.org/ns/sparql#ENCODE_FOR_URI"; // SparqlBuiltInFunctionFactory also accepts this, any case
}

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

    /// <summary>Argument rules: a string literal (simple, xsd:string or language-tagged). Anything else is a type error (RdfQueryException), which BIND turns into unbound and FILTER into a dropped row.</summary>
    public static string ArgumentString(object inner)
    {
        if (inner is ILiteralNode lit)
        {
            string dt = lit.DataType?.AbsoluteUri;
            if (dt == null || dt == "http://www.w3.org/2001/XMLSchema#string" || dt == "http://www.w3.org/1999/02/22-rdf-syntax-ns#langString") return lit.Value;
            throw new RdfQueryException("encode-for-uri needs a string literal, got datatype " + dt);
        }
        if (inner == null) throw new RdfQueryException("encode-for-uri of an unbound value");
        throw new RdfQueryException("encode-for-uri needs a literal");
    }
}

/// <summary>
/// The extension function as an expression. It implements the public ISparqlExpression interface directly.
/// The engine has no processor method for custom functions, so Accept evaluates the argument through the processor it is given
/// and computes the result itself. That works for any processor whose result type is IValuedNode (the Leviathan one).
/// </summary>
sealed class ExtEncodeForUri : ISparqlExpression
{
    public static int TransformCalls, VariablesCalls, ArgumentsCalls, CanParCalls; // counters for question 5 only
    public static string Quirk = ""; // experiment switch for question 5 only: "novars", "noargs", "transform-throws", "transform-this", "noparallel"
    public ISparqlExpression Inner { get; }
    public ExtEncodeForUri(ISparqlExpression inner) { Inner = inner; }

    public TResult Accept<TResult, TContext, TBinding>(ISparqlExpressionProcessor<TResult, TContext, TBinding> processor, TContext context, TBinding binding)
    {
        if ((object)processor is ISparqlExpressionProcessor<IValuedNode, TContext, TBinding> p)
        {
            IValuedNode arg = Inner.Accept(p, context, binding);
            return (TResult)(object)new StringNode(Rfc3986.Encode(Rfc3986.ArgumentString(arg)));
        }
        throw new NotSupportedException("urn:example:fn:encode-for-uri needs a processor that returns IValuedNode, got " + processor.GetType());
    }

    // Visitors have no extension-function hook either. UnknownFunction is the node type that carries a function IRI and arguments.
    public T Accept<T>(ISparqlExpressionVisitor<T> visitor) => visitor.VisitUnknownFunction(new UnknownFunction(new Uri(Fn.Iri), Inner));
    public IEnumerable<string> Variables { get { Interlocked.Increment(ref VariablesCalls); return Quirk == "novars" ? [] : Inner.Variables; } }
    public SparqlExpressionType Type => SparqlExpressionType.Function;
    public string Functor => Fn.Iri;
    public IEnumerable<ISparqlExpression> Arguments { get { Interlocked.Increment(ref ArgumentsCalls); return Quirk == "noargs" ? [] : [Inner]; } }
    public ISparqlExpression Transform(IExpressionTransformer transformer)
        => Interlocked.Increment(ref TransformCalls) < 0 ? null : Quirk == "transform-throws" ? throw new NotImplementedException("Transform") : Quirk == "transform-this" ? this : new ExtEncodeForUri(transformer.Transform(Inner));
    public bool CanParallelise { get { Interlocked.Increment(ref CanParCalls); return Quirk == "noparallel" ? false : Inner.CanParallelise; } }
    public override string ToString() => "<" + Fn.Iri + ">(" + Inner + ")";
}

/// <summary>The factory a parser consults for the function IRI. Registration is needed at parse time only.</summary>
sealed class ExtFactory : ISparqlCustomExpressionFactory
{
    public bool TryCreateExpression(Uri u, List<ISparqlExpression> args, Dictionary<string, ISparqlExpression> scalarArguments, out ISparqlExpression expr)
    {
        expr = null;
        if (u.AbsoluteUri != Fn.Iri) return false;
        if (args.Count != 1) throw new RdfParseException("Incorrect number of arguments for <" + Fn.Iri + ">, expected 1");
        expr = new ExtEncodeForUri(args[0]);
        return true;
    }
    public IEnumerable<Uri> AvailableExtensionFunctions => [new Uri(Fn.Iri)];
    public IEnumerable<Uri> AvailableExtensionAggregates => [];
}

/// <summary>Experiment only (method a): a factory that claims the built-in IRI forms, to see whether a registered factory can pre-empt the built-in one.</summary>
sealed class HijackFactory : ISparqlCustomExpressionFactory
{
    public bool TryCreateExpression(Uri u, List<ISparqlExpression> args, Dictionary<string, ISparqlExpression> scalarArguments, out ISparqlExpression expr)
    {
        expr = null;
        if (args.Count != 1) return false;
        if (u.AbsoluteUri == Fn.XPathIri || string.Equals(u.AbsoluteUri, Fn.SparqlNsIri, StringComparison.OrdinalIgnoreCase)) { expr = new ExtEncodeForUri(args[0]); return true; }
        return false;
    }
    public IEnumerable<Uri> AvailableExtensionFunctions => [];
    public IEnumerable<Uri> AvailableExtensionAggregates => [];
}
