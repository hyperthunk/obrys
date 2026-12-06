// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

var started = Stopwatch.StartNew();
var cmd = args.Length > 0 ? args[0] : "all";
var rest = args.Skip(1).ToArray();
string Opt(string name, string dflt) { var i = Array.IndexOf(rest, "--" + name); return i >= 0 && i + 1 < rest.Length ? rest[i + 1] : dflt; }
bool Flag(string name) => Array.IndexOf(rest, "--" + name) >= 0;

var o = new Options
{
    Dir = Path.GetFullPath(Opt("dir", Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "work"))),
    PgHost = Opt("pg-host", "127.0.0.1"),
    PgPort = int.Parse(Opt("pg-port", "54329")),
    MaxTriples = long.Parse(Opt("max-triples", long.MaxValue.ToString())),
    Allow = Flag("allow"),
    Share = double.Parse(Opt("share", "0.6"), CultureInfo.InvariantCulture),
    MemOverride = Opt("avail-mem-mb", "") == "" ? -1 : long.Parse(Opt("avail-mem-mb", "0")) * Sizing.Mi,
    DiskOverride = Opt("free-disk-mb", "") == "" ? -1 : long.Parse(Opt("free-disk-mb", "0")) * Sizing.Mi,
    Dbs = Opt("dbs", "sqlite,pg").Split(',', StringSplitOptions.RemoveEmptyEntries),
    Variants = Opt("variants", "").Length == 0 ? Enum.GetValues<Variant>() : Opt("variants", "").Split(',').Select(VariantInfo.Parse).ToArray(),
    QueryReps = int.Parse(Opt("reps", "60")),
    ScanReps = int.Parse(Opt("scan-reps", "5")),
    ReplayReps = int.Parse(Opt("replay-reps", "3")),
    RebuildSizes = Opt("rebuild-sizes", "1000000").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToArray(),
    RebuildOnly = Flag("rebuild-only"),
    LoadIxMax = long.Parse(Opt("loadix-max", "1000000")),
    JoinMax = long.Parse(Opt("join-max", "1000000")),
};
Directory.CreateDirectory(o.Dir);
if (Flag("pg-rows")) Appender.PgArrays = false;

switch (cmd)
{
    case "selfcheck": return SelfCheck.Run(o) ? 0 : 1;
    case "plan": return Plan();
    case "explain": return Explain.Run(o, Opt("db", "sqlite"), VariantInfo.Parse(Opt("variant", "quad-text")), long.Parse(Opt("size", "1000000")));
    case "run": return Run(Opt("sizes", "100000").Split(',').Select(long.Parse).ToArray());
    case "all": return All();
    case "report": return Report.Run(Opt("in", Path.Combine(o.Dir, "..", "results.txt")));
    default:
        Console.WriteLine("usage: all | selfcheck | plan | run --sizes N[,N] | report   options: --dbs sqlite,pg --variants block-text,... --max-triples N --allow --share 0.6 --avail-mem-mb N --free-disk-mb N --pg-port N --reps N --scan-reps N --rebuild-sizes N");
        return 2;
}

void Machine()
{
    var gc = GC.GetGCMemoryInfo();
    var proc = Sizing.MemAvailableFromProc();
    Out.Line($"machine: {Environment.ProcessorCount} cores, {(RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "Linux" : RuntimeInformation.OSDescription)}, .NET {Environment.Version}, GC {(System.Runtime.GCSettings.IsServerGC ? "server" : "workstation")}");
    Out.Line($"memory: runtime reports {gc.TotalAvailableMemoryBytes / Sizing.Mi} MiB available, MemAvailable {(proc > 0 ? (proc / Sizing.Mi) + " MiB" : "not readable")}");
}

int Plan()
{
    Machine();
    var res = Sizing.Probe(o.Dir, o.MemOverride, o.DiskOverride);
    var cal = Sizing.Calibration.Load(Path.Combine(o.Dir, "calibration.tsv"));
    Out.Line($"resources: memory {Sizing.Fmt(res.MemBytes)} ({res.Source}), free disk {Sizing.Fmt(res.DiskBytes)}, share {o.Share:P0}");
    Out.Line($"calibration: {(File.Exists(Path.Combine(o.Dir, "calibration.tsv")) ? "from calibration.tsv" : "defaults, no calibration file")}");
    foreach (var size in Opt("sizes", "100000,1000000,5000000").Split(',').Select(long.Parse))
    {
        var m = new Model(20261205, size);
        foreach (var db in o.Dbs)
            foreach (var v in VariantInfo.For(db).Where(x => o.Variants.Contains(x)))
            {
                var n = Sizing.ForLoad(m.Total, db, v, cal);
                var ok = Sizing.Allowed(n, res, o.Share, out var why);
                Out.Line($"  {size,8} {db,-6} {VariantInfo.Name(v),-17} load, replay, queries: {(ok ? "runs" : "SKIPPED")}, needs {Sizing.Fmt(n.Mem)} memory, {Sizing.Fmt(n.Disk)} disk {(ok ? "" : "(" + why + ")")}");
            }
        var rb = Sizing.ForRebuild(m.Total, o.Dbs[0], Variant.QuadText, cal);
        var rok = Sizing.Allowed(rb, res, o.Share, out var rwhy);
        Out.Line($"  {size,8} rebuild into dotNetRDF: {(rok ? "runs" : "SKIPPED")}, needs {Sizing.Fmt(rb.Mem)} memory {(rok ? "" : "(" + rwhy + ")")}");
    }
    return 0;
}

static IEnumerable<string> RemoveOptions(List<string> a, params string[] names)
{
    for (var i = 0; i < a.Count; i++)
    {
        if (names.Contains(a[i])) { i++; continue; }
        yield return a[i];
    }
}

int Run(long[] sizes)
{
    Machine();
    if (!SelfCheck.Run(o)) { Out.Line("SELF CHECKS FAILED, no measurement made"); return 1; }
    var code = 0;
    foreach (var size in sizes) code |= new SizeRun(size, o).Run();
    return code;
}

int All()
{
    var sizes = Opt("sizes", "100000,1000000,5000000").Split(',').Select(long.Parse).ToArray();
    var outPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "results.txt"));
    var log = new StreamWriter(outPath, false);
    void Echo(string l) { Console.WriteLine(l); log.WriteLine(l); log.Flush(); }
    int Child(params string[] a)
    {
        var psi = new ProcessStartInfo(Environment.ProcessPath) { RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var x in a) psi.ArgumentList.Add(x);
        foreach (var x in rest.Where(x => !x.StartsWith("--sizes") ).ToArray()) { }
        var p = Process.Start(psi);
        p.OutputDataReceived += (_, e) => { if (e.Data != null) Echo(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) Echo("stderr: " + e.Data); };
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        p.WaitForExit();
        if (p.ExitCode != 0) Echo($"EXIT CODE {p.ExitCode}: {string.Join(' ', a)}");
        return p.ExitCode;
    }
    // each size in a process of its own, with the options this process was given
    var passthrough = new List<string>();
    for (var i = 0; i < rest.Length; i++)
    {
        if (rest[i] == "--sizes") { i++; continue; }
        passthrough.Add(rest[i]);
    }
    foreach (var size in sizes)
        Child(new[] { "run", "--sizes", size.ToString() }.Concat(passthrough).Append("--dir").Append(o.Dir).ToArray());
    // the rebuilds, each in a process of its own
    foreach (var size in sizes.Where(x => o.RebuildSizes.Contains(x)))
        foreach (var db in o.Dbs)
            foreach (var v in VariantInfo.For(db).Where(x => o.Variants.Contains(x)))
                Child(new[] { "run", "--sizes", size.ToString(), "--rebuild-only", "--dbs", db, "--variants", VariantInfo.Name(v) }
                    .Concat(RemoveOptions(passthrough, "--dbs", "--variants")).Append("--dir").Append(o.Dir).ToArray());
    Echo($"\nDONE in {started.Elapsed.TotalSeconds:0} s");
    log.Dispose();
    return 0;
}
