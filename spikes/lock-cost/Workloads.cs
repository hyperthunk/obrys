// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using Obrys.Eligibility;
using VDS.RDF;

/// <summary>What every reader and the writer share during one workload. Phase 0 warms up, 1 measures, 2 stops.</summary>
sealed class Shared
{
    public volatile int Phase;
    long _violations, _errors;
    public string FirstViolation, FirstError;
    public long Violations => Interlocked.Read(ref _violations);
    public long Errors => Interlocked.Read(ref _errors);

    public void Violate(string what)
    {
        if (Interlocked.Increment(ref _violations) == 1) FirstViolation = what;
    }

    public void Error(Exception e)
    {
        if (Interlocked.Increment(ref _errors) == 1) FirstError = e.GetType().Name + ": " + e.Message;
    }
}

/// <summary>One thread's figures. Latency runs from the call to its answer, the lock's wait included, and the wait is the time to enter the lock.</summary>
sealed class Stats
{
    public readonly Dictionary<string, Histogram> Latency = new();
    public readonly Histogram All = new(), Wait = new(), Hold = new();
    public long Ops;

    public void Record(string kind, long ticks, Gate.Timing t)
    {
        if (!Latency.TryGetValue(kind, out var h)) Latency[kind] = h = new Histogram();
        h.Add(ticks);
        All.Add(ticks);
        Wait.Add(t.Wait);
        Hold.Add(t.Hold);
        Ops++;
    }

    public void Merge(Stats s)
    {
        foreach (var (k, h) in s.Latency)
        {
            if (!Latency.TryGetValue(k, out var mine)) Latency[k] = mine = new Histogram();
            mine.Merge(h);
        }
        All.Merge(s.All); Wait.Merge(s.Wait); Hold.Merge(s.Hold);
        Ops += s.Ops;
    }
}

sealed record Options(double Seconds, double ImportShare, long BatchTriples, int WriteEveryMs, int EditEveryMs, double Share, bool Allow, long MemOverride, long Seed);

/// <summary>The three workloads and the plan step. Each runs readers matched to the cores against one writer, and fails on a wrong result, never on a time.</summary>
static class Workloads
{
    static long Now => Stopwatch.GetTimestamp();
    static double Seconds(long ticks) => ticks / (double)Stopwatch.Frequency;

    /// <summary>Runs reader threads and one writer. The writer decides when the measurement starts and ends by setting the phase.</summary>
    /// <summary>The writer's marks of the measured window.</summary>
    sealed class Window(Shared shared)
    {
        public long From, To;
        public TimeSpan PauseFrom, PauseTo;
        public int Gen2From, Gen2To;
        public void Start() { PauseFrom = GC.GetTotalPauseDuration(); Gen2From = GC.CollectionCount(2); From = Now; shared.Phase = 1; }
        /// <summary>Ends the measurement. Readers go on, unmeasured, until the writer returns.</summary>
        public void End() { To = Now; shared.Phase = 3; PauseTo = GC.GetTotalPauseDuration(); Gen2To = GC.CollectionCount(2); }
    }

    /// <summary>The collector's pauses inside the last measured window, which stop every reader and the writer alike.</summary>
    [ThreadStatic] public static string LastGc;

    static (Stats Readers, double MeasuredSeconds) Run(int readers, Shared shared, Func<int, Random, Stats, Action> readerOp, Action<Window> writer, long seed)
    {
        var stats = new Stats[readers];
        var threads = new List<Thread>();
        var window = new Window(shared);
        for (var r = 0; r < readers; r++)
        {
            var index = r;
            stats[r] = new Stats();
            var rnd = new Random((int)(seed + 7919 * (index + 1)));
            var op = readerOp(index, rnd, stats[r]);
            threads.Add(new Thread(() =>
            {
                while (shared.Phase != 2)
                {
                    try { op(); }
                    catch (Exception e) { shared.Error(e); }
                }
            }) { IsBackground = true, Name = "reader " + index });
        }
        var w = new Thread(() =>
        {
            try { writer(window); }
            catch (Exception e) { shared.Error(e); }
            finally
            {
                // the reads begun inside the window finish, measured, before the readers stop
                if (shared.Phase == 1) window.End();
                Thread.Sleep(300);
                shared.Phase = 2;
            }
        }) { IsBackground = true, Name = "writer" };
        foreach (var t in threads) t.Start();
        w.Start();
        w.Join();
        foreach (var t in threads) t.Join();
        if (window.To == 0) { window.To = Now; window.PauseTo = GC.GetTotalPauseDuration(); window.Gen2To = GC.CollectionCount(2); }
        LastGc = $"the collector paused {(window.PauseTo - window.PauseFrom).TotalMilliseconds:0} ms in all inside the window, with {window.Gen2To - window.Gen2From} full collections";
        var all = new Stats();
        foreach (var s in stats) all.Merge(s);
        return (all, Seconds(window.To - window.From));
    }

    /// <summary>Times a reader's call and records it while the measurement runs.</summary>
    static void Timed(Shared shared, Stats stats, string kind, Func<Gate.Timing> call)
    {
        // a read is measured where it starts inside the window, or starts before it and ends inside or after it, so a read the writer held up is never left out
        var before = shared.Phase;
        var start = Now;
        var t = call();
        var end = Now;
        var after = shared.Phase;
        if (before == 1 || (before == 0 && after is 1 or 3)) stats.Record(kind, end - start, t);
    }

    static string Line(Stats s, double seconds, string kind) =>
        s.Latency.TryGetValue(kind, out var h) ? $"{kind} {h.Count} ops, {h.Summary()}" : $"{kind} none";

    public static void Report(Action<string> say, string head, Stats readers, double seconds, Histogram writeWait, Histogram writeHold, Shared shared, string extra)
    {
        say($"RESULT {head}");
        say($"  measured {seconds * 1000:0} ms, {readers.Ops:N0} reads, {readers.Ops / Math.Max(seconds, 1e-9):N0} reads/s");
        say($"  read latency ms, median / p95 / p99 / max: all {readers.All.Summary()}");
        foreach (var k in readers.Latency.Keys.OrderBy(k => k)) say($"    {Line(readers, seconds, k)}");
        say($"  read lock wait ms, median / p95 / p99 / max: {readers.Wait.Summary()}, longest stall {Histogram.F(readers.Wait.Max)} ms");
        say($"  read lock hold ms, median / p95 / p99 / max: {readers.Hold.Summary()}");
        say($"  writes {writeWait.Count}, writer wait ms median / p95 / p99 / max: {writeWait.Summary()}, hold ms: {writeHold.Summary()}, total held {Histogram.F(writeHold.TotalMs)} ms");
        if (extra.Length > 0) say("  " + extra);
        say("  " + LastGc);
        say($"  check: {(shared.Violations == 0 && shared.Errors == 0 ? "pass" : "FAIL")}, {shared.Violations} wrong results{(shared.FirstViolation != null ? " (first: " + shared.FirstViolation + ")" : "")}, {shared.Errors} exceptions{(shared.FirstError != null ? " (first: " + shared.FirstError + ")" : "")}");
    }

    // ---------------------------------------------------------------- the reads every workload mixes

    static void LookupOp(World w, Shared shared, Stats stats, Random rnd)
    {
        var asset = rnd.NextInt64(w.M.Assets);
        Timed(shared, stats, "lookup", () =>
        {
            var (statuses, classes) = w.Lookup(asset, out var t);
            if (statuses != 1) shared.Violate($"asset {asset} has {statuses} statuses");
            if (classes.Count != 1 || ((IUriNode)classes[0]).Uri.AbsoluteUri != Model.ConceptIri(w.M.ConceptOf(asset))[1..^1]) shared.Violate($"asset {asset} has the wrong class");
            return t;
        });
    }

    static void EvaluateOp(World w, Shared shared, Stats stats, long asset, Func<(long Version, Plan Plan)> plan)
    {
        Timed(shared, stats, "evaluate", () =>
        {
            var (version, p) = plan();
            var d = w.Evaluate(p, asset, out var t);
            var expected = w.Elig.Permitted(version, w.M.ConceptOf(asset));
            if (expected ? !d.IsPermitted : !d.IsDenied) shared.Violate($"asset {asset} at version {version} decided {Eligible.Describe(d)}, the oracle says {(expected ? "Permitted" : "Denied")}");
            return t;
        });
    }

    static void AssetRowsOp(World w, Shared shared, Stats stats, Random rnd)
    {
        var asset = rnd.NextInt64(w.M.Assets);
        Timed(shared, stats, "sparql-asset", () =>
        {
            var rows = w.AssetRows(asset, out var t);
            if (rows != Model.TriplesPerAsset) shared.Violate($"asset {asset} has {rows} rows by SPARQL");
            return t;
        });
    }

    static void SiteOp(World w, Shared shared, Stats stats, Random rnd, Func<int, long, bool> allowed)
    {
        var site = rnd.Next(Model.Sites);
        Timed(shared, stats, "sparql-site", () =>
        {
            var n = w.SiteCount(site, out var t);
            if (!allowed(site, n)) shared.Violate($"site {site} counts {n} assets, base {w.BaseBySite[site]}");
            return t;
        });
    }

    // ---------------------------------------------------------------- interactive

    public static int Interactive(World w, Options o, int readers, Action<string> say, string head, bool splitWrites = false)
    {
        var shared = new Shared();
        var plan = w.BuildPlan(out _);
        if (plan.Version != 0) throw new InvalidOperationException("the vocabulary is not at version 0");
        var writeWait = new Histogram(); var writeHold = new Histogram();
        var last = new Dictionary<long, int>();
        var (stats, seconds) = Run(readers, shared, (i, rnd, s) => () =>
        {
            var r = rnd.Next(100);
            if (r < 55) LookupOp(w, shared, s, rnd);
            else if (r < 80) EvaluateOp(w, shared, s, rnd.NextInt64(w.M.Assets), () => plan);
            else if (r < 95) AssetRowsOp(w, shared, s, rnd);
            else SiteOp(w, shared, s, rnd, (site, n) => n == w.BaseBySite[site]);
        }, window =>
        {
            var rnd = new Random((int)o.Seed);
            Thread.Sleep(1000);
            var start = Now;
            window.Start();
            while (Seconds(Now - start) < o.Seconds)
            {
                Thread.Sleep(o.WriteEveryMs);
                var asset = rnd.NextInt64(w.M.Assets);
                var status = rnd.Next(Model.Statuses);
                w.SetStatus(asset, status, out var t, splitWrites);
                last[asset] = status;
                writeWait.Add(t.Wait); writeHold.Add(t.Hold);
            }
            window.End();
        }, o.Seed);
        // every asset written holds exactly the status written last
        var wrong = 0;
        foreach (var (asset, status) in last)
        {
            var s = World.U(Model.AssetIri(asset)[1..^1]);
            var found = w.Store[World.U(w.M.AssetGraph(asset)[1..^1])].GetTriplesWithSubjectPredicate(s, World.Status).Select(t => ((IUriNode)t.Object).Uri.AbsoluteUri).ToList();
            if (found.Count != 1 || found[0] != Model.Ex + "status/" + status) wrong++;
        }
        if (wrong > 0) shared.Violate($"{wrong} of {last.Count} assets written do not hold the status written last");
        Report(say, head, stats, seconds, writeWait, writeHold, shared, $"one status change every {o.WriteEveryMs} ms by SPARQL update, {last.Count} assets written, final statuses checked");
        return shared.Violations + shared.Errors == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- import

    public static readonly string[] ImportVariants = ["one-entry", "adopt", "batches", "stage"];

    public static int Import(World w, Options o, int readers, string variant, long importTriples, Action<string> say, string head, bool promiseOverride = false)
    {
        var shared = new Shared();
        var plan = w.BuildPlan(out _);
        var assets = importTriples / Model.TriplesPerAsset;
        var total = assets * Model.TriplesPerAsset;
        var batchAssets = Math.Max(1, o.BatchTriples / Model.TriplesPerAsset);
        var batchTriples = batchAssets * Model.TriplesPerAsset;
        var first = w.M.Assets;
        var bySite = w.ImportBySite(first, assets);
        var partial = variant == "batches" && !promiseOverride;
        var writeWait = new Histogram(); var writeHold = new Histogram();
        long before = w.TotalTriples();
        IGraph source = null;
        var adopted = false;
        if (variant != "adopt") w.Store.Add(new Graph(World.Import));
        if (variant is "one-entry" or "adopt") source = w.BuildImport(first, assets);
        var seen = new long[readers];

        var (stats, seconds) = Run(readers, shared, (i, rnd, s) => () =>
        {
            var r = rnd.Next(100);
            if (r < 40) LookupOp(w, shared, s, rnd);
            else if (r < 60) EvaluateOp(w, shared, s, rnd.NextInt64(w.M.Assets), () => plan);
            else if (r < 80)
                Timed(shared, s, "import-visible", () =>
                {
                    var n = w.ImportVisible(out var t);
                    if (n < seen[i]) shared.Violate($"a reader saw {n} imported triples after {seen[i]}");
                    seen[i] = n;
                    var ok = partial ? n == total || n % batchTriples == 0 : n == 0 || n == total;
                    if (!ok) shared.Violate($"a reader saw {n} of {total} imported triples, which the {variant} variant does not allow");
                    return t;
                });
            else if (r < 90) AssetRowsOp(w, shared, s, rnd);
            else SiteOp(w, shared, s, rnd, (site, n) => partial ? n >= w.BaseBySite[site] && n <= w.BaseBySite[site] + bySite[site] : n == w.BaseBySite[site] || n == w.BaseBySite[site] + bySite[site]);
        }, window =>
        {
            Thread.Sleep(1000);
            window.Start();
            Gate.Timing t;
            switch (variant)
            {
                case "one-entry":
                case "adopt":
                    w.Merge(source, list: true, out t);
                    writeWait.Add(t.Wait); writeHold.Add(t.Hold);
                    adopted = ReferenceEquals(w.Store[World.Import], source);
                    break;
                case "batches":
                case "stage":
                    for (long a = 0; a < assets; a += batchAssets)
                    {
                        var batch = w.BuildImport(first + a, Math.Min(batchAssets, assets - a));
                        w.Merge(batch, list: variant == "batches" && a == 0, out t);
                        writeWait.Add(t.Wait); writeHold.Add(t.Hold);
                    }
                    if (variant == "stage")
                    {
                        w.Publish(World.Import, out t);
                        writeWait.Add(t.Wait); writeHold.Add(t.Hold);
                    }
                    break;
            }
            window.End();
        }, o.Seed);
        source = null;

        var visible = w.ImportVisible(out _);
        var after = w.TotalTriples();
        if (visible != total) shared.Violate($"after the import a reader sees {visible} of {total} imported triples");
        if (after != before + total + 1) shared.Violate($"after the import the dataset holds {after} triples, {before} + {total} + 1 expected");
        var extra = $"{variant}: {total:N0} triples imported in {(variant is "batches" or "stage" ? $"batches of {batchTriples:N0}" : "one write")}, import took {seconds * 1000:0} ms of which the lock was held {Histogram.F(writeHold.TotalMs)} ms"
            + (variant is "one-entry" or "adopt" ? $", the built graph {(adopted ? "was adopted by the store, not copied" : "was copied into the store's graph")}" : "");
        Report(say, head, stats, seconds, writeWait, writeHold, shared, extra);
        w.DropImport();
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        return shared.Violations + shared.Errors == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- authoring

    sealed class PlanCache(World w, Histogram builds)
    {
        Lazy<(long, Plan)> _lazy = Make(w, builds);

        static Lazy<(long, Plan)> Make(World w, Histogram builds) => new(() =>
        {
            var p = w.BuildPlan(out var t);
            lock (builds) builds.Add(t.Hold);
            return p;
        }, LazyThreadSafetyMode.ExecutionAndPublication);

        public (long, Plan) Get() => Volatile.Read(ref _lazy).Value;
        public void Clear() => Volatile.Write(ref _lazy, Make(w, builds));
    }

    public static int Authoring(World w, Options o, int readers, Action<string> say, string head)
    {
        var shared = new Shared();
        var builds = new Histogram();
        var cache = new PlanCache(w, builds);
        var writeWait = new Histogram(); var writeHold = new Histogram();
        // the assets whose decision the edit changes, and some others, so evaluations meet both
        var under = new HashSet<int>();
        {
            var kids = w.M.Children();
            var q = new Queue<int>(); q.Enqueue(w.Elig.Moved); under.Add(w.Elig.Moved);
            while (q.Count > 0) foreach (var k in kids[q.Dequeue()]) if (under.Add(k)) q.Enqueue(k);
        }
        var moving = new List<long>();
        for (long i = 0; i < w.M.Assets && moving.Count < 500; i++)
            if (under.Contains(w.M.ConceptOf(i)) && w.Elig.Permitted(0, w.M.ConceptOf(i)) != w.Elig.Permitted(1, w.M.ConceptOf(i))) moving.Add(i);
        if (moving.Count == 0) throw new InvalidOperationException("no asset's decision changes with the edit, so the authoring check would prove nothing");
        long version = 0;
        var (stats, seconds) = Run(readers, shared, (i, rnd, s) => () =>
        {
            var r = rnd.Next(100);
            if (r < 35) EvaluateOp(w, shared, s, moving[rnd.Next(moving.Count)], cache.Get);
            else if (r < 70) EvaluateOp(w, shared, s, rnd.NextInt64(w.M.Assets), cache.Get);
            else LookupOp(w, shared, s, rnd);
        }, window =>
        {
            Thread.Sleep(1000);
            var start = Now;
            window.Start();
            while (Seconds(Now - start) < o.Seconds)
            {
                Thread.Sleep(o.EditEveryMs);
                version++;
                w.EditVocabulary(version, out var t);
                cache.Clear();
                writeWait.Add(t.Wait); writeHold.Add(t.Hold);
            }
            window.End();
        }, o.Seed);
        var final = w.BuildPlan(out _);
        if (final.Version != version) shared.Violate($"the vocabulary is at version {final.Version} after {version} edits");
        var extra = $"{version} vocabulary edits, one every {o.EditEveryMs} ms, each clearing the plan. {builds.Count} plan builds under the read lock, hold ms median / p95 / p99 / max: {builds.Summary()}. {moving.Count} assets whose decision each edit changes";
        Report(say, head, stats, seconds, writeWait, writeHold, shared, extra);
        // back to version 0's shape for anything after
        if (version % 2 == 1) w.EditVocabulary(version + 1, out _);
        return shared.Violations + shared.Errors == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- the plan as a scheme grows

    public static int PlanGrowth(int members, Options o, Action<string> say)
    {
        var w = World.ForScheme(members);
        var shared = new Shared();
        // single thread first, as many builds as fit in two seconds, at least three
        var single = new Histogram();
        var sw = Stopwatch.StartNew();
        (long, Plan) built = default;
        while (single.Count < 3 || (sw.Elapsed.TotalSeconds < 2 && single.Count < 200))
        {
            built = w.BuildPlan(out var t);
            single.Add(t.Hold);
        }
        foreach (var k in new[] { 0, 1, 2, members / 2, members - 1 })
        {
            var concept = Obrys.Eligibility.Term.NewIri(Model.Ex + "concept/" + k);
            var d = Evaluation.decide(built.Item2, Microsoft.FSharp.Collections.ListModule.OfSeq(new[] { new Fact(concept, Eligible.CandidateConcept, concept) }));
            var expected = w.Elig.Permitted(0, k);
            if (expected ? !d.IsPermitted : !d.IsDenied) shared.Violate($"member {k} decided {Eligible.Describe(d)}, the oracle says {(expected ? "Permitted" : "Denied")}");
        }
        // then a builder that never stops, a writer that arrives at random, and a reader of lookups behind them
        var writeWait = new Histogram(); var writeHold = new Histogram(); var contended = new Histogram();
        var (stats, seconds) = Run(2, shared, (i, rnd, s) => i == 0
            ? () =>
            {
                var measuring = shared.Phase == 1;
                w.BuildPlan(out var t);
                if (measuring) lock (contended) contended.Add(t.Hold);
            }
            : () =>
            {
                var k = rnd.Next(members);
                Timed(shared, s, "lookup", () => { w.LookupBroader(k, out var t); return t; });
            }, window =>
        {
            var rnd = new Random((int)o.Seed);
            Thread.Sleep(500);
            var start = Now;
            window.Start();
            var n = 0;
            while (Seconds(Now - start) < Math.Max(3, o.Seconds / 2) || n < (members >= 100_000 ? 5 : 20))
            {
                Thread.Sleep(rnd.Next(1, 10));
                w.Note(n++, out var t);
                writeWait.Add(t.Wait); writeHold.Add(t.Hold);
                if (Seconds(Now - start) > 120) break;
            }
            window.End();
        }, o.Seed);
        say($"RESULT plan members={members} triples={w.TotalTriples()}");
        say($"  plan build alone, {single.Count} builds, read lock held ms median / p95 / max: {Histogram.F(single.P(50))} / {Histogram.F(single.P(95))} / {Histogram.F(single.Max)}, {single.P(50) * 1000 / members:0.000} ms a thousand members at the median");
        say($"  beside a writer, {contended.Count} builds, held ms median / max: {Histogram.F(contended.P(50))} / {Histogram.F(contended.Max)}");
        say($"  writer wait ms median / p95 / p99 / max: {writeWait.Summary()} over {writeWait.Count} writes, hold ms median {Histogram.F(writeHold.P(50))}");
        say("  " + LastGc);
        say($"  a lookup reader behind them, {stats.Ops} lookups, latency ms median / p95 / p99 / max: {stats.All.Summary()}, longest stall {Histogram.F(stats.Wait.Max)} ms");
        say($"  check: {(shared.Violations == 0 && shared.Errors == 0 ? "pass" : "FAIL")}, {shared.Violations} wrong results{(shared.FirstViolation != null ? " (first: " + shared.FirstViolation + ")" : "")}, {shared.Errors} exceptions{(shared.FirstError != null ? " (first: " + shared.FirstError + ")" : "")}");
        return shared.Violations + shared.Errors == 0 ? 0 : 1;
    }
}
