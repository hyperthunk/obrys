// SPDX-License-Identifier: MPL-2.0
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Update;

/// <summary>How a query is parsed and run. ParseOpt is the parser's QueryOptimisation, AlgOpt is the processor's AlgebraOptimisation.</summary>
record Mode(string Name, bool ParseOpt, bool AlgOpt);

sealed class Outcome
{
    public string Err;
    public List<string> Rows;
    public bool? Ask;
    public List<string> Upd;
    public string Printed;
    public string Key(bool ordered) =>
        Err != null ? "ERR " + Err :
        Ask != null ? "ASK " + (Ask.Value ? "true" : "false") :
        Upd != null ? "UPD " + string.Join(" | ", Upd.OrderBy(x => x, StringComparer.Ordinal)) :
        "ROWS " + string.Join(" | ", ordered ? Rows : Rows.OrderBy(x => x, StringComparer.Ordinal));
}

static class Engine
{
    public const int TimeoutMs = 4000;
    public static readonly Mode[] Modes =
    [
        new("default", true, true),
        new("no-query-opt", false, true),
        new("no-algebra-opt", true, false),
        new("both-off", false, false),
    ];

    static readonly Dictionary<string, string> TrigCache = new();
    public static string Trig(string ds)
    {
        lock (TrigCache)
        {
            if (!TrigCache.TryGetValue(ds, out var t)) TrigCache[ds] = t = Data.ToTrig(Data.Triples(ds != "FLAT"));
            return t;
        }
    }

    public static (TripleStore store, InMemoryDataset ds) NewDs(string name)
    {
        if (name.StartsWith("TRIG:")) return NewDsFrom(name[5..]);
        var store = new TripleStore();
        new TriGParser().Load(store, new StringReader(Trig(name)));
        return (store, new InMemoryDataset(store, name == "SPLITU"));
    }

    public static (TripleStore store, InMemoryDataset ds) NewDsFrom(string trig, bool union = false)
    {
        var store = new TripleStore();
        new TriGParser().Load(store, new StringReader(Data.TrigPrefixes + trig));
        return (store, new InMemoryDataset(store, union));
    }

    // ---------------------------------------------------------------- formatting of terms
    static readonly (string ns, string p)[] Ns =
    [
        ("http://example.org/ns#", "ex:"), ("http://www.w3.org/2004/02/skos/core#", "skos:"),
        ("http://www.w3.org/1999/02/22-rdf-syntax-ns#", "rdf:"), ("http://www.w3.org/2000/01/rdf-schema#", "rdfs:"),
    ];
    const string XSD = "http://www.w3.org/2001/XMLSchema#";

    public static string Fmt(INode n)
    {
        switch (n)
        {
            case null: return "UNBOUND";
            case IUriNode u:
                var s = u.Uri.OriginalString;
                foreach (var (ns, p) in Ns) if (s.StartsWith(ns, StringComparison.Ordinal)) return p + s[ns.Length..];
                return "<" + s + ">";
            case ILiteralNode l when !string.IsNullOrEmpty(l.Language): return "\"" + l.Value + "\"@" + l.Language;
            case ILiteralNode l when l.DataType == null || l.DataType.AbsoluteUri == XSD + "string": return "\"" + l.Value + "\"";
            case ILiteralNode l when l.DataType.AbsoluteUri is XSD + "integer" or XSD + "boolean": return l.Value;
            case ILiteralNode l: return "\"" + l.Value + "\"^^<" + l.DataType.OriginalString + ">";
            case IBlankNode b: return "_:" + b.InternalID;
            default: return n.ToString();
        }
    }

    public static string Row(params (string k, string v)[] kv) =>
        string.Join(";", kv.OrderBy(x => x.k, StringComparer.Ordinal).Select(x => x.k + "=" + x.v));

    // ---------------------------------------------------------------- running
    static (T value, string err) Guarded<T>(Func<T> f, int ms)
    {
        T res = default; string err = null;
        var th = new Thread(() =>
        {
            try { res = f(); }
            catch (Exception e) { err = (e is AggregateException a && a.InnerException != null ? a.InnerException : e).GetType().Name + ": " + First(e.Message); }
        }, 64 * 1024 * 1024) { IsBackground = true };
        th.Start();
        if (!th.Join(ms)) return (default, "TIMEOUT after " + ms + " ms");
        return (res, err);
    }

    /// <summary>Shows that a case which does not return is reported as a timeout and the run goes on.</summary>
    public static string TimeoutSelfTest()
    {
        var (_, err) = Guarded<int>(() => { Thread.Sleep(10000); return 0; }, 300);
        return err;
    }

    static string First(string m) { m = m.Replace('\n', ' ').Replace('\r', ' '); return m.Length > 160 ? m[..160] : m; }

    public static Outcome Exec(char kind, string sparql, string dsName, Mode m, int timeoutMs = TimeoutMs, bool raw = false)
    {
        var o = new Outcome();
        var (v, err) = Guarded(() => ExecInner(kind, sparql, dsName, m, timeoutMs, raw), timeoutMs + 500);
        if (err != null) { o.Err = err; return o; }
        return v;
    }

    static Outcome ExecInner(char kind, string sparql, string dsName, Mode m, int timeoutMs, bool raw)
    {
        var o = new Outcome();
        var (store, ds) = NewDs(dsName);
        string text = raw ? sparql : Data.SparqlPrefixes + sparql;
        if (kind == 'U')
        {
            var cs = new SparqlUpdateParser { QueryOptimisation = m.ParseOpt }.ParseFromString(text);
            o.Printed = cs.ToString();
            new LeviathanUpdateProcessor(ds, opts => opts.AlgebraOptimisation = m.AlgOpt).ProcessCommandSet(cs);
            ds.Flush();
            o.Upd = new List<string>();
            foreach (var g in store.Graphs)
                foreach (var t in g.Triples)
                    if (t.Predicate is IUriNode p && p.Uri.AbsoluteUri == "http://example.org/ns#out")
                        o.Upd.Add(Fmt(t.Subject) + ">" + Fmt(t.Object));
            return o;
        }
        var q = new SparqlQueryParser { QueryOptimisation = m.ParseOpt }.ParseFromString(text);
        q.Timeout = timeoutMs;
        o.Printed = q.ToString();
        var res = new LeviathanQueryProcessor(ds, opts => opts.AlgebraOptimisation = m.AlgOpt).ProcessQuery(q);
        if (res is not SparqlResultSet rs) throw new InvalidOperationException("not a result set");
        if (rs.ResultsType == SparqlResultsType.Boolean) { o.Ask = rs.Result; return o; }
        o.Rows = new List<string>();
        var vars = rs.Variables.OrderBy(x => x, StringComparer.Ordinal).ToList();
        foreach (var r in rs.Results)
        {
            var parts = new List<(string, string)>();
            foreach (var var in vars) if (r.HasBoundValue(var)) parts.Add((var, Fmt(r[var])));
            o.Rows.Add(Row(parts.ToArray()));
        }
        return o;
    }
}
