// SPDX-License-Identifier: MPL-2.0
// The readers and what each checks, and the checks made after a run: the final state against the sequential model, and every index against a full scan.
using VDS.RDF;
using VDS.RDF.Query;

namespace WriterBesideReaders;

/// <summary>What one read saw. A read that is not <c>Ok</c> saw a state that no sequence of whole batches gives.</summary>
readonly record struct Seen(bool Ok, long Generation, string Detail);

static class Readers
{
    public const string Lookup = "lookup", Walk = "walk", Copy = "copy", SparqlGen = "sparql-gen", SparqlSides = "sparql-sides";

    static long Number(INode n) => long.Parse(((ILiteralNode)n).Value);

    static Seen Gen(int n, long lo, long hi)
    {
        bool ok = n == World.G && lo == hi;
        return new Seen(ok, lo, ok ? null : $"genA on {n} slots, generations {lo} to {hi}");
    }

    static Seen Sides(World w, int l, int r)
    {
        bool even = l == w.L0 && r == w.R0, odd = l == w.L0 - World.Movers && r == w.R0 + World.Movers;
        return new Seen(even || odd, even ? 0 : 1, even || odd ? null : $"left {l} right {r}, where ({w.L0}, {w.R0}) or ({w.L0 - World.Movers}, {w.R0 + World.Movers}) hold");
    }

    /// <summary>The slots' generations from one lookup, enumerated inside the read.</summary>
    public static Seen ReadLookup(Target t) => t.Read(v =>
    {
        int n = 0; long lo = long.MaxValue, hi = long.MinValue;
        foreach (var tr in v.WithPredicate(World.GenA)) { n++; long g = Number(tr.Object); lo = Math.Min(lo, g); hi = Math.Max(hi, g); }
        return Gen(n, lo, hi);
    });

    /// <summary>The evaluator's walk, breadth first down <c>skos:broader</c> from each side with a visited set, counting the assets classified at each concept reached. The whole walk is one read.</summary>
    public static Seen ReadWalk(Target t, World w) => t.Read(v => Sides(w, CountUnder(v.WithPredicateObject, w.Left), CountUnder(v.WithPredicateObject, w.Right)));

    static int CountUnder(Func<INode, INode, IEnumerable<Triple>> po, INode top)
    {
        var visited = new HashSet<INode> { top };
        var frontier = new List<INode> { top };
        int assets = 0;
        while (frontier.Count > 0)
        {
            var next = new List<INode>();
            foreach (var c in frontier)
            {
                assets += po(World.ClassifiedAs, c).Count();
                foreach (var child in po(World.Broader, c).Select(x => x.Subject).ToList())
                    if (visited.Add(child)) next.Add(child);
            }
            frontier = next;
        }
        return assets;
    }

    /// <summary>Every triple copied out in one read, as the store's eligibility snapshot does, then both invariants and their agreement checked on the copy.</summary>
    public static Seen ReadCopy(Target t, World w)
    {
        var all = t.Read(v => v.All().ToList());
        int n = 0; long lo = long.MaxValue, hi = long.MinValue;
        var index = new Dictionary<(INode, INode), List<INode>>();
        foreach (var (_, tr) in all)
        {
            if (tr.Predicate.Equals(World.GenA)) { n++; long g = Number(tr.Object); lo = Math.Min(lo, g); hi = Math.Max(hi, g); }
            if (tr.Predicate.Equals(World.ClassifiedAs) || tr.Predicate.Equals(World.Broader))
            {
                var key = (tr.Predicate, tr.Object);
                if (!index.TryGetValue(key, out var list)) index[key] = list = new List<INode>();
                list.Add(tr.Subject);
            }
        }
        IEnumerable<Triple> Po(INode p, INode o) => index.TryGetValue((p, o), out var s) ? s.Select(x => new Triple(x, p, o)) : Enumerable.Empty<Triple>();
        var gen = Gen(n, lo, hi);
        var sides = Sides(w, CountUnder(Po, w.Left), CountUnder(Po, w.Right));
        if (!gen.Ok) return gen;
        if (!sides.Ok) return new Seen(false, gen.Generation, "copy: " + sides.Detail);
        if (gen.Generation % 2 != sides.Generation) return new Seen(false, gen.Generation, $"copy: generation {gen.Generation} with the movers on the other side");
        return gen;
    }

    public static Seen ReadSparqlGen(Target t) => t.Read(v =>
    {
        var row = v.Query(World.GenQueryText).Single();
        int n = (int)Number(row["n"]);
        long lo = row.HasBoundValue("lo") ? Number(row["lo"]) : long.MaxValue, hi = row.HasBoundValue("hi") ? Number(row["hi"]) : long.MinValue;
        return Gen(n, lo, hi);
    });

    public static Seen ReadSparqlSides(Target t, World w) => t.Read(v =>
    {
        int l = 0, r = 0;
        foreach (var row in v.Query(World.SideQueryText))
        {
            var side = row["side"];
            if (side.Equals(w.Left)) l = (int)Number(row["n"]);
            else if (side.Equals(w.Right)) r = (int)Number(row["n"]);
        }
        return Sides(w, l, r);
    });

    public static Seen Read(string kind, Target t, World w) => kind switch
    {
        Lookup => ReadLookup(t),
        Walk => ReadWalk(t, w),
        Copy => ReadCopy(t, w),
        SparqlGen => ReadSparqlGen(t),
        SparqlSides => ReadSparqlSides(t, w),
        _ => throw new ArgumentException(kind),
    };
}

static class After
{
    /// <summary>The final triples against the model's, as counts of missing and extra triples with one example of each.</summary>
    public static string FinalState(Target t, World w, long ka, long kb, long counter)
    {
        bool named = t.GraphNamesKept;
        var expected = new HashSet<string>(w.Expected(ka, kb, counter).Select(x => World.Canon(x.Graph, x.Triple, named)));
        var actual = new HashSet<string>(t.GraphsForCheck().SelectMany(g => g.Triples.ToList().Select(tr => World.Canon(g.Name, tr, named))));
        var missing = expected.Except(actual).ToList();
        var extra = actual.Except(expected).ToList();
        if (missing.Count == 0 && extra.Count == 0) return "same";
        return $"differs: {missing.Count} missing, {extra.Count} extra" + (missing.Count > 0 ? "; missing " + missing[0] : "") + (extra.Count > 0 ? "; extra " + extra[0] : "");
    }

    /// <summary>
    /// Each of the six lookups, for every key of a triple the graph enumerates and of a triple the model expects, gives exactly the triples a full scan
    /// gives for that key, and the graph's count equals the scan's. A ghost in an index, a triple missing from one, or a count that drifted is reported.
    /// </summary>
    public static List<string> IndexIssues(IGraph g, IEnumerable<Triple> probes)
    {
        var issues = new List<string>();
        var all = g.Triples.ToList();
        var distinct = new HashSet<Triple>(all);
        if (distinct.Count != all.Count) issues.Add($"the scan gives {all.Count} triples of which {distinct.Count} are distinct");
        if (g.Triples.Count != all.Count) issues.Add($"the count says {g.Triples.Count} and the scan gives {all.Count}");
        var keys = all.Concat(probes).ToList();

        void Compare<TKey>(string name, Func<Triple, TKey> key, Func<Triple, IEnumerable<Triple>> lookup)
        {
            var groups = all.GroupBy(key).ToDictionary(x => x.Key, x => x.ToHashSet());
            var done = new HashSet<TKey>();
            foreach (var probe in keys)
            {
                var k = key(probe);
                if (!done.Add(k)) continue;
                var got = lookup(probe).ToList();
                var want = groups.TryGetValue(k, out var s) ? s : new HashSet<Triple>();
                if (got.Count != want.Count || !want.SetEquals(got))
                {
                    issues.Add($"{name} lookup for {k} gives {got.Count}, the scan {want.Count}");
                    if (issues.Count > 20) return;
                }
            }
        }

        Compare("subject", t => t.Subject, t => g.GetTriplesWithSubject(t.Subject));
        Compare("predicate", t => t.Predicate, t => g.GetTriplesWithPredicate(t.Predicate));
        Compare("object", t => t.Object, t => g.GetTriplesWithObject(t.Object));
        Compare("subject-predicate", t => (t.Subject, t.Predicate), t => g.GetTriplesWithSubjectPredicate(t.Subject, t.Predicate));
        Compare("predicate-object", t => (t.Predicate, t.Object), t => g.GetTriplesWithPredicateObject(t.Predicate, t.Object));
        Compare("subject-object", t => (t.Subject, t.Object), t => g.GetTriplesWithSubjectObject(t.Subject, t.Object));
        return issues;
    }
}
