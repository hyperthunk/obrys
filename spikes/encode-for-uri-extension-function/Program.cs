// SPDX-License-Identifier: MPL-2.0
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Query.Expressions;
using VDS.RDF.Storage;
using VDS.RDF.Update;
using VDS.RDF.Writing.Formatting;

Run.Main(args);

static class Run
{
    static string Hdr(string t) { Console.WriteLine(); Console.WriteLine(new string('=', 6) + " " + t + " " + new string('=', Math.Max(2, 100 - t.Length))); return t; }

    static List<Case> Extras()
    {
        const string XF = "<" + Fn.XPathIri + ">";
        string EA = Cases.EA; string S(string q) => Cases.H + q;
        return
        [
            new("e01", "QName form fn:encode-for-uri with PREFIX", 'S', S("PREFIX fn: <http://www.w3.org/2005/xpath-functions#> SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(fn:encode-for-uri(?x) AS ?e) }"), [Cases.Row("e", Cases.L(EA))]),
            new("e02", "sparql-ns IRI, upper case", 'S', S("SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(<http://www.w3.org/ns/sparql#ENCODE_FOR_URI>(?x) AS ?e) }"), [Cases.Row("e", Cases.L(EA))]),
            new("e03", "sparql-ns IRI, lower case", 'S', S("SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(<http://www.w3.org/ns/sparql#encode_for_uri>(?x) AS ?e) }"), [Cases.Row("e", Cases.L(EA))]),
            new("e04", "lower-case keyword, space before (, line break, comment and string literal holding the keyword text", 'S', S("SELECT ?e WHERE { <urn:s1> s:label ?x . # ENCODE_FOR_URI(?x) in a comment\n BIND(CONCAT(\"ENCODE_FOR_URI(\", encode_for_uri\n (?x)) AS ?e) }"), [Cases.Row("e", Cases.L("ENCODE_FOR_URI(" + EA))]),
            new("e05", "CALL(<xpath IRI>, ?x): function chosen at run time", 'S', S("SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(CALL(" + XF + ", ?x) AS ?e) }"), [Cases.Row("e", Cases.L(EA))]),
            new("e06", "CALL(<extension IRI>, ?x)", 'S', S("SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(CALL(<" + Fn.Iri + ">, ?x) AS ?e) }"), [Cases.Row("e", Cases.L(EA))]),
            new("e07", "relative IRI resolved against BASE", 'S', S("BASE <http://www.w3.org/2005/xpath-functions> SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(<#encode-for-uri>(?x) AS ?e) }"), [Cases.Row("e", Cases.L(EA))]),
            new("e08", "empty prefix bound to the xpath namespace", 'S', S("PREFIX : <http://www.w3.org/2005/xpath-functions#> SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(:encode-for-uri(?x) AS ?e) }"), [Cases.Row("e", Cases.L(EA))]),
            new("e10", "CALL with a computed IRI (cannot be checked)", 'S', S("SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(CALL(IRI(CONCAT(\"http://www.w3.org/2005/xpath-functions#\", \"encode-for-uri\")), ?x) AS ?e) }"), [Cases.Row("e", Cases.L(EA))]),
            new("e09", "update, QName form in WHERE", 'U', S("PREFIX fn: <http://www.w3.org/2005/xpath-functions#> INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x . FILTER(fn:encode-for-uri(?x) = \"Los%20Angeles\") BIND(fn:encode-for-uri(?x) AS ?e) }"), [Cases.Tr("default", "urn:s3", "urn:out", Cases.L(Cases.EC))]),
        ];
    }

    public static void Main(string[] args)
    {
        var all = Cases.All();
        var ext = Extras();
        SelfTest();
        Console.WriteLine($"cases: {all.Count} (queries {all.Count(c => c.Kind != 'U')}, updates {all.Count(c => c.Kind == 'U')}), extras {ext.Count}");
        int withKw = all.Count(c => System.Text.RegularExpressions.Regex.IsMatch(c.Sparql, "ENCODE_FOR_URI|encode-for-uri", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        Console.WriteLine($"cases whose text contains a built-in call: {withKw}");

        // ============================ PHASE 1: nothing registered globally, so per-parser behaviour is visible
        Hdr("PHASE 1 (no global registration yet)");

        var baseline = new Method("baseline", Prep: H.AuthorExt, Factories: "ext");

        Hdr("Q1 baseline: extension IRI written into the text, per-parser factory, default-configured engine");
        var q1 = H.RunAll(all, baseline);
        H.Summary("baseline, per-parser factory", q1, showEighteen: true);
        Console.WriteLine("    raw outputs for the 18 (first few), to show they are real results:");
        foreach (var r in q1.Where(r => H.Refused18.Contains(r.C.Id)).Take(6)) Console.WriteLine($"      {r.C.Id}: want {string.Join(" ; ", r.Want)}  got {H.Show(r.O)}");

        Hdr("Q1 control: ORIGINAL text with the built-in, no replacement (shows the defect, guard off)");
        var c0 = H.RunAll(all, new Method("builtin", Factories: "none", UseGuard: false));
        H.Summary("original text, built-in, no guard", c0, detail: false);

        Hdr("Q4 unregistered: extension IRI in text, NO factory anywhere");
        var u1 = H.RunAll(all, new Method("unreg", Prep: H.AuthorExt, Factories: "none", UseGuard: false));
        H.Summary("unregistered, AllowUnknownFunctions=true (default), guard off", u1, detail: false);
        var u2 = H.RunAll(all, new Method("unreg-guard", Prep: H.AuthorExt, Factories: "none", UseGuard: true));
        H.Summary("unregistered, default parse, guard on", u2, detail: false);
        var u3 = H.RunAll(all, new Method("unreg-strict", Prep: H.AuthorExt, Factories: "none", AllowUnknown: false, UseGuard: false));
        H.Summary("unregistered, AllowUnknownFunctions=false", u3, detail: false);
        foreach (var id in new[] { "q01", "q02", "q03", "q13d", "u01" })
        {
            var c = all.First(c => c.Id == id);
            Console.WriteLine($"      {id} unregistered default: want {string.Join(" ; ", H.Expected(c))}  got {H.Show(H.Run(c, new Method("x", Prep: H.AuthorExt, Factories: "none", UseGuard: false)))}");
            Console.WriteLine($"      {id} unregistered strict : {H.Show(H.Run(c, new Method("x", Prep: H.AuthorExt, Factories: "none", AllowUnknown: false, UseGuard: false)))}");
        }
        {
            int silent = u1.Count(r => r.Cell == "FAIL"); int exc = u1.Count(r => r.Cell == "EXC");
            Console.WriteLine($"    unregistered default parse: wrong result with no error {silent}, exception {exc}, correct {u1.Count(r => r.Cell == "PASS")} (correct ones are cases whose expected result is unbound or empty anyway)");
        }

        Hdr("Q2a parse-time hooks, per-parser factories, ORIGINAL text with the built-in");
        var a1 = H.RunAll(all, new Method("a1", Factories: "hijack", UseGuard: false));
        H.Summary("a1: local factories [hijack(xpath IRI, sparql-ns IRI), ext] consulted after the global built-ins, guard off", a1, detail: false);
        var a1g = H.RunAll(all, new Method("a1g", Factories: "hijack", UseGuard: true));
        H.Summary("a1 with guard on", a1g, detail: false);
        Console.WriteLine("    cases of the XPath-IRI-only kind (x-cases without the keyword):");
        foreach (var id in new[] { "x01", "x02", "x03", "x07" }) { var c = all.First(c => c.Id == id); Console.WriteLine($"      {id}: {H.Cell(c, H.Expected(c), H.Run(c, new Method("a", Factories: "hijack", UseGuard: false)))}"); }

        Q2Block(all, ext, "per-parser factory only, nothing global", "ext", compact: true);

        // ============================ Q4 phase 1 bypass
        Bypass.Run(all, "PHASE 1: ext factory only per parser, nothing global");

        // ============================ PHASE 2: global registration
        Hdr("PHASE 2: SparqlExpressionFactory.AddCustomFactory(new ExtFactory()) called once");
        int before = SparqlExpressionFactory.Factories.Count();
        SparqlExpressionFactory.AddCustomFactory(new ExtFactory());
        SparqlExpressionFactory.AddCustomFactory(new ExtFactory());
        Console.WriteLine($"  global factories before {before}, after two AddCustomFactory calls of the same type {SparqlExpressionFactory.Factories.Count()} (the type is deduplicated)");
        var gbase = new Method("global-baseline", Prep: H.AuthorExt, Factories: "none");
        var g1 = H.RunAll(all, gbase); H.Summary("baseline, global factory, parsers with NO local factories", g1, showEighteen: true);
        Console.WriteLine($"  per-case identical between per-parser baseline and global baseline: {q1.Zip(g1).All(p => p.First.Cell == p.Second.Cell && Equals(string.Join("|", p.First.O.Rows ?? []), string.Join("|", p.Second.O.Rows ?? [])))} (differences are the update cases and EXISTS-in-expression cases the per-parser route cannot reach)");
        Q2Block(all, ext, "global factory, parsers have no local factories", "none", compact: false);

        Bypass.Run(all, "PHASE 2: ext factory registered globally");

        Hdr("Q2a2 downcast of SparqlExpressionFactory.Factories to List<> and Insert(0, hijack), original text, parsers with no local factories");
        var list = SparqlExpressionFactory.Factories as List<ISparqlCustomExpressionFactory>;
        Console.WriteLine($"  Factories is a List<ISparqlCustomExpressionFactory>: {list != null} (public API returns IEnumerable, this relies on the implementation)");
        if (list != null)
        {
            var hj = new HijackFactory(); list.Insert(0, hj);
            try
            {
                var a2 = H.RunAll(all, new Method("a2", Factories: "none", UseGuard: false)); H.Summary("a2: hijack first in the global list, guard off", a2, detail: false);
                var a2g = H.RunAll(all, new Method("a2g", Factories: "none", UseGuard: true)); H.Summary("a2: hijack first in the global list, guard on", a2g, detail: false);
                foreach (var id in new[] { "x01", "x02", "x03", "x07", "x08", "x09", "x10", "u29", "q01" }) { var c = all.First(c => c.Id == id); Console.WriteLine($"      {id}: {H.Cell(c, H.Expected(c), H.Run(c, new Method("a", Factories: "none", UseGuard: false)))} {c.Pos}"); }
            }
            finally { list.Remove(hj); }
            Console.WriteLine($"  hijack removed again, list size {SparqlExpressionFactory.Factories.Count()}");
        }

        Hdr("Q5 engine treatment: expression quirks, baseline text, global factory");
        ExtEncodeForUri.TransformCalls = 0; ExtEncodeForUri.VariablesCalls = 0; ExtEncodeForUri.ArgumentsCalls = 0; ExtEncodeForUri.CanParCalls = 0;
        { var cnt = H.RunAll(all, new Method("count", Prep: H.AuthorExt, Factories: "none")); Console.WriteLine($"  calls into the expression object during the 262 default runs: Transform {ExtEncodeForUri.TransformCalls}, Variables {ExtEncodeForUri.VariablesCalls}, Arguments {ExtEncodeForUri.ArgumentsCalls}, CanParallelise {ExtEncodeForUri.CanParCalls}"); }
        var tcases = new List<Case>
        {
            new("t01", "IdentityFilterOptimiser substitutes ?s by <urn:s1> inside the BIND expression (calls Transform)", 'S', Cases.H + "SELECT ?e WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(STR(?s)) AS ?e) FILTER(?s = <urn:s1>) }", [Cases.Row("e", Cases.L("urn%3As1"))]),
            new("t02", "same with an IRI-valued object variable", 'S', Cases.H + "SELECT ?s ?e WHERE { ?s s:next ?n . BIND(ENCODE_FOR_URI(STR(?n)) AS ?e) FILTER(?n = <urn:s2>) }", [Cases.Row("e", Cases.L("urn%3As2"), "s", Cases.I("urn:s1"))]),
            new("t03", "aggregate hidden inside the extension call in a projection (ENCODE_FOR_URI(SAMPLE(?x)))", 'S', Cases.H + "SELECT (ENCODE_FOR_URI(SAMPLE(?x)) AS ?g) WHERE { <urn:s1> s:label ?x }", [Cases.Row("g", Cases.L(Cases.EA))]),
        };
        foreach (var quirk in new[] { "", "novars", "noargs", "transform-throws", "transform-this", "noparallel" })
        {
            ExtEncodeForUri.Quirk = quirk;
            Console.WriteLine($"  quirk '{quirk}' t01/t02/t03: " + string.Join("  ", tcases.Select(c => c.Id + "=" + H.Cell(c, H.Expected(c), H.Run(c, gbase)))));
            var rs = H.RunAll(all, gbase); Console.WriteLine($"  quirk '{quirk}': PASS {rs.Count(r => r.Cell == "PASS")}/{rs.Count}  not PASS: {string.Join(" ", rs.Where(r => r.Cell != "PASS").Select(r => r.C.Id + "(" + r.Cell + ")").Take(40))}");
            H.Plinq = true; var rp = H.RunAll(all, gbase); H.Plinq = false;
            Console.WriteLine($"  quirk '{quirk}' + PLINQ: PASS {rp.Count(r => r.Cell == "PASS")}/{rp.Count}  not PASS: {string.Join(" ", rp.Where(r => r.Cell != "PASS").Select(r => r.C.Id + "(" + r.Cell + ")").Take(40))}");
        }
        ExtEncodeForUri.Quirk = "";
        H.Plinq = true; var pl = H.RunAll(all, gbase); H.Plinq = false; H.Summary("PLINQ evaluation on, normal expression", pl, detail: true);
        Q5Extras();

        Hdr("Q2d detail: the cases where formatter round-trip did not pass");
        foreach (var id in new[] { "q11e", "q12e", "q13e", "q13h", "x05", "k04" })
        {
            var c = all.First(c => c.Id == id);
            var o = H.Run(c, new Method("d", Factories: "none", Post: "format", UseGuard: false));
            string formatted; try { formatted = new ExtFormatter().Format(new SparqlQueryParser().ParseFromString(c.Sparql)); } catch (Exception e) { formatted = "format threw " + H.Short(e); }
            Console.WriteLine($"  {id} {H.Cell(c, H.Expected(c), o)}: {c.Pos}");
            Console.WriteLine($"    original : {c.Sparql.Replace(Cases.H, "")}");
            Console.WriteLine($"    formatted: {formatted.Replace("\r", "").Replace("\n", " ")}");
            Console.WriteLine($"    want {string.Join(" ; ", H.Expected(c)).Replace("\n", "\\n")}\n    got  {H.Show(o).Replace("\n", "\\n")}");
        }

        Hdr("Guard sanity: SERVICE, MINUS, nested sub-query, CONSTRUCT template are walked (parse only, no execution)");
        foreach (var qt in new[] {
            "SELECT ?e WHERE { SERVICE <http://example.org/sparql> { ?s ?p ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } }",
            "SELECT ?s WHERE { ?s ?p ?o MINUS { ?s ?p ?x FILTER(ENCODE_FOR_URI(?x) = \"a\") } }",
            "SELECT ?s WHERE { { SELECT ?s WHERE { { SELECT ?s WHERE { ?s ?p ?x } ORDER BY ENCODE_FOR_URI(?x) } } } }",
            "SELECT ?s WHERE { ?s ?p ?x } GROUP BY ?s HAVING (ENCODE_FOR_URI(MAX(?x)) = \"a\")",
            "SELECT ?s (SUM(STRLEN(ENCODE_FOR_URI(?x))) AS ?n) WHERE { ?s ?p ?x } GROUP BY ?s" })
            Console.WriteLine($"  {Guard.CheckQuery(new SparqlQueryParser().ParseFromString(qt)).Count} hit(s) for {qt}   first: {Guard.CheckQuery(new SparqlQueryParser().ParseFromString(qt)).FirstOrDefault()}");

        Hdr("Q6 global state: two stores, parallel evaluation, one process");
        Parallel6(all);

        Console.WriteLine();
        Console.WriteLine("DONE");
    }

    // -------------------------------------------------------------------- guard tables
    static List<string> GuardOn(Case c, Method m, Func<string, string> prep)
    {
        string text = (prep ?? m.Prep ?? (s => s))(c.Sparql);
        if (c.Kind == 'U') { var cmds = H.UP(m).ParseFromString(text); if (m.Post == "walk") new ObjectWalk().Update(cmds); return Guard.CheckUpdate(cmds); }
        var q = H.QP(m).ParseFromString(text);
        if (m.Post == "format") q = H.QP(m).ParseFromString(new ExtFormatter().Format(q));
        if (m.Post == "walk") new ObjectWalk().Query(q);
        return Guard.CheckQuery(q);
    }

    static void Q2Block(List<Case> all, List<Case> ext, string label, string fac, bool compact)
    {
        Hdr("Q2 methods b/d/e from ORIGINAL text (built-in calls), " + label + ", default engine, guard on");
        Func<string, string> e = t => TokenSubst.Apply(t, out _);
        var mb = H.RunAll(all, new Method("b", Factories: fac, Post: "walk")); H.Summary("b: walk parsed object, public API only", mb, compact: compact);
        var mbr = H.RunAll(all, new Method("b-raw", Factories: fac, Post: "walk", Raw: true)); H.Summary("b with QueryOptimisation=false parse", mbr, detail: false, compact: true);
        var mbg = H.RunAll(all, new Method("b", Factories: fac, Post: "walk", UseGuard: false)); H.Summary("b, guard off (what a caller who trusts the walk would get)", mbg, detail: false, compact: true);
        var md = H.RunAll(all, new Method("d", Factories: fac, Post: "format")); H.Summary("d: SparqlFormatter subclass then re-parse (queries only, updates N/A)", md, compact: compact);
        var mdg = H.RunAll(all, new Method("d", Factories: fac, Post: "format", UseGuard: false)); H.Summary("d, guard off", mdg, detail: false, compact: true);
        var me = H.RunAll(all, new Method("e", Factories: fac, Prep: e)); H.Summary("e: engine tokeniser locates spans, text cut there", me, showEighteen: true, compact: compact);
        var meg = H.RunAll(all, new Method("e", Factories: fac, Prep: e, UseGuard: false)); H.Summary("e, guard off", meg, detail: false, compact: true);
        if (!compact)
        {
            Console.WriteLine("    b: unreachable positions found by the walk, per case (first 45):");
            foreach (var r in mb.Where(r => r.O.Unreach is { Count: > 0 }).Take(45)) Console.WriteLine($"      {r.C.Id,-8}{string.Join(", ", r.O.Unreach.Distinct())}");
        }
        Console.WriteLine("  extras (9 cases not in the 262), " + label + ":");
        foreach (var (name, m) in new[] { ("e", new Method("e", Factories: fac, Prep: t => TokenSubst.Apply(t, out _, true), Extended: true)), ("e, guard off", new Method("e", Factories: fac, Prep: t => TokenSubst.Apply(t, out _, true), UseGuard: false, Extended: true)), ("d", new Method("d", Factories: fac, Post: "format", Extended: true)), ("b", new Method("b", Factories: fac, Post: "walk", Extended: true)), ("no replacement, guard on", new Method("n", Factories: fac, Extended: true)) })
        {
            Console.WriteLine($"    method {name}:");
            foreach (var c in ext) { var o = H.Run(c, m); var cell = H.Cell(c, H.Expected(c), o); Console.WriteLine($"      {c.Id} {cell,-6}{c.Pos}{(o.Rows == null ? "  " + o.Error : cell == "PASS" ? "" : "  got " + H.Show(o))}{(o.Refused ? "  hits: " + string.Join(" | ", o.Hits.Take(2)) : "")}"); }
        }
        Console.WriteLine("  guard over the 262, " + label + ":");
        GuardTable(all, "original text, no local factory (before replacement)", new Method("g0", Factories: "none"), null);
        GuardTable(all, "after replacement e", new Method("g3", Factories: fac, Prep: e), null);
        GuardTable(all, "after replacement b (walk, then guard)", new Method("g4", Factories: fac, Post: "walk"), null);
        GuardTable(all, "after replacement d", new Method("g5", Factories: fac, Post: "format"), null);
        GuardTable(all, "baseline text (extension IRI written by the author)", new Method("g1", Factories: fac, Prep: H.AuthorExt), null);
    }

    static void GuardTable(List<Case> cases, string label, Method m, Func<string, string> prep)
    {
        int zero = 0, some = 0, exc = 0, calls = 0; var zeros = new List<string>(); var examples = new List<string>();
        var kinds = new Dictionary<string, int>();
        foreach (var c in cases)
        {
            try
            {
                var h = GuardOn(c, m, prep);
                if (h.Count == 0) { zero++; zeros.Add(c.Id); } else { some++; if (examples.Count < 3) examples.Add(c.Id + ": " + h[0]); }
                foreach (var x in h.Select(x => x.Split(" at ")[0].Split(" <")[0]).Distinct()) kinds[x] = kinds.GetValueOrDefault(x) + 1;
                if (h.Any(x => x.StartsWith(Guard.Call))) calls++;
            }
            catch (Exception e) { exc++; examples.Add(c.Id + " threw " + H.Short(e)); }
        }
        Console.WriteLine($"  {label}: cases with hits {some}, with none {zero}, exceptions {exc}; hit kinds {string.Join(", ", kinds.Select(k => k.Key + "=" + k.Value))}");
        if (zero > 0 && zero < 60) Console.WriteLine($"     no-hit ids: {string.Join(" ", zeros)}");
        foreach (var e in examples.Take(2)) Console.WriteLine($"     e.g. {e}");
    }

    // -------------------------------------------------------------------- Q5 extras: serialisation, copy, CALL, visitor
    static void Q5Extras()
    {
        Console.WriteLine("  serialisation and copy of a parsed query that holds the extension function:");
        var q = new SparqlQueryParser().ParseFromString(H.AuthorExt(Cases.H + "SELECT ?s (<" + Fn.Iri + ">(?x) AS ?e) WHERE { ?s s:label ?x FILTER(<" + Fn.Iri + ">(?x) != \"\") } ORDER BY <" + Fn.Iri + ">(?x)"));
        Console.WriteLine("    query.ToString(): " + q.ToString().Replace("\n", " ").Replace("\r", ""));
        string fmt = new SparqlFormatter().Format(q);
        Console.WriteLine("    SparqlFormatter.Format: " + fmt.Replace("\n", " ").Replace("\r", ""));
        var again = new SparqlQueryParser().ParseFromString(fmt);
        Console.WriteLine($"    re-parsed formatted text: guard hits {Guard.CheckQuery(again).Count} (0 = parsed back to ExtEncodeForUri via the registered factory)");
        var cp = q.Copy();
        var (st, ds) = H.NewStore();
        var res = (SparqlResultSet)new LeviathanQueryProcessor(ds).ProcessQuery(cp);
        Console.WriteLine($"    q.Copy() runs: {res.Count} rows");
        Console.WriteLine("  visitor view of the node: Accept(visitor) reports an UnknownFunction node with the IRI (checked by calling VisitUnknownFunction through a probe visitor, see ProbeVisitor in Q5)");
        Console.WriteLine("    " + new ExtEncodeForUri(new VDS.RDF.Query.Expressions.Primary.VariableTerm("x")).Accept<string>(ProbeVisitor.New()));
    }

    // -------------------------------------------------------------------- Q6
    static void Parallel6(List<Case> all)
    {
        var baseline = new Method("par", Prep: H.AuthorExt, Factories: "none");
        var cs = all.Where(c => c.Kind != 'U' && c.Kind != 'D').Take(120).ToList();
        var serial = cs.Select(c => H.Cell(c, H.Expected(c), H.Run(c, baseline))).ToList();
        var bad = 0; int total = 0;
        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 8 }, w =>
        {
            for (int rep = 0; rep < 3; rep++)
                for (int i = 0; i < cs.Count; i++)
                {
                    var cell = H.Cell(cs[i], H.Expected(cs[i]), H.Run(cs[i], baseline));
                    Interlocked.Increment(ref total); if (cell != serial[i]) Interlocked.Increment(ref bad);
                }
        });
        Console.WriteLine($"  8-way parallel, each run builds its own store: {total} runs, {bad} differ from the serial result (serial PASS {serial.Count(x => x == "PASS")}/{serial.Count})");
        // two stores with different data in one process, same global registration
        var s1 = new TripleStore(); var s2 = new TripleStore();
        new LeviathanUpdateProcessor(new InMemoryDataset(s1, false)).ProcessCommandSet(new SparqlUpdateParser().ParseFromString("INSERT DATA { <urn:a> <urn:p> \"one two\" }"));
        new LeviathanUpdateProcessor(new InMemoryDataset(s2, false)).ProcessCommandSet(new SparqlUpdateParser().ParseFromString("INSERT DATA { <urn:a> <urn:p> \"x/y\" }"));
        string qq = "SELECT ?e WHERE { <urn:a> <urn:p> ?v . BIND(<" + Fn.Iri + ">(?v) AS ?e) }";
        var r1 = (SparqlResultSet)new LeviathanQueryProcessor(new InMemoryDataset(s1, false)).ProcessQuery(new SparqlQueryParser().ParseFromString(qq));
        var r2 = (SparqlResultSet)new LeviathanQueryProcessor(new InMemoryDataset(s2, false)).ProcessQuery(new SparqlQueryParser().ParseFromString(qq));
        Console.WriteLine($"  two stores, same process, same registration: store1 -> {H.Fmt(r1.First()["e"])}  store2 -> {H.Fmt(r2.First()["e"])}");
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
