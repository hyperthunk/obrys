// SPDX-License-Identifier: MPL-2.0
using System.Text;

/// How an IRI is written to the engine. Hex is the probe's form. Base32hex is a shorter form that also keeps order.
enum Scheme { Hex, Base32Hex }

/// The reversible encoding at the store's boundary, option (a). An IRI is held as written where System.Uri gives it back unchanged and it does not start with the prefix. Any other IRI is held as the prefix and an encoding of its UTF-8 bytes, which System.Uri leaves alone. With All set, every IRI is held encoded, which is what keeps the engine's order of IRIs that of their code points.
static class Codec
{
    /// A placeholder. A real prefix is a namespace under the project's base IRI, which is a decision.
    public const string Prefix = "https://example.org/as-written/";

    public static Scheme Scheme = Scheme.Hex;
    public static bool All;

    /// Seeded faults, each turned on by one run of the harness to show a check catches it.
    public static bool FaultOff, FaultNoPrefixGuard, FaultForgetDecode;

    public static bool Stable(string s) => Uri.TryCreate(s, UriKind.Absolute, out var u) && u.AbsoluteUri == s;

    /// The namespaces whose IRIs the engine reads as datatypes or functions. With All set, a stable IRI in one of them is still held as written, or a typed literal, a cast and DATATYPE stop working.
    static readonly string[] Read = ["http://www.w3.org/2001/XMLSchema#", "http://www.w3.org/1999/02/22-rdf-syntax-ns#", "http://www.w3.org/2005/xpath-functions#", "http://www.w3.org/ns/sparql#", Fn.Ns];

    public static bool NeedsEncoding(string s) =>
        !Stable(s) || s.StartsWith(Prefix, StringComparison.Ordinal) && !FaultNoPrefixGuard || All && !Read.Any(ns => s.StartsWith(ns, StringComparison.Ordinal));

    public static string Encode(string s) => FaultOff || !NeedsEncoding(s) ? s : Prefix + Pack(Encoding.UTF8.GetBytes(s));

    /// The text as written, or a fault where the held form under the prefix is not one this codec makes.
    public static string Decode(string held)
    {
        if (FaultForgetDecode || !held.StartsWith(Prefix, StringComparison.Ordinal)) return held;
        var bytes = Unpack(held[Prefix.Length..]) ?? throw new FormatException("not an encoded IRI: " + held);
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    static string Pack(byte[] b) => Scheme == Scheme.Hex ? Convert.ToHexStringLower(b) : Base32Hex(b);

    static byte[] Unpack(string s)
    {
        if (Scheme == Scheme.Base32Hex) return FromBase32Hex(s);
        if (s.Length % 2 != 0 || s.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'f'))) return null;
        return Convert.FromHexString(s);
    }

    const string B32 = "0123456789abcdefghijklmnopqrstuv";

    /// RFC 4648 base32hex in lower case with no padding. Its alphabet is in ASCII order, so the order of encoded strings is the order of the bytes.
    public static string Base32Hex(byte[] bytes)
    {
        var sb = new StringBuilder((bytes.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in bytes)
        {
            buffer = buffer << 8 | b; bits += 8;
            while (bits >= 5) { sb.Append(B32[buffer >> (bits - 5) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(B32[buffer << (5 - bits) & 31]);
        return sb.ToString();
    }

    static byte[] FromBase32Hex(string s)
    {
        var bytes = new List<byte>(s.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var c in s)
        {
            int v = B32.IndexOf(c);
            if (v < 0) return null;
            buffer = buffer << 5 | v; bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        // The bits left over are padding and must be zero, so that each byte string has one spelling.
        return (buffer & ((1 << bits) - 1)) == 0 && bits < 5 ? bytes.ToArray() : null;
    }

    /// Whether a text is an absolute IRI by the IRIREF production of Turtle, N-Triples and SPARQL, with a scheme and well-formed percent-encodings as RFC 3987 adds. A full RFC 3987 check is not made.
    public static bool IsIri(string s)
    {
        int colon = s.IndexOf(':');
        if (colon < 1 || !char.IsAsciiLetter(s[0])) return false;
        for (int i = 1; i < colon; i++) if (!(char.IsAsciiLetterOrDigit(s[i]) || s[i] is '+' or '-' or '.')) return false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c <= ' ' || c is '<' or '>' or '"' or '{' or '}' or '|' or '^' or '`' or '\\') return false;
            if (char.IsSurrogate(c) && !(char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[++i]))) return false;
            if (c == '%' && !(i + 2 < s.Length && char.IsAsciiHexDigit(s[i + 1]) && char.IsAsciiHexDigit(s[i + 2]))) return false;
        }
        return true;
    }

    /// Compares two strings by code point, as SPARQL orders IRIs. Ordinal comparison of UTF-16 differs where a character above U+FFFF meets one from U+E000 to U+FFFF.
    public static int CodePointCompare(string a, string b)
    {
        var x = a.EnumerateRunes().GetEnumerator(); var y = b.EnumerateRunes().GetEnumerator();
        while (true)
        {
            bool mx = x.MoveNext(), my = y.MoveNext();
            if (!mx || !my) return mx ? 1 : my ? -1 : 0;
            int c = x.Current.Value.CompareTo(y.Current.Value);
            if (c != 0) return c;
        }
    }
}
