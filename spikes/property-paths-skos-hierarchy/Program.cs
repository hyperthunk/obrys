// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Writing.Formatting;
using static Engine;

static class Out
{
    public static readonly StringBuilder Log = new();
    public static void P(string s = "") { Console.WriteLine(s); Log.AppendLine(s); }
}

sealed class Result
{
    public Case C;
    public Outcome[] O;
    public bool[] Pass;
    public bool[] LoosePass;   // the verdict under the key of the first run, to report what the strict key changed
    public string Diff;
    public string RtNote;   // null when the printed query read back gave the same result
    public bool Rt = true;
    public bool ModesAgree = true;
}

static class Program
{
    static void P(string s = "") => Out.P(s);

    static Outcome Expected(Case c) => c.Kind switch
    {
        'A' => new Outcome { Ask = c.Ask },
        'U' => new Outcome { Upd = c.Upd },
        _ => new Outcome { Rows = c.Rows },
    };

    static string Diff(Case c, Outcome o)
    {
        if (o.Err != null) return "error: " + o.Err;
        if (c.Kind == 'A') return $"expected {c.Ask.ToString().ToLower()}, got {o.Ask.ToString().ToLower()}";
        var want = c.Kind == 'U' ? c.Upd.Distinct().ToList() : c.Rows;
        var got = c.Kind == 'U' ? o.Upd.Distinct().ToList() : o.Rows;
        if (c.Ordered && c.Kind == 'S') return $"ordered rows differ. expected [{string.Join(" | ", want)}] got [{string.Join(" | ", got)}]";
        var w = want.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        var h = got.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        var missing = w.SelectMany(kv => Enumerable.Repeat(kv.Key, Math.Max(0, kv.Value - h.GetValueOrDefault(kv.Key)))).ToList();
        var extra = h.SelectMany(kv => Enumerable.Repeat(kv.Key, Math.Max(0, kv.Value - w.GetValueOrDefault(kv.Key)))).ToList();
        string Few(List<string> l) => l.Count + (l.Count == 0 ? "" : " [" + string.Join(" | ", l.Take(6).Select(x => x == "" ? "(empty row)" : x)) + (l.Count > 6 ? " ..." : "") + "]");
        return $"expected {want.Count} rows, got {got.Count}. missing {Few(missing)}. unexpected {Few(extra)}";
    }

    static string OneLine(string q) => System.Text.RegularExpressions.Regex.Replace(q, @"\s+", " ").Trim();

    static Result RunCase(Case c)
    {
        var r = new Result { C = c, O = new Outcome[Modes.Length], Pass = new bool[Modes.Length], LoosePass = new bool[Modes.Length] };
        string exp = Expected(c).Key(c.Ordered), looseExp = Expected(c).LooseKey(c.Ordered);
        for (int i = 0; i < Modes.Length; i++)
        {
            r.O[i] = Exec(c.Kind, c.Sparql, c.Dataset, Modes[i]);
            r.Pass[i] = r.O[i].Key(c.Ordered) == exp;
            r.LoosePass[i] = r.O[i].LooseKey(c.Ordered) == looseExp;
        }
        var k0 = r.O[0].Key(c.Ordered);
        r.ModesAgree = r.O.All(o => o.Key(c.Ordered) == k0);
        if (!r.Pass[0]) r.Diff = Diff(c, r.O[0]);
        // print, read back, run again
        if (r.O[0].Printed != null)
        {
            var rt = Exec(c.Kind, r.O[0].Printed, c.Dataset, Modes[0], raw: true);
            if (rt.Key(c.Ordered) != k0) { r.Rt = false; r.RtNote = rt.Err != null ? "printed text refused: " + rt.Err : "printed text gives another result: " + Diff(c, rt); }
        }
        return r;
    }

    static int Main(string[] args)
    {
        var sw = Stopwatch.StartNew();
        P("property-paths-skos-hierarchy: dotNetRdf.Core " + typeof(IGraph).Assembly.GetName().Version + " (Leviathan, in memory)");
        P("modes: " + string.Join(", ", Modes.Select(m => $"{m.Name} (parser QueryOptimisation={m.ParseOpt}, AlgebraOptimisation={m.AlgOpt})")));
        P($"a case times out after {Engine.TimeoutMs} ms and a timeout is a FAIL");
        P();

        // ---------------------------------------------------------------- self test of the oracle and the data
        P("== self test of the hand-written tables and the data ==");
        var bad = Oracle.SelfTest();
        foreach (var b in bad) P("SELFTEST FAIL " + b);
        foreach (var dsName in new[] { "FLAT", "SPLIT", "SPLITU" })
        {
            var (store, _) = NewDs(dsName);
            int loaded = store.Graphs.Sum(g => g.Triples.Count);
            int listed = Data.Triples(dsName != "FLAT").Count;
            bool ok = loaded == listed;
            if (!ok) bad.Add(dsName);
            P($"{(ok ? "ok" : "SELFTEST FAIL")} dataset {dsName}: {listed} triples listed, {loaded} loaded, graphs: {string.Join(", ", store.Graphs.Select(g => g.Name == null ? "default" : g.Name.ToString()))}");
        }
        var cmp = Engine.ComparisonSelfTest();
        foreach (var b in cmp) P("SELFTEST FAIL comparison: " + b);
        bad.AddRange(cmp.Select(b => "comparison: " + b));
        P($"{(cmp.Count == 0 ? "ok" : "SELFTEST FAIL")} comparison: no row, one row with nothing bound and two such rows are three results, and an unbound variable is not the empty string");
        var to = Engine.TimeoutSelfTest();
        if (to == null || !to.StartsWith("TIMEOUT")) bad.Add("timeout guard");
        P($"{(to != null && to.StartsWith("TIMEOUT") ? "ok" : "SELFTEST FAIL")} timeout guard: a function that sleeps 10 s with a 300 ms limit gave \"{to}\"");
        P(bad.Count == 0 ? "self test passed" : "self test FAILED, the expected values below cannot be trusted");
        P();

        // ---------------------------------------------------------------- the cases
        var cases = Cases.Matrix().Concat(Cases.Hand()).ToList();
        if (args.Length > 0 && args[0] == "--only") cases = cases.Where(c => c.Id.Contains(args[1])).ToList();
        P($"== {cases.Count} cases ==");
        var results = new List<Result>();
        foreach (var c in cases)
        {
            var r = RunCase(c); results.Add(r);
            string flags = (r.ModesAgree ? "" : " [modes differ]") + (r.Rt ? "" : " [print/read-back differs]");
            P($"{(r.Pass[0] ? "PASS" : "FAIL")} {c.Id}{flags}  {Trim(OneLine(c.Sparql), 110)}");
            if (!r.Pass[0]) P("     " + r.Diff);
            if (!r.ModesAgree)
                for (int i = 1; i < Modes.Length; i++)
                    if (r.O[i].Key(c.Ordered) != r.O[0].Key(c.Ordered)) P($"     mode {Modes[i].Name}: {(r.Pass[i] ? "PASS" : "FAIL " + Diff(c, r.O[i]))}");
            if (!r.Rt) P("     read-back: " + r.RtNote);
        }
        P();

        // ---------------------------------------------------------------- summary
        P("== summary ==");
        for (int i = 0; i < Modes.Length; i++) P($"mode {Modes[i].Name,-15} PASS {results.Count(r => r.Pass[i])} of {results.Count}");
        P($"cases whose result differs between modes: {results.Count(r => !r.ModesAgree)}");
        P($"cases whose printed query reads back to another result or is refused: {results.Count(r => !r.Rt)}");
        P();
        Changed(results);
        P();
        Table(results);
        P();
        P("== failing cases by form and position, in the default mode ==");
        foreach (var g in results.Where(r => !r.Pass[0]).GroupBy(r => r.C.Form + " " + r.C.Pos).OrderBy(g => g.Key))
            P($"{g.Key,-22} {g.Count()}: {string.Join(", ", g.Take(6).Select(r => r.C.Id))}{(g.Count() > 6 ? " ..." : "")}");
        P();

        PathPrinting();
        P();
        Repro.Run(Out.P);
        P();
        P("== size ==");
        Size.Run(Out.P);
        P();
        P($"elapsed {sw.Elapsed.TotalSeconds:F0} s");
        try
        {
            var dir = AppContext.BaseDirectory;
            while (dir != null && !Directory.GetFiles(dir, "*.csproj").Any()) dir = Path.GetDirectoryName(dir);
            if (dir != null) File.WriteAllText(Path.Combine(dir, "results.txt"), Out.Log.ToString());
        }
        catch { }
        P("DONE");
        return 0;
    }

    /// <summary>The verdicts the strict comparison changed, against the key of the first run. A move from FAIL to PASS cannot come from a stricter key, so one is a fault in the change.</summary>
    static void Changed(List<Result> rs)
    {
        P("== verdicts changed by the strict comparison, against the key of the first run ==");
        for (int i = 0; i < Modes.Length; i++) P($"mode {Modes[i].Name,-15} first run PASS {rs.Count(r => r.LoosePass[i])} of {rs.Count}, now {rs.Count(r => r.Pass[i])}");
        var changed = rs.Where(r => Enumerable.Range(0, Modes.Length).Any(i => r.Pass[i] != r.LoosePass[i])).ToList();
        int wrongWay = rs.Sum(r => Enumerable.Range(0, Modes.Length).Count(i => r.Pass[i] && !r.LoosePass[i]));
        P($"cases with a changed verdict in any mode: {changed.Count}. moves from FAIL to PASS, which would be a fault in the change: {wrongWay}");
        foreach (var r in changed)
            P($"CHANGED {r.C.Id}  " + string.Join(", ", Enumerable.Range(0, Modes.Length).Select(i => $"{Modes[i].Name} {(r.LoosePass[i] ? "PASS" : "FAIL")}>{(r.Pass[i] ? "PASS" : "FAIL")}")) + $"  {Trim(OneLine(r.C.Sparql), 110)}");
    }

    static string Trim(string s, int n) => s.Length <= n ? s : s[..n] + "...";

    static void Table(List<Result> rs)
    {
        var cols = new[] { "vv", "values", "s-const", "o-const", "both", "count", "ask", "zero", "join-s-early", "join-s-late", "join-e-early", "join-e-late", "update" };
        P("== path forms by position, default mode, PASS count of cases ==");
        P("| form | path | " + string.Join(" | ", cols) + " | all |");
        P("|---|---|" + string.Join("|", cols.Select(_ => "---")) + "|---|");
        foreach (var f in Oracle.Forms)
        {
            var mine = rs.Where(r => r.C.Form == f.Id).ToList();
            string Cell(IEnumerable<Result> l) { var a = l.ToList(); return a.Count == 0 ? "-" : (a.All(x => x.Pass[0]) ? "PASS " : "FAIL ") + a.Count(x => x.Pass[0]) + "/" + a.Count; }
            P($"| {f.Id} | `{f.Path}` | " + string.Join(" | ", cols.Select(c => Cell(mine.Where(r => r.C.Pos == c)))) + " | " + Cell(mine) + " |");
        }
        P();
        P("== the other cases by group, default mode ==");
        P("| group | cases | PASS | FAIL |");
        P("|---|---|---|---|");
        foreach (var g in rs.Where(r => r.C.Form == "-").GroupBy(r => r.C.Group))
            P($"| {g.Key} | {g.Count()} | {g.Count(r => r.Pass[0])} | {g.Count(r => !r.Pass[0])} |");
    }

    // ---------------------------------------------------------------- parse, print and parse again
    static void PathPrinting()
    {
        P("== each path form printed by the engine and read back ==");
        P("A form survives when the printed text parses, the read-back query gives the same rows on the flat dataset, and printing it again gives the same text.");
        P("| form | path as written | ToString | Format | survives |");
        P("|---|---|---|---|---|");
        var extra = new List<(string id, string path)> { ("X1", "(skos:broader/skos:broader)*"), ("X2", "(skos:broader*)*"), ("X3", "ex:type/skos:broader*"), ("X4", "^(skos:broader/skos:broader)"), ("X5", "!(rdf:type|^rdf:type)"), ("X6", "skos:broader/skos:broader/skos:broader?") };
        foreach (var (id, path) in Oracle.Forms.Select(f => (f.Id, f.Path)).Concat(extra))
        {
            string text = Data.SparqlPrefixes + $"SELECT ?s ?o WHERE {{ ?s {path} ?o }}";
            string ts = null, fm = null, note = "";
            bool ok = true;
            try
            {
                var q = new SparqlQueryParser().ParseFromString(text);
                ts = q.ToString(); fm = new SparqlFormatter().Format(q);
                var baseRows = Exec('S', text, "FLAT", Modes[0], raw: true).Key(false);
                foreach (var (name, printed) in new[] { ("ToString", ts), ("Format", fm) })
                {
                    var o = Exec('S', printed, "FLAT", Modes[0], raw: true);
                    if (o.Err != null) { ok = false; note += $" {name} refused ({o.Err.Split(':')[0]})"; continue; }
                    if (o.Key(false) != baseRows) { ok = false; note += $" {name} changes the rows"; }
                    string again;
                    try { again = name == "ToString" ? new SparqlQueryParser().ParseFromString(printed).ToString() : new SparqlFormatter().Format(new SparqlQueryParser().ParseFromString(printed)); }
                    catch (Exception e) { ok = false; note += $" {name} cannot be parsed twice ({e.GetType().Name})"; continue; }
                    if (again != printed) { ok = false; note += $" {name} not stable"; }
                }
            }
            catch (Exception e) { ok = false; note = "parse failed: " + e.GetType().Name + " " + e.Message.Split('\n')[0]; }
            string Where(string s) { if (s == null) return "-"; var i = s.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase); var t = OneLine(i >= 0 ? s[i..] : s); return "`" + t.Replace("|", "\\|") + "`"; }
            P($"| {id} | `{path.Replace("|", "\\|")}` | {Where(ts)} | {Where(fm)} | {(ok ? "yes" : "NO." + note)} |");
        }
    }
}
