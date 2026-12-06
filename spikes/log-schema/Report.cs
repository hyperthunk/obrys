// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text;

/// <summary>Turns the RESULT lines of a run into the markdown tables of the README.</summary>
static class Report
{
    sealed record R(long Size, string Db, string Variant, string Key, string Value);

    static readonly Variant[] Order = [Variant.BlockText, Variant.BlockTextToast, Variant.BlockGz, Variant.QuadText, Variant.QuadDict];

    public static int Run(string path)
    {
        var rs = File.ReadLines(path).Where(l => l.StartsWith("RESULT\t")).Select(l => l.Split('\t')).Where(p => p.Length >= 6)
            .Select(p => new R(long.Parse(p[1]), p[2], p[3], p[4], p[5])).ToList();
        var sizes = rs.Select(r => r.Size).Distinct().OrderBy(x => x).ToList();
        var sb = new StringBuilder();
        string Get(long size, string db, string variant, string key) => rs.LastOrDefault(r => r.Size == size && r.Db == db && r.Variant == variant && r.Key == key)?.Value;
        double? D(string s) => s == null ? null : double.Parse(s, CultureInfo.InvariantCulture);
        string Cell(long size, string db, string variant, string key, Func<double, string> f) { var d = D(Get(size, db, variant, key)); return d == null ? "n/a" : f(d.Value); }
        var rows = new List<(string Db, string Variant)>();
        foreach (var db in new[] { "sqlite", "pg" })
            foreach (var v in Order) if (rs.Any(r => r.Db == db && r.Variant == VariantInfo.Name(v))) rows.Add((db, VariantInfo.Name(v)));

        void Table(string title, string[] cols, Func<(string Db, string Variant), long, string[]> row, bool perSize = true)
        {
            sb.AppendLine($"#### {title}").AppendLine();
            var head = new List<string> { "Database", "Schema" };
            foreach (var s in perSize ? sizes : [0L]) foreach (var c in cols) head.Add(perSize ? $"{c} at {s:N0}" : c);
            sb.AppendLine("| " + string.Join(" | ", head) + " |").AppendLine("|" + string.Join("|", head.Select(_ => "---")) + "|");
            foreach (var r in rows)
            {
                var cells = new List<string> { r.Db, r.Variant };
                foreach (var s in perSize ? sizes : [0L]) cells.AddRange(row(r, s));
                sb.AppendLine("| " + string.Join(" | ", cells) + " |");
            }
            sb.AppendLine();
        }
        string Mib(double b) => $"{b / 1048576.0:N1}";
        string Ms(double x) => x >= 100 ? $"{x:N0}" : x >= 1 ? $"{x:0.0}" : $"{x:0.000}";
        string S(double x) => x >= 100 ? $"{x:N0}" : $"{x:0.0}";

        sb.AppendLine("### Size on disk, MiB").AppendLine();
        Table("Size after the load, without the history indexes (MiB, bytes a final quad)", ["MiB"], (r, s) => [Cell(s, r.Db, r.Variant, "bytes.noix", Mib) + " (" + Cell(s, r.Db, r.Variant, "bytes.per_triple.noix", x => $"{x:0}") + " B)"]);
        Table("Size with the history indexes (MiB, bytes a final quad), and what they added", ["MiB"], (r, s) => [Mib((D(Get(s, r.Db, r.Variant, "bytes.noix")) ?? 0) + (D(Get(s, r.Db, r.Variant, "ix.bytes")) ?? 0)) + " (" + Cell(s, r.Db, r.Variant, "bytes.per_triple.ix", x => $"{x:0}") + " B), +" + Cell(s, r.Db, r.Variant, "ix.bytes", Mib)]);
        sb.AppendLine("### Bulk load and index build, seconds").AppendLine();
        Table("Load of the whole log, wall time (of which beyond generating the entries), the same with the indexes in place from the start (only up to 1 million), and the build of the indexes after the load", ["load s (beyond generating)", "with indexes in place s", "index build s"], (r, s) => [Cell(s, r.Db, r.Variant, "load.s", S) + " (" + Cell(s, r.Db, r.Variant, "load.net.s", S) + ")", Cell(s, r.Db, r.Variant, "loadix.s", S), Cell(s, r.Db, r.Variant, "ix.s", S)]);
        sb.AppendLine("### Append of one entry in its own transaction, median and p95 in milliseconds").AppendLine();
        foreach (var stage in new[] { "noix", "ix" })
            Table($"Append, {(stage == "noix" ? "without" : "with")} the history indexes", ["1 quad", "100 quads", "500 quads"], (r, s) => new[] { 1, 100, 500 }.Select(n => Cell(s, r.Db, r.Variant, $"append{n}.{stage}.med_ms", Ms) + " / " + Cell(s, r.Db, r.Variant, $"append{n}.{stage}.p95_ms", Ms)).ToArray());
        sb.AppendLine("### Replay, tail and rebuild").AppendLine();
        Table("Replay to memory (median s), tail of the last 1 percent of entries (median ms, and for the dictionary schema also with joins in SQL instead of a term table read first), rebuild into dotNetRDF (s)", ["replay s", "tail ms", "rebuild s"], (r, s) => [Cell(s, r.Db, r.Variant, "replay.med_s", x => $"{x:0.00}"), Cell(s, r.Db, r.Variant, "tail.med_ms", Ms) + (Get(s, r.Db, r.Variant, "tailjoin.med_ms") != null ? " (joins " + Cell(s, r.Db, r.Variant, "tailjoin.med_ms", Ms) + ")" : ""), Cell(s, r.Db, r.Variant, "rebuild.s", S)]);
        Table("Replay of the dictionary schema with the four joins done by SQL (s)", ["replay with joins s"], (r, s) => [Cell(s, r.Db, r.Variant, "replay.join_s", x => $"{x:0.00}")]);
        sb.AppendLine("### History queries, median (p95) in milliseconds").AppendLine();
        foreach (var (q, name) in new[] { ("q1", "Q1 every entry that touched a subject"), ("q2", "Q2 every change to a subject and predicate"), ("q3v", "Q3 the vocabulary graph (about 20,000 quads) as of the last entry"), ("q3a", "Q3 one asset graph (one sixth of the quads) as of the middle of the log"), ("q4", "Q4 the entries of one principal in a time range") })
            Table(name, ["without indexes", "with indexes"], (r, s) => new[] { "noix", "ix" }.Select(stage => Cell(s, r.Db, r.Variant, $"{q}.{stage}.med_ms", Ms) + " (" + Cell(s, r.Db, r.Variant, $"{q}.{stage}.p95_ms", Ms) + ")").ToArray());
        sb.AppendLine("### Correctness and the guard").AppendLine();
        sb.AppendLine("| Size | Database | Schema | replay equals generator | rebuild equals generator | guard | race, one winner / unique refusal / coherent |").AppendLine("|---|---|---|---|---|---|---|");
        foreach (var s in sizes) foreach (var r in rows)
                sb.AppendLine($"| {s:N0} | {r.Db} | {r.Variant} | {Get(s, r.Db, r.Variant, "correct.replay") ?? "n/a"} | {Get(s, r.Db, r.Variant, "correct.rebuild") ?? "n/a"} | {Get(s, r.Db, r.Variant, "guard") ?? "n/a"} | {Get(s, r.Db, r.Variant, "race") ?? "n/a"} |");
        sb.AppendLine();
        sb.AppendLine("### The block itself").AppendLine();
        sb.AppendLine("| Size | entries | lines | patch text MiB | gzip MiB | brotli MiB | generation s | gzip s | brotli s |").AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var s in sizes)
            sb.AppendLine($"| {s:N0} | {Get(s, "-", "patch", "entries")} | {Get(s, "-", "patch", "lines")} | {Cell(s, "-", "patch", "bytes.raw", Mib)} | {Cell(s, "-", "patch", "bytes.gzip", Mib)} | {Cell(s, "-", "patch", "bytes.brotli", Mib)} | {Cell(s, "-", "patch", "gen.s", S)} | {Cell(s, "-", "patch", "gzip.s", S)} | {Cell(s, "-", "patch", "brotli.s", S)} |");
        sb.AppendLine();
        sb.AppendLine("### Answers that differed between schemas, skipped steps, failures").AppendLine();
        foreach (var r in rs.Where(r => r.Key is "answer.mismatches" or "failed" || r.Db == "skip")) sb.AppendLine($"- {r.Size} {r.Db} {r.Variant} {r.Key}: {r.Value}");
        var o = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "results.md");
        File.WriteAllText(o, sb.ToString());
        Console.Write(sb.ToString());
        return 0;
    }
}
