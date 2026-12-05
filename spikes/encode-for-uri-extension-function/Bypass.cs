// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Query.Expressions;
using VDS.RDF.Storage;
using VDS.RDF.Update;

/// <summary>Records which visitor method the expression's Accept(visitor) calls.</summary>
public class ProbeVisitor : DispatchProxy
{
    public static ISparqlExpressionVisitor<string> New() => Create<ISparqlExpressionVisitor<string>, ProbeVisitor>();
    protected override object Invoke(MethodInfo targetMethod, object[] args) => targetMethod.Name + (args.Length > 0 && args[0] is ISparqlExpression e ? " functor=" + e.Functor : "");
}

/// <summary>
/// Which paths run the extension function correctly. Input text is the extension IRI written in the text (the baseline), so a path only needs the factory at PARSE time.
/// "text" paths let the engine parse, so only a global registration helps. Cell = PASS, FAIL (wrong result, no error), EXC, REFUS (guard).
/// The same internal-parse paths are also given the ORIGINAL text with the built-in, to show what a forgotten replacement does.
/// </summary>
static class Bypass
{
    static SparqlQuery P(string t) => new SparqlQueryParser { ExpressionFactories = [new ExtFactory()] }.ParseFromString(t);
    static SparqlQuery PRaw(string t) => new SparqlQueryParser { QueryOptimisation = false, ExpressionFactories = [new ExtFactory()] }.ParseFromString(t);
    static SparqlUpdateCommandSet PU(string t) => new SparqlUpdateParser { ExpressionFactories = [new ExtFactory()] }.ParseFromString(t);

    static Outcome Q(Case c, bool original, Func<TripleStore, InMemoryDataset, string, object> exec)
    {
        try { var (st, ds) = H.NewStore(); string t = original ? c.Sparql : H.AuthorExt(c.Sparql); var o = exec(st, ds, t); return new Outcome(H.Norm(H.Canon(o), c), null); }
        catch (Exception e) { return new Outcome(null, H.Short(e)); }
    }
    static Outcome U(Case c, bool original, Action<TripleStore, InMemoryDataset, string> exec)
    {
        try { var (st, ds) = H.NewStore(); string t = original ? c.Sparql : H.AuthorExt(c.Sparql); exec(st, ds, t); ds.Flush(); return new Outcome(H.Norm(H.Dump(st), c), null); }
        catch (Exception e) { return new Outcome(null, H.Short(e)); }
    }

    public static void Run(List<Case> cases, string label)
    {
        Console.WriteLine(); Console.WriteLine("====== Q4 BYPASS PATHS, " + label + " ======");
        Case G(string id) => cases.First(c => c.Id == id);
        var qs = new[] { "q01", "q02", "q11a", "q12a", "q13e", "q13a", "q13d", "q14b" }.Select(G).ToArray();
        var us = new[] { "u01", "u19", "u25", "u23", "u24" }.Select(G).ToArray();

        void Row(string name, Case[] set, Func<Case, Outcome> run)
        {
            var cells = set.Select(c => { var sw = Console.Out; if (name.StartsWith("P5")) Console.SetOut(TextWriter.Null); Outcome o; try { o = run(c); } finally { Console.SetOut(sw); } var cell = H.Cell(c, H.Expected(c), o); return c.Id + "=" + cell + (cell == "EXC" ? "(" + Trim(o.Error) + ")" : cell == "FAIL" && o.Rows != null && o.Rows.Count > 0 ? "" : ""); });
            Console.WriteLine($"  {name,-68} {string.Join("  ", cells)}");
        }
        Console.WriteLine("queries, input text has the extension IRI. q13a/q13d/q14b are GROUP BY / HAVING / ORDER BY positions.");
        Row("P1  parse with local factory, default LeviathanQueryProcessor", qs, c => Q(c, false, (st, ds, t) => new LeviathanQueryProcessor(ds).ProcessQuery(P(t))));
        Row("P2  options.AlgebraOptimisation = false", qs, c => Q(c, false, (st, ds, t) => new LeviathanQueryProcessor(ds, o => o.AlgebraOptimisation = false).ProcessQuery(P(t))));
        Row("P3  options.AlgebraOptimisers = null", qs, c => Q(c, false, (st, ds, t) => new LeviathanQueryProcessor(ds, o => o.AlgebraOptimisers = null).ProcessQuery(P(t))));
        Row("P4  parse with QueryOptimisation = false (raw)", qs, c => Q(c, false, (st, ds, t) => new LeviathanQueryProcessor(ds).ProcessQuery(PRaw(t))));
        Row("P5  ExplainQueryProcessor", qs, c => Q(c, false, (st, ds, t) => new ExplainQueryProcessor(ds).ProcessQuery(P(t))));
        Row("P6  PLINQ evaluation", qs, c => Q(c, false, (st, ds, t) => new LeviathanQueryProcessor(ds, o => o.UsePLinqEvaluation = true).ProcessQuery(P(t))));
        Row("P7  ProcessQuery(rdfHandler, resultsHandler, q)", qs, c => Q(c, false, (st, ds, t) =>
        {
            var q = P(t); var rs = new SparqlResultSet(); var g = new Graph();
            new LeviathanQueryProcessor(ds).ProcessQuery(new VDS.RDF.Parsing.Handlers.GraphHandler(g), new VDS.RDF.Parsing.Handlers.ResultSetHandler(rs), q);
            return rs;
        }));
        Row("P8  ProcessQueryAsync", qs, c => Q(c, false, (st, ds, t) => new LeviathanQueryProcessor(ds).ProcessQueryAsync(P(t)).GetAwaiter().GetResult()));
        Row("P9  SparqlQuery.Copy() then run", qs, c => Q(c, false, (st, ds, t) => new LeviathanQueryProcessor(ds).ProcessQuery(P(t).Copy())));
        Row("P10 query -> ToString() -> parse with local factory -> run", qs, c => Q(c, false, (st, ds, t) => new LeviathanQueryProcessor(ds).ProcessQuery(P(P(t).ToString()))));
        Row("P11 one parsed query, same processor run twice (second shown)", qs, c => Q(c, false, (st, ds, t) => { var p = new LeviathanQueryProcessor(ds); var q = P(t); p.ProcessQuery(q); return p.ProcessQuery(q); }));
        Row("T1  InMemoryManager(ds).Query(text)   (engine parses, global only)", qs, c => Q(c, false, (st, ds, t) => new InMemoryManager(ds).Query(t)));
        Row("T3  SparqlQueryParser with no local factory, then run", qs, c => Q(c, false, (st, ds, t) => new LeviathanQueryProcessor(ds).ProcessQuery(new SparqlQueryParser().ParseFromString(t))));
        Row("T1o InMemoryManager(ds).Query(ORIGINAL text, no replacement step)", qs, c => Q(c, true, (st, ds, t) => new InMemoryManager(ds).Query(t)));
        {
            var g = new Graph(); g.Assert(new Triple(g.CreateUriNode(new Uri("urn:s1")), g.CreateUriNode(new Uri("urn:seed:label")), g.CreateLiteralNode("a b/c:d")));
            string qtext = "SELECT ?e WHERE { <urn:s1> <urn:seed:label> ?x . BIND(<" + Fn.Iri + ">(?x) AS ?e) }";
            string r;
            try { var res = (SparqlResultSet)g.ExecuteQuery(qtext); r = Cell(res.First().HasBoundValue("e") ? res.First()["e"] : null); } catch (Exception e) { r = "EXC(" + Trim(H.Short(e)) + ")"; }
            string o2;
            try { var res = (SparqlResultSet)g.ExecuteQuery(qtext.Replace("<" + Fn.Iri + ">", "ENCODE_FOR_URI")); o2 = Cell(res.First().HasBoundValue("e") ? res.First()["e"] : null); } catch (Exception e) { o2 = "EXC(" + Trim(H.Short(e)) + ")"; }
            Console.WriteLine($"  {"T4  IGraph.ExecuteQuery(text), BIND case (engine parses, global only)",-68} extension IRI -> {r}   built-in original -> {o2}");
        }

        Console.WriteLine("updates, input text has the extension IRI. u23/u24 are GROUP BY+HAVING / ORDER BY positions inside an update sub-query.");
        Row("U1  parse with local factory, default LeviathanUpdateProcessor", us, c => U(c, false, (st, ds, t) => new LeviathanUpdateProcessor(ds).ProcessCommandSet(PU(t))));
        Row("U2  options.AlgebraOptimisation = false", us, c => U(c, false, (st, ds, t) => new LeviathanUpdateProcessor(ds, o => o.AlgebraOptimisation = false).ProcessCommandSet(PU(t))));
        Row("U3  ProcessCommand per command", us, c => U(c, false, (st, ds, t) => { var p = new LeviathanUpdateProcessor(ds); var cmds = PU(t); for (int i = 0; i < cmds.CommandCount; i++) p.ProcessCommand(cmds[i]); }));
        Row("U4  PLINQ evaluation", us, c => U(c, false, (st, ds, t) => new LeviathanUpdateProcessor(ds, o => o.UsePLinqEvaluation = true).ProcessCommandSet(PU(t))));
        Row("U5  TripleStore.ExecuteUpdate(parsed set)", us, c => U(c, false, (st, ds, t) => st.ExecuteUpdate(PU(t))));
        Row("V1  TripleStore.ExecuteUpdate(text)      (engine parses, global only)", us, c => U(c, false, (st, ds, t) => st.ExecuteUpdate(t)));
        Row("V2  InMemoryManager(ds).Update(text)     (engine parses, global only)", us, c => U(c, false, (st, ds, t) => new InMemoryManager(ds).Update(t)));
        Row("V3  SparqlUpdateParser with no local factory, then run", us, c => U(c, false, (st, ds, t) => new LeviathanUpdateProcessor(ds).ProcessCommandSet(new SparqlUpdateParser().ParseFromString(t))));
        Row("V1o TripleStore.ExecuteUpdate(ORIGINAL text, no replacement step)", us, c => U(c, true, (st, ds, t) => st.ExecuteUpdate(t)));
        Row("V2o InMemoryManager(ds).Update(ORIGINAL text)", us, c => U(c, true, (st, ds, t) => new InMemoryManager(ds).Update(t)));
    }

    static string Cell(INode n) => n is ILiteralNode l && l.Value == Cases.EA && string.IsNullOrEmpty(l.Language) ? "PASS" : n == null ? "FAIL(unbound)" : "FAIL(" + H.Fmt(n) + ")";
    static string Trim(string s) => s.Length > 70 ? s[..70] + "..." : s;
}
