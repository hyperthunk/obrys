// SPDX-License-Identifier: MPL-2.0
// Single-threaded probes of what the source says, where a claim can be run directly.
using System.Reflection;
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Update;

namespace WriterBesideReaders;

static class Probes
{
    public static void Run(int size)
    {
        Program.Say();
        Program.Say("PROBES");
        var w = World.Build(Math.Min(size, 20_000), 20261206);

        // P1. The dataset's own lock refuses recursion, so a caller cannot hold it around a processor call.
        {
            var t = new DatasetTarget(false, false);
            t.Load(w);
            var ds = t.Dataset;
            Program.Say($"  P1 InMemoryDataset.Lock recursion policy: {ds.Lock.RecursionPolicy}");
            ds.Lock.EnterReadLock();
            try
            {
                using var p = new LeviathanQueryProcessor(ds);
                p.ProcessQuery(new SparqlQueryParser().ParseFromString(World.GenQueryText));
                Program.Say("  P1 a query with the dataset's read lock already held on the thread: ran");
            }
            catch (Exception e) { Program.Say($"  P1 a query with the dataset's read lock already held on the thread: {e.GetType().Name}: {e.Message}"); }
            // The processor enters the lock inside its try, so when entering fails its finally exits a hold it never took, which is the caller's.
            Program.Say($"  P1 after it the caller's read lock is {(ds.Lock.IsReadLockHeld ? "still held" : "no longer held, released by the processor")}");
            if (ds.Lock.IsReadLockHeld) ds.Lock.ExitReadLock();
            ds.Lock.EnterWriteLock();
            try
            {
                new LeviathanUpdateProcessor(ds).ProcessCommandSet(new SparqlUpdateParser().ParseFromString(World.IncrementText));
                Program.Say("  P1 an update with the dataset's write lock already held on the thread: ran");
            }
            catch (Exception e) { Program.Say($"  P1 an update with the dataset's write lock already held on the thread: {e.GetType().Name}: {e.Message}"); }
            Program.Say($"  P1 after it the caller's write lock is {(ds.Lock.IsWriteLockHeld ? "still held" : "no longer held, released by the processor")}");
            if (ds.Lock.IsWriteLockHeld) ds.Lock.ExitWriteLock();
        }

        // P2. The dataset's active and default graphs are kept per thread, in a type of VDS.Common.
        {
            var field = typeof(BaseDataset).GetField("_activeGraph", BindingFlags.NonPublic | BindingFlags.Instance);
            var type = field?.FieldType;
            Program.Say($"  P2 BaseDataset._activeGraph is {type?.FullName?.Split('[')[0]} from {type?.Assembly.GetName().Name} {type?.Assembly.GetName().Version}");
            var inner = type?.GetFields(BindingFlags.NonPublic | BindingFlags.Instance).Select(f => f.Name + ": " + f.FieldType.Name);
            Program.Say($"  P2 its fields: {string.Join(", ", inner ?? Array.Empty<string>())}");
        }

        // P3. A command set that fails part way is undone, and a reader by the graph API can see the part that ran before the undo.
        foreach (var failing in new[]
                 {
                     $"CREATE GRAPH <{World.Ex}graph/vocab>",
                     $"DROP GRAPH <{World.Ex}graph/missing>",
                     $"ADD <{World.Ex}graph/missing> TO DEFAULT",
                 })
        {
            var t = new DatasetTarget(false, false);
            t.Load(w);
            var text = World.UpdateText(w.BatchA(1), World.G) + " ;\n" + failing;
            string outcome;
            try { t.SparqlApply(text); outcome = "no exception"; }
            catch (Exception e) { outcome = e.GetType().Name + ": " + e.Message; }
            Program.Say($"  P3 four operations then `{failing}`: {outcome}. Afterwards the state is {(After.FinalState(t, w, 0, 0, 0) == "same" ? "generation 0, so the set was undone" : After.FinalState(t, w, 1, 0, 0) == "same" ? "generation 1, so the set was kept" : "neither: " + After.FinalState(t, w, 0, 0, 0))}");
        }

        // P4. While the dataset's write lock is held, as it is for the whole of a command set, a reader by SPARQL waits and a reader by the graph API does not.
        {
            var t = new DatasetTarget(false, false);
            t.Load(w);
            var ds = t.Dataset;
            // Hold the dataset's write lock on another thread, as a running update would, and ask both readers.
            var held = new ManualResetEventSlim();
            var release = new ManualResetEventSlim();
            var holder = new Thread(() => { ds.Lock.EnterWriteLock(); held.Set(); release.Wait(); ds.Lock.ExitWriteLock(); }) { IsBackground = true };
            holder.Start();
            held.Wait();
            var api = Readers.ReadLookup(t);
            var sparql = Task.Run(() => Readers.ReadSparqlGen(t));
            bool finishedWhileHeld = sparql.Wait(1000);
            release.Set();
            sparql.Wait(10_000);
            Program.Say($"  P4 with the dataset's write lock held elsewhere: the graph API read ran ({(api.Ok ? "generation " + api.Generation : api.Detail)}), the SPARQL read {(finishedWhileHeld ? "did not wait" : "waited until the lock was released")}");
        }
    }
}
