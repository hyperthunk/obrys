// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using Obrys.Eligibility;
using ETerm = Obrys.Eligibility.Term;

/// <summary>Where a plan's build spends its time, the reader's lookups or the plan's own work.</summary>
static class Profile
{
    sealed class Timed(IGraphReader inner) : IGraphReader
    {
        public long Ticks, Calls;
        public Microsoft.FSharp.Collections.FSharpList<ETerm> Objects(ETerm s, ETerm p) { var t = Stopwatch.GetTimestamp(); var r = inner.Objects(s, p); Ticks += Stopwatch.GetTimestamp() - t; Calls++; return r; }
        public Microsoft.FSharp.Collections.FSharpList<ETerm> Subjects(ETerm p, ETerm o) { var t = Stopwatch.GetTimestamp(); var r = inner.Subjects(p, o); Ticks += Stopwatch.GetTimestamp() - t; Calls++; return r; }
    }

    public static void Run(int[] sizes, Action<string> say)
    {
        foreach (var n in sizes)
        {
            var w = World.ForScheme(n);
            for (var rep = 0; rep < 3; rep++)
            {
                GC.Collect();
                var pause = GC.GetTotalPauseDuration();
                var reader = new Timed(new IndexReader(w.LiveGraphs()));
                var sw = Stopwatch.StartNew();
                var r = Evaluation.plan(reader, w.Elig.Context, w.Elig.Condition);
                sw.Stop();
                say($"profile {n,8}: plan {sw.Elapsed.TotalMilliseconds:0.0} ms, of which the reader {Histogram.Ms(reader.Ticks):0.0} ms over {reader.Calls} calls, collector paused {(GC.GetTotalPauseDuration() - pause).TotalMilliseconds:0} ms, ok {r.IsOk}");
            }
        }
    }
}
