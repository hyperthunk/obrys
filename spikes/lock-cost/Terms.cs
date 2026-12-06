// SPDX-License-Identifier: MPL-2.0
// Copied from spikes/log-schema, not referenced, so that this spike stands alone.
using VDS.RDF;

/// <summary>Terms in N-Triples spelling to nodes and back. Handles the subset the generator writes, so a literal holds no quote or backslash.</summary>
static class Terms
{
    const string XsdString = "http://www.w3.org/2001/XMLSchema#string";

    public static INode Make(ReadOnlySpan<char> t)
    {
        if (t[0] == '<') return new UriNode(new Uri(new string(t[1..^1])));
        var q = t.LastIndexOf('"');
        var value = new string(t[1..q]);
        var rest = t[(q + 1)..];
        if (rest.Length == 0) return new LiteralNode(value);
        if (rest[0] == '@') return new LiteralNode(value, new string(rest[1..]));
        return new LiteralNode(value, new Uri(new string(rest[3..^1])));
    }

    public static INode Make(string t) => Make(t.AsSpan());

    public static string Canon(INode n) => n switch
    {
        IUriNode u => "<" + u.Uri.AbsoluteUri + ">",
        ILiteralNode l when l.Language.Length > 0 => "\"" + l.Value + "\"@" + l.Language,
        ILiteralNode l when l.DataType == null || l.DataType.AbsoluteUri == XsdString => "\"" + l.Value + "\"",
        ILiteralNode l => "\"" + l.Value + "\"^^<" + l.DataType.AbsoluteUri + ">",
        _ => throw new InvalidOperationException("a node of a kind the generator never writes: " + n),
    };

    public static Triple T(Q q, NodeCache c) => new(c.Get(q.S), c.Get(q.P), c.Get(q.O));
    public static Triple T(Q q) => new(Make(q.S), Make(q.P), Make(q.O));

    /// <summary>The terms of a line, "+ s p o g ." with no escapes. Returns spans into the line.</summary>
    public static ReadOnlySpan<char> Next(ReadOnlySpan<char> line, ref int pos)
    {
        while (line[pos] == ' ') pos++;
        var start = pos;
        if (line[pos] == '<') pos = start + line[start..].IndexOf('>') + 1;
        else
        {
            pos = start + 1 + line[(start + 1)..].IndexOf('"') + 1;
            while (line[pos] != ' ') pos++;
        }
        return line[start..pos];
    }
}

/// <summary>Shares one node among all the triples that name the same term, keyed by the term's text.</summary>
sealed class NodeCache
{
    readonly Dictionary<string, INode> _d = new();
    readonly Dictionary<string, INode>.AlternateLookup<ReadOnlySpan<char>> _alt;
    public NodeCache() { _alt = _d.GetAlternateLookup<ReadOnlySpan<char>>(); }
    public int Count => _d.Count;

    public INode Get(ReadOnlySpan<char> t)
    {
        if (_alt.TryGetValue(t, out var n)) return n;
        n = Terms.Make(t);
        _d.Add(new string(t), n);
        return n;
    }

    public INode Get(string t) => Get(t.AsSpan());
}
