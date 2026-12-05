// SPDX-License-Identifier: MPL-2.0
using Rel = System.Collections.Generic.Dictionary<(string s, string o), int>;

/// <summary>The active graph's node set (with any constant terms of the pattern added) and its triples.</summary>
record Ctx(HashSet<string> N, List<T> Active);

/// <summary>A path form, its text and its expected relation. IsSet is true where the specification evaluates it as a set.</summary>
record Form(string Id, string Path, bool IsSet, Func<Ctx, Rel> R);

/// <summary>
/// The expected results. The closures below are written by hand from the data lists in Data.cs and checked against a
/// breadth-first walk in SelfTest. The oracle never asks the engine anything.
/// </summary>
static class Oracle
{
    // ancestors one or more steps up, by skos:broader alone (SPARQL 1.1 section 18.4, OneOrMorePath over a set of nodes)
    const string PlusText = """
        Ch0: Ch1 Ch2 Ch3 Ch4 Ch5 Ch6
        Ch1: Ch2 Ch3 Ch4 Ch5 Ch6
        Ch2: Ch3 Ch4 Ch5 Ch6
        Ch3: Ch4 Ch5 Ch6
        Ch4: Ch5 Ch6
        Ch5: Ch6
        Database: Technology
        Messaging: Technology
        RelationalDatabase: Database Technology
        GraphDatabase: Database Technology
        Postgres: RelationalDatabase Database Technology
        MySql: RelationalDatabase Database Technology
        Neo4j: GraphDatabase Database Technology
        Kafka: Messaging Technology
        DiaBottom: DiaLeft DiaRight DiaTop
        DiaLeft: DiaTop
        DiaRight: DiaTop
        CycA: CycB CycA
        CycB: CycA CycB
        CycC: CycA CycB
        Self: Self
        """;

    // what the match links add when followed with (broader|broadMatch|exactMatch)+
    const string PlusMatchExtraText = """
        DeployedPostgres: Postgres RelationalDatabase Database Technology
        DeployedKafka: Messaging Technology
        """;

    // exactly two broader steps, a multiset. The diamond reaches its top twice.
    const string TwoText = """
        Ch0: Ch2
        Ch1: Ch3
        Ch2: Ch4
        Ch3: Ch5
        Ch4: Ch6
        RelationalDatabase: Technology
        GraphDatabase: Technology
        Postgres: Database
        MySql: Database
        Neo4j: Database
        Kafka: Technology
        DiaBottom: DiaTop DiaTop
        CycA: CycA
        CycB: CycB
        CycC: CycB
        Self: Self
        """;

    static Dictionary<string, string[]> Parse(string text)
    {
        var d = new Dictionary<string, string[]>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = line.IndexOf(':');
            d[line[..i]] = line[(i + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        }
        return d;
    }

    public static readonly Dictionary<string, string[]> PlusTable = Parse(PlusText);
    public static readonly Dictionary<string, string[]> PlusMatchExtraTable = Parse(PlusMatchExtraText);
    public static readonly Dictionary<string, string[]> TwoTable = Parse(TwoText);

    // ---------------------------------------------------------------- multiset helpers
    public static void Add(Rel r, string s, string o, int n = 1) => r[(s, o)] = r.GetValueOrDefault((s, o)) + n;
    static Rel FromTable(Dictionary<string, string[]> t) { var r = new Rel(); foreach (var kv in t) foreach (var o in kv.Value) Add(r, "ex:" + kv.Key, "ex:" + o); return r; }
    static Rel Sum(params Rel[] rs) { var r = new Rel(); foreach (var x in rs) foreach (var kv in x) Add(r, kv.Key.s, kv.Key.o, kv.Value); return r; }
    static Rel AsSet(Rel x) { var r = new Rel(); foreach (var kv in x) r[kv.Key] = 1; return r; }
    static Rel Zero(IEnumerable<string> n) { var r = new Rel(); foreach (var x in n) Add(r, x, x); return r; }
    static Rel Inv(Rel x) { var r = new Rel(); foreach (var kv in x) Add(r, kv.Key.o, kv.Key.s, kv.Value); return r; }
    static Rel Direct() { var r = new Rel(); foreach (var e in Data.Broader) { var p = e.Split('>'); Add(r, "ex:" + p[0], "ex:" + p[1]); } return r; }
    static Rel NarrowInv() { var r = new Rel(); foreach (var e in Data.Narrower) { var p = e.Split('>'); Add(r, "ex:" + p[1], "ex:" + p[0]); } return r; }

    static Rel Star(Ctx c) => AsSet(Sum(FromTable(PlusTable), Zero(c.N)));

    public static readonly Form[] Forms =
    [
        new("F1", "skos:broader*", true, Star),
        new("F2", "skos:broader+", true, c => AsSet(FromTable(PlusTable))),
        new("F3", "skos:broader?", true, c => AsSet(Sum(Direct(), Zero(c.N)))),
        new("F4", "^skos:narrower", false, c => NarrowInv()),
        new("F5", "(skos:broader|^skos:narrower)*", true, Star),
        new("F6", "skos:broader/skos:broader", false, c => FromTable(TwoTable)),
        new("F7", "(skos:broader|skos:broadMatch|skos:exactMatch)*", true, c => AsSet(Sum(FromTable(PlusTable), FromTable(PlusMatchExtraTable), Zero(c.N)))),
        new("F8", "^skos:broader*", true, c => Inv(Star(c))),
        new("F9", "!(rdf:type)", false, c => { var r = new Rel(); foreach (var t in c.Active.Where(t => t.P != "rdf:type")) Add(r, t.S, t.O); return r; }),
        new("F10", "ex:type/skos:broader*", true, c =>
        {
            var r = new Rel();
            foreach (var (a, t) in Data.TypeOf())
            {
                // the type must be a triple of the active graph, and the star starts from it
                if (!c.Active.Any(x => x.S == a && x.P == "ex:type" && x.O == t)) continue;
                Add(r, a, t);
                if (PlusTable.TryGetValue(t[3..], out var anc)) foreach (var y in anc) r[(a, "ex:" + y)] = 1;
            }
            return r;
        }),
        new("F11", "(skos:broader|^skos:narrower)", false, c => Sum(Direct(), NarrowInv())),
    ];

    // ---------------------------------------------------------------- self test of the hand-written tables
    public static List<string> SelfTest()
    {
        var bad = new List<string>();
        var edges = Data.Broader.Select(e => e.Split('>')).ToLookup(p => p[0], p => p[1]);
        foreach (var c in Data.Concepts)
        {
            var seen = new HashSet<string>(); var q = new Queue<string>(edges[c]);
            foreach (var x in edges[c]) seen.Add(x);
            while (q.Count > 0) { var x = q.Dequeue(); foreach (var y in edges[x]) if (seen.Add(y)) q.Enqueue(y); }
            var want = PlusTable.TryGetValue(c, out var w) ? w : [];
            if (!seen.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(want.OrderBy(x => x, StringComparer.Ordinal)))
                bad.Add($"closure of {c}: walk [{string.Join(' ', seen.OrderBy(x => x))}] table [{string.Join(' ', want.OrderBy(x => x))}]");
            var two = edges[c].SelectMany(x => edges[x]).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            var wantTwo = (TwoTable.TryGetValue(c, out var w2) ? w2 : []).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            if (!two.SequenceEqual(wantTwo)) bad.Add($"two steps of {c}: walk [{string.Join(' ', two)}] table [{string.Join(' ', wantTwo)}]");
        }
        // the claim that F5 equals F1: each narrower edge is also a broader edge, so the union adds no pair to the set
        var d = Direct();
        foreach (var kv in NarrowInv()) if (!d.ContainsKey(kv.Key)) bad.Add("narrower edge not a broader edge: " + kv.Key);
        // match extras: follow match links, then broader+
        foreach (var kv in PlusMatchExtraTable)
        {
            var start = kv.Key == "DeployedKafka" ? "Messaging" : "Postgres";
            var want = new HashSet<string> { start }; foreach (var y in PlusTable[start]) want.Add(y);
            if (!want.SetEquals(kv.Value)) bad.Add("match closure of " + kv.Key);
        }
        return bad;
    }
}
