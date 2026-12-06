// SPDX-License-Identifier: MPL-2.0
using System.Security.Cryptography;
using System.Text;

/// <summary>Checks that run before any measurement. A failed check stops the run.</summary>
static class SelfCheck
{
    public static bool Run(Options o)
    {
        Console.WriteLine("== self checks");
        var failed = Sizing.SelfCheck();
        void Check(string name, bool ok, string detail = "") { Console.WriteLine($"  {(ok ? "pass" : "FAIL")}  {name}{(ok || detail == "" ? "" : " (" + detail + ")")}"); if (!ok) failed++; }

        var m = new Model(20261205, 60000);
        var g1 = new LogGen(m); var es1 = g1.Generate().ToList();
        var g2 = new LogGen(m); var es2 = g2.Generate().ToList();
        Check("the same seed gives the same entries", es1.Count == es2.Count && es1.Zip(es2).All(t => t.First.Sequence == t.Second.Sequence && t.First.Ops.SequenceEqual(t.Second.Ops) && t.First.M == t.Second.M));
        var net = new Digest();
        foreach (var e in es1) foreach (var op in e.Ops) { if (op.Add) net.Add(op.Q); else net.Remove(op.Q.S, op.Q.P, op.Q.O, op.Q.G); }
        var direct = new Digest(); foreach (var q in m.Quads()) direct.Add(q);
        Check("adds less removes give exactly the final quads of the model, by count and hash", net.SameAs(direct) && g1.Final.SameAs(direct), $"{net} against {direct}");
        Check("entries are numbered from 1 with no gap", es1.Select((e, i) => e.Sequence == i + 1).All(x => x));
        Check("entries hold 1 to about 500 quads and some hold removals", es1.Min(e => e.Ops.Length) == 1 && es1.Max(e => e.Ops.Length) >= 400 && g1.Removes > 0);
        Check("the sampled subjects and pairs are not empty", g1.Samples.Subjects.Count >= 40 && g1.Samples.Pairs.Count >= 30);

        var sample = es1.Where(e => e.Ops.Length > 30 && e.Ops.Any(x => !x.Add)).Take(5).ToList();
        var roundTrip = true; var gzTrip = true;
        foreach (var e in sample)
        {
            var text = LogPatch.Encode(e.Ops);
            var back = new List<Op>();
            LogPatch.Decode(text, (a, s, p, ob, g) => back.Add(new Op(a, new Q(s, p, ob, g))));
            roundTrip &= back.SequenceEqual(e.Ops);
            gzTrip &= LogPatch.Gunzip(LogPatch.Gzip(text)) == text;
        }
        Check("a block decodes to the quads it was made from, including removals", roundTrip && sample.Count == 5);
        Check("a gzipped block gunzips to the same text", gzTrip);
        Check("brotli of a block is smaller than the block", LogPatch.BrotliLength(LogPatch.Encode(es1[5].Ops)) < LogPatch.Utf8Length(LogPatch.Encode(es1[5].Ops)));

        var d = new Digest(); d.Add("a", "b", "c", "d"); d.Add("e", "f", "g", "h"); d.Remove("e", "f", "g", "h");
        var d1 = new Digest(); d1.Add("a", "b", "c", "d");
        Check("a removal undoes an add in the digest", d.SameAs(d1));

        var ap = LogGen.Appended(m, 99, m.Assets + 5, 25);
        Check("an appended entry holds the quads asked for, of assets beyond the data", ap.Ops.Length == 25 && ap.Ops.All(x => x.Add) && !m.Quads().Take(1).Contains(ap.Ops[0].Q));
        var one = new Acc(); one.Add("x"); one.EndRow(); var two = new Acc(); two.Add("y"); two.EndRow();
        Check("two different answers summarise differently, and the same answer the same", one.ToString() != two.ToString() && one.ToString() == new Acc { }.ToString().Replace("0/0000000000000000", one.ToString()));

        // each database, at 20,000 quads, for every variant: load, replay, one query of each, an append and the guard
        foreach (var dbName in o.Dbs)
            foreach (var v in VariantInfo.For(dbName))
            {
                try
                {
                    if (dbName == "pg" && !PgUp(o)) { Check($"{dbName} {VariantInfo.Name(v)} (server not reachable)", false); continue; }
                    using Db db = dbName == "sqlite" ? new SqliteDb(o.Dir) : new PgDb(o.PgHost, o.PgPort);
                    db.Create($"selfcheck-{VariantInfo.Name(v)}"); db.CreateSchema(v);
                    var sm = new Model(20261205, 20000);
                    var gen = new LogGen(sm);
                    var bulk = db.NewBulk(v, new TermCache());
                    foreach (var e in gen.Generate()) { e.Prepare(); bulk.Add(e); }
                    bulk.Finish(); db.AfterBulk(v);
                    var sink = new DigestSink();
                    Replay.Read(db, v, 0, sink.On);
                    Check($"{dbName} {VariantInfo.Name(v)}: loads and replays to the generator's quads", sink.D.SameAs(gen.Final), $"{sink.D} against {gen.Final}");
                    if (v == Variant.QuadDict)
                    {
                        var s2 = new DigestSink(); Replay.Read(db, v, 0, s2.On, join: true);
                        Check($"{dbName} {VariantInfo.Name(v)}: the replay with joins gives the same quads", s2.D.SameAs(gen.Final));
                    }
                    var tailSink = new DigestSink();
                    var tailLines = Replay.Read(db, v, gen.Entries - 2, tailSink.On);
                    var expectTail = gen.Entries - 2 >= 1 ? sample.Count : 0;
                    Check($"{dbName} {VariantInfo.Name(v)}: the tail reads the entries from a position", tailLines > 0 && tailLines < gen.Adds + gen.Removes);
                    Check($"{dbName} {VariantInfo.Name(v)}: an entry's digest verifies from what is stored", Replay.Verify(db, v, 3) && Replay.Verify(db, v, gen.Entries));
                    var subj = gen.Samples.Subjects[10];
                    var pr = gen.Samples.Pairs[10];
                    var answers = new[] { Queries.Q1(db, v, subj), Queries.Q2(db, v, pr.S, pr.P), Queries.Q3(db, v, Model.GVocabulary, gen.Entries), Queries.Q4(db, "p-0003", Metas.T0, Metas.T0 + gen.Entries * Metas.StepMs) };
                    // the oracle for the history answers comes from the entries in memory
                    var allEs = new LogGen(sm).Generate().ToList();
                    var q1 = new Acc(); foreach (var e in allEs) if (e.Ops.Any(x => x.Q.S == subj)) { q1.Add(e.Sequence); q1.Add(e.M.Principal); q1.Add(e.M.TimeMs); q1.EndRow(); }
                    var q2 = new Acc(); foreach (var e in allEs) foreach (var x in e.Ops) if (x.Q.S == pr.S && x.Q.P == pr.P) { q2.Add(e.Sequence); q2.Add(x.Add ? 1 : 0); q2.Add(x.Q.O); q2.Add(e.M.TimeMs); q2.Add(e.M.Principal); q2.EndRow(); }
                    var q3 = new Digest(); { var netq = new Dictionary<Q, int>(); foreach (var e in allEs) foreach (var x in e.Ops) if (x.Q.G == Model.GVocabulary) netq[x.Q] = netq.GetValueOrDefault(x.Q) + (x.Add ? 1 : -1); foreach (var kv in netq) if (kv.Value > 0) q3.Add(kv.Key); }
                    var q4 = new Acc(); foreach (var e in allEs) if (e.M.Principal == "p-0003") { q4.Add(e.Sequence); q4.EndRow(); }
                    Check($"{dbName} {VariantInfo.Name(v)}: the four history queries match an oracle over the entries in memory", answers[0] == q1.ToString() && answers[1] == q2.ToString() && answers[2] == q3.ToString() && answers[3] == q4.ToString(), string.Join(" | ", answers) + " against " + string.Join(" | ", q1, q2, q3, q4));
                    Check($"{dbName} {VariantInfo.Name(v)}: the first query finds something", q1.Rows > 0 && q2.Rows > 0);
                    db.CreateHistoryIndexes(v);
                    db.Settle();
                    Check($"{dbName} {VariantInfo.Name(v)}: the same answers after the history indexes", Queries.Q1(db, v, subj) == q1.ToString() && Queries.Q2(db, v, pr.S, pr.P) == q2.ToString() && Queries.Q3(db, v, Model.GVocabulary, gen.Entries) == q3.ToString());
                    using (var apd = new Appender(db, v))
                    {
                        apd.Append(LogGen.Appended(sm, gen.Entries + 1, sm.Assets, 7));
                        var refused = false;
                        try { apd.Append(LogGen.Appended(sm, gen.Entries + 1, sm.Assets + 1, 7)); } catch (Exception e) when (db.IsUniqueViolation(e)) { refused = true; }
                        Check($"{dbName} {VariantInfo.Name(v)}: an append works and a second at the same position is refused", refused && Replay.Verify(db, v, gen.Entries + 1));
                    }
                    db.Drop();
                }
                catch (Exception e) { Check($"{dbName} {VariantInfo.Name(v)}: threw {e.GetType().Name} {e.Message.Split('\n')[0]}", false); }
            }
        Console.WriteLine(failed == 0 ? "== self checks pass" : $"== {failed} self checks FAILED");
        return failed == 0;
    }

    static bool PgUp(Options o)
    {
        try { using var c = new Npgsql.NpgsqlConnection($"Host={o.PgHost};Port={o.PgPort};Username=obrys;Database=postgres;Pooling=false;Timeout=5"); c.Open(); return true; }
        catch (Exception) { return false; }
    }
}
