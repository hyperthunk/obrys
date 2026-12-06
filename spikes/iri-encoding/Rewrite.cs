// SPDX-License-Identifier: MPL-2.0
using System.Text;
using VDS.RDF.Parsing;
using VDS.RDF.Parsing.Tokens;

enum Lang { Turtle, TriG, NQuads, Sparql }

/// Rewrites Turtle, TriG, N-Quads or SPARQL text so that every IRI reaches the engine in its held form, at the spans the engine's own tokeniser reports and nowhere else. A relative IRI is resolved here against the base in force, a \u escape in an IRI and an escape in a local name are read here, and every prefixed name is written out in full. With Functions set, option (b), the built-in STR, IRI, URI and ENCODE_FOR_URI, and the casts to xsd:string, are replaced by calls of our functions. Each cut is checked against the text it should hold, and a mismatch or an input this pass cannot read is refused with an exception, never passed on.
static class Rewrite
{
    public static bool Functions;

    /// A seeded fault: the IRI is taken from the token's value as the engine read it, and the text is not checked against it.
    public static bool FaultTrustTokenValue;

    public const string Xsd = "http://www.w3.org/2001/XMLSchema#string";
    public const string XPathEncode = "http://www.w3.org/2005/xpath-functions#encode-for-uri";

    public static string Text(string text, Lang lang)
    {
        var reader = new StringReader(text);
        ITokeniser tk = lang switch
        {
            Lang.Turtle => new TurtleTokeniser(reader, TurtleSyntax.W3C),
            Lang.TriG => new TurtleTokeniser(reader, TurtleSyntax.W3C, false, true),
            Lang.NQuads => new NTriplesTokeniser(reader, NTriplesSyntax.Rdf11),
            _ => new SparqlTokeniser(reader, SparqlQuerySyntax.Sparql_1_1),
        };
        var lineStart = new List<int> { 0, 0 };
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n') lineStart.Add(i + 1);
        int Off(int line, int pos) => lineStart[line] + pos - 1;

        var cuts = new List<(int from, int to, string with)>();
        var prefixes = new Dictionary<string, string>();
        string baseIri = null, pendingPrefix = null;
        bool pendingBase = false, afterPrefixDirective = false;
        // An IRI that names a built-in and waits for the next token, which decides whether it is a call.
        (int from, int to, string term, string fn)? candidate = null;
        // GROUP_CONCAT reads the string form of each value, so with Functions its argument is wrapped in our STR. The depth of brackets finds where the argument ends.
        int depth = 0, groupConcatDepth = -1;
        bool groupConcatPending = false, groupConcatFirst = false;

        IToken t;
        do
        {
            t = tk.GetNextToken();
            if (t.TokenType == Token.COMMENT) continue;
            if (candidate is { } c)
            {
                cuts.Add((c.from, c.to, t.TokenType == Token.LEFTBRACKET ? "<" + c.fn + ">" : c.term));
                candidate = null;
            }
            int from = Off(t.StartLine, t.StartPosition), to = Off(t.EndLine, t.EndPosition);
            if (groupConcatFirst)
            {
                cuts.Add(t.TokenType == Token.DISTINCT ? (to, to, "<" + Fn.Str + ">(") : (from, from, "<" + Fn.Str + ">("));
                groupConcatFirst = false;
            }
            if (t.TokenType == Token.LEFTBRACKET)
            {
                depth++;
                if (groupConcatPending) { groupConcatDepth = depth; groupConcatPending = false; groupConcatFirst = true; }
            }
            else if (t.TokenType is Token.RIGHTBRACKET or Token.SEMICOLON && depth == groupConcatDepth)
            {
                cuts.Add((from, from, ")"));
                groupConcatDepth = -1;
            }
            if (t.TokenType == Token.RIGHTBRACKET) depth--;
            switch (t.TokenType)
            {
                case Token.GROUPCONCAT when Functions:
                    groupConcatPending = true;
                    break;
                case Token.BASEDIRECTIVE:
                    pendingBase = true;
                    break;
                case Token.PREFIXDIRECTIVE:
                    afterPrefixDirective = true;
                    break;
                case Token.PREFIX when afterPrefixDirective:
                    pendingPrefix = t.Value;
                    afterPrefixDirective = false;
                    break;
                case Token.URI:
                case Token.DATATYPE when t.Value.StartsWith('<'):
                {
                    var value = t.TokenType == Token.URI ? t.Value : t.Value[1..^1];
                    var (start, end, written) = IriAt(text, from, value);
                    var full = Resolve.Against(baseIri, written);
                    if (pendingBase) { baseIri = full; pendingBase = false; }
                    else if (pendingPrefix != null) { prefixes[pendingPrefix] = full; pendingPrefix = null; }
                    if (!Codec.IsIri(full)) throw new NotSupportedException("not an absolute IRI: " + Show(full));
                    var term = "<" + Codec.Encode(full) + ">";
                    var fn = Functions && t.TokenType == Token.URI ? Function(full) : null;
                    if (fn != null) candidate = (start, end, term, fn);
                    else if (term != text[start..end]) cuts.Add((start, end, term));
                    break;
                }
                case Token.QNAME:
                case Token.DATATYPE:
                {
                    var raw = text[from..to];
                    int colon = raw.IndexOf(':');
                    if (colon < 0 || !(raw == t.Value || Resolve.LocalName(raw) == t.Value || FaultTrustTokenValue))
                        throw new InvalidOperationException($"prefixed name span [{from},{to}) holds {Show(raw)}, the token {Show(t.Value)}");
                    if (!prefixes.TryGetValue(raw[..(colon + 1)], out var ns)) break;
                    var full = ns + Resolve.LocalName(raw[(colon + 1)..]);
                    if (!Codec.IsIri(full)) throw new NotSupportedException("not an absolute IRI: " + Show(full));
                    var term = "<" + Codec.Encode(full) + ">";
                    var fn = Functions && t.TokenType == Token.QNAME ? Function(full) : null;
                    if (fn != null) candidate = (from, to, term, fn);
                    else cuts.Add((from, to, term));
                    break;
                }
                case Token.STR or Token.IRI or Token.URIFUNC or Token.ENCODEFORURI when Functions:
                {
                    var raw = text[from..to];
                    var expected = t.TokenType switch { Token.STR => "STR", Token.IRI => "IRI", Token.URIFUNC => "URI", _ => "ENCODE_FOR_URI" };
                    if (!raw.Equals(expected, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"keyword span [{from},{to}) holds {Show(raw)}, expected {expected}");
                    var fn = t.TokenType switch
                    {
                        Token.STR => Fn.Str,
                        Token.ENCODEFORURI => Fn.EncodeForUri,
                        _ => Fn.IriWithBase(baseIri),
                    };
                    cuts.Add((from, to, "<" + fn + ">"));
                    break;
                }
            }
        } while (t.TokenType != Token.EOF);

        var sb = new StringBuilder(text.Length + cuts.Count * 64);
        int at = 0;
        foreach (var (from, to, with) in cuts.OrderBy(x => x.from).ThenBy(x => x.to))
        {
            if (from < at) throw new InvalidOperationException($"overlapping cuts at {from}");
            sb.Append(text, at, from - at).Append(with);
            at = to;
        }
        sb.Append(text, at, text.Length - at);
        return sb.ToString();
    }

    /// Our function for an IRI that names a built-in function or cast, or none.
    static string Function(string iri) => iri switch
    {
        XPathEncode => Fn.EncodeForUri,
        Xsd => Fn.StringCast,
        _ => null,
    };

    /// The span of an IRI with its brackets, and the IRI as written with its escapes read. The tokenisers do not agree on whether a reported span includes the brackets, so the bracket is looked for at and next to the reported start. The text between the brackets must read as the token's value, or nothing is cut.
    static (int start, int end, string written) IriAt(string text, int from, string value)
    {
        foreach (var start in new[] { from - 1, from, from - 2, from + 1 })
        {
            if (start < 0 || start >= text.Length || text[start] != '<') continue;
            int end = text.IndexOf('>', start + 1);
            if (end < 0) continue;
            var raw = text[(start + 1)..end];
            var written = Resolve.Uchar(raw);
            if (FaultTrustTokenValue) return (start, end + 1, value);
            // The tokeniser reads some escapes into the value and leaves others as written, an escape of an ASCII character among them, so both sides are read before they are compared.
            if (written == Resolve.Uchar(value)) return (start, end + 1, written);
        }
        throw new InvalidOperationException($"IRI span at {from} does not hold <{Show(value)}>");
    }

    public static string Show(string s)
    {
        var b = new StringBuilder();
        foreach (var r in s.EnumerateRunes()) b.Append(r.Value < 128 ? ((char)r.Value).ToString() : r.Value > 0xFFFF ? $"\\U{r.Value:X8}" : $"\\u{r.Value:X4}");
        return b.ToString();
    }
}
