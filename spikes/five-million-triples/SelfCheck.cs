// SPDX-License-Identifier: MPL-2.0
using VDS.RDF;

/// <summary>Checks that run before any measurement. A failed check stops the run.</summary>
static class SelfCheck
{
    static int _failed;

    static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine($"  {(ok ? "pass" : "FAIL")}  {name}{(ok || detail == "" ? "" : " (" + detail + ")")}");
        if (!ok) _failed++;
    }

    static Digest DigestOf(IEnumerable<Q> qs) { var d = new Digest(); foreach (var q in qs) d.Add(q); return d; }

    public static bool Run(long seed, string dir)
    {
        _failed = 0;
        Console.WriteLine("== self checks");
        const long small = 60000;
        var m = new Model(seed, small);
        var again = new Model(seed, small);
        var other = new Model(seed + 1, small);
        var all = m.Quads().ToList();
        Check("the same seed gives the same quads", DigestOf(all).SameAs(DigestOf(again.Quads())));
        Check("another seed gives other quads", !DigestOf(all).SameAs(DigestOf(other.Quads())));
        Check("the digest does not depend on order", DigestOf(all).SameAs(DigestOf(Enumerable.Reverse(all))));
        Check("the digest sees one quad missing", !DigestOf(all).SameAs(DigestOf(all.Skip(1))));
        Check($"the quad count is the model's count ({m.Total})", all.Count == m.Total, $"{all.Count}");
        Check("the model's count is the vocabulary plus ten per asset", m.Total == m.VocabTriples + 10 * m.Assets);
        Check("no quad appears twice", all.Distinct().Count() == all.Count);
        Check("the vocabulary reaches depth 8", m.Level.Max() == 8);
        Check($"some concepts have two parents, so there are diamonds ({m.Parents.Count(p => p.Length == 2)} of {m.Concepts})", m.Parents.Count(p => p.Length == 2) > 100);
        Check("every concept with a parent has its parent one level up", Enumerable.Range(0, m.Concepts).All(n => m.Parents[n].All(p => m.Level[p] == m.Level[n] - 1)));
        Check("every term reads back to its own spelling", all.Take(20000).All(q => new[] { q.S, q.P, q.O, q.G }.All(t => Terms.Canon(Terms.Make(t)) == t)));
        Check("a term holds no quote or backslash but its delimiters", all.All(q => q.O.Count(ch => ch == '"') <= 2 && !q.O.Contains('\\')));
        Check("a model of 1 million is near 1 million", Math.Abs(new Model(seed, 1000000).Total - 1000000) < 10);

        HandWalk();

        // a whole small run through every path
        var sc = Path.Combine(dir, "selfcheck");
        if (Directory.Exists(sc)) Directory.Delete(sc, true);
        Directory.CreateDirectory(sc);
        Writers w;
        using (w = new Writers(m, sc, small)) { foreach (var q in m.Quads()) w.Add(q); w.Finish(); }
        Check("the log holds removes", w.Removes > 0, $"{w.Removes}");
        Check("the log's batches run from 1 to near 500 quads", w.MinBatch >= 1 && w.MaxBatch >= 400, $"{w.MinBatch} to {w.MaxBatch}");
        Check("the generator's digest is the model's digest", w.Final.SameAs(DigestOf(all)));
        string P(string ext) => Path.Combine(sc, $"s{small}.{ext}");
        var loads = new (string, Func<TripleStore>)[]
        {
            ("replayed log", () => Loaders.Replay(P("log"), "indexed", true, true, out var s, out _) is var st && s.AbsentRemoves == 0 && s.DuplicateAdds == 0 ? st : null),
            ("replayed log without shared nodes", () => Loaders.Replay(P("log"), "indexed", false, true, out _, out _)),
            ("N-Quads", () => Loaders.NQuads(P("nq"), false)),
            ("gzip N-Quads", () => Loaders.NQuads(P("nq.gz"), true)),
            ("binary snapshot", () => Loaders.Binary(P("bin"), false, "indexed")),
            ("gzip binary snapshot", () => Loaders.Binary(P("bin.gz"), true, "indexed")),
            ("binary snapshot, three indexes", () => Loaders.Binary(P("bin"), false, "three")),
            ("binary snapshot, pair indexes", () => Loaders.Binary(P("bin"), false, "pairs")),
            ("binary snapshot, scapegoat", () => Loaders.Binary(P("bin"), false, "scapegoat")),
            ("binary snapshot, no index", () => Loaders.Binary(P("bin"), false, "none")),
        };
        TripleStore keep = null;
        foreach (var (name, make) in loads)
        {
            var st = make();
            Check($"{name} holds the generated quads", st != null && Loaders.DigestOf(st).SameAs(w.Final), st == null ? "replay saw a duplicate assert or an absent retract" : Loaders.DigestOf(st).ToString());
            if (name == "replayed log") keep = st;
        }
        Console.WriteLine("  walks on the replayed small store against the generator's tables");
        var kids = m.Children();
        var okAnc = Enumerable.Range(0, m.Concepts).All(c =>
            Walk.Ancestors(keep, Reads.U(Model.ConceptIri(c)[1..^1])).Select(x => ((IUriNode)x).Uri.AbsoluteUri).ToHashSet()
                .SetEquals(m.OracleAncestors(c).Select(x => Model.ConceptIri(x)[1..^1])));
        Check($"ancestors of all {m.Concepts} concepts", okAnc);
        var okUnder = Enumerable.Range(0, m.Concepts).Where(c => c % 7 == 0 || m.Level[c] < 3).All(c =>
            Walk.AssetsUnder(keep, Reads.U(Model.ConceptIri(c)[1..^1])).Count == m.OracleAssetsUnder(c, kids));
        Check("assets under every seventh concept and every concept of the top three levels", okUnder);
        Directory.Delete(sc, true);
        Console.WriteLine(_failed == 0 ? "self checks passed" : $"SELF CHECKS FAILED: {_failed}");
        return _failed == 0;
    }

    /// <summary>A hand-written case. A chain A-B-C-D, a shortcut E, a non-IRI object F, a cycle X-Y and a self loop Z, over two graphs.</summary>
    static void HandWalk()
    {
        const string e = "http://example.org/hand/";
        IUriNode N(string n) => new UriNode(new Uri(e + n));
        var st = new TripleStore();
        var g1 = new Graph(new UriNode(new Uri(e + "g1"))); var g2 = new Graph(new UriNode(new Uri(e + "g2")));
        st.Add(g1); st.Add(g2);
        void B(IGraph g, string a, string b) => g.Assert(new Triple(N(a), Walk.Broader, N(b)));
        B(g1, "A", "B"); B(g1, "B", "C"); B(g2, "C", "D");
        B(g1, "E", "B"); B(g2, "E", "C");
        B(g1, "F", "B"); g1.Assert(new Triple(N("F"), Walk.Broader, new LiteralNode("not an IRI")));
        B(g1, "X", "Y"); B(g2, "Y", "X"); B(g1, "Z", "Z");
        void T(IGraph g, string a, string c) => g.Assert(new Triple(N(a), Walk.ClassifiedAs, N(c)));
        T(g1, "asset1", "A"); T(g2, "asset2", "E"); T(g1, "asset3", "C"); T(g2, "asset4", "X");
        string J(IEnumerable<INode> ns) => string.Join(" ", ns.Select(x => ((IUriNode)x).Uri.AbsoluteUri[e.Length..]).Order());
        Check("hand case, ancestors of A are B C D", J(Walk.Ancestors(st, N("A"))) == "B C D");
        Check("hand case, ancestors of E are B C D", J(Walk.Ancestors(st, N("E"))) == "B C D");
        Check("hand case, ancestors of F ignore the literal", J(Walk.Ancestors(st, N("F"))) == "B C D");
        Check("hand case, ancestors of X on a cycle are X Y", J(Walk.Ancestors(st, N("X"))) == "X Y");
        Check("hand case, ancestors of Z on a self loop are Z", J(Walk.Ancestors(st, N("Z"))) == "Z");
        Check("hand case, ancestors of D are none", J(Walk.Ancestors(st, N("D"))) == "");
        Check("hand case, descendants of D are A B C E F", J(Walk.Descendants(st, N("D"))) == "A B C E F");
        Check("hand case, descendants of B are A E F", J(Walk.Descendants(st, N("B"))) == "A E F");
        Check("hand case, assets under B are asset1 asset2", J(Walk.AssetsUnder(st, N("B"))) == "asset1 asset2");
        Check("hand case, assets under C are asset1 asset2 asset3", J(Walk.AssetsUnder(st, N("C"))) == "asset1 asset2 asset3");
        Check("hand case, assets under Y are asset4", J(Walk.AssetsUnder(st, N("Y"))) == "asset4");
        Check("hand case, assets under A are asset1", J(Walk.AssetsUnder(st, N("A"))) == "asset1");
    }
}
