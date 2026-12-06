// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;

/// <summary>
/// A copy of the rule in <c>Dataset</c> of <c>src/Obrys.Store/SparqlEngine.fs</c>, not the store's code. One <see cref="ReaderWriterLockSlim"/> that refuses recursion. A write excludes every reader and every other write, and readers run together.
/// Each entry is timed, the wait to enter and the time held. With <see cref="NoLock"/> set it takes no lock at all, which is the seeded fault that shows the checks can fail.
/// </summary>
sealed class Gate
{
    readonly ReaderWriterLockSlim _lock = new(LockRecursionPolicy.NoRecursion);
    public bool NoLock;

    public readonly struct Timing(long wait, long hold)
    {
        public long Wait { get; } = wait;
        public long Hold { get; } = hold;
    }

    public T Read<T>(Func<T> body, out Timing timing)
    {
        var start = Stopwatch.GetTimestamp();
        if (!NoLock) _lock.EnterReadLock();
        var entered = Stopwatch.GetTimestamp();
        try { return body(); }
        finally
        {
            if (!NoLock) _lock.ExitReadLock();
            timing = new Timing(entered - start, Stopwatch.GetTimestamp() - entered);
        }
    }

    public T Write<T>(Func<T> body, out Timing timing)
    {
        var start = Stopwatch.GetTimestamp();
        if (!NoLock) _lock.EnterWriteLock();
        var entered = Stopwatch.GetTimestamp();
        try { return body(); }
        finally
        {
            if (!NoLock) _lock.ExitWriteLock();
            timing = new Timing(entered - start, Stopwatch.GetTimestamp() - entered);
        }
    }
}
