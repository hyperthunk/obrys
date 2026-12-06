// SPDX-License-Identifier: MPL-2.0
// The invented data, the batches the writers apply, and the state the data must be in after any number of whole batches.
using System.Globalization;
using VDS.RDF;
using VDS.RDF.Parsing;

namespace WriterBesideReaders;

/// <summary>A batch removes its triples, in order, then adds its triples, in order. Every triple of it is in the default graph.</summary>
sealed record Batch(List<Triple> Remove, List<Triple> Add);

/// <summary>
/// Invented, domain-neutral data under example.org, a pure function of a seed and a size. A concept hierarchy with two sides, assets classified under it,
/// two sets of slots that each carry a generation number, and a counter. Every batch keeps two invariants that a reader can check in one read.
/// <list type="bullet">
/// <item>Exactly G slots carry the predicate genA, all with the same generation. A batch retracts all G and then asserts all G with the next number.</item>
/// <item>B mover assets sit under one leaf of the left side or one leaf of the right side, all together. The assets under the left side and under the right
/// side are (L0, R0) or (L0 - B, R0 + B), and nothing else.</item>
/// </list>
/// </summary>
sealed class World
{
    public const string Ex = "http://example.org/wbr/";
    public const string Skos = "http://www.w3.org/2004/02/skos/core#";
    public const int G = 100;
    public const int Movers = 50;

    static readonly NodeFactory F = new();
    public static IUriNode U(string local) => F.CreateUriNode(new Uri(Ex + local));
    public static ILiteralNode Int(long n) => F.CreateLiteralNode(n.ToString(CultureInfo.InvariantCulture), new Uri(XmlSpecsHelper.XmlSchemaDataTypeInteger));

    public static readonly IUriNode RdfType = F.CreateUriNode(new Uri("http://www.w3.org/1999/02/22-rdf-syntax-ns#type"));
    public static readonly IUriNode Broader = F.CreateUriNode(new Uri(Skos + "broader"));
    public static readonly IUriNode PrefLabel = F.CreateUriNode(new Uri(Skos + "prefLabel"));
    public static readonly IUriNode InScheme = F.CreateUriNode(new Uri(Skos + "inScheme"));
    public static readonly IUriNode Concept = F.CreateUriNode(new Uri(Skos + "Concept"));
    public static readonly IUriNode GenA = U("genA"), GenB = U("genB"), ClassifiedAs = U("classifiedAs"), Side = U("side"), Value = U("value");
    public static readonly IUriNode Counter = U("counter"), Scheme = U("scheme"), AssetClass = U("Asset");
    public static readonly IUriNode VocabGraph = U("graph/vocab");

    public IUriNode Root, Left, Right, LeftLeaf, RightLeaf;
    public readonly List<Triple> Vocab = new();
    /// <summary>Every asset triple except the movers' classification, which depends on the generation.</summary>
    public readonly List<Triple> AssetsFixed = new();
    public readonly List<IUriNode> SlotsA = new(), SlotsB = new(), MoverAssets = new();
    public int L0, R0, AssetCount;

    public int TripleCount(long ka, long kb, long counter) => Expected(ka, kb, counter).Count;

    public static World Build(int targetTriples, int seed)
    {
        var w = new World();
        var rng = new Random(seed);
        w.Root = U("concept/root");
        w.Vocab.Add(new Triple(w.Root, RdfType, Concept));
        w.Vocab.Add(new Triple(w.Root, PrefLabel, F.CreateLiteralNode("root", "en")));
        var leftSide = new List<IUriNode>();
        var rightSide = new List<IUriNode>();
        w.Left = Subtree(w, "left", w.Root, leftSide);
        w.Right = Subtree(w, "right", w.Root, rightSide);
        w.LeftLeaf = leftSide[^1];
        w.RightLeaf = rightSide[^1];
        var all = leftSide.Concat(rightSide).ToList();

        int fixedOther = w.Vocab.Count + 2 * G + 1;
        w.AssetCount = Math.Max(Movers + 10, (targetTriples - fixedOther) / 10);
        var sideOf = leftSide.ToDictionary(c => c, _ => true);
        foreach (var c in rightSide) sideOf[c] = false;
        for (int i = 0; i < w.AssetCount; i++)
        {
            var a = U("asset/" + i);
            bool mover = i < Movers;
            if (mover) w.MoverAssets.Add(a);
            else
            {
                var c = all[rng.Next(all.Count)];
                w.AssetsFixed.Add(new Triple(a, ClassifiedAs, c));
                if (sideOf[c]) w.L0++; else w.R0++;
            }
            w.AssetsFixed.Add(new Triple(a, RdfType, AssetClass));
            w.AssetsFixed.Add(new Triple(a, U("label"), F.CreateLiteralNode("Asset " + i, "en")));
            w.AssetsFixed.Add(new Triple(a, U("serial"), F.CreateLiteralNode("S-" + i.ToString("D7"))));
            w.AssetsFixed.Add(new Triple(a, U("owner"), U("owner/" + (i % 500))));
            w.AssetsFixed.Add(new Triple(a, U("site"), U("site/" + (i % 2000))));
            w.AssetsFixed.Add(new Triple(a, U("status"), U("status/" + (i % 5))));
            w.AssetsFixed.Add(new Triple(a, U("since"), F.CreateLiteralNode("2026-01-" + (1 + i % 28).ToString("D2"), new Uri(XmlSpecsHelper.XmlSchemaDataTypeDate))));
            w.AssetsFixed.Add(new Triple(a, U("weight"), Int(i % 997)));
            w.AssetsFixed.Add(new Triple(a, U("partOf"), U("asset/" + (i / 7))));
        }
        w.L0 += Movers; // the movers start under the left leaf
        for (int i = 0; i < G; i++)
        {
            w.SlotsA.Add(U("slotA/" + i));
            w.SlotsB.Add(U("slotB/" + i));
        }
        return w;
    }

    /// <summary>Three children a concept, five levels below the top of a side. Each concept is typed, labelled, in the scheme, linked to its parent and to its side.</summary>
    static IUriNode Subtree(World w, string side, IUriNode root, List<IUriNode> members)
    {
        var top = U("concept/" + side);
        var sideNode = top;
        var frontier = new List<IUriNode> { top };
        void Add(IUriNode c, IUriNode parent)
        {
            w.Vocab.Add(new Triple(c, RdfType, Concept));
            w.Vocab.Add(new Triple(c, PrefLabel, F.CreateLiteralNode(c.Uri.AbsolutePath, "en")));
            w.Vocab.Add(new Triple(c, InScheme, Scheme));
            w.Vocab.Add(new Triple(c, Broader, parent));
            w.Vocab.Add(new Triple(c, Side, sideNode));
            members.Add(c);
        }
        Add(top, root);
        for (int level = 1; level <= 5; level++)
        {
            var next = new List<IUriNode>();
            foreach (var parent in frontier)
                for (int k = 0; k < 3; k++)
                {
                    var c = U("concept/" + side + "/" + level + "/" + (next.Count));
                    Add(c, parent);
                    next.Add(c);
                }
            frontier = next;
        }
        return top;
    }

    public IUriNode MoverPlace(long generation) => generation % 2 == 0 ? LeftLeaf : RightLeaf;

    /// <summary>The batch writer A applies to go from generation k - 1 to k. It retracts the slots, moves the movers, then asserts the slots.</summary>
    public Batch BatchA(long k)
    {
        var remove = SlotsA.Select(s => new Triple(s, GenA, Int(k - 1))).ToList();
        remove.AddRange(MoverAssets.Select(a => new Triple(a, ClassifiedAs, MoverPlace(k - 1))));
        var add = MoverAssets.Select(a => new Triple(a, ClassifiedAs, MoverPlace(k))).ToList();
        add.AddRange(SlotsA.Select(s => new Triple(s, GenA, Int(k))));
        return new Batch(remove, add);
    }

    /// <summary>The batch writer B applies, on slots of its own and nothing else.</summary>
    public Batch BatchB(long k) =>
        new(SlotsB.Select(s => new Triple(s, GenB, Int(k - 1))).ToList(), SlotsB.Select(s => new Triple(s, GenB, Int(k))).ToList());

    /// <summary>The state after writer A has applied ka whole batches, writer B kb, and the counter holds a value. The vocabulary is in its named graph and everything else in the default graph.</summary>
    public List<(IRefNode Graph, Triple Triple)> Expected(long ka, long kb, long counter)
    {
        var all = new List<(IRefNode, Triple)>(Vocab.Count + AssetsFixed.Count + 2 * G + Movers + 1);
        all.AddRange(Vocab.Select(t => ((IRefNode)VocabGraph, t)));
        all.AddRange(AssetsFixed.Select(t => ((IRefNode)null, t)));
        all.AddRange(MoverAssets.Select(a => ((IRefNode)null, new Triple(a, ClassifiedAs, MoverPlace(ka)))));
        all.AddRange(SlotsA.Select(s => ((IRefNode)null, new Triple(s, GenA, Int(ka)))));
        all.AddRange(SlotsB.Select(s => ((IRefNode)null, new Triple(s, GenB, Int(kb)))));
        all.Add((null, new Triple(Counter, Value, Int(counter))));
        return all;
    }

    // SPARQL text for the writers. Every value is a number or an IRI this program made, never input, so the text is built here (a spike, not product code).
    static string N(INode n) => n switch
    {
        IUriNode u => "<" + u.Uri.AbsoluteUri + ">",
        ILiteralNode l => l.Value,
        _ => throw new ArgumentException("unexpected node"),
    };

    static string Data(IEnumerable<Triple> ts) => string.Join(" ", ts.Select(t => N(t.Subject) + " " + N(t.Predicate) + " " + N(t.Object) + " ."));

    /// <summary>Four operations, in the order of the batch, so a reader that sees between two of them sees a half-applied write.</summary>
    public static string UpdateText(Batch b, int slots)
    {
        var gensOut = b.Remove.Take(slots);
        var moversOut = b.Remove.Skip(slots);
        var moversIn = b.Add.Take(b.Add.Count - slots);
        var gensIn = b.Add.Skip(b.Add.Count - slots);
        var parts = new List<string> { "DELETE DATA { " + Data(gensOut) + " }" };
        if (moversOut.Any()) parts.Add("DELETE DATA { " + Data(moversOut) + " }");
        if (moversIn.Any()) parts.Add("INSERT DATA { " + Data(moversIn) + " }");
        parts.Add("INSERT DATA { " + Data(gensIn) + " }");
        return string.Join(" ;\n", parts);
    }

    public static readonly string IncrementText =
        $"DELETE {{ <{Ex}counter> <{Ex}value> ?n }} INSERT {{ <{Ex}counter> <{Ex}value> ?m }} WHERE {{ <{Ex}counter> <{Ex}value> ?n . BIND(?n + 1 AS ?m) }}";

    public static readonly string GenQueryText = $"SELECT (COUNT(?s) AS ?n) (MIN(?g) AS ?lo) (MAX(?g) AS ?hi) WHERE {{ ?s <{Ex}genA> ?g }}";

    public static readonly string SideQueryText =
        $"SELECT ?side (COUNT(?a) AS ?n) WHERE {{ ?a <{Ex}classifiedAs> ?c . GRAPH <{Ex}graph/vocab> {{ ?c <{Ex}side> ?side }} }} GROUP BY ?side";

    public static string Canon(INode n) => n switch
    {
        IUriNode u => "<" + u.Uri.AbsoluteUri + ">",
        ILiteralNode l when !string.IsNullOrEmpty(l.Language) => "\"" + l.Value + "\"@" + l.Language,
        ILiteralNode l when l.DataType != null => "\"" + l.Value + "\"^^<" + l.DataType.AbsoluteUri + ">",
        ILiteralNode l => "\"" + l.Value + "\"",
        IBlankNode b => "_:" + b.InternalID,
        null => "null",
        _ => n.ToString(),
    };

    public static string Canon(IRefNode g, Triple t, bool withGraph) =>
        (withGraph ? (g == null ? "default" : Canon(g)) + " " : "") + Canon(t.Subject) + " " + Canon(t.Predicate) + " " + Canon(t.Object);
}
