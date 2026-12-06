// SPDX-License-Identifier: MPL-2.0
using System.Security.Cryptography;
using System.Text;

readonly record struct Op(bool Add, Q Q);

/// <summary>Commit metadata of an entry, the fields OB-KDR-008 decision 1 lists. All values are invented.</summary>
readonly record struct Meta(string Cause, string Principal, string Profile, string PackDigest, long TimeMs, string Scope);

/// <summary>One entry of the log. The patch text and its digest are filled by the loader, so each schema pays for them alike.</summary>
sealed class Entry
{
    public const int Epoch = 1;
    public long Sequence;
    public Op[] Ops;
    public Meta M;
    public string Patch;
    public byte[] Digest;

    public Entry Prepare()
    {
        Patch = LogPatch.Encode(Ops);
        Digest = SHA256.HashData(Encoding.UTF8.GetBytes(Patch));
        return this;
    }
}

static class Metas
{
    static readonly string[] Causes =
    [
        "http://example.org/cause/import-vocabulary", "http://example.org/cause/import-assets", "http://example.org/cause/edit-asset",
        "http://example.org/cause/edit-vocabulary", "http://example.org/cause/correction", "http://example.org/cause/retire-draft",
    ];
    public const string Profile = "http://example.org/profile/none-declared";
    static readonly string[] Packs = Enumerable.Range(1, 3).Select(i => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("pack " + i))).ToLowerInvariant()).ToArray();
    public const long T0 = 1767225600000;      // 2026-01-01T00:00:00Z in milliseconds
    public const long StepMs = 600000;          // an entry every ten minutes, with a jitter below that
    public const int Principals = 50;

    public static Meta Of(Model m, long seq) => new(
        Causes[(int)(m.H(seq, 101) % (ulong)Causes.Length)],
        "p-" + (m.H(seq, 102) % Principals).ToString("D4"),
        Profile,
        Packs[(int)(m.H(seq, 103) % (ulong)Packs.Length)],
        T0 + seq * StepMs + (long)(m.H(seq, 104) % 300000),
        "http://example.org/scope/" + m.H(seq, 105) % 8);
}

/// <summary>What the history queries ask about, taken from the data as it streams past so that every schema is asked the same.</summary>
sealed class Samples
{
    public readonly List<string> Subjects = new();
    public readonly List<(string S, string P)> Pairs = new();
}

/// <summary>
/// The log of the earlier spike as a stream of entries instead of a file. Batches of 1 to about 500 quads, skewed to small ones, and about 3 percent
/// of the quads also add a draft value that a later entry removes. The final state is the model's quads. Sequences start at 1.
/// </summary>
sealed class LogGen
{
    readonly Model _m;
    ulong _rng;
    readonly List<Op> _batch = new();
    readonly SortedDictionary<long, List<Op>> _removals = new();
    long _entry, _decoys, _batchTarget, _nReal;
    readonly long _subjPeriod, _pairPeriod, _decoyPeriod;
    public long Entries, Adds, Removes, MinBatch = long.MaxValue, MaxBatch;
    public Digest Final;
    public readonly Samples Samples = new();

    public LogGen(Model m)
    {
        _m = m;
        _rng = (ulong)m.Seed ^ 0xA5A5A5A5UL;
        _subjPeriod = Math.Max(1, m.Total / 40);
        _pairPeriod = Math.Max(1, m.Total / 20);
        _decoyPeriod = Math.Max(1, (long)(m.Total * 0.03 / 20));
        foreach (var c in new[] { 0, 7, 100, 1000, 3000 })
        {
            Samples.Subjects.Add(Model.ConceptIri(c));
            Samples.Pairs.Add((Model.ConceptIri(c), Model.PBroader));
        }
        NewBatchTarget();
    }

    ulong Rand() { _rng = Digest.Mix(_rng); return _rng; }
    void NewBatchTarget() { var u = (Rand() >> 11) / (double)(1UL << 53); _batchTarget = 1 + (long)(500 * u * u * u); }

    public IEnumerable<Entry> Generate()
    {
        foreach (var q in _m.Quads())
        {
            Final.Add(q);
            _nReal++;
            if (_nReal % _subjPeriod == 0 && Samples.Subjects.Count < 45) Samples.Subjects.Add(q.S);
            if (_nReal % _pairPeriod == 1 && Samples.Pairs.Count < 25) Samples.Pairs.Add((q.S, q.P));
            _batch.Add(new Op(true, q));
            Adds++;
            if (Rand() % 100 < 3)
            {
                var d = new Q(q.S, q.P, Model.Iri(Model.Ex + "draft/" + _decoys++), q.G);
                _batch.Add(new Op(true, d));
                Adds++;
                if (_decoys % _decoyPeriod == 0 && Samples.Pairs.Count < 50) Samples.Pairs.Add((d.S, d.P));
                var due = _entry + 1 + (long)(Rand() % 30);
                if (!_removals.TryGetValue(due, out var l)) _removals[due] = l = new();
                l.Add(new Op(false, d));
            }
            if (_batch.Count >= _batchTarget) { var e = Flush(false); if (e != null) yield return e; }
        }
        var e1 = Flush(false); if (e1 != null) yield return e1;
        var e2 = Flush(true); if (e2 != null) yield return e2;
    }

    Entry Flush(bool drain)
    {
        foreach (var due in _removals.Keys.Where(k => drain || k <= _entry).ToList())
        {
            foreach (var r in _removals[due]) { _batch.Add(r); Removes++; }
            _removals.Remove(due);
        }
        if (_batch.Count == 0) return null;
        var seq = _entry + 1;
        var e = new Entry { Sequence = seq, Ops = _batch.ToArray(), M = Metas.Of(_m, seq) };
        MinBatch = Math.Min(MinBatch, _batch.Count);
        MaxBatch = Math.Max(MaxBatch, _batch.Count);
        Entries++;
        _entry++;
        _batch.Clear();
        NewBatchTarget();
        return e;
    }

    /// <summary>An entry of new assets beyond the model's last, for the append test. A quad count that is not a multiple of ten stops inside an asset.</summary>
    public static Entry Appended(Model m, long seq, long firstAsset, int quads)
    {
        var ops = new List<Op>(quads);
        for (var a = firstAsset; ops.Count < quads; a++)
            foreach (var q in m.AssetQuads(a)) { if (ops.Count < quads) ops.Add(new Op(true, q)); }
        return new Entry { Sequence = seq, Ops = ops.ToArray(), M = Metas.Of(m, seq) };
    }
}
