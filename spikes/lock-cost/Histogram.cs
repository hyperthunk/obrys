// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;

/// <summary>Durations in a fixed number of buckets, so a run of millions of reads holds no list of them. A bucket is exact below 64 ticks of the stopwatch and within 1/64 of its value above, and the largest value is kept exactly.</summary>
sealed class Histogram
{
    const int Sub = 64;
    readonly long[] _counts = new long[64 * Sub];
    public long Count { get; private set; }
    public long MaxTicks { get; private set; }
    public long SumTicks { get; private set; }

    static int Index(long v)
    {
        if (v < Sub) return (int)Math.Max(0, v);
        var e = 63 - System.Numerics.BitOperations.LeadingZeroCount((ulong)v); // v >= 2^e, e >= 6
        var shift = e - 6;
        return (e - 5) * Sub + (int)((v >> shift) - Sub);
    }

    /// <summary>The top of a bucket, the value reported for a percentile that falls in it.</summary>
    static long Upper(int i)
    {
        if (i < Sub) return i;
        var e = i / Sub + 5;
        var shift = e - 6;
        return ((long)(i % Sub + Sub + 1) << shift) - 1;
    }

    public void Add(long ticks)
    {
        _counts[Index(ticks)]++;
        Count++;
        SumTicks += ticks;
        if (ticks > MaxTicks) MaxTicks = ticks;
    }

    public void Merge(Histogram h)
    {
        for (var i = 0; i < _counts.Length; i++) _counts[i] += h._counts[i];
        Count += h.Count;
        SumTicks += h.SumTicks;
        if (h.MaxTicks > MaxTicks) MaxTicks = h.MaxTicks;
    }

    public long PercentileTicks(double p)
    {
        if (Count == 0) return 0;
        var rank = (long)Math.Ceiling(p / 100.0 * Count);
        if (rank < 1) rank = 1;
        long seen = 0;
        for (var i = 0; i < _counts.Length; i++)
        {
            seen += _counts[i];
            if (seen >= rank) return Math.Min(Upper(i), MaxTicks);
        }
        return MaxTicks;
    }

    public static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    public double P(double p) => Ms(PercentileTicks(p));
    public double Max => Ms(MaxTicks);
    public double TotalMs => Ms(SumTicks);

    /// <summary>Median, p95, p99 and maximum in milliseconds.</summary>
    public string Summary() => Count == 0 ? "none" : $"{F(P(50))} / {F(P(95))} / {F(P(99))} / {F(Max)}";

    public static string F(double ms) => ms switch
    {
        < 0.01 => ms.ToString("0.0000"),
        < 1 => ms.ToString("0.000"),
        < 100 => ms.ToString("0.00"),
        _ => ms.ToString("0"),
    };

    /// <summary>Checks the buckets on made-up values. Returns the number of failures.</summary>
    public static int SelfCheck(Action<string, bool> check)
    {
        var failed = 0;
        void C(string n, bool ok) { check(n, ok); if (!ok) failed++; }
        var h = new Histogram();
        for (long v = 1; v <= 1000; v++) h.Add(v);
        C("the median of 1..1000 is within 1/64 of 500", Math.Abs(h.PercentileTicks(50) - 500) <= 500 / 64 + 1);
        C("p99 of 1..1000 is within 1/64 of 990", Math.Abs(h.PercentileTicks(99) - 990) <= 990 / 64 + 1);
        C("the maximum is kept exactly", h.MaxTicks == 1000 && h.PercentileTicks(100) == 1000);
        var g = new Histogram();
        for (var i = 0; i < 99; i++) g.Add(10);
        g.Add(5_000_000_000);
        C("one outlier in a hundred is the maximum and not the p95", g.PercentileTicks(95) == 10 && g.MaxTicks == 5_000_000_000);
        C("a large value lands in a bucket whose top is within 1/64 above it", g.PercentileTicks(100) == 5_000_000_000 && Upper(Index(5_000_000_000)) >= 5_000_000_000 && Upper(Index(5_000_000_000)) <= 5_000_000_000 + 5_000_000_000 / 64);
        var m = new Histogram(); m.Merge(h); m.Merge(g);
        C("a merge adds the counts and keeps the larger maximum", m.Count == 1100 && m.MaxTicks == 5_000_000_000);
        var mono = true;
        for (long v = 0; v < 1 << 20; v += 7) if (Upper(Index(v)) < v || (v > 0 && Index(v) < Index(v - 7))) { mono = false; break; }
        C("every value is at or below the top of its bucket, and buckets rise with values", mono);
        return failed;
    }
}
