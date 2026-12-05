// SPDX-License-Identifier: MPL-2.0
using System.IO.Compression;
using System.Text;

/// <summary>Writes the log, the N-Quads files and the binary snapshot from one pass over the final quads.</summary>
sealed class Writers : IDisposable
{
    static readonly UTF8Encoding Utf8 = new(false);
    readonly StreamWriter _log, _nq, _nqgz;
    readonly Stream _nqgzStream;
    readonly Model _m;
    readonly Dictionary<string, int> _terms = new();
    readonly List<string> _termList = new();
    readonly List<int> _ids = new();
    readonly string _binPath, _bingzPath;

    // the log. A batch holds up to 500 quads plus the decoys and the removals due.
    ulong _rng;
    readonly List<string> _batch = new();
    readonly SortedDictionary<long, List<string>> _removals = new();
    long _entry, _decoys, _batchTarget;
    public long Entries, Adds, Removes, MinBatch = long.MaxValue, MaxBatch;
    public Digest Final;

    public Writers(Model m, string dir, long target)
    {
        _m = m;
        _rng = (ulong)m.Seed ^ 0xA5A5A5A5UL;
        string P(string ext) => Path.Combine(dir, $"s{target}.{ext}");
        _log = new StreamWriter(P("log"), false, Utf8, 1 << 20) { NewLine = "\n" };
        _nq = new StreamWriter(P("nq"), false, Utf8, 1 << 20) { NewLine = "\n" };
        _nqgzStream = new GZipStream(File.Create(P("nq.gz")), CompressionLevel.Optimal);
        _nqgz = new StreamWriter(_nqgzStream, Utf8, 1 << 20) { NewLine = "\n" };
        _binPath = P("bin");
        _bingzPath = P("bin.gz");
        NewBatchTarget();
    }

    ulong Rand() { _rng = Digest.Mix(_rng); return _rng; }
    void NewBatchTarget() { var u = (Rand() >> 11) / (double)(1UL << 53); _batchTarget = 1 + (long)(500 * u * u * u); }

    int Id(string term)
    {
        if (_terms.TryGetValue(term, out var id)) return id;
        id = _termList.Count;
        _terms.Add(term, id);
        _termList.Add(term);
        return id;
    }

    public void Add(Q q)
    {
        Final.Add(q);
        var line = q.S + " " + q.P + " " + q.O + " " + q.G + " .";
        _nq.WriteLine(line);
        _nqgz.WriteLine(line);
        _ids.Add(Id(q.S)); _ids.Add(Id(q.P)); _ids.Add(Id(q.O)); _ids.Add(Id(q.G));

        _batch.Add("+ " + line);
        Adds++;
        if (Rand() % 100 < 3)
        {
            // a draft value that the log asserts now and retracts a few entries later
            var d = new Q(q.S, q.P, Model.Iri(Model.Ex + "draft/" + _decoys++), q.G);
            var dl = d.S + " " + d.P + " " + d.O + " " + d.G + " .";
            _batch.Add("+ " + dl);
            Adds++;
            var due = _entry + 1 + (long)(Rand() % 30);
            if (!_removals.TryGetValue(due, out var l)) _removals[due] = l = new();
            l.Add("- " + dl);
        }
        if (_batch.Count >= _batchTarget) Flush();
    }

    void Flush(bool drain = false)
    {
        foreach (var due in _removals.Keys.Where(k => drain || k <= _entry).ToList())
        {
            foreach (var r in _removals[due]) { _batch.Add(r); Removes++; }
            _removals.Remove(due);
        }
        if (_batch.Count == 0) return;
        _log.WriteLine("BEGIN " + _entry);
        foreach (var l in _batch) _log.WriteLine(l);
        _log.WriteLine("COMMIT " + _entry);
        MinBatch = Math.Min(MinBatch, _batch.Count);
        MaxBatch = Math.Max(MaxBatch, _batch.Count);
        Entries++;
        _entry++;
        _batch.Clear();
        NewBatchTarget();
    }

    public void Finish()
    {
        Flush();
        Flush(true);
        _log.Flush(); _nq.Flush(); _nqgz.Flush(); _nqgzStream.Flush();
        WriteBin();
    }

    static void Varint(Stream s, long v)
    {
        var u = (ulong)v;
        while (u >= 0x80) { s.WriteByte((byte)(u | 0x80)); u >>= 7; }
        s.WriteByte((byte)u);
    }

    static void Str(Stream s, string v)
    {
        var b = Utf8.GetBytes(v);
        Varint(s, b.Length);
        s.Write(b);
    }

    /// <summary>
    /// The binary snapshot. A term dictionary, then the quads as four varint term numbers each. A term is a kind byte (0 IRI, 1 plain, 2 language,
    /// 3 typed) and its strings. Node objects are made once per term at load, so every triple naming a term shares one node.
    /// </summary>
    void WriteBin()
    {
        using (var f = new BufferedStream(File.Create(_binPath), 1 << 20))
        {
            f.Write("OBSNAP01"u8);
            Varint(f, _termList.Count);
            foreach (var t in _termList)
            {
                if (t[0] == '<') { f.WriteByte(0); Str(f, t[1..^1]); continue; }
                var q = t.LastIndexOf('"');
                var rest = t[(q + 1)..];
                if (rest.Length == 0) { f.WriteByte(1); Str(f, t[1..q]); }
                else if (rest[0] == '@') { f.WriteByte(2); Str(f, t[1..q]); Str(f, rest[1..]); }
                else { f.WriteByte(3); Str(f, t[1..q]); Str(f, rest[3..^1]); }
            }
            Varint(f, _ids.Count / 4);
            foreach (var id in _ids) Varint(f, id);
        }
        using (var src = File.OpenRead(_binPath))
        using (var dst = new GZipStream(File.Create(_bingzPath), CompressionLevel.Optimal))
            src.CopyTo(dst);
    }

    public int DistinctTerms => _termList.Count;

    public void Dispose()
    {
        _log.Dispose(); _nq.Dispose(); _nqgz.Dispose();
    }
}

/// <summary>A varint reader over a buffered stream.</summary>
sealed class ByteReader(Stream s)
{
    readonly byte[] _buf = new byte[1 << 20];
    int _pos, _len;

    byte B()
    {
        if (_pos == _len)
        {
            _len = s.Read(_buf, 0, _buf.Length);
            _pos = 0;
            if (_len == 0) throw new EndOfStreamException();
        }
        return _buf[_pos++];
    }

    public int Byte() => B();

    public long Varint()
    {
        ulong r = 0;
        var shift = 0;
        while (true)
        {
            var b = B();
            r |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return (long)r;
            shift += 7;
        }
    }

    public string Str()
    {
        var n = (int)Varint();
        var bytes = new byte[n];
        for (var i = 0; i < n; i++) bytes[i] = B();
        return Encoding.UTF8.GetString(bytes);
    }
}
