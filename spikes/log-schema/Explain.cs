// SPDX-License-Identifier: MPL-2.0
using System.Data;

/// <summary>Prints the plan the database chooses for the history queries on a loaded log, with and without the indexes, so a timing can be read against it.</summary>
static class Explain
{
    public static int Run(Options o, string dbName, Variant v, long size)
    {
        var m = new Model(20261205, size);
        using Db db = dbName == "sqlite" ? new SqliteDb(o.Dir) : new PgDb(o.PgHost, o.PgPort);
        db.Create($"explain-{dbName}-{VariantInfo.Name(v)}"); db.CreateSchema(v);
        var bulk = db.NewBulk(v, new TermCache());
        foreach (var e in new LogGen(m).Generate()) { e.Prepare(); bulk.Add(e); }
        bulk.Finish(); db.AfterBulk(v); db.Settle();
        void Plans(string stage)
        {
            Console.WriteLine($"== {dbName} {VariantInfo.Name(v)} {size} {stage}");
            foreach (var (name, sql, ps) in new[] { ("Q1", Queries.Q1Sql(v), new[] { "@s" }), ("Q2", Queries.Q2Sql(v), new[] { "@s", "@p" }), ("Q3", Queries.Q3Sql(v), new[] { "@g", "@e", "@q" }) })
            {
                Console.WriteLine($"-- {name}");
                using var c = db.Cmd((dbName == "sqlite" ? "EXPLAIN QUERY PLAN " : "EXPLAIN ") + sql);
                foreach (var p in ps) { var x = Db.P(c, p, p == "@e" ? DbType.Int32 : p == "@q" ? DbType.Int64 : DbType.String); x.Value = p == "@e" ? 1 : p == "@q" ? 1000L : "<http://example.org/x>"; }
                using var r = c.ExecuteReader();
                while (r.Read()) Console.WriteLine("   " + (dbName == "sqlite" ? r.GetString(3) : r.GetString(0)));
            }
        }
        Plans("without the history indexes");
        db.CreateHistoryIndexes(v); db.Settle();
        Plans("with the history indexes");
        db.Drop();
        return 0;
    }
}
