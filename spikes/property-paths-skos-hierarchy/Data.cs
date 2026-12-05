// SPDX-License-Identifier: MPL-2.0
using System.Text;

/// <summary>One triple of the invented data, in prefixed form. G is null for the default graph.</summary>
record T(string S, string P, string O, string G);

/// <summary>The invented concepts and assets. The engine is never asked what is in the data. The oracle reads these lists.</summary>
static class Data
{
    public const string GScheme = "urn:g:scheme", GAssets = "urn:g:assets";

    public const string TrigPrefixes =
        "@prefix ex: <http://example.org/ns#> .\n@prefix skos: <http://www.w3.org/2004/02/skos/core#> .\n" +
        "@prefix rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#> .\n@prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .\n";

    public const string SparqlPrefixes =
        "PREFIX ex: <http://example.org/ns#>\nPREFIX skos: <http://www.w3.org/2004/02/skos/core#>\n" +
        "PREFIX rdf: <http://www.w3.org/1999/02/22-rdf-syntax-ns#>\nPREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>\n";

    public static readonly string[] Concepts =
        ("Technology Database Messaging RelationalDatabase GraphDatabase Postgres MySql Neo4j Kafka " +
         "Ch0 Ch1 Ch2 Ch3 Ch4 Ch5 Ch6 DiaBottom DiaLeft DiaRight DiaTop CycA CycB CycC Self Loner Sub1 " +
         "DeployedPostgres DeployedKafka Orphan").Split(' ');

    /// <summary>skos:broader edges, narrow to broad. A chain of 6 edges, a tree, a diamond, a cycle and a self-loop.</summary>
    public static readonly string[] Broader =
    [
        "Ch0>Ch1", "Ch1>Ch2", "Ch2>Ch3", "Ch3>Ch4", "Ch4>Ch5", "Ch5>Ch6",
        "Database>Technology", "Messaging>Technology", "RelationalDatabase>Database", "GraphDatabase>Database",
        "Postgres>RelationalDatabase", "MySql>RelationalDatabase", "Neo4j>GraphDatabase", "Kafka>Messaging",
        "DiaBottom>DiaLeft", "DiaBottom>DiaRight", "DiaLeft>DiaTop", "DiaRight>DiaTop",
        "CycA>CycB", "CycB>CycA", "CycC>CycA", "Self>Self",
    ];

    /// <summary>skos:narrower edges written the other way round, parent then child. Both also hold as broader edges.</summary>
    public static readonly string[] Narrower = ["Technology>Database", "DiaTop>DiaLeft"];

    /// <summary>First asset number, last asset number, type. Assets 42 to 50 have no type.</summary>
    static readonly (int From, int To, string Type)[] Typing =
    [
        (1, 1, "Technology"), (2, 3, "Database"), (4, 6, "RelationalDatabase"), (7, 8, "GraphDatabase"),
        (9, 14, "Postgres"), (15, 18, "MySql"), (19, 21, "Neo4j"), (22, 23, "Messaging"), (24, 27, "Kafka"),
        (28, 28, "DiaBottom"), (29, 29, "DiaLeft"), (30, 30, "Ch0"), (31, 31, "Ch3"), (32, 32, "Ch6"),
        (33, 33, "CycA"), (34, 34, "CycC"), (35, 35, "Self"), (36, 36, "Loner"), (37, 37, "Sub1"),
        (38, 38, "DeployedPostgres"), (39, 39, "DeployedKafka"), (40, 41, "Orphan"),
    ];

    public static string Asset(int i) => $"ex:a{i:00}";

    /// <summary>asset -> type, for the typed assets only.</summary>
    public static Dictionary<string, string> TypeOf()
    {
        var d = new Dictionary<string, string>();
        foreach (var (from, to, type) in Typing) for (int i = from; i <= to; i++) d[Asset(i)] = "ex:" + type;
        return d;
    }

    public static List<T> Triples(bool split)
    {
        var l = new List<T>();
        string gS = split ? GScheme : null, gA = split ? GAssets : null;
        void A(string s, string p, string o, string g) => l.Add(new T(s, p, o, g));
        A("ex:Scheme", "rdf:type", "skos:ConceptScheme", gS);
        foreach (var c in Concepts)
        {
            A("ex:" + c, "rdf:type", "skos:Concept", gS);
            if (c != "Orphan") A("ex:" + c, "skos:inScheme", "ex:Scheme", gS);
        }
        A("ex:Technology", "skos:topConceptOf", "ex:Scheme", gS);
        A("ex:Loner", "skos:topConceptOf", "ex:Scheme", gS);
        foreach (var e in Broader) { var p = e.Split('>'); A("ex:" + p[0], "skos:broader", "ex:" + p[1], gS); }
        foreach (var e in Narrower) { var p = e.Split('>'); A("ex:" + p[0], "skos:narrower", "ex:" + p[1], gS); }
        A("ex:DeployedKafka", "skos:broadMatch", "ex:Messaging", gS);
        A("ex:DeployedPostgres", "skos:exactMatch", "ex:Postgres", gS);
        A("ex:broaderPartitive", "rdfs:subPropertyOf", "skos:broader", gS);
        A("ex:Sub1", "ex:broaderPartitive", "ex:Technology", gS);
        var typeOf = TypeOf();
        for (int i = 1; i <= 50; i++)
        {
            A(Asset(i), "rdf:type", "ex:Asset", gA);
            if (typeOf.TryGetValue(Asset(i), out var t)) A(Asset(i), "ex:type", t, gA);
        }
        if (split) A("ex:Decoy", "skos:broader", "ex:Technology", null);
        return l;
    }

    public static HashSet<string> Nodes(IEnumerable<T> ts)
    {
        var n = new HashSet<string>();
        foreach (var t in ts) { n.Add(t.S); n.Add(t.O); }
        return n;
    }

    public static string ToTrig(List<T> ts)
    {
        var sb = new StringBuilder(TrigPrefixes);
        foreach (var t in ts.Where(t => t.G == null)) sb.Append($"{t.S} {t.P} {t.O} .\n");
        foreach (var g in ts.Where(t => t.G != null).GroupBy(t => t.G))
        {
            sb.Append($"GRAPH <{g.Key}> {{\n");
            foreach (var t in g) sb.Append($"  {t.S} {t.P} {t.O} .\n");
            sb.Append("}\n");
        }
        return sb.ToString();
    }
}
