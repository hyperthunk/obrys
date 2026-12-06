// SPDX-License-Identifier: MPL-2.0
// After spikes/log-schema's Sizing, cut to memory, since this spike writes nothing to disk but results.txt.
using System.Globalization;

/// <summary>What the machine has free, what a step needs, and the rule that shrinks or skips a step that asks for too much.</summary>
static class Sizing
{
    public const double DefaultShare = 0.6;
    public const long Mi = 1048576, Gi = 1073741824;
    /// <summary>Bytes a triple takes in dotNetRDF's default graph with six indexes, measured by spikes/five-million-triples (1.28 KB), rounded up.</summary>
    public const double BytesPerTriple = 1300;
    /// <summary>The process with the libraries loaded, the reader threads and their histograms.</summary>
    public const long RuntimeBase = 300 * Mi;
    /// <summary>A margin on every estimate for the collector's slack.</summary>
    public const double Margin = 1.15;

    public static long MemAvailableFromProc()
    {
        try
        {
            foreach (var l in File.ReadLines("/proc/meminfo"))
                if (l.StartsWith("MemAvailable:", StringComparison.Ordinal))
                    return long.Parse(l.Split(':')[1].Trim().Split(' ')[0], CultureInfo.InvariantCulture) * 1024;
        }
        catch (Exception) { }
        return -1;
    }

    /// <summary>The memory free now, the smaller of what the runtime may still use and, on Linux, MemAvailable. An override from the command line wins, less what this process already holds.</summary>
    public static (long Bytes, string Source) Available(long overrideBytes)
    {
        var gcInfo = GC.GetGCMemoryInfo();
        var held = Environment.WorkingSet;
        if (overrideBytes >= 0) return (Math.Max(0, overrideBytes - Math.Max(0, held - RuntimeBase)), "given on the command line, less what this process holds beyond its base");
        var gc = Math.Max(0, gcInfo.TotalAvailableMemoryBytes - gcInfo.HeapSizeBytes);
        var proc = MemAvailableFromProc();
        return proc > 0 ? (Math.Min(gc, proc), "the smaller of the runtime's remaining limit and MemAvailable") : (gc, "the runtime's remaining limit (no /proc/meminfo)");
    }

    public static long Graph(long triples) => (long)(triples * BytesPerTriple * Margin);

    public sealed record Need(long Mem, string Why);

    /// <summary>A size's base dataset, loaded once in its own process.</summary>
    public static Need ForBase(long triples) => new(RuntimeBase + Graph(triples), $"{triples:N0} triples at {BytesPerTriple:0} bytes each with a {Margin - 1:P0} margin, and {Fmt(RuntimeBase)} for the process");

    /// <summary>What an import adds to a loaded base. The import's triples are built outside the lock and then indexed into the dataset, so one entry holds both at once. Batches hold one batch outside. Adopting the built graph holds one copy.</summary>
    public static Need ForImport(long import, long batch, string variant)
    {
        var outside = variant switch { "one-entry" => import, "adopt" => 0, _ => Math.Min(batch, import) };
        return new(Graph(import + outside), $"{import:N0} imported triples indexed in the dataset and {outside:N0} built outside the lock");
    }

    /// <summary>A scheme of members for the plan step, three triples a member, in a process of its own.</summary>
    public static Need ForScheme(long members) => new(RuntimeBase + Graph(members * 3) + members * 600, $"{members:N0} members at three triples each, and about 600 bytes a member for the plan's own sets and maps");

    public static bool Allowed(Need n, long available, double share, out string why)
    {
        var cap = (long)(available * share);
        why = n.Mem > cap ? $"memory {Fmt(n.Mem)} needed, {Fmt(cap)} allowed ({share:P0} of {Fmt(available)} free)" : "";
        return n.Mem <= cap;
    }

    /// <summary>The largest import, halving from the one asked for, that fits, or 0 where even the smallest does not.</summary>
    public static long ShrinkImport(long asked, long batch, string variant, long available, double share, long floor)
    {
        for (var n = asked; n >= floor; n /= 2)
            if (Allowed(ForImport(n, batch, variant), available, share, out _)) return n;
        return 0;
    }

    public static string Fmt(long b) => b >= Gi ? $"{b / (double)Gi:0.0} GiB" : $"{b / (double)Mi:0} MiB";

    /// <summary>Checks the rule on made-up inputs. Returns the number of failures.</summary>
    public static int SelfCheck(Action<string, bool> check)
    {
        var failed = 0;
        void C(string n, bool ok) { check(n, ok); if (!ok) failed++; }
        string w;
        C("600 MiB of 1000 MiB at 60 percent is allowed, the edge", Allowed(new Need(600 * Mi, ""), 1000 * Mi, 0.6, out w));
        C("601 MiB of 1000 MiB at 60 percent is refused and says memory", !Allowed(new Need(601 * Mi, ""), 1000 * Mi, 0.6, out w) && w.Contains("memory"));
        C("nothing free refuses any step", !Allowed(new Need(1, ""), 0, 0.6, out w));
        C("5 million triples are refused where 2 GiB are free", !Allowed(ForBase(5_000_000), 2 * Gi, 0.6, out w));
        C("1 million triples are refused where 2 GiB are free", !Allowed(ForBase(1_000_000), 2 * Gi, 0.6, out w));
        C("50,000 triples are allowed where 1 GiB is free", Allowed(ForBase(50_000), 1 * Gi, 0.6, out w));
        C("5 million triples need between 6 and 9 GiB", ForBase(5_000_000).Mem > 6 * Gi && ForBase(5_000_000).Mem < 9 * Gi);
        C("one entry needs more than batches for the same import", ForImport(1_000_000, 5000, "one-entry").Mem > ForImport(1_000_000, 5000, "batches").Mem);
        var shrunk = ShrinkImport(1_000_000, 5000, "one-entry", 1 * Gi, 0.6, 5000);
        C("an import that does not fit is halved until it does", shrunk > 0 && shrunk < 1_000_000 && Allowed(ForImport(shrunk, 5000, "one-entry"), 1 * Gi, 0.6, out w) && !Allowed(ForImport(shrunk * 2, 5000, "one-entry"), 1 * Gi, 0.6, out w));
        C("an import is skipped where even the floor does not fit", ShrinkImport(1_000_000, 5000, "one-entry", 1 * Mi, 0.6, 5000) == 0);
        C("the override is used and less what the process holds", Available(10 * Gi).Bytes <= 10 * Gi && Available(10 * Gi).Source.Contains("command line"));
        C("the probe reads a positive figure here", Available(-1).Bytes > 0);
        return failed;
    }
}
