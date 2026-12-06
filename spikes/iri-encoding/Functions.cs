// SPDX-License-Identifier: MPL-2.0
using System.Text;
using VDS.RDF;
using VDS.RDF.Nodes;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Expressions;
using VDS.RDF.Query.Expressions.Functions;

/// Option (b). Functions of our own that stand in for STR, IRI, URI, ENCODE_FOR_URI and the cast to xsd:string, registered with the engine as the store registers its ENCODE_FOR_URI. STR and the cast decode, IRI encodes, and IRI carries the query's base in its own IRI, so no argument has to be added to the call.
static class Fn
{
    /// A placeholder, as the codec's prefix is.
    public const string Ns = "https://example.org/fn/";
    public const string Str = Ns + "str";
    public const string StringCast = Ns + "string";
    public const string EncodeForUri = Ns + "encode-for-uri";
    public const string Iri = Ns + "iri";

    /// A seeded fault: our STR gives the held form and does not decode.
    public static bool FaultStrNoDecode;

    public static string IriWithBase(string baseIri) => baseIri == null ? Iri : Iri + "/" + Convert.ToHexStringLower(Encoding.UTF8.GetBytes(baseIri));

    static readonly object Gate = new();
    static bool registered;

    public static void Register()
    {
        lock (Gate)
        {
            if (registered) return;
            SparqlExpressionFactory.AddCustomFactory(new Factory());
            registered = true;
        }
    }

    sealed class Factory : ISparqlCustomExpressionFactory
    {
        public bool TryCreateExpression(Uri u, List<ISparqlExpression> args, Dictionary<string, ISparqlExpression> scalar, out ISparqlExpression expr)
        {
            expr = null;
            var iri = u.AbsoluteUri;
            if (!iri.StartsWith(Ns, StringComparison.Ordinal)) return false;
            if (args.Count != 1) throw new RdfParseException("Incorrect number of arguments for <" + iri + ">, expected 1");
            if (iri is Str or StringCast) expr = new Call(iri, args[0], StrOf);
            else if (iri == EncodeForUri) expr = new Call(iri, args[0], n => new StringNode(EncodeForUriOf(TextOf(n))));
            else if (iri == Iri) expr = new Call(iri, args[0], n => IriOf(n, null));
            else if (iri.StartsWith(Iri + "/", StringComparison.Ordinal))
            {
                var baseIri = Encoding.UTF8.GetString(Convert.FromHexString(iri[(Iri.Length + 1)..]));
                expr = new Call(iri, args[0], n => IriOf(n, baseIri));
            }
            else return false;
            return true;
        }

        public IEnumerable<Uri> AvailableExtensionFunctions => [new(Str), new(StringCast), new(EncodeForUri), new(Iri)];
        public IEnumerable<Uri> AvailableExtensionAggregates => [];
    }

    /// STR as SPARQL 1.1 section 17.4.2.5 defines it, over the IRI as written.
    static IValuedNode StrOf(INode n) => n switch
    {
        IUriNode u => new StringNode(FaultStrNoDecode ? u.Uri.OriginalString : Codec.Decode(u.Uri.OriginalString)),
        ILiteralNode l => new StringNode(l.Value),
        _ => throw new RdfQueryException("STR of a blank node or no value"),
    };

    /// IRI as SPARQL 1.1 section 17.4.2.8 defines it. An IRI is given back as it is. A simple or xsd:string literal is resolved against the base and held through the codec. Anything else, or text that is not an absolute IRI, is a type error.
    static IValuedNode IriOf(INode n, string baseIri)
    {
        if (n is IUriNode) return n.AsValuedNode();
        var text = TextOf(n);
        string full;
        try { full = Resolve.Against(baseIri, text); }
        catch (NotSupportedException e) { throw new RdfQueryException(e.Message); }
        if (!Codec.IsIri(full)) throw new RdfQueryException("IRI() of text that is not an IRI");
        return new UriNode(new Uri(Codec.Encode(full))).AsValuedNode();
    }

    static string TextOf(INode n) => n is ILiteralNode l && l.Language == "" && (l.DataType == null || l.DataType.AbsoluteUri == Rewrite.Xsd)
        ? l.Value
        : throw new RdfQueryException("a simple or xsd:string literal is needed");

    static string EncodeForUriOf(string s)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(s))
            sb.Append(b is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9' or (byte)'-' or (byte)'_' or (byte)'.' or (byte)'~' ? ((char)b).ToString() : $"%{b:X2}");
        return sb.ToString();
    }

    /// One argument, evaluated through the processor the engine gives, and a function of its value. A type error is raised as the engine's own functions raise it, so BIND leaves the variable unbound and FILTER drops the row.
    sealed class Call(string iri, ISparqlExpression inner, Func<INode, IValuedNode> f) : ISparqlExpression
    {
        public TResult Accept<TResult, TContext, TBinding>(ISparqlExpressionProcessor<TResult, TContext, TBinding> processor, TContext context, TBinding binding)
        {
            if (processor is not ISparqlExpressionProcessor<IValuedNode, TContext, TBinding> valued)
                throw new NotSupportedException("a processor that returns IValuedNode is needed");
            var arg = inner.Accept(valued, context, binding) ?? throw new RdfQueryException("no value");
            return (TResult)(object)f(arg);
        }

        public T Accept<T>(ISparqlExpressionVisitor<T> visitor) => visitor.VisitUnknownFunction(new UnknownFunction(new Uri(iri), inner));
        public IEnumerable<string> Variables => inner.Variables;
        public SparqlExpressionType Type => SparqlExpressionType.Function;
        public string Functor => iri;
        public IEnumerable<ISparqlExpression> Arguments => [inner];
        public ISparqlExpression Transform(IExpressionTransformer t) => new Call(iri, t.Transform(inner), f);
        public bool CanParallelise => inner.CanParallelise;
        public override string ToString() => "<" + iri + ">(" + inner + ")";
    }
}
