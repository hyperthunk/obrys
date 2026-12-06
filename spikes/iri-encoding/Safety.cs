// SPDX-License-Identifier: MPL-2.0
using VDS.RDF;
using VDS.RDF.Writing;

/// Part 1, question 5. Collisions, whether the encoding is injective and total over legal IRIs, which prefix it can use, and what an encoded IRI does when it leaks.
static class Safety
{
    const string P = "http://example.org/p";

    /// The base of every IRI Obrys coins, as OB-KDR-002's addendum states it, used here only to try candidate prefixes.
    const string ProjectBase = "https://www.nebularis.org/";

    public static void Run(int count, int seed)
    {
        Fn.Register();
        Rep.P("\n== 5. Collisions and safety");

        // Someone writes an IRI that already looks like a held form.
        const string cafe = "http://example.org/café";
        var lookalike = Codec.Encode(cafe);
        var st = new Store(Mode.AB);
        st.Add([(cafe, P, "http://example.org/o"), (lookalike, P, "http://example.org/o")]);
        Rep.P($"- café is held as {lookalike}");
        Rep.P($"- that text written as an IRI is held as {Codec.Encode(lookalike)[..80]}…, a node apart");
        Rep.P($"- the store holds {st.Quads().Count} triples, given back as {Rep.Show(string.Join(" and ", st.Quads().Select(q => q.Split(' ')[0])))}");
        Rep.Check(st.Quads().Count == 2 && st.Quads().Any(q => q.StartsWith("<" + lookalike + ">")), "an IRI under the prefix is held apart from the IRI it looks like");

        // Injective, total and stable over generated IRIs, under each setting.
        var r = new Random(seed);
        var iris = Enumerable.Range(0, count).Select(_ => Gen.Iri(r)).Distinct().ToList();
        foreach (var (name, scheme, all) in new[] { ("hex, where needed", Scheme.Hex, false), ("hex, every IRI", Scheme.Hex, true), ("base32hex, every IRI", Scheme.Base32Hex, true) })
        {
            (Codec.Scheme, Codec.All) = (scheme, all);
            try
            {
                var held = iris.Select(Codec.Encode).ToList();
                int distinct = held.Distinct(StringComparer.Ordinal).Count();
                int stable = held.Count(Codec.Stable);
                int back = iris.Zip(held).Count(z => Codec.Decode(z.Second) == z.First);
                var nodes = new HashSet<INode>(held.Select(h => (INode)new UriNode(new Uri(h))));
                int encoded = held.Count(h => h.StartsWith(Codec.Prefix));
                Rep.P($"- {name}: {iris.Count} distinct IRIs, {encoded} held encoded, {distinct} distinct held texts, {nodes.Count} distinct nodes, {stable} stable under System.Uri, {back} decode to the IRI as written");
                Rep.Check(distinct == iris.Count && nodes.Count == iris.Count && stable == iris.Count && back == iris.Count, name + ": injective, stable and reversible");
            }
            finally { (Codec.Scheme, Codec.All) = (Scheme.Hex, false); }
        }

        // Legal IRIs that System.Uri refuses or rewrites, and illegal text.
        Rep.P("\n| Text | legal by our check | System.Uri | held | round trip |");
        Rep.P("|---|---|---|---|---|");
        foreach (var s in new[] { "http://example.org:99999/a", "http:", "foo:", "http://[v7.x]/a", "http://example.org:/a", "http://ex%41mple.org/", "tag:example.org,2026:x", "http://example.org/%zz", "http://example.org/a b", "relative/x" })
        {
            var legal = Codec.IsIri(s);
            var sys = Uri.TryCreate(s, UriKind.Absolute, out var u) ? (u.AbsoluteUri == s ? "unchanged" : "gives " + u.AbsoluteUri) : "refuses";
            var held = legal ? Codec.Encode(s) : "refused";
            var trip = legal ? (Codec.Decode(held) == s && Codec.Stable(held) ? "yes" : "no") : "";
            Rep.P($"| `{s}` | {(legal ? "yes" : "no")} | {sys} | {(held.Length > 60 ? held[..60] + "…" : held)} | {trip} |");
        }

        // Candidate prefixes, each must itself be stable and keep every held form stable.
        Rep.P("\nCandidate prefixes, each with the held form of café:");
        foreach (var prefix in new[] { ProjectBase + "obrys/as-written/", ProjectBase + "obrys/iri#", "urn:x-obrys:iri:", ProjectBase + "obrys/As-Written/", ProjectBase.Replace(".org/", ".org:443/") + "obrys/x/" })
        {
            var h = prefix + Convert.ToHexStringLower(System.Text.Encoding.UTF8.GetBytes(cafe));
            Rep.P($"- `{prefix}`: prefix stable {Codec.Stable(prefix)}, held form stable {Codec.Stable(h)}");
        }

        // A leak: the engine's own writers over what the boundary holds.
        Rep.P("\nWhat leaks where a held form leaves without a decode:");
        var leak = new Store(Mode.AB);
        leak.Add([(cafe, P, "http://example.org/o")]);
        var sw = new System.IO.StringWriter();
        new NQuadsWriter(VDS.RDF.Parsing.NQuadsSyntax.Rdf11).Save(leak.Triples, sw);
        var nq = sw.ToString().Trim();
        Rep.P($"- the engine's N-Quads writer gives {nq}");
        Rep.Check(nq.Contains(Codec.Prefix), "the engine's writer leaks the held form");
        var reread = new Store(Mode.AB);
        reread.Load(nq, Lang.NQuads);
        var again = reread.Quads().Single().Split(' ')[0];
        Rep.P($"- read back through the boundary it is held as a third IRI and given back as {again}, not café");
        Rep.P($"- a guard that refuses outbound text holding the prefix finds it: {nq.Contains(Codec.Prefix)}");
    }
}
