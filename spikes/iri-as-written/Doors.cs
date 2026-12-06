// SPDX-License-Identifier: MPL-2.0
using VDS.RDF;
using VDS.RDF.Query;
using static Nodes;

/// Each door of the store on the engine as it ships, for each awkward IRI.
static class Doors
{
    /// "as written" where the store gives back the IRI as written, "URI form" where it gives System.Uri's form, otherwise the spelling itself.
    public static string Mark(string written, string got)
    {
        if (got == written) return "as written";
        if (got == Iris.UriForm(written)) return "URI form";
        return Iris.Show(got);
    }

    public static void Run()
    {
        Rep.P("\n== 1. System.Uri on each IRI");
        Rep.P("| IRI | as written | AbsoluteUri | OriginalString kept | with DangerousDisablePathAndQueryCanonicalization |");
        Rep.P("|---|---|---|---|---|");
        var dangerous = new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true };
        foreach (var (label, s) in Iris.All)
        {
            var abs = Iris.UriForm(s);
            var orig = Rep.Cell(() => new Uri(s).OriginalString == s ? "yes" : "no");
            var dang = Rep.Cell(() => Mark(s, new Uri(s, dangerous).AbsoluteUri));
            Rep.P($"| {label} | `{Iris.Show(s)}` | {(abs == s ? "as written" : "`" + Iris.Show(abs) + "`")} | {orig} | {dang} |");
        }

        Rep.P("\n== 2. Doors in, on the engine as it ships: the spelling held, read back as Obrys.Store reads it (Uri.OriginalString)");
        Rep.P("| IRI | graph API (addTriples) | Turtle load | INSERT DATA | CONSTRUCT template | N-Triples writer after graph API |");
        Rep.P("|---|---|---|---|---|---|");
        foreach (var (label, s) in Iris.All)
        {
            var api = Rep.Cell(() => { var st = new Store(); st.Add(T(s)); return Mark(s, Spelling(st.All()[0].Subject)); });
            var ttl = Rep.Cell(() => { var st = new Store(); st.LoadTurtle($"<{s}> <{Iris.P}> \"v\" ."); return Mark(s, Spelling(st.All()[0].Subject)); });
            var ins = Rep.Cell(() => { var st = new Store(); st.Update($"INSERT DATA {{ <{s}> <{Iris.P}> \"v\" }}"); return Mark(s, Spelling(st.All()[0].Subject)); });
            var con = Rep.Cell(() =>
            {
                var st = new Store(); st.Add(T(Iris.X));
                var g = (IGraph)st.Query($"CONSTRUCT {{ <{s}> <{Iris.P}> ?o }} WHERE {{ ?x <{Iris.P}> ?o }}");
                return Mark(s, Spelling(g.Triples.Single().Subject));
            });
            var nt = Rep.Cell(() =>
            {
                var st = new Store(); st.Add(T(s));
                var line = st.NTriples().Trim();
                var iri = line[1..line.IndexOf('>')];
                return Mark(s, iri);
            });
            Rep.P($"| {label} | {api} | {ttl} | {ins} | {con} | {nt} |");
        }

        Rep.P("\n== 3. Doors out and lookups, on the engine as it ships, after the graph API held the IRI as written");
        Rep.P("| IRI | SELECT, constant as written, rows | SELECT, constant in URI form, rows | SELECT binding | STR() | DELETE DATA as written, left | DELETE DATA in URI form, left |");
        Rep.P("|---|---|---|---|---|---|---|");
        foreach (var (label, s) in Iris.All)
        {
            var abs = Iris.UriForm(s);
            Store Held() { var st = new Store(); st.Add(T(s)); return st; }
            var constant = Rep.Cell(() => Rows(Held().Query($"SELECT ?o WHERE {{ <{s}> <{Iris.P}> ?o }}")).Count.ToString());
            var constantAbs = abs == s ? "same text" : Rep.Cell(() => Rows(Held().Query($"SELECT ?o WHERE {{ <{abs}> <{Iris.P}> ?o }}")).Count.ToString());
            var binding = Rep.Cell(() => Mark(s, Spelling(Rows(Held().Query($"SELECT ?s WHERE {{ ?s <{Iris.P}> ?o }}"))[0]["s"])));
            var str = Rep.Cell(() => Mark(s, Spelling(Rows(Held().Query($"SELECT (STR(?s) AS ?t) WHERE {{ ?s <{Iris.P}> ?o }}"))[0]["t"])));
            var del = Rep.Cell(() => { var st = Held(); st.Update($"DELETE DATA {{ <{s}> <{Iris.P}> \"v\" }}"); return st.All().Count.ToString(); });
            var delAbs = abs == s ? "same text" : Rep.Cell(() => { var st = Held(); st.Update($"DELETE DATA {{ <{abs}> <{Iris.P}> \"v\" }}"); return st.All().Count.ToString(); });
            Rep.P($"| {label} | {constant} | {constantAbs} | {binding} | {str} | {del} | {delAbs} |");
        }

        Rep.P("\n== 4. Equality and index lookup inside a graph, as written against the URI form, both made by the graph API");
        Rep.P("| IRI | Equals | same hash | CompareTo | triples held after asserting both | spelling held | lookup by the other spelling finds |");
        Rep.P("|---|---|---|---|---|---|---|");
        foreach (var (label, s) in Iris.All)
        {
            var abs = Iris.UriForm(s);
            if (abs == s || abs.StartsWith("refused")) { Rep.P($"| {label} | one spelling | | | | | |"); continue; }
            var a = Iri(s); var b = Iri(abs);
            var g = new Graph();
            g.Assert(new Triple(a, Iri(Iris.P), Lit("v")));
            g.Assert(new Triple(b, Iri(Iris.P), Lit("v")));
            var held = string.Join(", ", g.Triples.Select(t => Mark(s, Spelling(t.Subject))));
            var g2 = new Graph(); g2.Assert(new Triple(a, Iri(Iris.P), Lit("v")));
            var found = g2.GetTriplesWithSubject(b).Count();
            Rep.P($"| {label} | {a.Equals(b)} | {a.GetHashCode() == b.GetHashCode()} | {a.CompareTo(b)} | {g.Triples.Count} | {held} | {found} |");
        }
    }
}
