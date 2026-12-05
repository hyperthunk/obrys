// SPDX-License-Identifier: MPL-2.0
using System.Text;
using System.Text.RegularExpressions;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Algebra;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Query.Expressions;
using VDS.RDF.Query.Expressions.Primary;
using VDS.RDF.Query.Optimisation;
using VDS.RDF.Query.Patterns;
using VDS.RDF.Query.Filters;
using VDS.RDF.Update;
using Sp = VDS.RDF.Query.Expressions.Functions.Sparql.String;

Harness.Main(args);

enum Mode { None, Spike, Append, Prepend, SpikeVerified }

/// <summary>The original spike, kept as the baseline: rebuilds only exact Bgp, handles only the SPARQL-namespace class, expression transform without EXISTS/aggregate handling.</summary>
sealed class SpikeFix : IAlgebraOptimiser, IExpressionTransformer
{
    public bool UnsafeOptimisation { get; set; }
    public bool IsApplicable(SparqlQuery q) => true;
    public bool IsApplicable(SparqlUpdateCommandSet cmds) => true;
    public ISparqlAlgebra Optimise(ISparqlAlgebra algebra) => algebra switch
    {
        IAbstractJoin j => j.Transform(this),
        IUnaryOperator u => u.Transform(this),
        IBgp b when b.GetType() == typeof(Bgp) => new Bgp(b.TriplePatterns.Select(Pattern).ToList()),
        _ => algebra,
    };
    ITriplePattern Pattern(ITriplePattern p) => p switch
    {
        BindPattern bind => new BindPattern(bind.VariableName, Transform(bind.AssignExpression)),
        FilterPattern f => new FilterPattern(new UnaryExpressionFilter(Transform(f.Filter.Expression))),
        _ => p,
    };
    public ISparqlExpression Transform(ISparqlExpression expr) => expr switch
    {
        FixedEncodeForUri f => f,
        Sp.EncodeForUriFunction f => new FixedEncodeForUri(Transform(f.InnerExpression)),
        _ when expr.Type == SparqlExpressionType.Primary => expr,
        _ => expr.Transform(this),
    };
}

record Outcome(List<string> Rows, string Error, bool Refused = false);

static class Harness
{
    static bool RawParse, Plinq;

    // ------------------------------------------------------------------------------------------ wiring
    static IAlgebraOptimiser[] Defaults() => LeviathanOptimiser.AlgebraOptimisers.ToArray();
    public static IAlgebraOptimiser[] QueryList(Mode m) => m switch
    {
        Mode.None => Defaults(),
        Mode.Spike => [.. Defaults(), new SpikeFix()],
        Mode.Append => [.. Defaults(), new EncodeFix(), new EncodeVerifier()],
        Mode.Prepend => [new EncodeFix(), .. Defaults(), new EncodeVerifier()],
        Mode.SpikeVerified => [.. Defaults(), new SpikeFix(), new EncodeVerifier()],
        _ => throw new ArgumentException(),
    };
    public static IAlgebraOptimiser[] UpdateLocal(Mode m) => m switch
    {
        Mode.None => [],
        Mode.Spike => [new SpikeFix()],
        Mode.Append or Mode.Prepend => [new EncodeFix(), new EncodeVerifier()],
        Mode.SpikeVerified => [new SpikeFix(), new EncodeVerifier()],
        _ => throw new ArgumentException(),
    };
    /// <summary>What the update processor's options carry. The engine uses these for sub-queries inside an update.</summary>
    public static IAlgebraOptimiser[] UpdateOptions(Mode m) => m switch
    {
        Mode.None or Mode.Spike => Defaults(),
        Mode.Append => [.. Defaults(), new EncodeFix(), new EncodeVerifier()],
        Mode.Prepend => [new EncodeFix(), .. Defaults(), new EncodeVerifier()],
        Mode.SpikeVerified => [.. Defaults(), new SpikeFix(), new EncodeVerifier()],
        _ => throw new ArgumentException(),
    };

    const string Seed = """
        INSERT DATA {
          <urn:s1> <urn:seed:label> "a b/c:d" ; <urn:seed:kind> "k1" ; <urn:seed:next> <urn:s2> .
          <urn:s2> <urn:seed:label> "~bébé?x=1&y=#z" ; <urn:seed:next> <urn:s3> .
          <urn:s3> <urn:seed:label> "Los Angeles"@en ; <urn:seed:kind> "k3" .
          GRAPH <urn:g1> { <urn:s1> <urn:seed:label> "a b/c:d" ; <urn:seed:kind> "k1" . <urn:s2> <urn:seed:label> "~bébé?x=1&y=#z" ; <urn:seed:kind> "k2" . }
          GRAPH <urn:g2> { <urn:s3> <urn:seed:label> "Los Angeles"@en ; <urn:seed:kind> "k3" . }
        }
        """;

    public static (TripleStore store, InMemoryDataset ds) NewStore()
    {
        var store = new TripleStore();
        var ds = new InMemoryDataset(store, false);
        new LeviathanUpdateProcessor(ds).ProcessCommandSet(new SparqlUpdateParser().ParseFromString(Seed));
        ds.Flush();
        return (store, ds);
    }

    static SparqlQuery ParseQ(string q) => new SparqlQueryParser { QueryOptimisation = !RawParse }.ParseFromString(q);
    static SparqlUpdateCommandSet ParseU(string u) => new SparqlUpdateParser { QueryOptimisation = !RawParse }.ParseFromString(u);

    // ------------------------------------------------------------------------------------------ formatting
    const string XSD = "http://www.w3.org/2001/XMLSchema#";
    public static string Fmt(INode n) => n switch
    {
        null => "UNBOUND",
        ILiteralNode l when !string.IsNullOrEmpty(l.Language) => "\"" + l.Value + "\"@" + l.Language,
        ILiteralNode l when l.DataType == null || l.DataType.AbsoluteUri == XSD + "string" => "\"" + l.Value + "\"",
        ILiteralNode l => "\"" + l.Value + "\"^^<" + l.DataType.OriginalString + ">",
        IUriNode u => "<" + u.Uri.OriginalString + ">",
        IBlankNode b => "_:" + b.InternalID,
        _ => n.ToString(),
    };

    static List<string> Canon(object res, char kind)
    {
        switch (res)
        {
            case SparqlResultSet rs when rs.ResultsType == SparqlResultsType.Boolean: return [rs.Result ? "true" : "false"];
            case SparqlResultSet rs:
                var rows = new List<string>();
                foreach (var r in rs)
                {
                    var kv = new List<string>();
                    foreach (var v in r.Variables) if (r.HasBoundValue(v)) { kv.Add(v); kv.Add(Fmt(r[v])); }
                    rows.Add(Cases.Row(kv.ToArray()));
                }
                return rows;
            case IGraph g:
                return g.Triples.Select(t => Fmt(t.Subject) + " " + Fmt(t.Predicate) + " " + Fmt(t.Object)).ToList();
            default: throw new InvalidOperationException("unexpected result " + res?.GetType());
        }
    }

    static List<string> Dump(TripleStore store)
    {
        var lines = new List<string>();
        foreach (var g in store.Graphs)
        {
            string name = g.Name == null ? "default" : (g.Name is IUriNode u ? u.Uri.OriginalString : g.Name.ToString());
            foreach (var t in g.Triples)
            {
                if (t.Predicate is IUriNode p && p.Uri.OriginalString.StartsWith("urn:seed:")) continue;
                lines.Add(name + "|" + Fmt(t.Subject) + "|" + Fmt(t.Predicate) + "|" + Fmt(t.Object));
            }
        }
        return lines;
    }

    static string Short(Exception e)
    {
        while (e is AggregateException || (e.InnerException != null && e is not EncodeRefusedException && e.GetType() == typeof(Exception))) e = e.InnerException ?? e;
        return e.GetType().Name + ": " + e.Message.Split('\n')[0];
    }

    static bool IsRefusal(Exception e) { for (var x = e; x != null; x = x.InnerException) if (x is EncodeRefusedException) return true; return false; }

    // ------------------------------------------------------------------------------------------ runners
    public static Outcome Run(Case c, Mode m, string sparqlOverride = null)
    {
        string text = sparqlOverride ?? c.Sparql;
        try
        {
            if (c.Kind == 'U')
            {
                var (store, ds) = NewStore();
                var cmds = ParseU(text);
                cmds.AlgebraOptimisers = UpdateLocal(m);
                var opts = UpdateOptions(m);
                new LeviathanUpdateProcessor(ds, o => { o.AlgebraOptimisers = opts; o.UsePLinqEvaluation = Plinq; }).ProcessCommandSet(cmds);
                ds.Flush();
                return new Outcome(Norm(Dump(store), c), null);
            }
            else
            {
                var (store, ds) = NewStore();
                var q = ParseQ(text);
                var opts = QueryList(m);
                var proc = new LeviathanQueryProcessor(ds, o => { o.AlgebraOptimisers = opts; o.UsePLinqEvaluation = Plinq; });
                return new Outcome(Norm(Canon(proc.ProcessQuery(q), c.Kind), c), null);
            }
        }
        catch (Exception e) { return new Outcome(null, Short(e), IsRefusal(e)); }
    }

    /// <summary>Bypass experiments: run a case through an arbitrary query path over the seeded store.</summary>
    public static Outcome RunQ(Case c, Func<TripleStore, InMemoryDataset, string, SparqlQuery, object> exec)
    {
        try { var (store, ds) = NewStore(); var q = ParseQ(c.Sparql); return new Outcome(Norm(Canon(exec(store, ds, c.Sparql, q), c.Kind), c), null); }
        catch (Exception e) { return new Outcome(null, Short(e), IsRefusal(e)); }
    }
    public static Outcome RunU(Case c, Action<TripleStore, InMemoryDataset, string, SparqlUpdateCommandSet> exec)
    {
        try { var (store, ds) = NewStore(); var cmds = ParseU(c.Sparql); exec(store, ds, c.Sparql, cmds); ds.Flush(); return new Outcome(Norm(Dump(store), c), null); }
        catch (Exception e) { return new Outcome(null, Short(e), IsRefusal(e)); }
    }
    public static string Judge(Case c, Outcome o) => Cell(c, Expected(c), o);
    public static string ShowOutcome(Outcome o) => Show(o);

    static List<string> Norm(List<string> rows, Case c)
    {
        if (!c.SortPipes) return rows;
        return rows.Select(r => Regex.Replace(r, "\"([^\"]*\\|[^\"]*)\"", mm => "\"" + string.Join("|", mm.Groups[1].Value.Split('|').OrderBy(x => x, StringComparer.Ordinal)) + "\"")).ToList();
    }

    public static List<string> Guards(Case c, Mode m)
    {
        try
        {
            if (c.Kind == 'U')
            {
                var cmds = ParseU(c.Sparql);
                cmds.AlgebraOptimisers = UpdateLocal(m);
                return Guard.CheckUpdate(cmds, UpdateOptions(m));
            }
            return Guard.CheckQuery(ParseQ(c.Sparql), QueryList(m));
        }
        catch (Exception e) { return ["guard threw " + Short(e)]; }
    }

    static List<string> Expected(Case c)
    {
        if (c.Kind == 'D')
        {
            var ctrl = Run(c with { Kind = 'C', Sparql = c.Control }, Mode.None);
            return ctrl.Rows ?? [ctrl.Error];
        }
        return Norm(c.Expect.ToList(), c);
    }

    static bool Same(Case c, List<string> want, Outcome o)
    {
        if (o.Rows == null) return false;
        var a = o.Rows; var b = want;
        if (c.Kind == 'O') return a.SequenceEqual(b);
        return a.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(b.OrderBy(x => x, StringComparer.Ordinal));
    }

    static string Cell(Case c, List<string> want, Outcome o) => o.Rows == null ? (c.Unreach && o.Refused ? "REFUS" : "EXC") : Same(c, want, o) ? "PASS" : "FAIL";
    static bool Ok(string cell) => cell is "PASS" or "REFUS";
    static string Show(Outcome o) => o.Rows == null ? "!! " + o.Error : "[" + string.Join(" ; ", o.Rows.Select(r => r.Length > 140 ? r[..140] + "..." : r)) + "]";

    // ------------------------------------------------------------------------------------------ matrix
    sealed record RowResult(Case C, List<string> Want, Dictionary<Mode, Outcome> Out, Dictionary<Mode, List<string>> Guard);

    static List<RowResult> Matrix(List<Case> cases, Mode[] modes, bool guards)
    {
        var res = new List<RowResult>();
        foreach (var c in cases)
        {
            var want = Expected(c);
            var o = new Dictionary<Mode, Outcome>(); var g = new Dictionary<Mode, List<string>>();
            foreach (var m in modes) { o[m] = Run(c, m); if (guards) g[m] = Guards(c, m); }
            res.Add(new RowResult(c, want, o, g));
        }
        return res;
    }

    static string Trunc(string s, int n) => s.Length <= n ? s.PadRight(n) : s[..(n - 1)] + "~";

    public static void Main(string[] args)
    {
        var cases = Cases.All();
        if (args.Length > 0 && args[0] == "--q")
        {
            if (args.Contains("--raw")) RawParse = true;
            foreach (var t in args.Skip(1).Where(a => a != "--raw"))
            {
                var c = new Case("adhoc", "adhoc", t.TrimStart().StartsWith("INSERT") || t.TrimStart().StartsWith("DELETE") ? 'U' : 'S', Cases.H + t, []);
                Console.WriteLine("== " + t);
                foreach (var m in new[] { Mode.None, Mode.Append }) Console.WriteLine($"   {m,-8}: {Show(Run(c, m))}");
            }
            return;
        }
        if (args.Length > 1 && args[0] == "--case")
        {
            foreach (var c in cases.Where(c => args.Skip(1).Contains(c.Id)))
            {
                var want = Expected(c);
                Console.WriteLine($"== {c.Id} {c.Pos}\n   sparql: {c.Sparql.Replace(Cases.H, "")}\n   want  : {string.Join(" ; ", want)}");
                foreach (var m in Enum.GetValues<Mode>()) Console.WriteLine($"   {m,-14}: {Show(Run(c, m))}   guard={string.Join(" || ", Guards(c, m))}");
            }
            return;
        }
        SelfTest();
        Console.WriteLine($"cases: {cases.Count} (queries {cases.Count(c => c.Kind != 'U')}, updates {cases.Count(c => c.Kind == 'U')})");
        var modes = new[] { Mode.None, Mode.Spike, Mode.Append, Mode.Prepend, Mode.SpikeVerified };
        var main = Matrix(cases, modes, true);

        Console.WriteLine();
        Console.WriteLine("=== MAIN MATRIX (default parse, no PLINQ) ===");
        Console.WriteLine("none/spike/append/prepend = result vs expected. spike+verifier = REFUSED when the in-pipeline verifier stopped a wrong run, else PASS/WRONG.");
        Console.WriteLine("guard(x) = residual unfixed ENCODE_FOR_URI objects reported for optimiser list x, before running (none: should be >=1, spike: >=1 iff spike FAIL, append/prepend: 0).");
        Console.WriteLine();
        Console.WriteLine($"{"id",-9}{"position",-60}{"none",-6}{"spike",-6}{"append",-7}{"prepend",-8}{"spk+vfy",-9}{"g(none)",-8}{"g(spk)",-7}{"g(app)",-7}{"g(pre)",-7}");
        var summary = new Dictionary<string, (int n, int none, int spike, int app, int pre, int refused, int silentWrong)>();
        var details = new StringBuilder();
        var guardProblems = new List<string>();
        foreach (var r in main)
        {
            var c = r.C;
            string none = Cell(c, r.Want, r.Out[Mode.None]), spike = Cell(c, r.Want, r.Out[Mode.Spike]), app = Cell(c, r.Want, r.Out[Mode.Append]), pre = Cell(c, r.Want, r.Out[Mode.Prepend]);
            var sv = r.Out[Mode.SpikeVerified];
            string svc = sv.Refused ? "REFUSED" : Cell(c, r.Want, sv) == "PASS" ? "PASS" : "WRONG";
            int gn = r.Guard[Mode.None].Count, gs = r.Guard[Mode.Spike].Count, ga = r.Guard[Mode.Append].Count, gp = r.Guard[Mode.Prepend].Count;
            string fam = c.Family ?? "";
            if (fam == "")
                Console.WriteLine($"{c.Id,-9}{Trunc(c.Pos, 59)} {none,-6}{spike,-6}{app,-7}{pre,-8}{svc,-9}{gn,-8}{gs,-7}{ga,-7}{gp,-7}");
            var key = fam == "" ? "(individual)" : fam;
            summary.TryGetValue(key, out var s);
            summary[key] = (s.n + 1, s.none + (none == "PASS" ? 1 : 0), s.spike + (spike == "PASS" ? 1 : 0), s.app + (Ok(app) ? 1 : 0), s.pre + (Ok(pre) ? 1 : 0), s.refused + (svc == "REFUSED" ? 1 : 0), s.silentWrong + (svc == "WRONG" ? 1 : 0));
            // guard consistency
            if (gn == 0) guardProblems.Add($"{c.Id}: guard BLIND with no fix (0 residual reported)");
            if (c.Unreach && ga == 0) guardProblems.Add($"{c.Id}: unreachable position but guard(append) sees nothing");
            if (!c.Unreach && ga != 0) guardProblems.Add($"{c.Id}: guard reports {ga} residual with append wiring: {string.Join(" || ", r.Guard[Mode.Append])}");
            if (!c.Unreach && gp != 0) guardProblems.Add($"{c.Id}: guard reports {gp} residual with prepend wiring: {string.Join(" || ", r.Guard[Mode.Prepend])}");
            if ((spike != "PASS") != (gs > 0) && !(spike == "PASS" && gs == 0) ) guardProblems.Add($"{c.Id}: spike result {spike} but guard(spike)={gs}");
            if (svc == "WRONG") guardProblems.Add($"{c.Id}: verifier let a wrong spike result through");
            if (!Ok(app) || !Ok(pre) || fam != "" && (none == "PASS") == false && false)
            {
                details.AppendLine($"-- {c.Id} {c.Pos}");
                details.AppendLine($"   sparql: {c.Sparql.Replace(Cases.H, "")}");
                details.AppendLine($"   want  : {string.Join(" ; ", r.Want)}");
                if (!Ok(app)) details.AppendLine($"   append : {Show(r.Out[Mode.Append])}");
                if (!Ok(pre)) details.AppendLine($"   prepend: {Show(r.Out[Mode.Prepend])}");
                details.AppendLine($"   none   : {Show(r.Out[Mode.None])}");
            }
        }
        Console.WriteLine();
        Console.WriteLine("--- family summaries (PASS counts) ---");
        foreach (var (k, v) in summary) Console.WriteLine($"{k,-14} n={v.n,-4} none={v.none,-4} spike={v.spike,-4} append={v.app,-4} prepend={v.pre,-4} spike+verifier: refused={v.refused} silentWrong={v.silentWrong}");
        Console.WriteLine();
        Console.WriteLine("--- cases where the fix did not pass ---");
        Console.WriteLine(details.Length == 0 ? "(none)" : details.ToString());
        Console.WriteLine("--- guard problems ---");
        Console.WriteLine(guardProblems.Count == 0 ? "(none)" : string.Join("\n", guardProblems));
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "results.txt"), "see console\n");

        // spike failures listing (what had to be added)
        Console.WriteLine();
        Console.WriteLine("--- spike FAIL/EXC ids (compare with append) ---");
        Console.WriteLine(string.Join(" ", main.Where(r => Cell(r.C, r.Want, r.Out[Mode.Spike]) != "PASS").Select(r => r.C.Id + "(" + Cell(r.C, r.Want, r.Out[Mode.Spike]) + ")")));

        // variants
        foreach (var (name, raw, plinq) in new[] { ("raw parse (query optimisation off, filters/binds stay unplaced)", true, false), ("PLINQ evaluation", false, true), ("raw parse + PLINQ", true, true) })
        {
            RawParse = raw; Plinq = plinq;
            var vm = Matrix(cases, [Mode.None, Mode.Append, Mode.Prepend], false);
            Console.WriteLine();
            Console.WriteLine($"=== VARIANT: {name} ===");
            foreach (var m in new[] { Mode.None, Mode.Append, Mode.Prepend })
                Console.WriteLine($"{m,-8} PASS {vm.Count(r => Ok(Cell(r.C, r.Want, r.Out[m])))}/{vm.Count}   not-PASS: {string.Join(" ", vm.Where(r => !Ok(Cell(r.C, r.Want, r.Out[m]))).Select(r => r.C.Id + "(" + Cell(r.C, r.Want, r.Out[m]) + ")").Take(60))}");
        }
        RawParse = false; Plinq = false;

        Bypass.Run(cases);
        Console.WriteLine();
        Console.WriteLine("EncodeFix.Failures (internal rewrite exceptions): " + (EncodeFix.Failures.IsEmpty ? "none" : string.Join(" | ", EncodeFix.Failures.Distinct())));
    }

    static void SelfTest()
    {
        string[] corpus = ["", "a b/c:d", "~bébé?x=1&y=#z", "!*'()", "%", "日本語", "😀", "a+b", "-_.~", "\n", ";,/?:@&=+$#[]", new string('x', 70000)];
        int bad = 0;
        foreach (var s in corpus) if (Rfc3986.Encode(s) != Uri.EscapeDataString(s)) { bad++; Console.WriteLine($"SELFTEST: Rfc3986.Encode != Uri.EscapeDataString for [{(s.Length > 20 ? s[..20] : s)}]"); }
        bool hand = Rfc3986.Encode(Cases.VA) == Cases.EA && Rfc3986.Encode(Cases.VB) == Cases.EB && Rfc3986.Encode(Cases.VC) == Cases.EC;
        Console.WriteLine($"selftest: encoder vs Uri.EscapeDataString on {corpus.Length} strings, mismatches={bad}; encoder vs hand-written A/B/C = {(hand ? "ok" : "MISMATCH")}");
    }
}
