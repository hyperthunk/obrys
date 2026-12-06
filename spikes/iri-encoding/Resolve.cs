// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;

/// Text handling the engine's tokeniser leaves to us: resolving a relative IRI against a base, and reading the escapes of an IRI and of a prefixed name's local part.
static class Resolve
{
    /// Resolves a reference against a base by the basic algorithm of RFC 3986 section 5.2, on the strings as written, with no normalisation, as Turtle 1.1 section 6.3 and SPARQL 1.1 section 4.1.1 ask. An absolute reference is given back as written, without removing its dot segments, which section 5.2.2 would do. That choice is open (see the README).
    public static string Against(string baseIri, string reference)
    {
        if (HasScheme(reference)) return reference;
        if (baseIri == null) throw new NotSupportedException("a relative IRI with no base: " + reference);
        var b = Split(baseIri);
        var r = Split(reference);
        string authority, path, query;
        if (r.Authority != null) { authority = r.Authority; path = RemoveDots(r.Path); query = r.Query; }
        else
        {
            authority = b.Authority;
            if (r.Path == "") { path = b.Path; query = r.Query ?? b.Query; }
            else
            {
                path = r.Path.StartsWith('/') ? RemoveDots(r.Path) : RemoveDots(Merge(b, r.Path));
                query = r.Query;
            }
        }
        var sb = new StringBuilder(b.Scheme).Append(':');
        if (authority != null) sb.Append("//").Append(authority);
        sb.Append(path);
        if (query != null) sb.Append('?').Append(query);
        if (r.Fragment != null) sb.Append('#').Append(r.Fragment);
        return sb.ToString();
    }

    static bool HasScheme(string s)
    {
        int colon = s.IndexOf(':');
        if (colon < 1 || !char.IsAsciiLetter(s[0])) return false;
        for (int i = 1; i < colon; i++) if (!(char.IsAsciiLetterOrDigit(s[i]) || s[i] is '+' or '-' or '.')) return false;
        return true;
    }

    record struct Parts(string Scheme, string Authority, string Path, string Query, string Fragment);

    /// The regular expression of RFC 3986 appendix B, written out.
    static Parts Split(string s)
    {
        string scheme = null, authority = null, query = null, fragment = null;
        int hash = s.IndexOf('#');
        if (hash >= 0) { fragment = s[(hash + 1)..]; s = s[..hash]; }
        int q = s.IndexOf('?');
        if (q >= 0) { query = s[(q + 1)..]; s = s[..q]; }
        if (HasScheme(s)) { int c = s.IndexOf(':'); scheme = s[..c]; s = s[(c + 1)..]; }
        if (s.StartsWith("//")) { int slash = s.IndexOf('/', 2); authority = slash < 0 ? s[2..] : s[2..slash]; s = slash < 0 ? "" : s[slash..]; }
        return new Parts(scheme, authority, s, query, fragment);
    }

    static string Merge(Parts b, string refPath) =>
        b.Authority != null && b.Path == "" ? "/" + refPath : b.Path[..(b.Path.LastIndexOf('/') + 1)] + refPath;

    /// remove_dot_segments of RFC 3986 section 5.2.4.
    static string RemoveDots(string input)
    {
        var output = new StringBuilder();
        while (input.Length > 0)
        {
            if (input.StartsWith("../")) input = input[3..];
            else if (input.StartsWith("./")) input = input[2..];
            else if (input.StartsWith("/./")) input = input[2..];
            else if (input == "/.") input = "/";
            else if (input.StartsWith("/../") || input == "/..")
            {
                input = "/" + input[(input == "/.." ? 3 : 4)..];
                var o = output.ToString(); int last = o.LastIndexOf('/');
                output.Clear().Append(last < 0 ? "" : o[..last]);
            }
            else if (input is "." or "..") input = "";
            else
            {
                int next = input.IndexOf('/', input.StartsWith('/') ? 1 : 0);
                if (next < 0) next = input.Length;
                output.Append(input[..next]); input = input[next..];
            }
        }
        return output.ToString();
    }

    /// Reads the \u and \U escapes of an IRI as written, the UCHAR production. Anything else after a backslash is refused.
    public static string Uchar(string raw)
    {
        if (!raw.Contains('\\')) return raw;
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] != '\\') { sb.Append(raw[i]); continue; }
            int n = i + 1 < raw.Length ? raw[i + 1] switch { 'u' => 4, 'U' => 8, _ => 0 } : 0;
            if (n == 0 || i + 2 + n > raw.Length || !int.TryParse(raw.AsSpan(i + 2, n), NumberStyles.AllowHexSpecifier, null, out int cp) || !Rune.IsValid(cp))
                throw new NotSupportedException("a malformed escape in an IRI: " + raw);
            sb.Append(char.ConvertFromUtf32(cp));
            i += 1 + n;
        }
        return sb.ToString();
    }

    /// Reads the escapes of a prefixed name's local part, the PN_LOCAL_ESC production. A percent-encoding is part of the IRI and is kept.
    public static string LocalName(string raw)
    {
        if (!raw.Contains('\\')) return raw;
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '\\' && i + 1 < raw.Length && "_~.-!$&'()*+,;=/?#@%".Contains(raw[i + 1])) { sb.Append(raw[++i]); continue; }
            if (raw[i] == '\\') throw new NotSupportedException("a malformed escape in a local name: " + raw);
            sb.Append(raw[i]);
        }
        return sb.ToString();
    }
}
