// SPDX-License-Identifier: MPL-2.0
using System.Text;
using VDS.RDF;

/// Part 1, question 3. Whether ORDER BY, MIN and MAX on IRIs can follow the code points of the IRI as written, as SPARQL 1.1 section 15.1 orders IRIs, and with which encoding.
static class Ordering
{
    const string P = "http://example.org/p";

    public static void Run(int count, int seed)
    {
        Fn.Register();
        Rep.P("\n== 3. Ordering of IRIs");

        // Stable IRIs, each held as written on every mode, where the engine's order by components differs from the order of code points.
        string[] stable = ["http://example.org/", "http://example.org.uk/", "http://example.org:9/", "http://example.org:10/", "http://a@z.example.org/", "http://b.example.org/"];
        var st = new Store(Mode.Ships);
        st.Add(stable.Select(s => (s, P, "http://example.org/o")));
        var engine = st.Lines(st.Query($"SELECT ?s WHERE {{ ?s <{P}> ?o }} ORDER BY ?s")).Select(l => l[3..^1]).ToList();
        var codePoint = stable.OrderBy(s => s, Comparer<string>.Create(Codec.CodePointCompare)).ToList();
        Rep.P("IRIs System.Uri leaves alone, on the engine as it ships:");
        Rep.P("- ORDER BY gives " + string.Join(", ", engine));
        Rep.P("- code point order " + string.Join(", ", codePoint));
        Rep.Check(!engine.SequenceEqual(codePoint), "the engine orders IRIs by its components, not by code point");

        // The encodings, compared on their own: does ordinal order of the encoded text follow code point order of the IRI as written.
        var r = new Random(seed);
        var iris = Enumerable.Range(0, count).Select(_ => Gen.Iri(r)).Distinct().ToList();
        Rep.P($"\nOrder kept by an encoding of {iris.Count} distinct generated IRIs, over every pair, encoded text compared ordinally against the IRI as written by code point:");
        Rep.P("| Encoding | pairs out of order | length against the IRI as written |");
        Rep.P("|---|---|---|");
        var encodings = new (string name, Func<string, string> f)[]
        {
            ("hex of UTF-8, lower case", s => Convert.ToHexStringLower(Encoding.UTF8.GetBytes(s))),
            ("base32hex of UTF-8, lower case, no padding", s => Codec.Base32Hex(Encoding.UTF8.GetBytes(s))),
            ("base64url of UTF-8", s => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_')),
            ("percent-encoding of every byte but A-Z a-z 0-9 - . _ ~", Fn_EncodeForUri),
            ("the IRI as written, compared as UTF-16 ordinal", s => s),
        };
        foreach (var (name, f) in encodings)
        {
            var enc = iris.Select(f).ToList();
            long bad = 0, pairs = 0;
            for (int i = 0; i < iris.Count; i++)
                for (int j = i + 1; j < iris.Count; j++)
                {
                    pairs++;
                    if (Math.Sign(string.CompareOrdinal(enc[i], enc[j])) != Math.Sign(Codec.CodePointCompare(iris[i], iris[j]))) bad++;
                }
            var ratio = enc.Sum(e => (double)e.Length) / iris.Sum(s => (double)s.Length);
            Rep.P($"| {name} | {bad} of {pairs} | {ratio:F2} |");
            if (name.StartsWith("hex") || name.StartsWith("base32hex")) Rep.Check(bad == 0, name + " keeps code point order");
        }

        // The engine itself, through the boundary, with the IRIs held under each codec setting.
        Rep.P($"\nORDER BY ?s, MIN and MAX on the engine over the same {iris.Count} IRIs, held through the boundary:");
        Rep.P("| Held | ORDER BY ?s, rows out of place | MIN | MAX |");
        Rep.P("|---|---|---|---|");
        var oracle = iris.OrderBy(s => s, Comparer<string>.Create(Codec.CodePointCompare)).ToList();
        foreach (var (name, scheme, all) in new[] { ("hex, where needed", Scheme.Hex, false), ("hex, every IRI", Scheme.Hex, true), ("base32hex, every IRI", Scheme.Base32Hex, true) })
        {
            (Codec.Scheme, Codec.All) = (scheme, all);
            try
            {
                var b = new Store(Mode.AB);
                b.Add(iris.Select(s => (s, P, "http://example.org/o")));
                var got = b.Lines(b.Query($"SELECT ?s WHERE {{ ?s <{P}> ?o }} ORDER BY ?s")).Select(l => l[3..^1]).ToList();
                int misplaced = got.Zip(oracle).Count(z => z.First != z.Second);
                var min = b.Lines(b.Query($"SELECT (MIN(?s) AS ?m) WHERE {{ ?s <{P}> ?o }}"))[0][3..^1];
                var max = b.Lines(b.Query($"SELECT (MAX(?s) AS ?m) WHERE {{ ?s <{P}> ?o }}"))[0][3..^1];
                Rep.P($"| {name} | {misplaced} of {got.Count} | {(min == oracle[0] ? "right" : "wrong")} | {(max == oracle[^1] ? "right" : "wrong")} |");
                if (all) Rep.Check(misplaced == 0 && min == oracle[0] && max == oracle[^1], name + ": ORDER BY, MIN and MAX follow code point order");
                // Every row's text must still come back as written under this setting.
                Rep.Check(got.OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(iris.OrderBy(s => s, StringComparer.Ordinal)), name + ": every IRI comes back as written");
            }
            finally { (Codec.Scheme, Codec.All) = (Scheme.Hex, false); }
        }

        // Relational < on IRIs is a type error in SPARQL 1.1, and the engine keeps it one, so there is nothing to order there.
        var lt = new Store(Mode.AB);
        lt.Add([("http://example.org/a", P, "http://example.org/b")]);
        var ltRows = lt.Lines(lt.Query($"SELECT ?s WHERE {{ ?s <{P}> ?o FILTER(?s < ?o) }}")).Count;
        Rep.P($"\n- FILTER(?s < ?o) on two IRIs gives {ltRows} rows, a type error as the specification has it");
    }

    static string Fn_EncodeForUri(string s)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(s))
            sb.Append(b is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9' or (byte)'-' or (byte)'.' or (byte)'_' or (byte)'~' ? ((char)b).ToString() : $"%{b:X2}");
        return sb.ToString();
    }
}
