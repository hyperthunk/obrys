// SPDX-License-Identifier: MPL-2.0
using System.Globalization;

/// <summary>What a machine has to give a step, what a step needs, and the rule that skips a step that asks for too much.</summary>
static class Sizing
{
    public const double DefaultShare = 0.6;
    public const long Mi = 1048576, Gi = 1073741824;

    public sealed record Resources(long MemBytes, long DiskBytes, string Source);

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

    /// <summary>The smaller of what the runtime reports it may use and, on Linux, MemAvailable. Elsewhere the runtime's figure alone.</summary>
    public static Resources Probe(string dir, long memOverride = -1, long diskOverride = -1)
    {
        var gc = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var proc = MemAvailableFromProc();
        var mem = proc > 0 ? Math.Min(gc, proc) : gc;
        var src = proc > 0 ? "min of GC total available and /proc/meminfo MemAvailable" : "GC total available (no /proc/meminfo)";
        long disk;
        try { Directory.CreateDirectory(dir); disk = new DriveInfo(Path.GetFullPath(dir)).AvailableFreeSpace; }
        catch (Exception) { disk = 0; }
        if (memOverride >= 0) { mem = memOverride; src = "given on the command line"; }
        if (diskOverride >= 0) disk = diskOverride;
        return new Resources(mem, disk, src);
    }

    /// <summary>Bytes a triple takes in a database, by database, variant and whether the history indexes are there. Measured at 100,000 and kept in a file, with the defaults below until then.</summary>
    public sealed class Calibration
    {
        readonly Dictionary<string, double> _bpt = new();
        public double TermsPerTriple = 0.35;
        public static string Key(string db, Variant v, bool ix) => $"{db}/{VariantInfo.Name(v)}/{(ix ? "ix" : "noix")}";
        public void Set(string db, Variant v, bool ix, double bytesPerTriple) => _bpt[Key(db, v, ix)] = bytesPerTriple;
        public bool Has(string db, Variant v, bool ix) => _bpt.ContainsKey(Key(db, v, ix));

        public double Get(string db, Variant v, bool ix)
        {
            if (_bpt.TryGetValue(Key(db, v, ix), out var x)) return x;
            // pessimistic defaults before a measurement exists
            var quad = VariantInfo.IsQuad(v);
            return (quad ? 330.0 : 200.0) * (db == "pg" ? 1.4 : 1.0) * (ix && quad ? 1.5 : 1.0);
        }

        public void Save(string path) => File.WriteAllLines(path, _bpt.Select(kv => $"{kv.Key}\t{kv.Value.ToString("0.0", CultureInfo.InvariantCulture)}"));

        public static Calibration Load(string path)
        {
            var c = new Calibration();
            if (File.Exists(path))
                foreach (var l in File.ReadAllLines(path))
                {
                    var p = l.Split('\t');
                    if (p.Length == 2) c._bpt[p[0]] = double.Parse(p[1], CultureInfo.InvariantCulture);
                }
            return c;
        }
    }

    public const double InMemoryBytesPerTriple = 1280;        // the earlier spike, default collection with six indexes
    public const long RuntimeBase = 300 * Mi;                  // the process with the libraries loaded
    public const long SqliteOverhead = 120 * Mi;               // 64 MiB page cache, statements, buffers
    public const long PgOverhead = 650 * Mi;                   // shared_buffers 256 MiB, the backends and the server's own use
    public const long PgWalAllowance = 2 * Gi;                 // max_wal_size
    public const long SqliteWalAllowance = 200 * Mi;
    public const double TermCacheBytesPerTerm = 190;

    public sealed record Need(long Mem, long Disk, string Why);

    /// <summary>The memory and disk a (size, database, variant) needs to load, replay and query, not counting the rebuild into the graph.</summary>
    public static Need ForLoad(long triples, string db, Variant v, Calibration cal)
    {
        var terms = triples * cal.TermsPerTriple;
        var mem = RuntimeBase + (db == "pg" ? PgOverhead : SqliteOverhead);
        if (v == Variant.QuadDict) mem += (long)(terms * TermCacheBytesPerTerm);
        if (VariantInfo.IsBlock(v)) mem += (long)(triples / 6.0 * 48) + 24 * Mi;      // the net-count table of a graph scan, and compression buffers
        var bpt = Math.Max(cal.Get(db, v, false), cal.Get(db, v, true));
        var disk = (long)(triples * bpt * 1.25) + (db == "pg" ? PgWalAllowance : SqliteWalAllowance);
        return new Need(mem, disk, $"{bpt:0} bytes a triple with a 25 percent margin" + (db == "pg" ? " and 2 GiB of WAL" : " and 200 MiB of WAL"));
    }

    /// <summary>The memory to read the log back into dotNetRDF's in-memory store, on top of the database's own.</summary>
    public static Need ForRebuild(long triples, string db, Variant v, Calibration cal)
    {
        var mem = RuntimeBase + (db == "pg" ? PgOverhead : SqliteOverhead) + (long)(triples * InMemoryBytesPerTriple * 1.15)
                  + (long)(triples * cal.TermsPerTriple * TermCacheBytesPerTerm);
        return new Need(mem, 0, $"{InMemoryBytesPerTriple:0} bytes a triple in the graph plus 15 percent and the term cache");
    }

    public static bool Allowed(Need n, Resources r, double share, out string why)
    {
        var memCap = (long)(r.MemBytes * share); var diskCap = (long)(r.DiskBytes * share);
        var bad = new List<string>();
        if (n.Mem > memCap) bad.Add($"memory {Fmt(n.Mem)} needed, {Fmt(memCap)} allowed ({share:P0} of {Fmt(r.MemBytes)})");
        if (n.Disk > diskCap) bad.Add($"disk {Fmt(n.Disk)} needed, {Fmt(diskCap)} allowed ({share:P0} of {Fmt(r.DiskBytes)} free)");
        why = string.Join(", ", bad);
        return bad.Count == 0;
    }

    public static string Fmt(long b) => b >= Gi ? $"{b / (double)Gi:0.0} GiB" : $"{b / (double)Mi:0} MiB";

    /// <summary>Checks the rule on made-up inputs. Returns the number of failures.</summary>
    public static int SelfCheck()
    {
        var failed = 0;
        void Check(string name, bool ok) { Console.WriteLine($"  {(ok ? "pass" : "FAIL")}  {name}"); if (!ok) failed++; }
        var r = new Resources(1000 * Mi, 10000 * Mi, "made up");
        string w;
        Check("500 MiB of 1000 MiB at 60 percent is allowed", Allowed(new Need(500 * Mi, 0, ""), r, 0.6, out w));
        Check("600 MiB of 1000 MiB at 60 percent is allowed, the edge", Allowed(new Need(600 * Mi, 0, ""), r, 0.6, out w));
        Check("601 MiB of 1000 MiB at 60 percent is refused and says memory", !Allowed(new Need(601 * Mi, 0, ""), r, 0.6, out w) && w.Contains("memory"));
        Check("a disk need over its share is refused and says disk", !Allowed(new Need(1, 7000 * Mi, ""), r, 0.6, out w) && w.Contains("disk") && !w.Contains("memory"));
        Check("both over their shares are both named", !Allowed(new Need(900 * Mi, 9000 * Mi, ""), r, 0.6, out w) && w.Contains("memory") && w.Contains("disk"));
        Check("a share of 1.0 allows everything the machine has", Allowed(new Need(1000 * Mi, 10000 * Mi, ""), r, 1.0, out w));
        Check("a machine with nothing free refuses any step", !Allowed(new Need(1, 1, ""), new Resources(0, 0, ""), 0.6, out w));
        var cal = new Calibration();
        var small = ForLoad(100000, "sqlite", Variant.QuadText, cal);
        var big = ForLoad(5000000, "sqlite", Variant.QuadText, cal);
        Check("the disk need grows with the triples", big.Disk > small.Disk && big.Mem >= small.Mem);
        Check("postgres needs more memory and disk than sqlite for the same step", ForLoad(1000000, "pg", Variant.QuadText, cal).Mem > ForLoad(1000000, "sqlite", Variant.QuadText, cal).Mem && ForLoad(1000000, "pg", Variant.QuadText, cal).Disk > ForLoad(1000000, "sqlite", Variant.QuadText, cal).Disk);
        Check("a dictionary variant needs more memory than text rows for the term cache", ForLoad(5000000, "sqlite", Variant.QuadDict, cal).Mem > ForLoad(5000000, "sqlite", Variant.QuadText, cal).Mem);
        var rb = ForRebuild(5000000, "sqlite", Variant.QuadText, cal);
        Check("a rebuild at 5 million is about 6 GiB and more, from 1.28 KB a triple", rb.Mem > 6 * Gi && rb.Mem < 9 * Gi);
        Check("a rebuild at 5 million is refused where 2 GiB are free", !Allowed(rb, new Resources(2 * Gi, 100 * Gi, ""), 0.6, out w));
        Check("a rebuild at 100,000 is allowed where 2 GiB are free", Allowed(ForRebuild(100000, "sqlite", Variant.QuadText, cal), new Resources(2 * Gi, 100 * Gi, ""), 0.6, out w));
        cal.Set("sqlite", Variant.QuadText, true, 500);
        Check("a measured figure replaces the default", Math.Abs(cal.Get("sqlite", Variant.QuadText, true) - 500) < 1e-9);
        var tmp = Path.GetTempFileName();
        cal.Save(tmp);
        var back = Calibration.Load(tmp);
        File.Delete(tmp);
        Check("a calibration file reads back", back.Has("sqlite", Variant.QuadText, true) && Math.Abs(back.Get("sqlite", Variant.QuadText, true) - 500) < 0.1);
        var probe = Probe(Path.GetTempPath());
        Check("the probe reads a positive memory and disk figure here", probe.MemBytes > 0 && probe.DiskBytes > 0);
        Check("the probe's override is used", Probe(Path.GetTempPath(), 123, 456) is { MemBytes: 123, DiskBytes: 456 });
        return failed;
    }
}
