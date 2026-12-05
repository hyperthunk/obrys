// SPDX-License-Identifier: MPL-2.0
using System.IO.Compression;
using System.Text;
using VDS.RDF;
using VDS.RDF.Parsing;

/// <summary>How the graphs of a store keep their triples.</summary>
static class Collections
{
    public static readonly string[] All = ["indexed", "scapegoat", "three", "pairs", "none"];

    public static string Describe(string mode) => mode switch
    {
        "indexed" => "TreeIndexedTripleCollection, six indexes, the default of new Graph()",
        "scapegoat" => "TreeIndexedTripleCollection, six indexes, scapegoat trees for the pair indexes",
        "three" => "TreeIndexedTripleCollection(false), subject, predicate and object indexes only",
        "pairs" => "TreeIndexedTripleCollection with the subject-predicate and predicate-object indexes only",
        "none" => "NonIndexedGraph, no index",
        _ => throw new ArgumentException(mode),
    };

    public static IGraph New(string mode, IRefNode name) => mode switch
    {
        "indexed" => new Graph(name),
        "scapegoat" => new Graph(name, new TreeIndexedTripleCollection(VDS.Common.Collections.MultiDictionaryMode.Scapegoat, true)),
        "three" => new Graph(name, new TreeIndexedTripleCollection(false)),
        "pairs" => new Graph(name, new TreeIndexedTripleCollection(false, false, false, true, false, true, VDS.Common.Collections.MultiDictionaryMode.Avl)),
        "none" => new NonIndexedGraph(name),
        _ => throw new ArgumentException(mode),
    };
}

static class Loaders
{
    public sealed record ReplayStats(long Entries, long Adds, long Removes, long DuplicateAdds, long AbsentRemoves, int CachedTerms);

    /// <summary>Replays the log into an empty store through Assert and Retract. Nodes are shared per term when intern is on.</summary>
    public static TripleStore Replay(string path, string collection, bool intern, bool applyToGraph, out ReplayStats stats, out NodeCache cache)
    {
        var store = new TripleStore();
        var graphs = new Dictionary<string, IGraph>();
        cache = new NodeCache();
        long entries = 0, adds = 0, removes = 0, dupes = 0, absent = 0, inEntry = 0;
        long open = -1;
        using var r = new StreamReader(path, new UTF8Encoding(false), false, 1 << 20);
        string line;
        while ((line = r.ReadLine()) != null)
        {
            var c = line[0];
            if (c == 'B') { open = long.Parse(line.AsSpan(6)); inEntry = 0; continue; }
            if (c == 'C')
            {
                if (long.Parse(line.AsSpan(7)) != open || open != entries) throw new InvalidDataException("entry numbers out of order near " + open);
                entries++; open = -1;
                continue;
            }
            var span = line.AsSpan();
            var pos = 2;
            var s = Terms.Next(span, ref pos); var p = Terms.Next(span, ref pos); var o = Terms.Next(span, ref pos); var g = Terms.Next(span, ref pos);
            INode sn, pn, on;
            if (intern) { sn = cache.Get(s); pn = cache.Get(p); on = cache.Get(o); }
            else { sn = Terms.Make(s); pn = Terms.Make(p); on = Terms.Make(o); }
            if (!applyToGraph) { if (c == '+') adds++; else removes++; continue; }
            var gname = new string(g);
            if (!graphs.TryGetValue(gname, out var graph))
            {
                graph = Collections.New(collection, (IRefNode)Terms.Make(g));
                graphs[gname] = graph;
                store.Add(graph);
            }
            var t = new Triple(sn, pn, on);
            if (c == '+') { adds++; if (!graph.Assert(t)) dupes++; }
            else { removes++; if (!graph.Retract(t)) absent++; }
            inEntry++;
        }
        if (open != -1) throw new InvalidDataException("the log ends inside an entry");
        stats = new(entries, adds, removes, dupes, absent, cache.Count);
        return store;
    }

    /// <summary>The library's own N-Quads parser into a TripleStore. It makes its own graphs, so the collection is the default.</summary>
    public static TripleStore NQuads(string path, bool gzip)
    {
        var store = new TripleStore();
        using Stream f = gzip ? new GZipStream(File.OpenRead(path), CompressionMode.Decompress) : File.OpenRead(path);
        using var r = new StreamReader(f, new UTF8Encoding(false), false, 1 << 20);
        new NQuadsParser().Load(store, r);
        return store;
    }

    /// <summary>The binary snapshot. One node per dictionary term, then a triple per quad.</summary>
    public static TripleStore Binary(string path, bool gzip, string collection)
    {
        using Stream f = gzip ? new GZipStream(File.OpenRead(path), CompressionMode.Decompress) : File.OpenRead(path);
        var br = new ByteReader(f);
        Span<byte> magic = stackalloc byte[8];
        foreach (ref var b in magic) b = (byte)br.Byte();
        if (!magic.SequenceEqual("OBSNAP01"u8)) throw new InvalidDataException("not a snapshot");
        var n = (int)br.Varint();
        var nodes = new INode[n];
        var datatypes = new Dictionary<string, Uri>();
        for (var i = 0; i < n; i++)
        {
            switch (br.Byte())
            {
                case 0: nodes[i] = new UriNode(new Uri(br.Str())); break;
                case 1: nodes[i] = new LiteralNode(br.Str()); break;
                case 2: { var v = br.Str(); nodes[i] = new LiteralNode(v, br.Str()); break; }
                default:
                    {
                        var v = br.Str(); var dt = br.Str();
                        if (!datatypes.TryGetValue(dt, out var u)) datatypes[dt] = u = new Uri(dt);
                        nodes[i] = new LiteralNode(v, u);
                        break;
                    }
            }
        }
        var store = new TripleStore();
        var graphs = new IGraph[n];
        var quads = br.Varint();
        for (long q = 0; q < quads; q++)
        {
            var s = nodes[br.Varint()]; var p = nodes[br.Varint()]; var o = nodes[br.Varint()]; var gi = (int)br.Varint();
            var g = graphs[gi];
            if (g == null) { g = graphs[gi] = Collections.New(collection, (IRefNode)nodes[gi]); store.Add(g); }
            g.Assert(new Triple(s, p, o));
        }
        return store;
    }

    public static Digest DigestOf(ITripleStore store)
    {
        var d = new Digest();
        foreach (var g in store.Graphs)
        {
            var name = Terms.Canon(g.Name);
            foreach (var t in g.Triples) d.Add(Terms.Canon(t.Subject), Terms.Canon(t.Predicate), Terms.Canon(t.Object), name);
        }
        return d;
    }

    public static long CountOf(ITripleStore store) => store.Graphs.Sum(g => (long)g.Triples.Count);
}
