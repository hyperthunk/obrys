// SPDX-License-Identifier: MPL-2.0
using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Npgsql;
using NpgsqlTypes;

enum Variant { BlockText, BlockGz, QuadText, QuadDict, BlockTextToast }

static class VariantInfo
{
    public static bool IsBlock(Variant v) => v is Variant.BlockText or Variant.BlockGz or Variant.BlockTextToast;
    public static bool IsQuad(Variant v) => !IsBlock(v);
    public static string Name(Variant v) => v switch
    {
        Variant.BlockText => "block-text",
        Variant.BlockGz => "block-gzip",
        Variant.QuadText => "quad-text",
        Variant.QuadDict => "quad-dict",
        Variant.BlockTextToast => "block-text-toast",
        _ => throw new ArgumentException(v.ToString()),
    };
    public static Variant Parse(string s) => Enum.GetValues<Variant>().First(v => Name(v) == s);
    public static IEnumerable<Variant> For(string db) => db == "pg"
        ? [Variant.BlockText, Variant.BlockTextToast, Variant.BlockGz, Variant.QuadText, Variant.QuadDict]
        : [Variant.BlockText, Variant.BlockGz, Variant.QuadText, Variant.QuadDict];
}

/// <summary>Shares one id among all the rows that name the same term. Ids start at 1.</summary>
sealed class TermCache
{
    readonly Dictionary<string, int> _d = new();
    public int Count => _d.Count;
    public int Get(string term, List<(int Id, string Text)> fresh)
    {
        if (_d.TryGetValue(term, out var id)) return id;
        id = _d.Count + 1;
        _d.Add(term, id);
        fresh?.Add((id, term));
        return id;
    }
}

interface IBulk
{
    void Add(Entry e);
    void Finish();
    long Entries { get; }
    long Quads { get; }
}

/// <summary>A database the log lives in. Statements are shared where the two dialects agree and the differences are the members below.</summary>
abstract class Db : IDisposable
{
    public abstract string Name { get; }
    public DbConnection Conn { get; protected set; }
    public abstract void Create(string key);
    public abstract string Describe();
    public abstract string Version();
    public abstract void CreateSchema(Variant v);
    public abstract void CreateHistoryIndexes(Variant v);
    public abstract void Settle();
    public abstract long SizeBytes();
    public abstract string Breakdown();
    public abstract DbTransaction Begin();
    public abstract DbConnection OpenOther();
    public abstract bool IsUniqueViolation(Exception e);
    public abstract bool IsForeignKeyViolation(Exception e);
    public abstract IBulk NewBulk(Variant v, TermCache terms);
    public abstract void AfterBulk(Variant v);
    public abstract void Drop();
    /// <summary>The same database through a connection of its own, for two writers at once.</summary>
    public abstract Db Fork();
    public virtual void Dispose() { Conn?.Dispose(); }

    public DbCommand Cmd(string sql, DbTransaction tx = null)
    {
        var c = Conn.CreateCommand();
        c.CommandText = sql;
        c.CommandTimeout = 0;
        if (tx != null) c.Transaction = tx;
        return c;
    }

    public void Exec(string sql) { using var c = Cmd(sql); c.ExecuteNonQuery(); }
    public object Scalar(string sql) { using var c = Cmd(sql); return c.ExecuteScalar(); }
    public long Count(string table) => Convert.ToInt64(Scalar("SELECT count(*) FROM " + table));

    public static DbParameter P(DbCommand c, string name, DbType t)
    {
        var p = c.CreateParameter();
        p.ParameterName = name;
        p.DbType = t;
        c.Parameters.Add(p);
        return p;
    }

    public const string EntryColumns = "epoch, sequence, cause, principal, profile, pack_digest, transaction_time, provenance_scope";
    public const string EntryParams = "@epoch, @sequence, @cause, @principal, @profile, @pack, @time, @scope";

    public static string EntryInsertSql(Variant v) => VariantInfo.IsBlock(v)
        ? $"INSERT INTO log_entry ({EntryColumns}, patch, patch_digest) VALUES ({EntryParams}, @patch, @digest)"
        : $"INSERT INTO log_entry ({EntryColumns}, patch_digest) VALUES ({EntryParams}, @digest)";

    public const string QuadInsertSql = "INSERT INTO log_quad (epoch, sequence, ordinal, op, s, p, o, g) VALUES (@epoch, @sequence, @ordinal, @op, @s, @p, @o, @g)";

    public static DbParameter[] EntryParams_(DbCommand c, Variant v)
    {
        var ps = new List<DbParameter>
        {
            P(c, "@epoch", DbType.Int32), P(c, "@sequence", DbType.Int64), P(c, "@cause", DbType.String), P(c, "@principal", DbType.String),
            P(c, "@profile", DbType.String), P(c, "@pack", DbType.String), P(c, "@time", DbType.Int64), P(c, "@scope", DbType.String),
        };
        if (VariantInfo.IsBlock(v)) ps.Add(P(c, "@patch", v == Variant.BlockGz ? DbType.Binary : DbType.String));
        ps.Add(P(c, "@digest", DbType.Binary));
        return ps.ToArray();
    }

    public static void SetEntry(DbParameter[] ps, Variant v, Entry e)
    {
        ps[0].Value = Entry.Epoch; ps[1].Value = e.Sequence; ps[2].Value = e.M.Cause; ps[3].Value = e.M.Principal;
        ps[4].Value = e.M.Profile; ps[5].Value = e.M.PackDigest; ps[6].Value = e.M.TimeMs; ps[7].Value = e.M.Scope;
        if (VariantInfo.IsBlock(v)) { ps[8].Value = v == Variant.BlockGz ? LogPatch.Gzip(e.Patch) : e.Patch; ps[9].Value = e.Digest; }
        else ps[8].Value = e.Digest;
    }
}

/// <summary>The two bulk writers share a batching rule, 500 entries or 30,000 quads to a transaction.</summary>
abstract class BulkBase(Db db, Variant v, TermCache terms) : IBulk
{
    protected readonly Db Db = db;
    protected readonly Variant V = v;
    protected readonly TermCache Terms = terms;
    readonly List<Entry> _batch = new();
    int _quads;
    public long Entries { get; private set; }
    public long Quads { get; private set; }

    public void Add(Entry e)
    {
        _batch.Add(e); _quads += e.Ops.Length; Entries++; Quads += e.Ops.Length;
        if (_batch.Count >= 500 || _quads >= 30000) FlushBatch();
    }

    public void Finish() => FlushBatch();

    void FlushBatch()
    {
        if (_batch.Count == 0) return;
        Write(_batch);
        _batch.Clear(); _quads = 0;
    }

    protected abstract void Write(List<Entry> batch);

    /// <summary>Term ids of every op of the batch, four to an op, and the terms that are new.</summary>
    protected int[][] Resolve(List<Entry> batch, List<(int, string)> fresh)
    {
        var all = new int[batch.Count][];
        for (var i = 0; i < batch.Count; i++)
        {
            var ops = batch[i].Ops;
            var ids = new int[ops.Length * 4];
            for (var k = 0; k < ops.Length; k++)
            {
                var q = ops[k].Q;
                ids[4 * k] = Terms.Get(q.S, fresh); ids[4 * k + 1] = Terms.Get(q.P, fresh); ids[4 * k + 2] = Terms.Get(q.O, fresh); ids[4 * k + 3] = Terms.Get(q.G, fresh);
            }
            all[i] = ids;
        }
        return all;
    }
}

// ------------------------------------------------------------------------------------------------ SQLite

sealed class SqliteDb(string dir) : Db
{
    string _path;
    public override string Name => "sqlite";
    public string Path => _path;

    public override void Create(string key)
    {
        _path = System.IO.Path.Combine(dir, $"log-{key}.db");
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" }) if (File.Exists(f)) File.Delete(f);
        Conn = new SqliteConnection($"Data Source={_path};Pooling=False");
        Conn.Open();
        // WAL, and synchronous FULL so that a commit is on disk when it returns, since the log is the authority. A 64 MiB page cache.
        Exec("PRAGMA journal_mode=WAL");
        Exec("PRAGMA synchronous=FULL");
        Exec("PRAGMA foreign_keys=ON");
        Exec("PRAGMA cache_size=-65536");
    }

    public override string Describe() => $"SQLite {Version()} through Microsoft.Data.Sqlite, journal_mode={Scalar("PRAGMA journal_mode")}, synchronous=FULL ({Scalar("PRAGMA synchronous")}), foreign_keys=ON, cache_size=64 MiB, page_size={Scalar("PRAGMA page_size")}";
    public override string Version() => (string)Scalar("SELECT sqlite_version()");

    public override void CreateSchema(Variant v)
    {
        var patch = VariantInfo.IsBlock(v) ? (v == Variant.BlockGz ? "patch BLOB NOT NULL, " : "patch TEXT NOT NULL, ") : "";
        Exec($@"CREATE TABLE log_entry (
            epoch INTEGER NOT NULL, sequence INTEGER NOT NULL, cause TEXT NOT NULL, principal TEXT NOT NULL, profile TEXT NOT NULL, pack_digest TEXT NOT NULL,
            transaction_time INTEGER NOT NULL, provenance_scope TEXT NOT NULL, {patch} patch_digest BLOB NOT NULL,
            PRIMARY KEY (epoch, sequence))");
        if (v == Variant.QuadText)
            Exec(@"CREATE TABLE log_quad (
                epoch INTEGER NOT NULL, sequence INTEGER NOT NULL, ordinal INTEGER NOT NULL, op INTEGER NOT NULL, s TEXT NOT NULL, p TEXT NOT NULL, o TEXT NOT NULL, g TEXT NOT NULL,
                PRIMARY KEY (epoch, sequence, ordinal), FOREIGN KEY (epoch, sequence) REFERENCES log_entry (epoch, sequence)) WITHOUT ROWID");
        if (v == Variant.QuadDict)
        {
            Exec("CREATE TABLE term (id INTEGER PRIMARY KEY, text TEXT NOT NULL UNIQUE)");
            Exec(@"CREATE TABLE log_quad (
                epoch INTEGER NOT NULL, sequence INTEGER NOT NULL, ordinal INTEGER NOT NULL, op INTEGER NOT NULL,
                s INTEGER NOT NULL REFERENCES term (id), p INTEGER NOT NULL REFERENCES term (id), o INTEGER NOT NULL REFERENCES term (id), g INTEGER NOT NULL REFERENCES term (id),
                PRIMARY KEY (epoch, sequence, ordinal), FOREIGN KEY (epoch, sequence) REFERENCES log_entry (epoch, sequence)) WITHOUT ROWID");
        }
    }

    public override void CreateHistoryIndexes(Variant v)
    {
        Exec("CREATE INDEX ix_entry_principal_time ON log_entry (principal, transaction_time)");
        if (VariantInfo.IsQuad(v)) Exec("CREATE INDEX ix_quad_sp ON log_quad (s, p)");
    }

    public override void Settle()
    {
        Exec("ANALYZE");
        Exec("PRAGMA wal_checkpoint(TRUNCATE)");
    }

    public override long SizeBytes()
    {
        Exec("PRAGMA wal_checkpoint(TRUNCATE)");
        return new FileInfo(_path).Length + (File.Exists(_path + "-wal") ? new FileInfo(_path + "-wal").Length : 0);
    }

    public override string Breakdown()
    {
        try
        {
            using var c = Cmd("SELECT name, SUM(pgsize) FROM dbstat WHERE aggregate=FALSE GROUP BY name ORDER BY 2 DESC");
            using var r = c.ExecuteReader();
            var parts = new List<string>();
            while (r.Read()) { var n = r.GetString(0); if (!n.StartsWith("sqlite_stat")) parts.Add($"{n} {r.GetInt64(1) / 1048576.0:0.0} MiB"); }
            return string.Join(", ", parts);
        }
        catch (Exception) { return "dbstat not available"; }
    }

    public override DbTransaction Begin() => ((SqliteConnection)Conn).BeginTransaction(deferred: false);

    public override DbConnection OpenOther()
    {
        var c = new SqliteConnection($"Data Source={_path};Pooling=False");
        c.Open();
        using (var k = c.CreateCommand()) { k.CommandText = "PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=20000"; k.ExecuteNonQuery(); }
        return c;
    }

    public override bool IsUniqueViolation(Exception e) => e is SqliteException { SqliteErrorCode: 19, SqliteExtendedErrorCode: 1555 or 2067 };
    public override bool IsForeignKeyViolation(Exception e) => e is SqliteException { SqliteExtendedErrorCode: 787 };

    public override IBulk NewBulk(Variant v, TermCache terms) => new SqliteBulk(this, v, terms);
    public override void AfterBulk(Variant v) { }

    public override Db Fork() => new SqliteDb(dir) { _path = _path, Conn = OpenOther() };

    public override void Drop()
    {
        Conn?.Dispose(); Conn = null;
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" }) if (File.Exists(f)) File.Delete(f);
    }
}

sealed class SqliteBulk : BulkBase
{
    readonly DbCommand _entry, _quad, _term;
    readonly DbParameter[] _ep, _qp, _tp;

    public SqliteBulk(SqliteDb db, Variant v, TermCache terms) : base(db, v, terms)
    {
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
            _term = db.Cmd("INSERT INTO term (id, text) VALUES (@id, @text)");
            _tp = [Db.P(_term, "@id", DbType.Int32), Db.P(_term, "@text", DbType.String)];
            _term.Prepare();
        }
    }

    protected override void Write(List<Entry> batch)
    {
        using var tx = Db.Begin();
        _entry.Transaction = tx;
        if (_quad != null) _quad.Transaction = tx;
        if (_term != null) _term.Transaction = tx;
        var fresh = V == Variant.QuadDict ? new List<(int, string)>() : null;
        var ids = V == Variant.QuadDict ? Resolve(batch, fresh) : null;
        foreach (var e in batch) { Db.SetEntry(_ep, V, e); _entry.ExecuteNonQuery(); }
        if (fresh != null) foreach (var (id, text) in fresh) { _tp[0].Value = id; _tp[1].Value = text; _term.ExecuteNonQuery(); }
        if (VariantInfo.IsQuad(V))
            for (var i = 0; i < batch.Count; i++)
            {
                var e = batch[i];
                _qp[0].Value = Entry.Epoch; _qp[1].Value = e.Sequence;
                for (var k = 0; k < e.Ops.Length; k++)
                {
                    var op = e.Ops[k]; var q = op.Q;
                    _qp[2].Value = k; _qp[3].Value = (short)(op.Add ? 1 : 0);
                    if (V == Variant.QuadDict) { _qp[4].Value = ids[i][4 * k]; _qp[5].Value = ids[i][4 * k + 1]; _qp[6].Value = ids[i][4 * k + 2]; _qp[7].Value = ids[i][4 * k + 3]; }
                    else { _qp[4].Value = q.S; _qp[5].Value = q.P; _qp[6].Value = q.O; _qp[7].Value = q.G; }
                    _quad.ExecuteNonQuery();
                }
            }
        tx.Commit();
    }
}

// ------------------------------------------------------------------------------------------------ PostgreSQL

sealed class PgDb(string host, int port) : Db
{
    string _database;
    string _cs;
    public override string Name => "pg";
    string Cs(string database) => $"Host={host};Port={port};Username=obrys;Database={database};Pooling=false;Command Timeout=0;Timeout=30;Maximum Pool Size=1";

    public override void Create(string key)
    {
        _database = "ls_" + key.Replace('-', '_').ToLowerInvariant();
        using (var admin = new NpgsqlConnection(Cs("postgres")))
        {
            admin.Open();
            using (var c = admin.CreateCommand()) { c.CommandText = $"DROP DATABASE IF EXISTS {_database} WITH (FORCE)"; c.ExecuteNonQuery(); }
            using (var c = admin.CreateCommand()) { c.CommandText = $"CREATE DATABASE {_database} TEMPLATE template0 ENCODING 'UTF8' LC_COLLATE 'C' LC_CTYPE 'C'"; c.ExecuteNonQuery(); }
        }
        _cs = Cs(_database);
        Conn = new NpgsqlConnection(_cs);
        Conn.Open();
        Exec("SET work_mem = '64MB'");
    }

    public override string Describe() => $"{Version()} through Npgsql, synchronous_commit={Scalar("SHOW synchronous_commit")}, fsync={Scalar("SHOW fsync")}, shared_buffers={Scalar("SHOW shared_buffers")}, work_mem=64MB (session), max_wal_size={Scalar("SHOW max_wal_size")}, encoding UTF8, collation C, parallel workers per gather={Scalar("SHOW max_parallel_workers_per_gather")}, default TOAST compression={Scalar("SHOW default_toast_compression")}";
    public override string Version() => "PostgreSQL " + ((string)Scalar("SHOW server_version")).Split(' ')[0];

    public override void CreateSchema(Variant v)
    {
        var patch = VariantInfo.IsBlock(v) ? (v == Variant.BlockGz ? "patch bytea NOT NULL, " : "patch text NOT NULL, ") : "";
        Exec($@"CREATE TABLE log_entry (
            epoch integer NOT NULL, sequence bigint NOT NULL, cause text NOT NULL, principal text NOT NULL, profile text NOT NULL, pack_digest text NOT NULL,
            transaction_time bigint NOT NULL, provenance_scope text NOT NULL, {patch} patch_digest bytea NOT NULL,
            PRIMARY KEY (epoch, sequence))");
        // text is compressed by TOAST by default. BlockText keeps the block as it is, so that it is the uncompressed case, and BlockTextToast leaves the default.
        if (v is Variant.BlockText or Variant.BlockGz) Exec("ALTER TABLE log_entry ALTER COLUMN patch SET STORAGE EXTERNAL");
        if (v == Variant.QuadText)
            Exec(@"CREATE TABLE log_quad (
                epoch integer NOT NULL, sequence bigint NOT NULL, ordinal integer NOT NULL, op smallint NOT NULL, s text NOT NULL, p text NOT NULL, o text NOT NULL, g text NOT NULL,
                PRIMARY KEY (epoch, sequence, ordinal), FOREIGN KEY (epoch, sequence) REFERENCES log_entry (epoch, sequence))");
        if (v == Variant.QuadDict)
        {
            Exec("CREATE TABLE term (id integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, text text NOT NULL UNIQUE)");
            Exec(@"CREATE TABLE log_quad (
                epoch integer NOT NULL, sequence bigint NOT NULL, ordinal integer NOT NULL, op smallint NOT NULL,
                s integer NOT NULL REFERENCES term (id), p integer NOT NULL REFERENCES term (id), o integer NOT NULL REFERENCES term (id), g integer NOT NULL REFERENCES term (id),
                PRIMARY KEY (epoch, sequence, ordinal), FOREIGN KEY (epoch, sequence) REFERENCES log_entry (epoch, sequence))");
        }
    }

    public override void CreateHistoryIndexes(Variant v)
    {
        Exec("CREATE INDEX ix_entry_principal_time ON log_entry (principal, transaction_time)");
        if (VariantInfo.IsQuad(v)) Exec("CREATE INDEX ix_quad_sp ON log_quad (s, p)");
    }

    string Tables(Variant? v = null) => "'log_entry','log_quad','term'";

    public override void Settle()
    {
        foreach (var t in new[] { "log_entry", "log_quad", "term" })
        {
            if ((long)Scalar($"SELECT count(*) FROM pg_class WHERE relname='{t}' AND relkind='r'") == 0) continue;
            Exec($"VACUUM (ANALYZE) {t}");
        }
        Exec("CHECKPOINT");
    }

    public override long SizeBytes() => Convert.ToInt64(Scalar($"SELECT COALESCE(sum(pg_total_relation_size(c.oid)), 0) FROM pg_class c WHERE c.relname IN ({Tables()}) AND c.relkind='r'"));

    public override string Breakdown()
    {
        var parts = new List<string>();
        using var c = Cmd("SELECT c.relname, pg_table_size(c.oid), pg_indexes_size(c.oid) FROM pg_class c WHERE c.relname IN ('log_entry','log_quad','term') AND c.relkind='r' ORDER BY 1");
        using var r = c.ExecuteReader();
        while (r.Read()) parts.Add($"{r.GetString(0)} table+toast {r.GetInt64(1) / 1048576.0:0.0} MiB, indexes {r.GetInt64(2) / 1048576.0:0.0} MiB");
        return string.Join("; ", parts);
    }

    public override DbTransaction Begin() => Conn.BeginTransaction();

    public override DbConnection OpenOther()
    {
        var c = new NpgsqlConnection(_cs);
        c.Open();
        return c;
    }

    public override bool IsUniqueViolation(Exception e) => e is PostgresException { SqlState: "23505" };
    public override bool IsForeignKeyViolation(Exception e) => e is PostgresException { SqlState: "23503" };

    public override IBulk NewBulk(Variant v, TermCache terms) => new PgBulk(this, v, terms);

    public override void AfterBulk(Variant v)
    {
        if (v == Variant.QuadDict) Exec("SELECT setval(pg_get_serial_sequence('term', 'id'), COALESCE((SELECT max(id) FROM term), 1))");
    }

    public override Db Fork() => new PgDb(host, port) { _database = _database, _cs = _cs, Conn = OpenOther() };

    public override void Drop()
    {
        Conn?.Dispose(); Conn = null;
        using var admin = new NpgsqlConnection(Cs("postgres"));
        admin.Open();
        using var c = admin.CreateCommand();
        c.CommandText = $"DROP DATABASE IF EXISTS {_database} WITH (FORCE)";
        c.ExecuteNonQuery();
    }
}

sealed class PgBulk(PgDb db, Variant v, TermCache terms) : BulkBase(db, v, terms)
{
    protected override void Write(List<Entry> batch)
    {
        var conn = (NpgsqlConnection)Db.Conn;
        using var tx = conn.BeginTransaction();
        var fresh = V == Variant.QuadDict ? new List<(int, string)>() : null;
        var ids = V == Variant.QuadDict ? Resolve(batch, fresh) : null;
        var cols = VariantInfo.IsBlock(V)
            ? "epoch, sequence, cause, principal, profile, pack_digest, transaction_time, provenance_scope, patch, patch_digest"
            : "epoch, sequence, cause, principal, profile, pack_digest, transaction_time, provenance_scope, patch_digest";
        using (var w = conn.BeginBinaryImport($"COPY log_entry ({cols}) FROM STDIN (FORMAT BINARY)"))
        {
            foreach (var e in batch)
            {
                w.StartRow();
                w.Write(Entry.Epoch, NpgsqlDbType.Integer); w.Write(e.Sequence, NpgsqlDbType.Bigint);
                w.Write(e.M.Cause, NpgsqlDbType.Text); w.Write(e.M.Principal, NpgsqlDbType.Text); w.Write(e.M.Profile, NpgsqlDbType.Text); w.Write(e.M.PackDigest, NpgsqlDbType.Text);
                w.Write(e.M.TimeMs, NpgsqlDbType.Bigint); w.Write(e.M.Scope, NpgsqlDbType.Text);
                if (V == Variant.BlockGz) w.Write(LogPatch.Gzip(e.Patch), NpgsqlDbType.Bytea);
                else if (VariantInfo.IsBlock(V)) w.Write(e.Patch, NpgsqlDbType.Text);
                w.Write(e.Digest, NpgsqlDbType.Bytea);
            }
            w.Complete();
        }
        if (fresh != null && fresh.Count > 0)
            using (var w = conn.BeginBinaryImport("COPY term (id, text) FROM STDIN (FORMAT BINARY)"))
            {
                foreach (var (id, text) in fresh) { w.StartRow(); w.Write(id, NpgsqlDbType.Integer); w.Write(text, NpgsqlDbType.Text); }
                w.Complete();
            }
        if (VariantInfo.IsQuad(V))
            using (var w = conn.BeginBinaryImport("COPY log_quad (epoch, sequence, ordinal, op, s, p, o, g) FROM STDIN (FORMAT BINARY)"))
            {
                for (var i = 0; i < batch.Count; i++)
                {
                    var e = batch[i];
                    for (var k = 0; k < e.Ops.Length; k++)
                    {
                        var op = e.Ops[k]; var q = op.Q;
                        w.StartRow();
                        w.Write(Entry.Epoch, NpgsqlDbType.Integer); w.Write(e.Sequence, NpgsqlDbType.Bigint); w.Write(k, NpgsqlDbType.Integer); w.Write((short)(op.Add ? 1 : 0), NpgsqlDbType.Smallint);
                        if (V == Variant.QuadDict)
                        {
                            w.Write(ids[i][4 * k], NpgsqlDbType.Integer); w.Write(ids[i][4 * k + 1], NpgsqlDbType.Integer); w.Write(ids[i][4 * k + 2], NpgsqlDbType.Integer); w.Write(ids[i][4 * k + 3], NpgsqlDbType.Integer);
                        }
                        else { w.Write(q.S, NpgsqlDbType.Text); w.Write(q.P, NpgsqlDbType.Text); w.Write(q.O, NpgsqlDbType.Text); w.Write(q.G, NpgsqlDbType.Text); }
                    }
                }
                w.Complete();
            }
        tx.Commit();
    }
}
