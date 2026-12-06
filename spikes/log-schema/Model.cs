// SPDX-License-Identifier: MPL-2.0
using System.Text;

/// <summary>One quad as four terms in N-Triples spelling, which is also the canonical form that the digest hashes.</summary>
readonly record struct Q(string S, string P, string O, string G);

/// <summary>An order-independent summary of a set of quads. Count, a sum and an exclusive-or of 64-bit hashes of each quad.</summary>
struct Digest
{
    public long Count;
    public ulong Sum, Xor;

    public static ulong Mix(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    static ulong Fnv(ulong h, string s)
    {
        foreach (var c in s) { h ^= c; h *= 1099511628211UL; }
        return (h ^ ' ') * 1099511628211UL;
    }

    public static ulong HashOf(string s, string p, string o, string g) => Mix(Fnv(Fnv(Fnv(Fnv(14695981039346656037UL, s), p), o), g));

    public void Add(string s, string p, string o, string g) => AddHash(HashOf(s, p, o, g));
    public void AddHash(ulong h) { Count++; Sum += h; Xor ^= h; }
    public void Remove(string s, string p, string o, string g) { var h = HashOf(s, p, o, g); Count--; Sum -= h; Xor ^= h; }

    public void Add(Q q) => Add(q.S, q.P, q.O, q.G);
    public override string ToString() => $"{Count}/{Sum:x16}/{Xor:x16}";
    public bool SameAs(Digest d) => Count == d.Count && Sum == d.Sum && Xor == d.Xor;
}

/// <summary>
/// The invented data, a pure function of a seed and a target size. A SKOS-like vocabulary of 3987 concepts in nine levels (depth 8) with
/// some second parents, and assets with ten triples each in six asset graphs. Every field of an asset comes from a hash of its number,
/// so an asset beyond the last one can be made on demand for the write test.
/// </summary>
sealed class Model
{
    public const string Ex = "http://example.org/";
    public const string Ns = Ex + "ns/";
    public const string Skos = "http://www.w3.org/2004/02/skos/core#";
    public const string Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    public const string Xsd = "http://www.w3.org/2001/XMLSchema#";
    public const int AssetGraphs = 6, TriplesPerAsset = 10, Owners = 500, Sites = 2000, Statuses = 5;
    public static readonly int[] LevelSizes = [1, 6, 20, 60, 150, 350, 700, 1200, 1500];
    public const double SecondParentPercent = 8;

    public static string Iri(string s) => "<" + s + ">";
    public static readonly string PType = Iri(Rdf + "type"), PBroader = Iri(Skos + "broader"), PClassifiedAs = Iri(Ns + "classifiedAs"),
        PLabel = Iri(Ns + "label"), PSerial = Iri(Ns + "serialNumber"), PInstalled = Iri(Ns + "installedOn"), PCapacity = Iri(Ns + "capacity"),
        POwner = Iri(Ns + "owner"), PSite = Iri(Ns + "site"), PStatus = Iri(Ns + "status"), PPartOf = Iri(Ns + "partOf"),
        PPrefLabel = Iri(Skos + "prefLabel"), PNotation = Iri(Skos + "notation"), PInScheme = Iri(Skos + "inScheme"),
        PTopConceptOf = Iri(Skos + "topConceptOf"), PHasTopConcept = Iri(Skos + "hasTopConcept");
    public static readonly string TConcept = Iri(Skos + "Concept"), TScheme = Iri(Skos + "ConceptScheme"), TAsset = Iri(Ns + "Asset"),
        Scheme = Iri(Ex + "scheme/1"), GVocabulary = Iri(Ex + "graph/vocabulary");

    public readonly long Seed;
    public readonly int Concepts;
    public readonly int[] Level, LevelStart;
    public readonly int[][] Parents;
    public readonly long VocabTriples, Assets, Total;

    public Model(long seed, long target)
    {
        Seed = seed;
        LevelStart = new int[LevelSizes.Length + 1];
        for (var l = 0; l < LevelSizes.Length; l++) LevelStart[l + 1] = LevelStart[l] + LevelSizes[l];
        Concepts = LevelStart[^1];
        Level = new int[Concepts];
        Parents = new int[Concepts][];
        long links = 0;
        for (var l = 0; l < LevelSizes.Length; l++)
            for (var n = LevelStart[l]; n < LevelStart[l + 1]; n++)
            {
                Level[n] = l;
                if (l == 0) { Parents[n] = []; continue; }
                var cnt = LevelSizes[l - 1];
                var p1 = LevelStart[l - 1] + (int)(H(n, 1) % (ulong)cnt);
                if (cnt > 1 && H(n, 2) % 100 < (ulong)SecondParentPercent)
                {
                    var off = (p1 - LevelStart[l - 1] + 1 + (int)(H(n, 3) % (ulong)(cnt - 1))) % cnt;
                    Parents[n] = [p1, LevelStart[l - 1] + off];
                }
                else Parents[n] = [p1];
                links += Parents[n].Length;
            }
        // scheme: type, prefLabel, hasTopConcept. concept: type, prefLabel, notation, inScheme, and one broader per parent. the root also has topConceptOf.
        VocabTriples = 3 + 4L * Concepts + links + 1;
        Assets = Math.Max(1, (target - VocabTriples + TriplesPerAsset - 1) / TriplesPerAsset);
        Total = VocabTriples + TriplesPerAsset * Assets;
    }

    public ulong H(long a, long b) => Digest.Mix(Digest.Mix((ulong)Seed ^ Digest.Mix((ulong)a * 0x9E3779B97F4A7C15UL)) + (ulong)b);

    public static string ConceptIri(int n) => Iri(Ex + "concept/" + n);
    public static string AssetIri(long i) => Iri(Ex + "asset/" + i);
    public string AssetGraph(long i) => Iri(Ex + "graph/assets-" + (i % AssetGraphs));
    public int ConceptOf(long i) => (int)(H(i, 10) % (ulong)Concepts);
    public static IEnumerable<string> GraphNames() => new[] { GVocabulary }.Concat(Enumerable.Range(0, AssetGraphs).Select(k => Iri(Ex + "graph/assets-" + k)));

    public IEnumerable<Q> VocabQuads()
    {
        var g = GVocabulary;
        yield return new(Scheme, PType, TScheme, g);
        yield return new(Scheme, PPrefLabel, "\"Invented scheme\"@en", g);
        yield return new(Scheme, PHasTopConcept, ConceptIri(0), g);
        for (var n = 0; n < Concepts; n++)
        {
            var c = ConceptIri(n);
            yield return new(c, PType, TConcept, g);
            yield return new(c, PPrefLabel, $"\"Concept {n}\"@en", g);
            yield return new(c, PNotation, $"\"C-{n:D5}\"", g);
            yield return new(c, PInScheme, Scheme, g);
            if (n == 0) yield return new(c, PTopConceptOf, Scheme, g);
            foreach (var p in Parents[n]) yield return new(c, PBroader, ConceptIri(p), g);
        }
    }

    public IEnumerable<Q> AssetQuads(long i)
    {
        var s = AssetIri(i);
        var g = AssetGraph(i);
        yield return new(s, PType, TAsset, g);
        yield return new(s, PClassifiedAs, ConceptIri(ConceptOf(i)), g);
        yield return new(s, PLabel, $"\"Asset {i:D8} unit\"@en", g);
        yield return new(s, PSerial, $"\"SN-{H(i, 11):x16}\"", g);
        var day = new DateOnly(2010, 1, 1).AddDays((int)(H(i, 12) % 5000));
        yield return new(s, PInstalled, $"\"{day:yyyy-MM-dd}\"^^<{Xsd}date>", g);
        yield return new(s, PCapacity, $"\"{1 + H(i, 13) % 1000}\"^^<{Xsd}integer>", g);
        yield return new(s, POwner, Iri(Ex + "owner/" + H(i, 14) % Owners), g);
        yield return new(s, PSite, Iri(Ex + "site/" + H(i, 15) % Sites), g);
        yield return new(s, PStatus, Iri(Ex + "status/" + H(i, 16) % Statuses), g);
        yield return new(s, PPartOf, AssetIri(i == 0 ? 0 : (long)(H(i, 17) % (ulong)i)), g);
    }

    public IEnumerable<Q> Quads()
    {
        foreach (var q in VocabQuads()) yield return q;
        for (long i = 0; i < Assets; i++)
            foreach (var q in AssetQuads(i)) yield return q;
    }

    // ---- what the generator knows, for an oracle that does not read the store
    public int[][] Children()
    {
        var kids = new List<int>[Concepts];
        for (var n = 0; n < Concepts; n++) kids[n] = [];
        for (var n = 0; n < Concepts; n++) foreach (var p in Parents[n]) kids[p].Add(n);
        return kids.Select(k => k.ToArray()).ToArray();
    }

    static HashSet<int> Reach(int[][] next, int start)
    {
        var seen = new HashSet<int>();
        var q = new Queue<int>();
        q.Enqueue(start);
        while (q.Count > 0) foreach (var y in next[q.Dequeue()]) if (seen.Add(y)) q.Enqueue(y);
        return seen;
    }

    public HashSet<int> OracleAncestors(int c) => Reach(Parents, c);
    public HashSet<int> OracleDescendants(int c, int[][] kids) => Reach(kids, c);

    long[] _perConcept;
    public long OracleAssetsUnder(int c, int[][] kids)
    {
        if (_perConcept == null)
        {
            _perConcept = new long[Concepts];
            for (long i = 0; i < Assets; i++) _perConcept[ConceptOf(i)]++;
        }
        var d = OracleDescendants(c, kids); d.Add(c);
        return d.Sum(x => _perConcept[x]);
    }
}
