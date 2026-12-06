// SPDX-License-Identifier: MPL-2.0
using System.Data;
using System.Data.Common;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Npgsql;
using NpgsqlTypes;

/// <summary>Appends an entry in its own transaction. The primary key on (epoch, sequence) is the guard, so a second entry at a position is refused by the database.</summary>
sealed class Appender : IDisposable
{
    public enum Order { Normal, TermsFirst, QuadsFirst }

    readonly Db _db;
    readonly Variant _v;
    readonly DbCommand _entry, _quad, _selTerm, _insTerm;
    readonly DbParameter[] _ep, _qp;
    readonly DbParameter _selP, _insP;
    /// <summary>On PostgreSQL a statement is a network round trip, so a quad append sends its quads and its term lookups as array parameters, a statement each. Set it false to send a statement for each quad.</summary>
    public static bool PgArrays = true;
    readonly bool _arrays;
    readonly DbCommand _quadArr, _selArr, _insArr;

    public Appender(Db db, Variant v)
    {
        _db = db; _v = v;
        _arrays = db is PgDb && PgArrays && VariantInfo.IsQuad(v);
        if (_arrays)
        {
            _quadArr = db.Cmd(@"INSERT INTO log_quad (epoch, sequence, ordinal, op, s, p, o, g)
                SELECT @epoch, @sequence, t.ordinal, t.op, t.s, t.p, t.o, t.g FROM unnest(@ordinals, @ops, @ss, @ps, @os, @gs) AS t (ordinal, op, s, p, o, g)");
            _quadArr.Parameters.Add(new NpgsqlParameter("@epoch", NpgsqlDbType.Integer));
            _quadArr.Parameters.Add(new NpgsqlParameter("@sequence", NpgsqlDbType.Bigint));
            _quadArr.Parameters.Add(new NpgsqlParameter("@ordinals", NpgsqlDbType.Array | NpgsqlDbType.Integer));
            _quadArr.Parameters.Add(new NpgsqlParameter("@ops", NpgsqlDbType.Array | NpgsqlDbType.Smallint));
            var et = v == Variant.QuadDict ? NpgsqlDbType.Integer : NpgsqlDbType.Text;
            foreach (var n in new[] { "@ss", "@ps", "@os", "@gs" }) _quadArr.Parameters.Add(new NpgsqlParameter(n, NpgsqlDbType.Array | et));
            if (v == Variant.QuadDict)
            {
                _selArr = db.Cmd("SELECT id, text FROM term WHERE text = ANY (@t)");
                _selArr.Parameters.Add(new NpgsqlParameter("@t", NpgsqlDbType.Array | NpgsqlDbType.Text));
                _insArr = db.Cmd("INSERT INTO term (text) SELECT unnest(@t) ON CONFLICT (text) DO NOTHING RETURNING id, text");
                _insArr.Parameters.Add(new NpgsqlParameter("@t", NpgsqlDbType.Array | NpgsqlDbType.Text));
            }
        }
        _entry = db.Cmd(Db.EntryInsertSql(v));
        _ep = Db.EntryParams_(_entry, v);
        _entry.Prepare();
        if (VariantInfo.IsQuad(v))
        {
            _quad = db.Cmd(Db.QuadInsertSql);
            var t = v == Variant.QuadDict ? DbType.Int32 : DbType.String;
            _qp = [Db.P(_quad, "@epoch", DbType.Int32), Db.P(_quad, "@sequence", DbType.Int64), Db.P(_quad, "@ordinal", DbType.Int32), Db.P(_quad, "@op", DbType.Int16),
                   Db.P(_quad, "@s", t), Db.P(_quad, "@p", t), Db.P(_quad, "@o", t), Db.P(_quad, "@g", t)];
            _quad.Prepare();
        }
        if (v == Variant.QuadDict)
        {
            _selTerm = db.Cmd("SELECT id FROM term WHERE text = @t");
            _selP = Db.P(_selTerm, "@t", DbType.String);
            _selTerm.Prepare();
            _insTerm = db.Cmd("INSERT INTO term (text) VALUES (@t) ON CONFLICT (text) DO NOTHING RETURNING id");
            _insP = Db.P(_insTerm, "@t", DbType.String);
            _insTerm.Prepare();
        }
    }

    public void Append(Entry e, Order order = Order.Normal)
    {
        if (e.Patch == null) e.Prepare();
        using var tx = _db.Begin();
        try
        {
            _entry.Transaction = tx;
            if (_quad != null) _quad.Transaction = tx;
            if (_selTerm != null) { _selTerm.Transaction = tx; _insTerm.Transaction = tx; }
            if (_arrays) { _quadArr.Transaction = tx; if (_selArr != null) { _selArr.Transaction = tx; _insArr.Transaction = tx; } }
            int[] ids = null;
            if (order == Order.Normal) { InsEntry(e); ids = ResolveTerms(e); InsQuads(e, ids); }
            else if (order == Order.TermsFirst) { ids = ResolveTerms(e); InsEntry(e); InsQuads(e, ids); }
            else { ids = ResolveTerms(e); InsQuads(e, ids); InsEntry(e); }
            tx.Commit();
        }
        catch
        {
            try { tx.Rollback(); } catch (Exception) { }
            throw;
        }
    }

    void InsEntry(Entry e) { Db.SetEntry(_ep, _v, e); _entry.ExecuteNonQuery(); }

    int[] ResolveTerms(Entry e)
    {
        if (_v != Variant.QuadDict) return null;
        if (_arrays) return ResolveArrays(e);
        var local = new Dictionary<string, int>();
        var ids = new int[e.Ops.Length * 4];
        int Id(string t)
        {
            if (local.TryGetValue(t, out var id)) return id;
            _selP.Value = t;
            var o = _selTerm.ExecuteScalar();
            if (o == null || o is DBNull)
            {
                _insP.Value = t;
                o = _insTerm.ExecuteScalar();
                if (o == null || o is DBNull) { _selP.Value = t; o = _selTerm.ExecuteScalar(); }
            }
            id = Convert.ToInt32(o);
            local[t] = id;
            return id;
        }
        for (var k = 0; k < e.Ops.Length; k++)
        {
            var q = e.Ops[k].Q;
            ids[4 * k] = Id(q.S); ids[4 * k + 1] = Id(q.P); ids[4 * k + 2] = Id(q.O); ids[4 * k + 3] = Id(q.G);
        }
        return ids;
    }

    int[] ResolveArrays(Entry e)
    {
        var map = new Dictionary<string, int>();
        var distinct = new HashSet<string>();
        foreach (var op in e.Ops) { distinct.Add(op.Q.S); distinct.Add(op.Q.P); distinct.Add(op.Q.O); distinct.Add(op.Q.G); }
        void Fill(DbCommand c, IEnumerable<string> texts)
        {
            c.Parameters[0].Value = texts.ToArray();
            using var r = c.ExecuteReader();
            while (r.Read()) map[r.GetString(1)] = r.GetInt32(0);
        }
        Fill(_selArr, distinct);
        var missing = distinct.Where(t => !map.ContainsKey(t)).ToList();
        if (missing.Count > 0)
        {
            Fill(_insArr, missing);
            missing = distinct.Where(t => !map.ContainsKey(t)).ToList();      // a term another writer added in between
            if (missing.Count > 0) Fill(_selArr, missing);
        }
        var ids = new int[e.Ops.Length * 4];
        for (var k = 0; k < e.Ops.Length; k++)
        {
            var q = e.Ops[k].Q;
            ids[4 * k] = map[q.S]; ids[4 * k + 1] = map[q.P]; ids[4 * k + 2] = map[q.O]; ids[4 * k + 3] = map[q.G];
        }
        return ids;
    }

    void InsQuads(Entry e, int[] ids)
    {
        if (_arrays)
        {
            var n = e.Ops.Length;
            var ord = new int[n]; var ops = new short[n];
            for (var k = 0; k < n; k++) { ord[k] = k; ops[k] = (short)(e.Ops[k].Add ? 1 : 0); }
            _quadArr.Parameters[0].Value = Entry.Epoch; _quadArr.Parameters[1].Value = e.Sequence; _quadArr.Parameters[2].Value = ord; _quadArr.Parameters[3].Value = ops;
            if (_v == Variant.QuadDict)
                for (var c = 0; c < 4; c++) { var a = new int[n]; for (var k = 0; k < n; k++) a[k] = ids[4 * k + c]; _quadArr.Parameters[4 + c].Value = a; }
            else
                for (var c = 0; c < 4; c++)
                {
                    var a = new string[n];
                    for (var k = 0; k < n; k++) { var q = e.Ops[k].Q; a[k] = c == 0 ? q.S : c == 1 ? q.P : c == 2 ? q.O : q.G; }
                    _quadArr.Parameters[4 + c].Value = a;
                }
            _quadArr.ExecuteNonQuery();
            return;
        }
        if (_quad == null) return;
        _qp[0].Value = Entry.Epoch; _qp[1].Value = e.Sequence;
        for (var k = 0; k < e.Ops.Length; k++)
        {
            var op = e.Ops[k]; var q = op.Q;
            _qp[2].Value = k; _qp[3].Value = (short)(op.Add ? 1 : 0);
            if (_v == Variant.QuadDict) { _qp[4].Value = ids[4 * k]; _qp[5].Value = ids[4 * k + 1]; _qp[6].Value = ids[4 * k + 2]; _qp[7].Value = ids[4 * k + 3]; }
            else { _qp[4].Value = q.S; _qp[5].Value = q.P; _qp[6].Value = q.O; _qp[7].Value = q.G; }
            _quad.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        _entry.Dispose(); _quad?.Dispose(); _selTerm?.Dispose(); _insTerm?.Dispose(); _quadArr?.Dispose(); _selArr?.Dispose(); _insArr?.Dispose();
    }
}

/// <summary>Reads the log back in order. A sink gets each quad as four strings.</summary>
static class Replay
{
    public static long Read(Db db, Variant v, long fromSeq, Action<bool, string, string, string, string> sink, bool join = false)
    {
        long n = 0;
        var from = fromSeq > 0 ? " WHERE (epoch, sequence) >= (@e, @q)" : "";
        void Bind(DbCommand c) { if (fromSeq > 0) { Db.P(c, "@e", DbType.Int32).Value = Entry.Epoch; Db.P(c, "@q", DbType.Int64).Value = fromSeq; } }
        if (VariantInfo.IsBlock(v))
        {
            using var c = db.Cmd("SELECT patch FROM log_entry" + from + " ORDER BY epoch, sequence");
            Bind(c);
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var text = v == Variant.BlockGz ? LogPatch.Gunzip(r.GetFieldValue<byte[]>(0)) : r.GetString(0);
                LogPatch.Decode(text, (a, s, p, o, g) => { n++; sink(a, s, p, o, g); });
            }
            return n;
        }
        if (v == Variant.QuadText || (v == Variant.QuadDict && join))
        {
            var sql = v == Variant.QuadText
                ? "SELECT op, s, p, o, g FROM log_quad" + from + " ORDER BY epoch, sequence, ordinal"
                : "SELECT q.op, ts.text, tp.text, tobj.text, tg.text FROM log_quad q JOIN term ts ON ts.id = q.s JOIN term tp ON tp.id = q.p JOIN term tobj ON tobj.id = q.o JOIN term tg ON tg.id = q.g"
                  + (fromSeq > 0 ? " WHERE (q.epoch, q.sequence) >= (@e, @q)" : "") + " ORDER BY q.epoch, q.sequence, q.ordinal";
            using var c = db.Cmd(sql);
            Bind(c);
            using var r = c.ExecuteReader();
            while (r.Read()) { n++; sink(r.GetInt16(0) == 1, r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)); }
            return n;
        }
        // dictionary variant with the dictionary held in memory
        var terms = new List<string> { null };
        using (var c = db.Cmd("SELECT id, text FROM term ORDER BY id"))
        using (var r = c.ExecuteReader())
            while (r.Read())
            {
                var id = r.GetInt32(0);
                while (terms.Count < id) terms.Add(null);
                terms.Add(r.GetString(1));
            }
        using (var c = db.Cmd("SELECT op, s, p, o, g FROM log_quad" + from + " ORDER BY epoch, sequence, ordinal"))
        {
            Bind(c);
            using var r = c.ExecuteReader();
            while (r.Read()) { n++; sink(r.GetInt16(0) == 1, terms[r.GetInt32(1)], terms[r.GetInt32(2)], terms[r.GetInt32(3)], terms[r.GetInt32(4)]); }
        }
        return n;
    }

    /// <summary>Recomputes an entry's patch digest from what is stored and compares it with the stored one.</summary>
    public static bool Verify(Db db, Variant v, long seq)
    {
        byte[] stored;
        using (var c = db.Cmd("SELECT patch_digest FROM log_entry WHERE epoch = @e AND sequence = @q"))
        {
            Db.P(c, "@e", DbType.Int32).Value = Entry.Epoch; Db.P(c, "@q", DbType.Int64).Value = seq;
            stored = (byte[])c.ExecuteScalar();
        }
        if (stored == null) return false;
        string text;
        if (VariantInfo.IsBlock(v))
        {
            using var c = db.Cmd("SELECT patch FROM log_entry WHERE epoch = @e AND sequence = @q");
            Db.P(c, "@e", DbType.Int32).Value = Entry.Epoch; Db.P(c, "@q", DbType.Int64).Value = seq;
            using var r = c.ExecuteReader(); r.Read();
            text = v == Variant.BlockGz ? LogPatch.Gunzip(r.GetFieldValue<byte[]>(0)) : r.GetString(0);
        }
        else
        {
            var sql = v == Variant.QuadText
                ? "SELECT op, s, p, o, g FROM log_quad WHERE epoch = @e AND sequence = @q ORDER BY ordinal"
                : "SELECT q.op, ts.text, tp.text, tobj.text, tg.text FROM log_quad q JOIN term ts ON ts.id = q.s JOIN term tp ON tp.id = q.p JOIN term tobj ON tobj.id = q.o JOIN term tg ON tg.id = q.g WHERE q.epoch = @e AND q.sequence = @q ORDER BY q.ordinal";
            using var c = db.Cmd(sql);
            Db.P(c, "@e", DbType.Int32).Value = Entry.Epoch; Db.P(c, "@q", DbType.Int64).Value = seq;
            using var r = c.ExecuteReader();
            var sb = new StringBuilder();
            while (r.Read()) sb.Append(r.GetInt16(0) == 1 ? '+' : '-').Append(' ').Append(r.GetString(1)).Append(' ').Append(r.GetString(2)).Append(' ').Append(r.GetString(3)).Append(' ').Append(r.GetString(4)).Append(" .\n");
            text = sb.ToString();
        }
        return SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan().SequenceEqual(stored);
    }
}

/// <summary>An order-sensitive summary of a result, so that two schemas can be compared on what they answered.</summary>
struct Acc
{
    public ulong H;
    public long Rows;
    public void Add(long v) { H = Digest.Mix(H ^ ((ulong)v + 0x9E3779B97F4A7C15UL)); }
    public void Add(string s) { ulong h = 14695981039346656037UL; foreach (var c in s) { h ^= c; h *= 1099511628211UL; } Add((long)h); }
    public void EndRow() => Rows++;
    public override string ToString() => $"{Rows}/{H:x16}";
}

/// <summary>The four history queries, by SQL for the row per quad schemas and by scanning blocks for the block schema.</summary>
static class Queries
{
    static IEnumerable<(long Seq, string Principal, long Time, string Patch)> Scan(Db db, Variant v, long upto)
    {
        using var c = db.Cmd("SELECT sequence, principal, transaction_time, patch FROM log_entry WHERE epoch = @e AND sequence <= @q ORDER BY epoch, sequence");
        Db.P(c, "@e", DbType.Int32).Value = Entry.Epoch; Db.P(c, "@q", DbType.Int64).Value = upto;
        using var r = c.ExecuteReader();
        while (r.Read())
        {
            var text = v == Variant.BlockGz ? LogPatch.Gunzip(r.GetFieldValue<byte[]>(3)) : r.GetString(3);
            yield return (r.GetInt64(0), r.GetString(1), r.GetInt64(2), text);
        }
    }

    public static string Q1Sql(Variant v) => v == Variant.QuadText
        ? @"SELECT e.sequence, e.principal, e.transaction_time FROM (SELECT DISTINCT epoch, sequence FROM log_quad WHERE s = @s) x
            JOIN log_entry e ON e.epoch = x.epoch AND e.sequence = x.sequence ORDER BY e.epoch, e.sequence"
        : @"SELECT e.sequence, e.principal, e.transaction_time FROM (SELECT DISTINCT epoch, sequence FROM log_quad WHERE s = (SELECT id FROM term WHERE text = @s)) x
            JOIN log_entry e ON e.epoch = x.epoch AND e.sequence = x.sequence ORDER BY e.epoch, e.sequence";

    public static string Q2Sql(Variant v) => v == Variant.QuadText
        ? @"SELECT q.sequence, q.op, q.o, e.transaction_time, e.principal FROM log_quad q JOIN log_entry e ON e.epoch = q.epoch AND e.sequence = q.sequence
            WHERE q.s = @s AND q.p = @p ORDER BY q.epoch, q.sequence, q.ordinal"
        : @"SELECT q.sequence, q.op, tobj.text, e.transaction_time, e.principal FROM log_quad q JOIN term tobj ON tobj.id = q.o JOIN log_entry e ON e.epoch = q.epoch AND e.sequence = q.sequence
            WHERE q.s = (SELECT id FROM term WHERE text = @s) AND q.p = (SELECT id FROM term WHERE text = @p) ORDER BY q.epoch, q.sequence, q.ordinal";

    const string Having = "AND (epoch < @e OR (epoch = @e AND sequence <= @q)) GROUP BY s, p, o HAVING SUM(CASE WHEN op = 1 THEN 1 ELSE -1 END) > 0";

    public static string Q3Sql(Variant v) => v == Variant.QuadText
        ? $"SELECT s, p, o FROM log_quad WHERE g = @g {Having}"
        : $@"SELECT ts.text, tp.text, tobj.text FROM (SELECT s, p, o FROM log_quad WHERE g = (SELECT id FROM term WHERE text = @g) {Having}) x
             JOIN term ts ON ts.id = x.s JOIN term tp ON tp.id = x.p JOIN term tobj ON tobj.id = x.o";

    /// <summary>Every entry that touched a subject, with its principal and time.</summary>
    public static string Q1(Db db, Variant v, string subject)
    {
        var a = new Acc();
        if (VariantInfo.IsBlock(v))
        {
            foreach (var (seq, principal, time, patch) in Scan(db, v, long.MaxValue))
            {
                if (patch.IndexOf(subject, StringComparison.Ordinal) < 0) continue;     // a cheap first look, the lines are then decoded
                var hit = false;
                LogPatch.Visit(patch, (add, s, p, o, g) => { if (!hit && s.SequenceEqual(subject)) hit = true; });
                if (hit) { a.Add(seq); a.Add(principal); a.Add(time); a.EndRow(); }
            }
            return a.ToString();
        }
        using var c = db.Cmd(Q1Sql(v));
        Db.P(c, "@s", DbType.String).Value = subject;
        using var r = c.ExecuteReader();
        while (r.Read()) { a.Add(r.GetInt64(0)); a.Add(r.GetString(1)); a.Add(r.GetInt64(2)); a.EndRow(); }
        return a.ToString();
    }

    /// <summary>Every change to a subject and predicate, in log order, with the operation, the object, the time and the principal.</summary>
    public static string Q2(Db db, Variant v, string subject, string predicate)
    {
        var a = new Acc();
        if (VariantInfo.IsBlock(v))
        {
            foreach (var (seq, principal, time, patch) in Scan(db, v, long.MaxValue))
            {
                if (patch.IndexOf(subject, StringComparison.Ordinal) < 0) continue;
                LogPatch.Visit(patch, (add, s, p, o, g) =>
                {
                    if (s.SequenceEqual(subject) && p.SequenceEqual(predicate)) { a.Add(seq); a.Add(add ? 1 : 0); a.Add(new string(o)); a.Add(time); a.Add(principal); a.EndRow(); }
                });
            }
            return a.ToString();
        }
        using var c = db.Cmd(Q2Sql(v));
        Db.P(c, "@s", DbType.String).Value = subject; Db.P(c, "@p", DbType.String).Value = predicate;
        using var r = c.ExecuteReader();
        while (r.Read()) { a.Add(r.GetInt64(0)); a.Add(r.GetInt16(1) == 1 ? 1 : 0); a.Add(r.GetString(2)); a.Add(r.GetInt64(3)); a.Add(r.GetString(4)); a.EndRow(); }
        return a.ToString();
    }

    /// <summary>The quads of a named graph as of a position, inclusive. A quad is there when its adds outnumber its removes, which holds for a log whose patches obey the patch rules.</summary>
    public static string Q3(Db db, Variant v, string graph, long seq)
    {
        var d = new Digest();
        if (VariantInfo.IsBlock(v))
        {
            var net = new Dictionary<ulong, int>();
            foreach (var (_, _, _, patch) in Scan(db, v, seq))
                LogPatch.Visit(patch, (add, s, p, o, g) =>
                {
                    if (!g.SequenceEqual(graph)) return;
                    var h = Digest.HashOf(new string(s), new string(p), new string(o), graph);
                    ref var x = ref CollectionsMarshal.GetValueRefOrAddDefault(net, h, out _);
                    x += add ? 1 : -1;
                });
            foreach (var kv in net) if (kv.Value > 0) d.AddHash(kv.Key);
            return d.ToString();
        }
        using var c = db.Cmd(Q3Sql(v));
        Db.P(c, "@g", DbType.String).Value = graph; Db.P(c, "@e", DbType.Int32).Value = Entry.Epoch; Db.P(c, "@q", DbType.Int64).Value = seq;
        using var r = c.ExecuteReader();
        while (r.Read()) d.Add(r.GetString(0), r.GetString(1), r.GetString(2), graph);
        return d.ToString();
    }

    /// <summary>The entries of one principal in a time range, metadata only, the same statement in every schema.</summary>
    public static string Q4(Db db, string principal, long from, long to)
    {
        var a = new Acc();
        using var c = db.Cmd("SELECT epoch, sequence FROM log_entry WHERE principal = @p AND transaction_time >= @a AND transaction_time < @b ORDER BY epoch, sequence");
        Db.P(c, "@p", DbType.String).Value = principal; Db.P(c, "@a", DbType.Int64).Value = from; Db.P(c, "@b", DbType.Int64).Value = to;
        using var r = c.ExecuteReader();
        while (r.Read()) { a.Add(r.GetInt64(1)); a.EndRow(); }
        return a.ToString();
    }
}
