// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;

var started = Stopwatch.StartNew();
var cmd = args.Length > 0 ? args[0] : "all";
var rest = args.Skip(1).ToArray();
string Opt(string name, string dflt) { var i = Array.IndexOf(rest, "--" + name); return i >= 0 && i + 1 < rest.Length ? rest[i + 1] : dflt; }
bool Flag(string name) => Array.IndexOf(rest, "--" + name) >= 0;
double D(string name, string dflt) => double.Parse(Opt(name, dflt), CultureInfo.InvariantCulture);

const long Seed = 20261206;
var o = new Options(
    Seconds: D("seconds", "10"),
    ImportShare: D("import-share", "0.2"),
    BatchTriples: long.Parse(Opt("batch", "5000")),
    WriteEveryMs: int.Parse(Opt("write-every", "50")),
    EditEveryMs: int.Parse(Opt("edit-every", "250")),
    Share: D("share", "0.6"),
    Allow: Flag("allow"),
    MemOverride: Opt("avail-mem-mb", "") == "" ? -1 : long.Parse(Opt("avail-mem-mb", "0")) * Sizing.Mi,
    Seed: Seed);
var sizes = Opt("sizes", "50000,1000000,5000000").Split(',').Select(long.Parse).ToArray();
var schemeSizes = Opt("scheme-sizes", "1000,10000,100000,1000000").Split(',').Select(int.Parse).ToArray();
void Say(string l) => Console.WriteLine(l);

switch (cmd)
{
    case "selfcheck": return SelfCheck.Run(Say) ? 0 : 1;
    case "plan": return Plan();
    case "run": return RunSize(long.Parse(Opt("size", "50000")));
    case "plans": return Plans();
    case "profile": Profile.Run(schemeSizes, Say); return 0;
    case "fault": return SelfCheck.SeededFaults(o, Say) ? 0 : 1;
    case "all": return All();
    default:
        Say("usage: all | selfcheck | fault | plan | run --size N | plans   options: --sizes 50000,1000000,5000000 --scheme-sizes 1000,... --cores 4,2 --seconds 10 --import-share 0.2 --import-min 100000 --batch 5000 --readers N --write-every 50 --edit-every 250 --share 0.6 --avail-mem-mb N --allow --gc workstation|server --out results.txt");
        return 2;
}

void Machine()
{
    var gc = GC.GetGCMemoryInfo();
    var proc = Sizing.MemAvailableFromProc();
    Say($"machine: {Environment.ProcessorCount} cores for this process, {(RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "Linux" : RuntimeInformation.OSDescription)}, .NET {Environment.Version}, GC {(GCSettings.IsServerGC ? "server" : "workstation")}, dotNetRDF {typeof(VDS.RDF.Graph).Assembly.GetName().Version}");
    Say($"memory: the runtime may use {gc.TotalAvailableMemoryBytes / Sizing.Mi} MiB, MemAvailable {(proc > 0 ? (proc / Sizing.Mi) + " MiB" : "not readable")}, share {o.Share:P0}{(o.MemOverride >= 0 ? $", available given as {o.MemOverride / Sizing.Mi} MiB" : "")}{(o.Allow ? ", --allow given, so the check reports and does not skip" : "")}");
}

long ImportFor(long size) => Math.Max(long.Parse(Opt("import-min", "100000")), (long)(size * o.ImportShare)) / Model.TriplesPerAsset * Model.TriplesPerAsset;

/// <summary>What would run and what would be skipped, from the memory free now, without loading anything.</summary>
int Plan()
{
    Machine();
    var (avail, source) = Sizing.Available(o.MemOverride);
    Say($"free: {Sizing.Fmt(avail)} ({source})");
    foreach (var size in sizes)
    {
        var m = new Model(Seed, size);
        var need = Sizing.ForBase(m.Total);
        var ok = Sizing.Allowed(need, avail, o.Share, out var why);
        Say($"  {size,9:N0} base: {(ok ? "runs" : "SKIPPED")}, needs {Sizing.Fmt(need.Mem)} {(ok ? "" : "(" + why + ")")}");
        if (!ok) continue;
        var left = avail - need.Mem;
        foreach (var v in Workloads.ImportVariants)
        {
            var asked = ImportFor(size);
            var n = Sizing.ShrinkImport(asked, o.BatchTriples, v, left, o.Share, o.BatchTriples);
            Say($"  {size,9:N0} import {v}: {(n == 0 ? "SKIPPED" : n == asked ? $"{n:N0} triples" : $"shrunk from {asked:N0} to {n:N0} triples")}, needs {Sizing.Fmt(Sizing.ForImport(n == 0 ? asked : n, o.BatchTriples, v).Mem)} beyond the base");
        }
    }
    foreach (var members in schemeSizes)
    {
        var need = Sizing.ForScheme(members);
        var ok = Sizing.Allowed(need, avail, o.Share, out var why);
        Say($"  plan, {members,9:N0} members: {(ok ? "runs" : "SKIPPED")}, needs {Sizing.Fmt(need.Mem)} {(ok ? "" : "(" + why + ")")}");
    }
    return 0;
}

/// <summary>One size in this process: the three workloads, with every import variant, each checked for memory first.</summary>
int RunSize(long size)
{
    Machine();
    if (!SelfCheck.Run(_ => { }, quiet: true)) { Say("SELF CHECKS FAILED, no measurement made. Run selfcheck to see which."); return 1; }
    var readers = int.Parse(Opt("readers", Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture)));
    var m = new Model(Seed, size);
    var (avail, source) = Sizing.Available(o.MemOverride);
    var need = Sizing.ForBase(m.Total);
    if (!Sizing.Allowed(need, avail, o.Share, out var why))
    {
        if (!o.Allow) { Say($"SKIPPED size {size:N0}: {why}"); return 0; }
        Say($"OVER THE SHARE but --allow given, size {size:N0}: {why}");
    }
    Say($"== size {size:N0}: {m.Total:N0} triples, {m.Concepts:N0} concepts, {m.Assets:N0} assets, {readers} readers and one writer, free {Sizing.Fmt(avail)} ({source}), the base needs {Sizing.Fmt(need.Mem)}");
    var sw = Stopwatch.StartNew();
    var w = World.Load(m);
    GC.Collect(2, GCCollectionMode.Aggressive, true, true);
    Say($"  loaded {w.TotalTriples():N0} triples in {sw.Elapsed.TotalSeconds:0.0} s, working set {Environment.WorkingSet / Sizing.Mi} MiB, heap {GC.GetTotalMemory(false) / Sizing.Mi} MiB");
    var plan = w.BuildPlan(out var pt);
    Say($"  the condition's plan over {m.Concepts:N0} members built in {Histogram.F(Histogram.Ms(pt.Hold))} ms alone");
    var code = 0;
    var head = $"size={size} cores={Environment.ProcessorCount} readers={readers}";
    code |= Workloads.Interactive(w, o, readers, Say, head + " workload=interactive");
    // the same with one core left to the writer, to separate the lock from the scheduler
    if (readers > 1) code |= Workloads.Interactive(w, o, readers - 1, Say, $"size={size} cores={Environment.ProcessorCount} readers={readers - 1} workload=interactive-spare-core");
    foreach (var v in Workloads.ImportVariants)
    {
        var (free, _) = Sizing.Available(o.MemOverride);
        var asked = ImportFor(size);
        var n = Sizing.ShrinkImport(asked, o.BatchTriples, v, free, o.Share, o.BatchTriples);
        if (n == 0 && !o.Allow) { Say($"SKIPPED import {v} at size {size:N0}: {Sizing.Fmt(Sizing.ForImport(o.BatchTriples, o.BatchTriples, v).Mem)} needed for the smallest import, {Sizing.Fmt((long)(free * o.Share))} allowed of {Sizing.Fmt(free)} free"); continue; }
        if (n == 0) n = asked;
        if (n != asked) Say($"SHRUNK import {v} at size {size:N0} from {asked:N0} to {n:N0} triples to fit {o.Share:P0} of {Sizing.Fmt(free)} free");
        code |= Workloads.Import(w, o, readers, v, n, Say, head + $" workload=import variant={v} import={n}");
    }
    code |= Workloads.Authoring(w, o, readers, Say, head + " workload=authoring");
    Say($"  size {size:N0} done in {sw.Elapsed.TotalSeconds:0} s, peak working set {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / Sizing.Mi} MiB");
    return code;
}

/// <summary>How long a plan's build holds writers off as a scheme grows, each size checked for memory first.</summary>
int Plans()
{
    Machine();
    var code = 0;
    foreach (var members in schemeSizes)
    {
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        var (avail, _) = Sizing.Available(o.MemOverride);
        var need = Sizing.ForScheme(members);
        if (!Sizing.Allowed(need, avail, o.Share, out var why) && !o.Allow) { Say($"SKIPPED plan with {members:N0} members: {why}"); continue; }
        code |= Workloads.PlanGrowth(members, o, Say);
    }
    return code;
}

/// <summary>Every size and every core count in a process of its own, then the plan step, all echoed into results.txt.</summary>
int All()
{
    var outPath = Path.GetFullPath(Opt("out", Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "results.txt")));
    using var log = new StreamWriter(outPath, false);
    void Echo(string l) { Console.WriteLine(l); log.WriteLine(l); log.Flush(); }
    var total = Environment.ProcessorCount;
    var cores = Opt("cores", $"{total},2").Split(',').Select(int.Parse).Where(c => c <= total).Distinct().ToArray();
    var taskset = new[] { "/usr/bin/taskset", "/bin/taskset" }.FirstOrDefault(File.Exists);
    var passthrough = new List<string>();
    for (var i = 0; i < rest.Length; i++)
    {
        if (rest[i] is "--sizes" or "--cores" or "--gc" or "--out") { i++; continue; }
        passthrough.Add(rest[i]);
    }
    var code = 0;
    int Child(int useCores, params string[] a)
    {
        ProcessStartInfo psi;
        if (useCores < total && taskset != null)
        {
            psi = new ProcessStartInfo(taskset);
            psi.ArgumentList.Add("-c"); psi.ArgumentList.Add($"0-{useCores - 1}");
            psi.ArgumentList.Add(Environment.ProcessPath);
        }
        else psi = new ProcessStartInfo(Environment.ProcessPath);
        if (useCores < total && taskset == null) psi.Environment["DOTNET_PROCESSOR_COUNT"] = useCores.ToString(CultureInfo.InvariantCulture);
        if (Opt("gc", "workstation") == "server") psi.Environment["DOTNET_gcServer"] = "1";
        psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
        psi.ArgumentList.Add(typeof(Options).Assembly.Location);
        foreach (var x in a) psi.ArgumentList.Add(x);
        foreach (var x in passthrough) psi.ArgumentList.Add(x);
        Echo($"-- {(useCores < total ? (taskset != null ? $"taskset -c 0-{useCores - 1} " : $"DOTNET_PROCESSOR_COUNT={useCores} ") : "")}{string.Join(' ', a.Concat(passthrough))}");
        using var p = Process.Start(psi);
        p.OutputDataReceived += (_, e) => { if (e.Data != null) Echo(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) Echo("stderr: " + e.Data); };
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        p.WaitForExit();
        if (p.ExitCode != 0) Echo($"EXIT CODE {p.ExitCode}: {string.Join(' ', a)}");
        return p.ExitCode;
    }
    Echo($"lock-cost, {DateTime.UtcNow:yyyy-MM-dd}, GC {Opt("gc", "workstation")}, sizes {string.Join(",", sizes)}, cores {string.Join(",", cores)}{(taskset == null && cores.Any(c => c < total) ? " (no taskset here, so fewer cores are only DOTNET_PROCESSOR_COUNT, which limits the runtime's view and not the scheduler)" : "")}");
    code |= Child(total, "selfcheck");
    code |= Child(total, "plan", "--sizes", string.Join(",", sizes));
    foreach (var c in cores)
        foreach (var size in sizes)
            code |= Child(c, "run", "--size", size.ToString(CultureInfo.InvariantCulture));
    code |= Child(total, "plans");
    Echo($"\nDONE in {started.Elapsed.TotalSeconds:0} s, {(code == 0 ? "every check passed" : "A CHECK FAILED, see above")}");
    return code;
}
