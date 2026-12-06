// SPDX-License-Identifier: MPL-2.0
// The harness. "all" runs the self-checks, the probes of the source's claims, the matrix of cases and the costs, and stops at the self-checks if one fails.
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace WriterBesideReaders;

static class Program
{
    static StreamWriter _log;

    public static void Say(string line = "")
    {
        Console.WriteLine(line);
        _log?.WriteLine(line);
        _log?.Flush();
    }

    static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length > 0 && args[0] == "child") return Child.Start(args[1..]);

        var mode = args.Length > 0 ? args[0] : "all";
        int runs = Option(args, "--runs", 20), duration = Option(args, "--duration", 1000), size = Option(args, "--size", 50_000);
        var only = OptionText(args, "--cases")?.Split(',');
        var variants = OptionText(args, "--variants")?.Split(',');
        _log = new StreamWriter(Path.Combine(AppContext.BaseDirectory, "../../../results.txt"), append: mode != "all");
        var total = Stopwatch.StartNew();
        Say($"writer-beside-readers {mode}, dotNetRdf.Core {typeof(VDS.RDF.Graph).Assembly.GetName().Version}, .NET {Environment.Version}, {Environment.ProcessorCount} cores, {RuntimeInfo()}");

        if (mode is "all" or "selfcheck")
        {
            if (!SelfChecks.Run(size))
            {
                Say("SELF CHECKS FAILED");
                return 1;
            }
        }
        if (mode is "all" or "probes") Probes.Run(size);
        if (mode is "all" or "matrix") Matrix.Run(runs, duration, size, only, variants);
        if (mode is "all" or "costs") Costs.Run(size);
        Say($"DONE in {total.Elapsed.TotalSeconds:F0} s");
        return 0;
    }

    static string RuntimeInfo() => System.Runtime.GCSettings.IsServerGC ? "server GC" : "workstation GC";

    static int Option(string[] args, string name, int fallback)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? int.Parse(args[i + 1]) : fallback;
    }

    static string OptionText(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>Runs this program again as a child with the arguments given. A child that has not exited by the timeout is killed with its tree, which is the guard against a hang the child's own watchdog cannot report.</summary>
    public static (int Exit, List<string> Lines, bool Killed) Spawn(IEnumerable<string> args, int timeoutMs)
    {
        var psi = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") psi.ArgumentList.Add(typeof(Program).Assembly.Location);
        psi.ArgumentList.Add("child");
        foreach (var a in args) psi.ArgumentList.Add(a);
        var lines = new List<string>();
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (lines) lines.Add(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (lines) lines.Add("STDERR\t" + e.Data); };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        if (!p.WaitForExit(timeoutMs))
        {
            p.Kill(entireProcessTree: true);
            p.WaitForExit();
            return (-1, lines, true);
        }
        p.WaitForExit();
        lock (lines) return (p.ExitCode, lines.ToList(), false);
    }
}

/// <summary>What the runs of one case on one target add up to.</summary>
sealed class Tally
{
    public int Runs, Hangs, ExceptionRuns, TornRuns, FinalDiffers, IndexBad, Crashes;
    public long BatchesA, BatchesB, Reads, Torn;
    public double Seconds;
    public readonly Dictionary<string, int> Exceptions = new();
    public readonly Dictionary<string, (long Ops, long Bad)> PerReader = new();
    public readonly List<string> Examples = new();

    public void Example(string s) { if (Examples.Count < 6 && !Examples.Contains(s)) Examples.Add(s); }

    public void Add((int Exit, List<string> Lines, bool Killed) r)
    {
        Runs++;
        var hang = r.Lines.FirstOrDefault(l => l.StartsWith("HANG"));
        if (r.Killed || hang != null)
        {
            Hangs++;
            Example(r.Killed ? "killed by the parent's timeout" : hang.Replace('\t', ' '));
            return;
        }
        var result = r.Lines.FirstOrDefault(l => l.StartsWith("RESULT"));
        if (result == null)
        {
            Crashes++;
            Example($"exit {r.Exit} with no result: " + string.Join(" / ", r.Lines.Take(4)));
            return;
        }
        var f = result.Split('\t').Skip(1).Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x[1]);
        BatchesA += long.Parse(f["batchesA"]);
        BatchesB += long.Parse(f["batchesB"]);
        Seconds += double.Parse(f["seconds"]);
        if (f["final"] != "same" && !f["final"].StartsWith("n/a")) { FinalDiffers++; Example("final state " + f["final"]); }
        if (f["index"] != "ok") { IndexBad++; Example("index: " + f["index"]); }
        bool torn = false;
        foreach (var (k, v) in f.Where(x => x.Key.StartsWith("reader:")))
        {
            var parts = v.Split('/', 3);
            long ops = long.Parse(parts[0]), bad = long.Parse(parts[1]);
            var name = k["reader:".Length..];
            var old = PerReader.GetValueOrDefault(name);
            PerReader[name] = (old.Ops + ops, old.Bad + bad);
            Reads += ops;
            Torn += bad;
            if (bad > 0) { torn = true; Example($"{name}: {parts[2]}"); }
        }
        if (torn) TornRuns++;
        var exc = r.Lines.Where(l => l.StartsWith("EXC")).ToList();
        if (exc.Count > 0) ExceptionRuns++;
        foreach (var e in exc)
        {
            var parts = e.Split('\t');
            var key = parts[1] + ": " + parts[3];
            Exceptions[key] = Exceptions.GetValueOrDefault(key) + int.Parse(parts[2]);
        }
    }

    public string Verdict()
    {
        var bad = new List<string>();
        if (Hangs > 0) bad.Add($"hang in {Hangs}");
        if (Crashes > 0) bad.Add($"crash in {Crashes}");
        if (ExceptionRuns > 0) bad.Add($"exception in {ExceptionRuns}");
        if (TornRuns > 0) bad.Add($"torn read in {TornRuns}");
        if (FinalDiffers > 0) bad.Add($"lost or extra write in {FinalDiffers}");
        if (IndexBad > 0) bad.Add($"index disagrees in {IndexBad}");
        return bad.Count == 0 ? $"none seen in {Runs} runs" : string.Join(", ", bad) + $" of {Runs} runs";
    }
}

static class Matrix
{
    public static void Run(int runs, int duration, int size, string[] only, string[] variants)
    {
        Program.Say();
        Program.Say($"MATRIX: {runs} runs a cell, {duration} ms of writing a run, about {size:N0} triples, a child process a run, 4 cores");
        var table = new List<string>();
        foreach (var c in Cases.All.Where(c => only == null || only.Contains(c.Name)))
            foreach (var v in c.Variants.Where(v => variants == null || variants.Contains(v)))
            {
                var tally = new Tally();
                // A snapshot target copies the whole graph at each commit, so it writes for five times as long to make as many swaps as the others make batches.
                int d = v == "snapshot" ? duration * 5 : duration;
                for (int i = 0; i < runs; i++)
                    tally.Add(Program.Spawn(new[] { c.Name, v, size.ToString(), (20261206 + i).ToString(), d.ToString() }, d + 120_000 + size / 5));
                var readers = string.Join(", ", tally.PerReader.Select(x => $"{x.Key} {x.Value.Ops:N0} ({x.Value.Ops / Math.Max(tally.Seconds, 0.001):N0}/s, {x.Value.Bad:N0} bad)"));
                var line = $"| {c.Name} | {v} | {tally.Runs} | {tally.BatchesA + tally.BatchesB:N0} | {(readers.Length == 0 ? "none" : readers)} | {tally.Verdict()} |";
                table.Add(line);
                Program.Say($"CASE {c.Name} on {v}: {c.Question}");
                Program.Say($"  runs {tally.Runs}, batches A {tally.BatchesA:N0} and B {tally.BatchesB:N0} in {tally.Seconds:F1} s of writing, {tally.Reads:N0} reads of which {tally.Torn:N0} saw a state no whole batch gives");
                foreach (var (name, (ops, bad)) in tally.PerReader) Program.Say($"  reader {name}: {ops:N0} reads, {bad:N0} bad");
                Program.Say($"  VERDICT {tally.Verdict()}");
                foreach (var (e, n) in tally.Exceptions.OrderByDescending(x => x.Value).Take(8)) Program.Say($"  exception x{n}: {e}");
                foreach (var ex in tally.Examples) Program.Say($"  example: {ex}");
            }
        Program.Say();
        Program.Say("| Case | Target | Runs | Batches | Reads (rate, bad) | Seen |");
        Program.Say("|---|---|---|---|---|---|");
        foreach (var l in table) Program.Say(l);
    }
}
