// SPDX-License-Identifier: MPL-2.0
using System.IO.Compression;
using System.Text;

/// <summary>
/// The block form of an entry's patch. One line for each quad, a marker for add (+) or remove (-), the four terms in N-Triples spelling and a full stop,
/// the form of the earlier spike's log. Compression is gzip from the framework at its optimal level, and brotli from the framework is measured beside it.
/// </summary>
static class LogPatch
{
    static readonly UTF8Encoding Utf8 = new(false);

    public static string Encode(Op[] ops)
    {
        var sb = new StringBuilder(ops.Length * 130);
        foreach (var op in ops)
            sb.Append(op.Add ? '+' : '-').Append(' ').Append(op.Q.S).Append(' ').Append(op.Q.P).Append(' ').Append(op.Q.O).Append(' ').Append(op.Q.G).Append(" .\n");
        return sb.ToString();
    }

    /// <summary>Calls the sink for each line, in order, with the four terms as strings.</summary>
    public static void Decode(string text, Action<bool, string, string, string, string> sink)
    {
        var span = text.AsSpan();
        var at = 0;
        while (at < span.Length)
        {
            var nl = span[at..].IndexOf('\n');
            var line = span.Slice(at, nl);
            at += nl + 1;
            var pos = 2;
            var s = Terms.Next(line, ref pos); var p = Terms.Next(line, ref pos); var o = Terms.Next(line, ref pos); var g = Terms.Next(line, ref pos);
            sink(line[0] == '+', new string(s), new string(p), new string(o), new string(g));
        }
    }

    /// <summary>Visits each line with spans, so a scan can compare terms before it makes a string.</summary>
    public delegate void LineVisitor(bool add, ReadOnlySpan<char> s, ReadOnlySpan<char> p, ReadOnlySpan<char> o, ReadOnlySpan<char> g);

    public static void Visit(string text, LineVisitor visit)
    {
        var span = text.AsSpan();
        var at = 0;
        while (at < span.Length)
        {
            var nl = span[at..].IndexOf('\n');
            var line = span.Slice(at, nl);
            at += nl + 1;
            var pos = 2;
            var s = Terms.Next(line, ref pos); var p = Terms.Next(line, ref pos); var o = Terms.Next(line, ref pos); var g = Terms.Next(line, ref pos);
            visit(line[0] == '+', s, p, o, g);
        }
    }

    public static byte[] Gzip(string patch)
    {
        var raw = Utf8.GetBytes(patch);
        using var ms = new MemoryStream(raw.Length / 4 + 64);
        using (var z = new GZipStream(ms, CompressionLevel.Optimal, true)) z.Write(raw);
        return ms.ToArray();
    }

    public static string Gunzip(byte[] gz)
    {
        using var z = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress);
        using var ms = new MemoryStream(gz.Length * 6);
        z.CopyTo(ms);
        return Utf8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    public static int BrotliLength(string patch)
    {
        var raw = Utf8.GetBytes(patch);
        using var ms = new MemoryStream(raw.Length / 4 + 64);
        using (var z = new BrotliStream(ms, CompressionLevel.Optimal, true)) z.Write(raw);
        return (int)ms.Length;
    }

    public static int Utf8Length(string patch) => Utf8.GetByteCount(patch);
}
