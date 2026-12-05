// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using VDS.RDF;

const long Seed = 20261205;
var started = Stopwatch.StartNew();
var cmd = args.Length > 0 ? args[0] : "all";
var rest = args.Skip(1).ToArray();
string Opt(string name, string dflt) { var i = Array.IndexOf(rest, "--" + name); return i >= 0 && i + 1 < rest.Length ? rest[i + 1] : dflt; }
var dir = Opt("dir", Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "work"));
dir = Path.GetFullPath(dir);

switch (cmd)
{
    case "selfcheck": return SelfCheck.Run(Seed, dir) ? 0 : 1;
    case "gen": return Gen(long.Parse(rest[0]));
    case "load": return Load(long.Parse(rest[0]), rest[1], rest[2]);
    case "all": return All();
    default: Console.WriteLine("usage: all | selfcheck | gen <target> | load <target> <log|logdecode|nq|nqgz|bin|bingz> <indexed|scapegoat|three|pairs|none>"); return 2;
}

int Gen(long target)
{
    var m = new Model(Seed, target);
    Directory.CreateDirectory(dir);
    var sw = Stopwatch.StartNew();
    Writers w;
    using (w = new Writers(m, dir, target))
    {
        long n = 0;
        foreach (var q in m.Quads()) { w.Add(q); n++; }
        w.Finish();
        if (n != m.Total) { Console.WriteLine($"GEN FAILED: emitted {n}, model says {m.Total}"); return 1; }
    }
    string P(string ext) => Path.Combine(dir, $"s{target}.{ext}");
    var meta = new[]
    {
        $"target={target}", $"seed={Seed}", $"concepts={m.Concepts}", $"assets={m.Assets}", $"vocabTriples={m.VocabTriples}", $"quads={m.Total}",
        $"expected={w.Final}", $"entries={w.Entries}", $"adds={w.Adds}", $"removes={w.Removes}", $"minBatch={w.MinBatch}", $"maxBatch={w.MaxBatch}",
        $"terms={w.DistinctTerms}",
        $"bytes.log={new FileInfo(P("log")).Length}", $"bytes.nq={new FileInfo(P("nq")).Length}", $"bytes.nq.gz={new FileInfo(P("nq.gz")).Length}",
        $"bytes.bin={new FileInfo(P("bin")).Length}", $"bytes.bin.gz={new FileInfo(P("bin.gz")).Length}",
    };
    File.WriteAllLines(P("meta"), meta);
    Console.WriteLine($"generated {target} in {sw.Elapsed.TotalSeconds:0.0} s");
    foreach (var l in meta) Console.WriteLine("  " + l);
    return 0;
}

Dictionary<string, string> Meta(long target) =>
    File.ReadAllLines(Path.Combine(dir, $"s{target}.meta")).Select(l => l.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);

Digest ParseDigest(string s) { var p = s.Split('/'); return new Digest { Count = long.Parse(p[0]), Sum = Convert.ToUInt64(p[1], 16), Xor = Convert.ToUInt64(p[2], 16) }; }

static string MemTotal() => File.ReadLines("/proc/meminfo").First(l => l.StartsWith("MemTotal")).Split(':')[1].Trim();

int Load(long target, string from, string collection)
{
    var m = new Model(Seed, target);
    var meta = Meta(target);
    var reads = Opt("reads", "full");
    var intern = Opt("intern", "on") == "on";
    string P(string ext) => Path.Combine(dir, $"s{target}.{ext}");
    var gc = GC.GetGCMemoryInfo();
    Console.WriteLine($"== load {target} from {from} into {collection} ({Collections.Describe(collection)}), reads {reads}, intern {(intern ? "on" : "off")}");
    Console.WriteLine($"  machine: {Environment.ProcessorCount} cores, {MemTotal()} installed, {gc.TotalAvailableMemoryBytes / 1048576} MiB available to the runtime, Linux, .NET {Environment.Version}");
    Console.WriteLine($"  gc: {(GCSettings.IsServerGC ? "server" : "workstation")}, concurrent {(GCSettings.LatencyMode == GCLatencyMode.Batch ? "off" : "on")}, latency mode {GCSettings.LatencyMode}, GC environment settings [{string.Join(" ", Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(k => k.StartsWith("DOTNET_gc", StringComparison.OrdinalIgnoreCase)).Select(k => k + "=" + Environment.GetEnvironmentVariable(k)))}]");
    Console.WriteLine($"  data: {meta["quads"]} final quads, {meta["concepts"]} concepts, {meta["assets"]} assets, {meta["terms"]} distinct terms, log of {meta["entries"]} entries with {meta["adds"]} adds and {meta["removes"]} removes");

    GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
    var baseline = Mem.Snap();
    var sw = Stopwatch.StartNew();
    TripleStore store = null;
    NodeCache cache = null;
    try
    {
        switch (from)
        {
            case "logdecode":
                Loaders.Replay(P("log"), collection, intern, false, out var ds, out cache);
                Console.WriteLine($"  decode only (read lines, make nodes, no graph): {sw.Elapsed.TotalSeconds:0.00} s, {ds.Adds + ds.Removes} lines, {(ds.Adds + ds.Removes) / sw.Elapsed.TotalSeconds:N0} lines/s");
                return 0;
            case "log":
                store = Loaders.Replay(P("log"), collection, intern, true, out var rs, out cache);
                Console.WriteLine($"  replay: {rs.Entries} entries, {rs.Adds} asserts, {rs.Removes} retracts, {rs.DuplicateAdds} asserts already present, {rs.AbsentRemoves} retracts of absent triples, {rs.CachedTerms} cached terms");
                break;
            case "nq": store = Loaders.NQuads(P("nq"), false); break;
            case "nqgz": store = Loaders.NQuads(P("nq.gz"), true); break;
            case "bin": store = Loaders.Binary(P("bin"), false, collection); break;
            case "bingz": store = Loaders.Binary(P("bin.gz"), true, collection); break;
            default: throw new ArgumentException(from);
        }
    }
    catch (OutOfMemoryException e)
    {
        Console.WriteLine($"  FAILED with OutOfMemoryException after {sw.Elapsed.TotalSeconds:0.0} s, peak working set {Mem.Peak() / 1048576} MiB, managed heap {GC.GetTotalMemory(false) / 1048576} MiB ({e.Message})");
        return 3;
    }
    sw.Stop();
    var count = Loaders.CountOf(store);
    var units = from == "log" ? long.Parse(meta["adds"]) + long.Parse(meta["removes"]) : count;
    Console.WriteLine($"  load time {sw.Elapsed.TotalSeconds:0.00} s, {count / sw.Elapsed.TotalSeconds:N0} final triples/s" + (from == "log" ? $", {units / sw.Elapsed.TotalSeconds:N0} log lines/s" : ""));
    Console.WriteLine($"  peak working set during load {Mem.Peak() / 1048576} MiB, gc collections gen0 {GC.CollectionCount(0)} gen1 {GC.CollectionCount(1)} gen2 {GC.CollectionCount(2)}, total gc pause {GC.GetTotalPauseDuration().TotalSeconds:0.0} s");

    if (cache != null)
    {
        var withCache = Mem.Snap();
        Console.WriteLine($"  memory with the replay's term cache still held: heap {(withCache.Heap - baseline.Heap) / 1048576} MiB, {cache.Count} terms");
        GC.KeepAlive(cache);
        cache = null;
    }
    var after = Mem.Snap();
    var dHeap = after.Heap - baseline.Heap;
    Console.WriteLine($"  memory after a forced full collection: heap {dHeap / 1048576} MiB ({dHeap / (double)count:0.0} bytes per triple), working set {after.Ws / 1048576} MiB ({after.Ws / (double)count:0.0} per triple), baseline heap before load {baseline.Heap / 1048576} MiB");
    Console.WriteLine($"  count {count}, graphs {store.Graphs.Count}");

    if (reads == "scans") Reads.Scans(store, m);
    else if (reads != "none")
    {
        Console.WriteLine($"  reads, {(reads == "minimal" ? "minimal (3 samples, no wide subtrees, one pass)" : reads == "light" ? "light (few samples, one pass)" : "full")}");
        Reads.Run(store, m, reads != "full", true, reads == "minimal");
    }
    var d = Loaders.DigestOf(store);
    var expected = ParseDigest(meta["expected"]);
    Console.WriteLine($"  digest {d}, expected {expected}, {(d.SameAs(expected) ? "SAME QUADS" : "DIFFERENT QUADS")}");
    var d2 = d;
    if (reads != "none" && reads != "scans")
    {
        Reads.Writes(store, m, reads == "full" ? 51 : 6);
        d2 = Loaders.DigestOf(store);
        Console.WriteLine($"  digest after the writes {(d2.SameAs(expected) ? "unchanged" : "CHANGED")}");
    }
    GC.KeepAlive(store);
    return d.SameAs(expected) && d2.SameAs(expected) ? 0 : 4;
}

int All()
{
    var sizes = Opt("sizes", "1000000,2500000,5000000").Split(',').Select(long.Parse).ToArray();
    if (!SelfCheck.Run(Seed, dir)) { Console.WriteLine("SELF CHECKS FAILED, no measurement made"); return 1; }
    var log = new StreamWriter(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "results.txt"), false);
    void Echo(string l) { Console.WriteLine(l); log.WriteLine(l); log.Flush(); }
    int Child(string what, params string[] a)
    {
        var psi = new ProcessStartInfo(Environment.ProcessPath) { RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var x in a) psi.ArgumentList.Add(x);
        psi.ArgumentList.Add("--dir"); psi.ArgumentList.Add(dir);
        var p = Process.Start(psi);
        p.OutputDataReceived += (_, e) => { if (e.Data != null) Echo(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) Echo("stderr: " + e.Data); };
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        if (!p.WaitForExit(TimeSpan.FromMinutes(60))) { p.Kill(true); Echo($"TIMEOUT after 60 minutes: {what}"); return 124; }
        p.WaitForExit();
        if (p.ExitCode != 0) Echo($"EXIT CODE {p.ExitCode}: {what}");
        return p.ExitCode;
    }
    foreach (var size in sizes)
    {
        Echo($"\n######## target {size}");
        if (Child("gen " + size, "gen", size.ToString()) != 0) continue;
        foreach (var from in new[] { "log", "nq", "nqgz", "bin", "bingz" })
            Child($"{size} {from} indexed", "load", size.ToString(), from, "indexed", "--reads", from is "log" or "bin" ? "full" : "none");
        Child($"{size} logdecode", "load", size.ToString(), "logdecode", "indexed");
        foreach (var coll in Collections.All.Where(c => c != "indexed"))
            Child($"{size} bin {coll}", "load", size.ToString(), "bin", coll, "--reads", coll is "scapegoat" ? "full" : coll is "none" ? "minimal" : "light");
        if (size == sizes[0]) Child($"{size} log without shared nodes", "load", size.ToString(), "log", "indexed", "--reads", "none", "--intern", "off");
    }
    Echo($"\nDONE in {started.Elapsed.TotalSeconds:0} s");
    log.Dispose();
    return 0;
}

static class Mem
{
    public readonly record struct S(long Heap, long Ws);

    public static S Snap()
    {
        for (var i = 0; i < 2; i++) { GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
        using var p = Process.GetCurrentProcess();
        return new S(GC.GetTotalMemory(true), p.WorkingSet64);
    }

    public static long Peak() { using var p = Process.GetCurrentProcess(); return p.PeakWorkingSet64; }
}
