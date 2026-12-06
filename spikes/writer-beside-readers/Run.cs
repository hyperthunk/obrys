// SPDX-License-Identifier: MPL-2.0
// One run of one case on one target, in a process of its own: the writers and readers on threads, a watchdog, and the checks after.
using System.Diagnostics;
using System.Text;

namespace WriterBesideReaders;

/// <summary>A case names its readers and its writers. A writer is "api" (the graph API) or "sparql" (an update through the processor), on the A or B slots.</summary>
sealed record Case(string Name, string[] Readers, (string How, char Slots)[] Writers, string[] Variants, string Question);

static class Cases
{
    static readonly string[] ApiReaders = { Readers.Lookup, Readers.Walk, Readers.Copy };
    static readonly string[] SparqlReaders = { Readers.SparqlGen, Readers.SparqlSides };
    static readonly string[] Datasets = { "dataset", "tsdataset", "locked" };

    public static readonly Case[] All =
    {
        new("api-rw", ApiReaders, new[] { ("api", 'A') }, new[] { "graph", "tsgraph", "dataset", "tsdataset", "locked", "snapshot" },
            "readers by the graph API beside one writer by the graph API"),
        new("sparql-rw", SparqlReaders, new[] { ("sparql", 'A') }, Datasets, "readers by SPARQL query beside one writer by SPARQL update"),
        new("api-read-sparql-write", ApiReaders, new[] { ("sparql", 'A') }, Datasets, "readers by the graph API beside one writer by SPARQL update"),
        new("sparql-read-api-write", SparqlReaders, new[] { ("api", 'A') }, Datasets, "readers by SPARQL beside one writer by the graph API"),
        new("api-ww", Array.Empty<string>(), new[] { ("api", 'A'), ("api", 'B') }, new[] { "graph", "tsgraph", "dataset", "tsdataset", "locked" },
            "two writers by the graph API, each on slots of its own and both on one counter"),
        new("sparql-ww", Array.Empty<string>(), new[] { ("sparql", 'A'), ("sparql", 'B') }, Datasets, "two writers by SPARQL update, each on slots of its own and both on one counter"),
        new("mixed-ww", Array.Empty<string>(), new[] { ("api", 'A'), ("sparql", 'B') }, Datasets, "one writer by the graph API and one by SPARQL update"),
    };

    public static Case Find(string name) => All.Single(c => c.Name == name);
}

/// <summary>The counts one worker keeps, read by the watchdog and the report.</summary>
sealed class Worker
{
    public string Name;
    public long Ops, Bad, Batches;
    public volatile string Doing = "starting";
    public string FirstBad;
    public long LastGeneration = -1;
    public readonly Dictionary<string, int> Exceptions = new();
    public bool WriterThrew;
    public volatile bool Finished;

    public void Record(Exception e)
    {
        var frames = new StackTrace(e).GetFrames().Take(4).Select(f => f.GetMethod() is { } m ? m.DeclaringType?.Name + "." + m.Name : "?");
        var message = e.Message.Length > 90 ? e.Message[..90] : e.Message;
        var key = e.GetType().FullName + ": " + message.Replace('\n', ' ').Replace('\t', ' ') + " @ " + string.Join(" < ", frames);
        lock (Exceptions) Exceptions[key] = Exceptions.GetValueOrDefault(key) + 1;
    }
}

static class Child
{
    /// <summary>child case variant size seed durationMs [watchdog|nowatchdog]. Prints lines the parent reads, and exits 0, or 3 when the watchdog finds a hang.</summary>
    public static int Start(string[] args)
    {
        string caseName = args[0], variant = args[1];
        int size = int.Parse(args[2]), seed = int.Parse(args[3]), duration = int.Parse(args[4]);
        bool watchdog = args.Length < 6 || args[5] != "nowatchdog";
        if (caseName.StartsWith("selfcheck-")) return SelfHang(caseName, watchdog);

        var c = Cases.Find(caseName);
        var w = World.Build(size, seed);
        var t = Target.Make(variant);
        var load = Stopwatch.StartNew();
        t.Load(w);
        load.Stop();

        var writers = c.Writers.Select(x => new Worker { Name = x.How + "-" + x.Slots }).ToList();
        var readers = c.Readers.Select(r => new Worker { Name = r }).ToList();
        int writersLeft = writers.Count;
        bool increment = c.Writers.Length > 1;
        var clock = Stopwatch.StartNew();
        var threads = new List<Thread>();

        for (int i = 0; i < writers.Count; i++)
        {
            var me = writers[i];
            var (how, slots) = c.Writers[i];
            threads.Add(new Thread(() =>
            {
                try
                {
                    for (long k = 1; clock.ElapsedMilliseconds < duration; k++)
                    {
                        var batch = slots == 'A' ? w.BatchA(k) : w.BatchB(k);
                        me.Doing = $"batch {k}";
                        try
                        {
                            if (how == "api") t.ApiApply(batch, increment);
                            else t.SparqlApply(World.UpdateText(batch, World.G) + (increment ? " ;\n" + World.IncrementText : ""));
                            me.Batches = k;
                        }
                        catch (Exception e)
                        {
                            me.Record(e);
                            me.WriterThrew = true;
                            break;
                        }
                    }
                }
                finally
                {
                    me.Doing = "done";
                    me.Finished = true;
                    Interlocked.Decrement(ref writersLeft);
                }
            }) { IsBackground = true, Name = me.Name });
        }

        foreach (var me in readers)
        {
            threads.Add(new Thread(() =>
            {
                while (Volatile.Read(ref writersLeft) > 0)
                {
                    me.Doing = "read " + me.Ops;
                    try
                    {
                        var seen = Readers.Read(me.Name, t, w);
                        if (!seen.Ok) { me.Bad++; me.FirstBad ??= seen.Detail; }
                        else if (seen.Generation < me.LastGeneration && me.Name != Readers.Walk && me.Name != Readers.SparqlSides)
                        { me.Bad++; me.FirstBad ??= $"generation went back from {me.LastGeneration} to {seen.Generation}"; }
                        else me.LastGeneration = seen.Generation;
                    }
                    catch (Exception e) { me.Record(e); }
                    me.Ops++;
                }
                me.Doing = "done";
                me.Finished = true;
            }) { IsBackground = true, Name = me.Name });
        }

        foreach (var th in threads) th.Start();
        var deadline = TimeSpan.FromMilliseconds(duration + 30_000);
        var sw = Stopwatch.StartNew();
        foreach (var th in threads)
        {
            var left = deadline - sw.Elapsed;
            if (!th.Join(left > TimeSpan.Zero ? left : TimeSpan.Zero) && watchdog)
            {
                var all = writers.Concat(readers).Select(x => $"{x.Name} {(x.Finished ? "finished" : "stuck at " + x.Doing)}");
                Console.WriteLine($"HANG\tafter {sw.Elapsed.TotalSeconds:F0} s\t{string.Join(", ", all)}");
                Console.Out.Flush();
                Environment.Exit(3);
            }
            else if (!watchdog) th.Join();
        }
        double seconds = clock.Elapsed.TotalSeconds;

        bool threw = writers.Any(x => x.WriterThrew);
        long ka = writers.Where((_, i) => c.Writers[i].Slots == 'A').Sum(x => x.Batches);
        long kb = writers.Where((_, i) => c.Writers[i].Slots == 'B').Sum(x => x.Batches);
        long counter = increment ? ka + kb : 0;
        string final;
        try { final = threw ? "n/a, a writer threw" : After.FinalState(t, w, ka, kb, counter); }
        catch (Exception e) { final = "the check threw " + e.GetType().Name + ": " + e.Message; }
        List<string> index;
        try
        {
            var probes = w.Expected(ka, kb, counter).Select(x => x.Triple).ToList();
            index = t.GraphsForCheck().SelectMany(g => After.IndexIssues(g, probes)).ToList();
        }
        catch (Exception e) { index = new List<string> { "the check threw " + e.GetType().Name + ": " + e.Message }; }

        var sb = new StringBuilder();
        sb.Append($"RESULT\tcase={caseName}\tvariant={variant}\tsize={w.TripleCount(ka, kb, counter)}\tseconds={seconds:F2}\tload={load.Elapsed.TotalSeconds:F2}");
        sb.Append($"\tbatchesA={ka}\tbatchesB={kb}\tfinal={final}\tindex={(index.Count == 0 ? "ok" : string.Join(" | ", index.Take(3)) + $" ({index.Count} issues)")}");
        foreach (var r in readers) sb.Append($"\treader:{r.Name}={r.Ops}/{r.Bad}/{(r.FirstBad ?? "-")}");
        Console.WriteLine(sb.ToString());
        foreach (var x in writers.Concat(readers))
            foreach (var (key, count) in x.Exceptions)
                Console.WriteLine($"EXC\t{x.Name}\t{count}\t{key}");
        return 0;
    }

    /// <summary>A hang made on purpose. With the watchdog, two threads that take two locks in opposite orders. Without it, a thread that never ends, which only the parent's timeout can stop.</summary>
    static int SelfHang(string kind, bool watchdog)
    {
        object a = new(), b = new();
        var t1 = new Thread(() => { lock (a) { Thread.Sleep(200); lock (b) { } } }) { IsBackground = true };
        var t2 = new Thread(() => { lock (b) { Thread.Sleep(200); lock (a) { } } }) { IsBackground = true };
        t1.Start(); t2.Start();
        if (!watchdog) { t1.Join(); return 0; }
        if (!t1.Join(TimeSpan.FromSeconds(5)) || !t2.Join(TimeSpan.FromSeconds(1)))
        {
            Console.WriteLine("HANG\tafter 5 s\tdeadlock-a stuck, deadlock-b stuck");
            Environment.Exit(3);
        }
        return 0;
    }
}
