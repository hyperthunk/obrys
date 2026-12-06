// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Globalization;

sealed class Options
{
    public string Dir, PgHost = "127.0.0.1";
    public int PgPort = 54329;
    public long MaxTriples = long.MaxValue;
    public bool Allow;
    public double Share = Sizing.DefaultShare;
    public long MemOverride = -1, DiskOverride = -1;
    public string[] Dbs = ["sqlite", "pg"];
    public Variant[] Variants;
    public int QueryReps = 60, ScanReps = 5, ReplayReps = 3;
    public long[] RebuildSizes = [1000000];
    public bool RebuildOnly;
    public long LoadIxMax = 1000000, JoinMax = 1000000;
}

static class Out
{
    public static void Line(string s) => Console.WriteLine(s);
    public static void Result(long size, string db, string variant, string key, string value) => Console.WriteLine($"RESULT\t{size}\t{db}\t{variant}\t{key}\t{value}");
    public static void Result(long size, string db, string variant, string key, double value) => Result(size, db, variant, key, value.ToString("0.###", CultureInfo.InvariantCulture));
}

static class Stats
{
    public static (double Med, double P95, double Max) Of(List<double> xs)
    {
        var s = xs.OrderBy(x => x).ToList();
        var med = s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
        var p95 = s[Math.Min(s.Count - 1, (int)Math.Ceiling(0.95 * s.Count) - 1)];
        return (med, p95, s[^1]);
    }

    public static double Ms(Action a) { var t = Stopwatch.GetTimestamp(); a(); return Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
}

sealed class DigestSink
{
    public Digest D;
    public void On(bool add, string s, string p, string o, string g) { if (add) D.Add(s, p, o, g); else D.Remove(s, p, o, g); }
}

/// <summary>One size: the generator's log is streamed into each database and variant in turn, and each is measured and dropped.</summary>
sealed class SizeRun
{
    const long Seed = 20261205;
    readonly long _size;
    readonly Options _o;
    readonly Model _m;
    readonly Sizing.Calibration _cal;
    readonly string _calPath;
    readonly Sizing.Resources _res;
    readonly Dictionary<string, string> _answers = new();
    int _mismatches;
    Digest _expected;
    long _entries, _quads;
    Samples _samples;
    double _genSeconds;
    string _tag => _size.ToString();

    public SizeRun(long size, Options o)
    {
        _size = size; _o = o;
        _m = new Model(Seed, size);
        _calPath = Path.Combine(o.Dir, "calibration.tsv");
        _cal = Sizing.Calibration.Load(_calPath);
        _res = Sizing.Probe(o.Dir, o.MemOverride, o.DiskOverride);
    }

    Db NewDb(string name) => name == "sqlite" ? new SqliteDb(_o.Dir) : new PgDb(_o.PgHost, _o.PgPort);

    // ---------------------------------------------------------------- the generator once, for the expected state, the samples and the sizes of the block forms
    void Study()
    {
        Out.Line($"-- generator pass, {_m.Total} final quads");
        var gen = new LogGen(_m);
        long raw = 0, gz = 0, br = 0, entriesOver1k = 0, small = 0;
        var swGen = Stopwatch.StartNew();
        double gzS = 0, brS = 0;
        foreach (var e in gen.Generate())
        {
            e.Prepare();
            var b = LogPatch.Utf8Length(e.Patch);
            raw += b;
            if (b > 1024) entriesOver1k++;
            if (e.Ops.Length <= 10) small++;
        }
        swGen.Stop();
        _genSeconds = swGen.Elapsed.TotalSeconds;
        _expected = gen.Final; _entries = gen.Entries; _quads = gen.Adds + gen.Removes;
        _samples = gen.Samples;
        Out.Line($"   {gen.Entries} entries, {gen.Adds} adds, {gen.Removes} removes, {gen.MinBatch} to {gen.MaxBatch} quads an entry, {small} entries of 10 or fewer quads, expected final {_expected}, generation and patch text and sha-256 {_genSeconds:0.0} s");
        // compression of every block, gzip and brotli from the framework at their optimal levels
        var gen2 = new LogGen(_m);
        var swc = Stopwatch.StartNew();
        foreach (var e in gen2.Generate())
        {
            e.Prepare();
            var t = Stopwatch.GetTimestamp(); gz += LogPatch.Gzip(e.Patch).Length; gzS += Stopwatch.GetElapsedTime(t).TotalSeconds;
            t = Stopwatch.GetTimestamp(); br += LogPatch.BrotliLength(e.Patch); brS += Stopwatch.GetElapsedTime(t).TotalSeconds;
        }
        Out.Line($"   patch text {raw / 1048576.0:0.0} MiB, gzip {gz / 1048576.0:0.0} MiB ({gz * 100.0 / raw:0.0} percent, {gzS:0.0} s), brotli {br / 1048576.0:0.0} MiB ({br * 100.0 / raw:0.0} percent, {brS:0.0} s), {entriesOver1k} of {gen.Entries} blocks over 1 KiB");
        Out.Result(_size, "-", "patch", "entries", gen.Entries);
        Out.Result(_size, "-", "patch", "lines", _quads);
        Out.Result(_size, "-", "patch", "bytes.raw", raw);
        Out.Result(_size, "-", "patch", "bytes.gzip", gz);
        Out.Result(_size, "-", "patch", "bytes.brotli", br);
        Out.Result(_size, "-", "patch", "gen.s", _genSeconds);
        Out.Result(_size, "-", "patch", "gzip.s", gzS);
        Out.Result(_size, "-", "patch", "brotli.s", brS);
    }

    // ---------------------------------------------------------------- the plan
    bool Decide(string what, Sizing.Need need)
    {
        var ok = Sizing.Allowed(need, _res, _o.Share, out var why);
        if (ok) { Out.Line($"   plan  {what}: runs, needs {Sizing.Fmt(need.Mem)} of memory and {Sizing.Fmt(need.Disk)} of disk"); return true; }
        if (_o.Allow) { Out.Line($"   plan  {what}: would be SKIPPED ({why}), runs because of --allow"); return true; }
        Out.Line($"   SKIP  {what}: {why}");
        Out.Result(_size, "-", "skip", what, why);
        return false;
    }

    public int Run()
    {
        Out.Line($"\n######## {_size} triples target, {_m.Total} final quads");
        Out.Line($"   resources: memory {Sizing.Fmt(_res.MemBytes)} ({_res.Source}), free disk {Sizing.Fmt(_res.DiskBytes)}, share {_o.Share:P0}");
        if (_size > _o.MaxTriples) { Out.Line($"   SKIP  size {_size}: above --max-triples {_o.MaxTriples}"); return 0; }
        Study();
        if (_o.RebuildOnly) return RunRebuilds();
        foreach (var dbName in _o.Dbs)
        {
            foreach (var v in _o.Variants.Where(x => VariantInfo.For(dbName).Contains(x)))
            {
                var what = $"{_size} {dbName} {VariantInfo.Name(v)}";
                if (!Decide(what, Sizing.ForLoad(_m.Total, dbName, v, _cal))) continue;
                try { RunVariant(dbName, v); }
                catch (Exception e) { Out.Line($"   FAILED {what}: {e.GetType().Name}: {e.Message}"); Out.Result(_size, dbName, VariantInfo.Name(v), "failed", e.Message.Replace('\t', ' ').Replace('\n', ' ')); }
            }
        }
        Out.Line($"   peak working set of this process for this size: {Mem.Peak() / 1048576} MiB, estimate for the largest step was {Sizing.Fmt(_o.Variants.Select(x => Sizing.ForLoad(_m.Total, "pg", x, _cal).Mem).Max())} with the database server counted, and for a rebuild {Sizing.Fmt(Sizing.ForRebuild(_m.Total, "sqlite", Variant.QuadText, _cal).Mem)}");
        Out.Result(_size, "-", "all", "peak.working.set.mib", Mem.Peak() / 1048576);
        Out.Line($"   answers that differed between schemas: {_mismatches}");
        Out.Result(_size, "-", "all", "answer.mismatches", _mismatches);
        return _mismatches == 0 ? 0 : 5;
    }

    /// <summary>
    /// The rebuild into the in-memory store, done in a process of its own for each database and variant. The engine keeps what it makes for a URI in a static cache,
    /// which a later gen 2 collection in the same process has to mark, so a rebuild beside other measurements would slow them.
    /// </summary>
    int RunRebuilds()
    {
        if (!_o.RebuildSizes.Contains(_size)) { Out.Line($"   no rebuild at {_size}, --rebuild-sizes says {string.Join(',', _o.RebuildSizes)}"); return 0; }
        foreach (var dbName in _o.Dbs)
            foreach (var v in _o.Variants.Where(x => VariantInfo.For(dbName).Contains(x)))
            {
                var vn = VariantInfo.Name(v);
                var what = $"{_size} {dbName} {vn} rebuild into dotNetRDF";
                if (!Decide(what, Sizing.ForRebuild(_m.Total, dbName, v, _cal))) continue;
                try
                {
                    using var db = NewDb(dbName);
                    db.Create($"{_size}-{dbName}-{vn}-rebuild"); db.CreateSchema(v);
                    Load(db, v, out _);
                    db.AfterBulk(v); db.Settle();
                    Out.Line($"\n== {what}");
                    var rb = Rebuild.Run(db, v);
                    Out.Result(_size, dbName, vn, "rebuild.s", rb.Seconds); Out.Result(_size, dbName, vn, "rebuild.bytes_per_triple", rb.HeapBytes / (double)rb.Count);
                    Out.Result(_size, dbName, vn, "correct.rebuild", rb.D.SameAs(_expected) ? "SAME" : "DIFFERENT");
                    Out.Line($"   rebuild into dotNetRDF {rb.Seconds:0.0} s ({rb.Lines} lines, {rb.Count} triples, {rb.HeapBytes / (double)rb.Count:0} bytes a triple), digest {rb.D} {(rb.D.SameAs(_expected) ? "SAME QUADS" : "DIFFERENT QUADS")}");
                    Out.Line($"   peak working set of this process {Mem.Peak() / 1048576} MiB, estimate {Sizing.Fmt(Sizing.ForRebuild(_m.Total, dbName, v, _cal).Mem)}");
                    Out.Result(_size, dbName, vn, "rebuild.peak.mib", Mem.Peak() / 1048576);
                    db.Drop();
                }
                catch (Exception e) { Out.Line($"   FAILED {what}: {e.GetType().Name}: {e.Message}"); }
            }
        return 0;
    }

    // ---------------------------------------------------------------- one database and variant
    void Check(string key, string answer)
    {
        if (!_answers.TryGetValue(key, out var first)) { _answers[key] = answer; return; }
        if (first != answer) { _mismatches++; if (_mismatches <= 10) Out.Line($"   MISMATCH {key}: {answer} against {first}"); }
    }

    void RunVariant(string dbName, Variant v)
    {
        var vn = VariantInfo.Name(v);
        var key = $"{_size}-{dbName}-{vn}";
        long R(string k, double x) { Out.Result(_size, dbName, vn, k, x); return 0; }
        void RS(string k, string x) => Out.Result(_size, dbName, vn, k, x);
        Out.Line($"\n== {_size} {dbName} {vn}");

        // ---- the load, with and without the indexes in place
        if (_size <= _o.LoadIxMax)
        {
            using var dbx = NewDb(dbName);
            dbx.Create(key + "-ix"); dbx.CreateSchema(v); dbx.CreateHistoryIndexes(v);
            var secs = Load(dbx, v, out _);
            dbx.Settle();
            R("loadix.s", secs); R("loadix.bytes", dbx.SizeBytes());
            Out.Line($"   load with the history indexes in place: {secs:0.0} s, {dbx.SizeBytes() / 1048576.0:0.0} MiB");
            dbx.Drop();
        }
        using var db = NewDb(dbName);
        db.Create(key);
        Out.Line($"   settings: {db.Describe()}");
        db.CreateSchema(v);
        var load = Load(db, v, out var bulkQuads);
        db.AfterBulk(v);
        R("load.s", load); R("load.net.s", load - _genSeconds); R("load.entries", _entries); R("load.lines", bulkQuads);
        Out.Line($"   bulk load {load:0.0} s ({load - _genSeconds:0.0} s beyond generating the entries), {_entries} entries, {bulkQuads} lines");
        var settle = Stats.Ms(db.Settle);
        var bytes = db.SizeBytes();
        R("bytes.noix", bytes);
        R("bytes.per_triple.noix", bytes / (double)_m.Total);
        Out.Line($"   size after load {bytes / 1048576.0:0.0} MiB, {bytes / (double)_m.Total:0.0} bytes a final triple ({db.Breakdown()}), settling took {settle / 1000:0.0} s");
        _cal.Set(dbName, v, false, bytes / (double)_m.Total);

        // ---- replay
        var reps = new List<double>();
        var ok = true;
        for (var i = 0; i < _o.ReplayReps; i++)
        {
            var sink = new DigestSink();
            reps.Add(Stats.Ms(() => Replay.Read(db, v, 0, sink.On)));
            ok &= sink.D.SameAs(_expected);
            if (i == 0) Out.Line($"   replay digest {sink.D}, generator's {_expected}, {(sink.D.SameAs(_expected) ? "SAME QUADS" : "DIFFERENT QUADS")}");
        }
        var st = Stats.Of(reps);
        R("replay.med_s", st.Med / 1000); R("replay.max_s", st.Max / 1000);
        RS("correct.replay", ok ? "SAME" : "DIFFERENT");
        Out.Line($"   replay to memory ({_o.ReplayReps} runs) median {st.Med / 1000:0.00} s, max {st.Max / 1000:0.00} s, {_quads / (st.Med / 1000):N0} lines/s");
        if (v == Variant.QuadDict && _size <= _o.JoinMax)
        {
            var sink = new DigestSink();
            var ms = Stats.Ms(() => Replay.Read(db, v, 0, sink.On, join: true));
            R("replay.join_s", ms / 1000);
            Out.Line($"   replay with the four term joins in SQL: {ms / 1000:0.00} s, {(sink.D.SameAs(_expected) ? "SAME QUADS" : "DIFFERENT QUADS")}");
        }
        var tailFrom = _entries - (long)Math.Ceiling(_entries * 0.01) + 1;
        var tails = new List<double>(); long tailLines = 0;
        for (var i = 0; i < 5; i++) { var sink = new DigestSink(); tails.Add(Stats.Ms(() => tailLines = Replay.Read(db, v, tailFrom, sink.On))); }
        var ts = Stats.Of(tails);
        R("tail.med_ms", ts.Med); R("tail.max_ms", ts.Max); R("tail.lines", tailLines);
        Out.Line($"   tail from entry {tailFrom} ({tailLines} lines, last 1 percent of entries) median {ts.Med:0.0} ms, max {ts.Max:0.0} ms" + (v == Variant.QuadDict ? ", the term table read into memory first" : ""));
        if (v == Variant.QuadDict)
        {
            var tj = new List<double>();
            for (var i = 0; i < 5; i++) { var sink = new DigestSink(); tj.Add(Stats.Ms(() => Replay.Read(db, v, tailFrom, sink.On, join: true))); }
            var tjs = Stats.Of(tj);
            R("tailjoin.med_ms", tjs.Med);
            Out.Line($"   tail with the four term joins in SQL, no term table read: median {tjs.Med:0.0} ms, max {tjs.Max:0.0} ms");
        }

        Guard(db, dbName, v);

        // ---- history queries without the history indexes, then appends, then the indexes
        RunQueries(db, dbName, v, "noix", scan: true);
        var next = _entries + 1;
        next = RunAppends(db, dbName, v, "noix", next, 0);
        db.Settle();
        var b2 = db.SizeBytes();
        var ixSecs = Stats.Ms(() => db.CreateHistoryIndexes(v)) / 1000;
        db.Settle();
        var b3 = db.SizeBytes();
        R("ix.s", ixSecs); R("ix.bytes", b3 - b2); R("bytes.ix", b3);
        R("bytes.per_triple.ix", (bytes + (b3 - b2)) / (double)_m.Total);
        _cal.Set(dbName, v, true, (bytes + (b3 - b2)) / (double)_m.Total);
        Out.Line($"   history indexes: {ixSecs:0.0} s to build, {(b3 - b2) / 1048576.0:0.0} MiB added, size now {b3 / 1048576.0:0.0} MiB ({db.Breakdown()})");
        RunQueries(db, dbName, v, "ix", scan: false);
        next = RunAppends(db, dbName, v, "ix", next, 100000);

        // ---- the log after the appends is the same in every schema
        var sink2 = new DigestSink();
        Replay.Read(db, v, 0, sink2.On);
        Check("replay.after.appends", sink2.D.ToString());
        Out.Line($"   replay after the appends {sink2.D}");

        Race(db, dbName, v, next);
        db.Drop();
        SaveCalibration();
    }

    void SaveCalibration()
    {
        var cur = Sizing.Calibration.Load(_calPath);
        foreach (var d in new[] { "sqlite", "pg" })
            foreach (var v in Enum.GetValues<Variant>())
                foreach (var ix in new[] { false, true })
                    if (_cal.Has(d, v, ix)) cur.Set(d, v, ix, _cal.Get(d, v, ix));
        cur.Save(_calPath);
    }

    double Load(Db db, Variant v, out long lines)
    {
        var terms = new TermCache();
        var bulk = db.NewBulk(v, terms);
        var gen = new LogGen(_m);
        var sw = Stopwatch.StartNew();
        foreach (var e in gen.Generate()) { e.Prepare(); bulk.Add(e); }
        bulk.Finish();
        sw.Stop();
        lines = bulk.Quads;
        if (!gen.Final.SameAs(_expected) || bulk.Entries != _entries) throw new InvalidOperationException("the generator was not repeatable");
        return sw.Elapsed.TotalSeconds;
    }

    // ---------------------------------------------------------------- the sequence guard
    void Guard(Db db, string dbName, Variant v)
    {
        var vn = VariantInfo.Name(v);
        var dict = v == Variant.QuadDict; var quad = VariantInfo.IsQuad(v);
        (long E, long Q, long T) Counts() => (db.Count("log_entry"), quad ? db.Count("log_quad") : 0, dict ? db.Count("term") : 0);
        var target = _entries;
        var marker = Model.Iri(Model.Ex + $"loser/{dbName}/{vn}");
        long MarkerRows()
        {
            using var c = db.Cmd(quad ? (dict ? "SELECT count(*) FROM term WHERE text = @m" : "SELECT count(*) FROM log_quad WHERE s = @m") : "SELECT count(*) FROM log_entry WHERE principal = @m");
            Db.P(c, "@m", System.Data.DbType.String).Value = dict || quad ? marker : "p-loser";
            return Convert.ToInt64(c.ExecuteScalar());
        }
        Entry Loser(long seq)
        {
            var g = Model.GVocabulary;
            var ops = Enumerable.Range(0, 3).Select(i => new Op(true, new Q(marker, Model.PLabel, $"\"loser {i}\"", g))).ToArray();
            return new Entry { Sequence = seq, Ops = ops, M = new Meta("http://example.org/cause/loser", "p-loser", Metas.Profile, "00", Metas.T0, "http://example.org/scope/0") };
        }
        var before = Counts();
        var verifiedBefore = Replay.Verify(db, v, target);
        var allOk = true;
        using var ap = new Appender(db, v);
        var tests = new List<(string Name, long Seq, Appender.Order Order)> { ("same position, entry first", target, Appender.Order.Normal) };
        if (dict) tests.Add(("same position, terms first", target, Appender.Order.TermsFirst));
        if (quad) { tests.Add(("same position, quads first", target, Appender.Order.QuadsFirst)); tests.Add(("a new position, quads first, no entry", target + 1, Appender.Order.QuadsFirst)); }
        foreach (var (name, seq, order) in tests)
        {
            string outcome;
            try
            {
                if (order == Appender.Order.QuadsFirst && seq > target) { ap.Append(Loser(seq), order); }
                else ap.Append(Loser(seq), order);
                outcome = "ACCEPTED";
                allOk = false;
            }
            catch (Exception e) when (db.IsUniqueViolation(e)) { outcome = "refused, unique violation"; }
            catch (Exception e) when (db.IsForeignKeyViolation(e)) { outcome = "refused, foreign key violation"; }
            catch (Exception e) { outcome = "refused, " + e.GetType().Name + " " + e.Message.Split('\n')[0]; }
            var after = Counts();
            var same = after == before && MarkerRows() == 0 && Replay.Verify(db, v, target);
            if (VariantInfo.IsQuad(v) && seq > target) same &= !EntryExists(db, seq);
            allOk &= same && outcome != "ACCEPTED";
            Out.Line($"   guard, {name}: {outcome}. Rows before {before}, after {after}, rows of the losing write {MarkerRows()}, entry {target} still verifies {Replay.Verify(db, v, target)}");
        }
        Out.Result(_size, dbName, vn, "guard", allOk && verifiedBefore ? "REFUSED, NOTHING CHANGED" : "FAILED");
    }

    static bool EntryExists(Db db, long seq)
    {
        using var c = db.Cmd("SELECT count(*) FROM log_entry WHERE epoch = @e AND sequence = @q");
        Db.P(c, "@e", System.Data.DbType.Int32).Value = Entry.Epoch; Db.P(c, "@q", System.Data.DbType.Int64).Value = seq;
        return Convert.ToInt64(c.ExecuteScalar()) > 0;
    }

    // ---------------------------------------------------------------- history queries
    void RunQueries(Db db, string dbName, Variant v, string stage, bool scan)
    {
        var vn = VariantInfo.Name(v);
        var quad = VariantInfo.IsQuad(v);
        // block schema answers Q1 to Q3 by scanning in both stages, quad schemas scan without the indexes
        var heavy = scan || !quad;
        var reps = heavy ? _o.ScanReps : _o.QueryReps;
        // the samples in a fixed shuffled order, so that any few of them are a mixture of the concepts and the assets, the same in every run
        static List<T> Shuffle<T>(List<T> xs) => xs.Select((x, k) => (x, h: Digest.Mix((ulong)k * 0x9E3779B97F4A7C15UL + 17))).OrderBy(t => t.h).Select(t => t.x).ToList();
        var subjects = Shuffle(_samples.Subjects); var pairs = Shuffle(_samples.Pairs);
        var span = _entries * Metas.StepMs;
        var ranges = Enumerable.Range(0, 20).Select(k => ("p-" + k.ToString("D4"), Metas.T0 + span * (k % 9) / 10, Metas.T0 + span * (k % 9) / 10 + span / 10)).ToList();

        void Run(string name, int n, Func<int, string> call)
        {
            var times = new List<double>();
            for (var i = 0; i < n + 1; i++)       // the first call is a warm-up and is not counted, but its answer is checked
            {
                string ans = null;
                var ms = Stats.Ms(() => ans = call(i));
                if (i > 0) times.Add(ms);
                Check($"{name}|{i}", ans);
            }
            var st = Stats.Of(times);
            Out.Result(_size, dbName, vn, $"{name}.{stage}.med_ms", st.Med); Out.Result(_size, dbName, vn, $"{name}.{stage}.p95_ms", st.P95);
            Out.Line($"   {name} {stage}: median {st.Med:0.000} ms, p95 {st.P95:0.000} ms over {n} calls");
        }
        Run("q1", reps, i => Queries.Q1(db, v, subjects[i % subjects.Count]));
        Run("q2", reps, i => Queries.Q2(db, v, pairs[i % pairs.Count].S, pairs[i % pairs.Count].P));
        Run("q3v", Math.Min(reps, 5), i => Queries.Q3(db, v, Model.GVocabulary, _entries));
        Run("q3a", Math.Min(reps, 3), i => Queries.Q3(db, v, _m.AssetGraph(0), _entries / 2));
        Run("q4", _o.QueryReps, i => Queries.Q4(db, ranges[i % ranges.Count].Item1, ranges[i % ranges.Count].Item2, ranges[i % ranges.Count].Item3));
    }

    // ---------------------------------------------------------------- appends of 1, 100 and 500 quads, each in its own transaction
    long RunAppends(Db db, string dbName, Variant v, string stage, long next, long assetOffset)
    {
        var vn = VariantInfo.Name(v);
        using var ap = new Appender(db, v);
        var asset = _m.Assets + assetOffset;
        foreach (var quads in new[] { 1, 100, 500 })
        {
            // single-quad appends vary with the disk's flush, so there are many. Larger ones are fewer at a small size, so that they do not outgrow the data
            var reps = quads == 1 ? 200 : quads == 100 ? (_size <= 100000 ? 30 : _size <= 1000000 ? 60 : 100) : (_size <= 100000 ? 10 : _size <= 1000000 ? 20 : 50);
            var times = new List<double>();
            for (var i = 0; i < reps + 3; i++)      // three warm-up appends first, counted in the log but not in the times
            {
                var e = LogGen.Appended(_m, next++, asset, quads);
                asset += (quads + 9) / 10;
                var ms = Stats.Ms(() => ap.Append(e));
                if (i >= 3) times.Add(ms);
            }
            var st = Stats.Of(times);
            Out.Result(_size, dbName, vn, $"append{quads}.{stage}.med_ms", st.Med); Out.Result(_size, dbName, vn, $"append{quads}.{stage}.p95_ms", st.P95);
            Out.Line($"   append of {quads} quads {stage}: median {st.Med:0.00} ms, p95 {st.P95:0.00} ms over {reps} entries");
        }
        return next;
    }

    // ---------------------------------------------------------------- two writers at one position
    void Race(Db db, string dbName, Variant v, long next)
    {
        var vn = VariantInfo.Name(v);
        const int rounds = 10;
        var oneWinner = 0; var coherent = 0; var refusedUnique = 0;
        using var a = db.Fork(); using var b = db.Fork();
        using var apA = new Appender(a, v); using var apB = new Appender(b, v);
        for (var r = 0; r < rounds; r++)
        {
            var seq = next++;
            var ea = LogGen.Appended(_m, seq, _m.Assets + 200000 + r * 100, 20);
            var eb = LogGen.Appended(_m, seq, _m.Assets + 300000 + r * 100, 21);
            ea.M = eb.M with { Principal = "p-race-a" }; eb.M = eb.M with { Principal = "p-race-b" };
            using var barrier = new Barrier(2);
            Exception exA = null, exB = null;
            var ta = new Thread(() => { barrier.SignalAndWait(); try { apA.Append(ea); } catch (Exception e) { exA = e; } });
            var tb = new Thread(() => { barrier.SignalAndWait(); try { apB.Append(eb); } catch (Exception e) { exB = e; } });
            ta.Start(); tb.Start(); ta.Join(); tb.Join();
            var winners = (exA == null ? 1 : 0) + (exB == null ? 1 : 0);
            if (winners == 1) oneWinner++;
            var loser = exA ?? exB;
            if (loser != null && db.IsUniqueViolation(loser)) refusedUnique++;
            var expect = exA == null ? 20 : 21;
            if (winners == 1 && CountOps(db, v, seq) == expect && Replay.Verify(db, v, seq)) coherent++;
        }
        Out.Line($"   race, two writers at one position, {rounds} rounds: exactly one accepted in {oneWinner}, the other refused with a unique violation in {refusedUnique}, the stored entry is the winner's alone and verifies in {coherent}");
        Out.Result(_size, dbName, vn, "race", $"{oneWinner}/{refusedUnique}/{coherent} of {rounds}");
    }

    static long CountOps(Db db, Variant v, long seq)
    {
        if (VariantInfo.IsQuad(v))
        {
            using var c = db.Cmd("SELECT count(*) FROM log_quad WHERE epoch = @e AND sequence = @q");
            Db.P(c, "@e", System.Data.DbType.Int32).Value = Entry.Epoch; Db.P(c, "@q", System.Data.DbType.Int64).Value = seq;
            return Convert.ToInt64(c.ExecuteScalar());
        }
        long n = 0;
        using var c2 = db.Cmd("SELECT patch FROM log_entry WHERE epoch = @e AND sequence = @q");
        Db.P(c2, "@e", System.Data.DbType.Int32).Value = Entry.Epoch; Db.P(c2, "@q", System.Data.DbType.Int64).Value = seq;
        using var r = c2.ExecuteReader(); r.Read();
        var text = v == Variant.BlockGz ? LogPatch.Gunzip(r.GetFieldValue<byte[]>(0)) : r.GetString(0);
        foreach (var ch in text) if (ch == '\n') n++;
        return n;
    }
}
