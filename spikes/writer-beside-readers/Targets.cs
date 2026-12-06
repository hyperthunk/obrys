// SPDX-License-Identifier: MPL-2.0
// What the cases run against: the library's graph and dataset, plain and thread-safe, the same under a lock of our own, readers on a snapshot, and a toy for the self-checks.
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Query;
using VDS.RDF.Query.Datasets;
using VDS.RDF.Update;

namespace WriterBesideReaders;

/// <summary>What a reader may ask. Each lookup is enumerated inside the read that asked for it.</summary>
interface IView
{
    IEnumerable<Triple> WithPredicate(INode p);
    IEnumerable<Triple> WithPredicateObject(INode p, INode o);
    IEnumerable<Triple> WithSubjectPredicate(INode s, INode p);
    /// <summary>Every triple of every graph, as the store's <c>quads</c> reads it.</summary>
    IEnumerable<(IRefNode Graph, Triple Triple)> All();
    SparqlResultSet Query(string text);
}

abstract class Target
{
    public abstract string Name { get; }
    public virtual bool HasSparql => false;
    public virtual bool GraphNamesKept => true;
    public abstract void Load(World w);
    public abstract T Read<T>(Func<IView, T> read);
    public abstract void ApiApply(Batch b, bool increment);
    public virtual void SparqlApply(string text) => throw new NotSupportedException(Name + " has no SPARQL");
    /// <summary>The graphs whose indexes are checked after a run, and whose triples are the final state.</summary>
    public abstract IEnumerable<IGraph> GraphsForCheck();

    public static Target Make(string variant) => variant switch
    {
        "graph" => new GraphTarget(threadSafe: false),
        "tsgraph" => new GraphTarget(threadSafe: true),
        "dataset" => new DatasetTarget(threadSafe: false, locked: false),
        "tsdataset" => new DatasetTarget(threadSafe: true, locked: false),
        "locked" => new DatasetTarget(threadSafe: false, locked: true),
        "snapshot" => new SnapshotTarget(),
        "toy" => new ToyTarget(),
        _ => throw new ArgumentException("unknown variant " + variant),
    };

    protected static long Number(INode n) => long.Parse(((ILiteralNode)n).Value);

    /// <summary>The counter read, retracted and asserted again one higher, through the graph API.</summary>
    protected static void Increment(Func<IEnumerable<Triple>> current, Action<Triple> retract, Action<Triple> assert)
    {
        var found = current().ToList();
        long value = found.Count == 0 ? 0 : found.Max(t => Number(t.Object));
        foreach (var t in found) retract(t);
        assert(new Triple(World.Counter, World.Value, World.Int(value + 1)));
    }
}

/// <summary>One graph holding everything, a plain <see cref="Graph"/> or a <see cref="ThreadSafeGraph"/>.</summary>
sealed class GraphTarget : Target, IView
{
    readonly bool _threadSafe;
    Graph _g;
    public GraphTarget(bool threadSafe) { _threadSafe = threadSafe; }
    public override string Name => _threadSafe ? "tsgraph" : "graph";
    public override bool GraphNamesKept => false;
    public Graph Graph => _g;

    public override void Load(World w) => LoadInto(w, _threadSafe ? new ThreadSafeGraph() : new Graph());

    public void LoadInto(World w, Graph g)
    {
        _g = g;
        _g.Assert(w.Expected(0, 0, 0).Select(x => x.Triple));
    }

    public override T Read<T>(Func<IView, T> read) => read(this);

    public override void ApiApply(Batch b, bool increment)
    {
        _g.Retract(b.Remove);
        _g.Assert(b.Add);
        if (increment) Increment(() => _g.GetTriplesWithSubjectPredicate(World.Counter, World.Value), t => _g.Retract(t), t => _g.Assert(t));
    }

    public override IEnumerable<IGraph> GraphsForCheck() => new[] { _g };
    public IEnumerable<Triple> WithPredicate(INode p) => _g.GetTriplesWithPredicate(p);
    public IEnumerable<Triple> WithPredicateObject(INode p, INode o) => _g.GetTriplesWithPredicateObject(p, o);
    public IEnumerable<Triple> WithSubjectPredicate(INode s, INode p) => _g.GetTriplesWithSubjectPredicate(s, p);
    public IEnumerable<(IRefNode Graph, Triple Triple)> All() => _g.Triples.Select(t => ((IRefNode)null, t));
    public SparqlResultSet Query(string text) => throw new NotSupportedException();
}

/// <summary>
/// A <see cref="TripleStore"/> and an <see cref="InMemoryDataset"/> over it with no union default graph, called as <c>Obrys.Store</c> calls them: a new
/// processor for each query and each update, <c>Flush</c> after an update outside the processor, an assertion by merging a new graph into the store and
/// flushing, a read of every triple by enumerating each graph. The thread-safe form uses <see cref="ThreadSafeTripleStore"/> with <see cref="ThreadSafeGraph"/>s.
/// The locked form is the plain one with a reader-writer lock of our own taken by every read and every write.
/// </summary>
sealed class DatasetTarget : Target, IView
{
    readonly bool _threadSafe, _locked;
    readonly ReaderWriterLockSlim _gate = new(LockRecursionPolicy.NoRecursion);
    TripleStore _store;
    InMemoryDataset _dataset;

    public DatasetTarget(bool threadSafe, bool locked) { _threadSafe = threadSafe; _locked = locked; }
    public override string Name => _locked ? "locked" : _threadSafe ? "tsdataset" : "dataset";
    public override bool HasSparql => true;
    public InMemoryDataset Dataset => _dataset;

    public override void Load(World w)
    {
        _store = _threadSafe ? new ThreadSafeTripleStore() : new TripleStore();
        IGraph def = _threadSafe ? new ThreadSafeGraph() : new Graph();
        IGraph vocab = _threadSafe ? new ThreadSafeGraph(World.VocabGraph) : new Graph(World.VocabGraph);
        foreach (var (g, t) in w.Expected(0, 0, 0)) (g == null ? def : vocab).Assert(t);
        _store.Add(def);
        _store.Add(vocab);
        _dataset = new InMemoryDataset(_store, false);
    }

    public override T Read<T>(Func<IView, T> read)
    {
        if (!_locked) return read(this);
        _gate.EnterReadLock();
        try { return read(this); }
        finally { _gate.ExitReadLock(); }
    }

    void Write(Action write)
    {
        if (!_locked) { write(); return; }
        _gate.EnterWriteLock();
        try { write(); }
        finally { _gate.ExitWriteLock(); }
    }

    /// <summary>As <c>Merge</c> in <c>Obrys.Store</c>: the triples into a new graph, the graph merged into the store, then a flush.</summary>
    void Merge(IEnumerable<Triple> ts)
    {
        var made = new Graph();
        made.Assert(ts);
        _store.Add(made, true);
        _dataset.Flush();
    }

    public override void ApiApply(Batch b, bool increment) => Write(() =>
    {
        var def = _store[(IRefNode)null];
        def.Retract(b.Remove);
        Merge(b.Add);
        if (increment) Increment(() => def.GetTriplesWithSubjectPredicate(World.Counter, World.Value), t => def.Retract(t), t => Merge(new[] { t }));
    });

    /// <summary>As <c>runUpdate</c>: a new processor, the command set, then a flush.</summary>
    public override void SparqlApply(string text)
    {
        var parsed = new SparqlUpdateParser(SparqlQuerySyntax.Sparql_1_1).ParseFromString(text);
        Write(() =>
        {
            new LeviathanUpdateProcessor(_dataset).ProcessCommandSet(parsed);
            _dataset.Flush();
        });
    }

    public override IEnumerable<IGraph> GraphsForCheck() => _store.Graphs.ToList();
    public IEnumerable<Triple> WithPredicate(INode p) => _store.GetTriplesWithPredicate(p);
    public IEnumerable<Triple> WithPredicateObject(INode p, INode o) => _store.GetTriplesWithPredicateObject(p, o);
    public IEnumerable<Triple> WithSubjectPredicate(INode s, INode p) => _store.GetTriplesWithSubjectPredicate(s, p);
    public IEnumerable<(IRefNode Graph, Triple Triple)> All() => _store.Graphs.SelectMany(g => g.Triples.Select(t => (g.Name, t)));

    /// <summary>As <c>runQuery</c>: parsed, then a new processor over the dataset.</summary>
    public SparqlResultSet Query(string text)
    {
        var parsed = new SparqlQueryParser(SparqlQuerySyntax.Sparql_1_1).ParseFromString(text);
        using var processor = new LeviathanQueryProcessor(_dataset);
        return (SparqlResultSet)processor.ProcessQuery(parsed);
    }
}

/// <summary>Readers on an immutable copy, swapped in when a write commits. The writer changes a master graph that no reader sees, then copies it whole into a new indexed graph and publishes that.</summary>
sealed class SnapshotTarget : Target
{
    readonly object _writer = new();
    Graph _master;
    Graph _current;
    public override string Name => "snapshot";
    public override bool GraphNamesKept => false;

    public override void Load(World w)
    {
        _master = new Graph();
        _master.Assert(w.Expected(0, 0, 0).Select(x => x.Triple));
        Publish();
    }

    void Publish()
    {
        var copy = new Graph();
        copy.Assert(_master.Triples.ToList());
        Volatile.Write(ref _current, copy);
    }

    public override T Read<T>(Func<IView, T> read) => read(new SnapshotView(Volatile.Read(ref _current)));

    public override void ApiApply(Batch b, bool increment)
    {
        lock (_writer)
        {
            _master.Retract(b.Remove);
            _master.Assert(b.Add);
            if (increment) Increment(() => _master.GetTriplesWithSubjectPredicate(World.Counter, World.Value), t => _master.Retract(t), t => _master.Assert(t));
            Publish();
        }
    }

    public override IEnumerable<IGraph> GraphsForCheck() => new[] { Volatile.Read(ref _current) };

    sealed class SnapshotView(Graph g) : IView
    {
        public IEnumerable<Triple> WithPredicate(INode p) => g.GetTriplesWithPredicate(p);
        public IEnumerable<Triple> WithPredicateObject(INode p, INode o) => g.GetTriplesWithPredicateObject(p, o);
        public IEnumerable<Triple> WithSubjectPredicate(INode s, INode p) => g.GetTriplesWithSubjectPredicate(s, p);
        public IEnumerable<(IRefNode Graph, Triple Triple)> All() => g.Triples.Select(t => ((IRefNode)null, t));
        public SparqlResultSet Query(string text) => throw new NotSupportedException();
    }
}

/// <summary>A list of triples with no lock, which yields the processor between the steps of a write. The self-checks run the harness on it, where torn reads and lost updates must be found.</summary>
sealed class ToyTarget : Target, IView
{
    readonly List<Triple> _triples = new();
    public override string Name => "toy";
    public override bool GraphNamesKept => false;
    public override void Load(World w) => _triples.AddRange(w.Expected(0, 0, 0).Select(x => x.Triple));
    public override T Read<T>(Func<IView, T> read) => read(this);

    public override void ApiApply(Batch b, bool increment)
    {
        foreach (var t in b.Remove) { _triples.Remove(t); Thread.Yield(); }
        foreach (var t in b.Add) { _triples.Add(t); Thread.Yield(); }
        if (increment)
        {
            var found = Scan(t => t.Subject.Equals(World.Counter) && t.Predicate.Equals(World.Value)).ToList();
            Thread.Yield();
            long value = found.Count == 0 ? 0 : found.Max(t => Number(t.Object));
            Thread.Sleep(0);
            foreach (var t in found) _triples.Remove(t);
            _triples.Add(new Triple(World.Counter, World.Value, World.Int(value + 1)));
        }
    }

    /// <summary>An index loop, so that a reader sees what the list holds at each step and seldom throws.</summary>
    List<Triple> Scan(Func<Triple, bool> keep)
    {
        var found = new List<Triple>();
        for (int i = 0; i < _triples.Count; i++)
        {
            Triple t;
            try { t = _triples[i]; } catch (ArgumentOutOfRangeException) { break; }
            if (t != null && keep(t)) found.Add(t);
        }
        return found;
    }

    public override IEnumerable<IGraph> GraphsForCheck()
    {
        var g = new Graph();
        g.Assert(_triples.ToList());
        return new[] { g };
    }

    public IEnumerable<Triple> WithPredicate(INode p) => Scan(t => t.Predicate.Equals(p));
    public IEnumerable<Triple> WithPredicateObject(INode p, INode o) => Scan(t => t.Predicate.Equals(p) && t.Object.Equals(o));
    public IEnumerable<Triple> WithSubjectPredicate(INode s, INode p) => Scan(t => t.Subject.Equals(s) && t.Predicate.Equals(p));
    public IEnumerable<(IRefNode Graph, Triple Triple)> All() => Scan(_ => true).Select(t => ((IRefNode)null, t));
    public SparqlResultSet Query(string text) => throw new NotSupportedException();
}
