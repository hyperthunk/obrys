<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: a writer beside readers on dotNetRDF's in-memory graph and dataset

**Run:** 2026-12-06, dotNetRdf.Core 3.5.2 (the in-memory `Graph`, `TripleStore` and `InMemoryDataset`, Leviathan), .NET SDK 10.0.404 and runtime 10.0.15, Linux, 4 cores, workstation GC. Written by an agent.
**For:** OB-3b in the [foundations plan](../../docs/developer/plans/foundations.md), [OB-KDR-006](../../docs/architecture/decisions/OB-KDR-006-dotnetrdf.md) and its addendum of 2026-12-06, and the open question "Writer beside readers" in [OB-KDR-008](../../docs/architecture/decisions/OB-KDR-008-storage-log-of-changes.md).

## Question

Are dotNetRDF 3.5.2's in-memory graph and dataset safe with one writer beside readers, and with two writers, and what rule must `Obrys.Store` keep. Safe means that no call raises, that no call hangs, that a reader sees the state before a write or after it and never part of it, that no write is lost, and that the indexes agree with the triples afterwards.

## Part A, what the source says

Every line number is in a clone of the dotNetRDF repository at the tag `v3.5.2`, under `Libraries/dotNetRdf.Core`, and in a clone of VDS.Common at `v3.0.1` for the one type it supplies.

### The plain graph

- `Graph` documents itself as unsafe when one or more threads may modify it (`Core/Graph.cs:36`). `Assert` of one triple is at `:187`, and `Assert` of several loops over them one at a time (`:203`). `Retract` is at `:213` and `:227`.
- Its collection is `TreeIndexedTripleCollection`. `Add` puts the triple in the main dictionary, counts it and then indexes it (`Core/AbstractIndexedTripleCollection.cs:97`, `:114`, `:115`), and `Delete` unindexes it (`:150`, `:162`). Nothing takes a lock.
- The six indexes are AVL `MultiDictionary`s of `HashSet<Triple>` (`Core/TreeIndexedTripleCollection.cs:45` to `:53`), updated by `IndexAsserted` (`:171`) and `UnindexAsserted` (`:249`). A lookup returns the live `HashSet` of the index, for example `WithPredicate` at `:361` and `:369`, `WithPredicateObject` at `:399` and `:408`, and `WithSubjectPredicate` at `:439` and `:448`. A reader that enumerates it while a writer changes it is enumerating the writer's set.
- `GraphCollection.Add(g, merge)` merges into the graph of the same name (`Core/GraphCollection.cs:88` to `:110`, the merge at `:96`), and `Merge` asserts triple by triple (`Core/BaseGraph.cs:572` to `:597`). The union lookups of `TripleStore` are lazy LINQ over the graphs (`Core/TripleStore.cs:144` to `:148`).

### The thread-safe types

- `ThreadSafeGraph` "should be safe for almost any concurrent read and write access scenario" (`Core/ThreadSafeGraph.cs:37`). Its lock is a `ReaderWriterLockSlim` that allows recursion (`:45`). `Assert` takes the write lock for one call (`:135` to `:146`), so `Assert` of several triples (`:152`) and `Retract` (`:170`, `:187`) hold it per call and never across a batch the caller makes of several calls. The lookups take the read lock (`:378` to `:528`), and `GetTriplesWithSubjectPredicate` and `GetTriplesWithPredicateObject` are not overridden.
- `ThreadSafeTripleCollection` takes its write lock per triple in `Add` (`Core/ThreadSafeTripleCollection.cs:94` to `:104`) and copies each lookup into a `List` under its read lock (for example `:496` to `:509`, and the enumerator at `:225` to `:238`).
- `ThreadSafeTripleStore` wraps the graph collection and nothing else (`Core/ThreadSafeTripleStore.cs:32` to `:39`), with a lock in `ThreadSafeGraphCollection` (`Core/ThreadSafeGraphCollection.cs:38` to `:43`).

### The dataset

- `InMemoryDataset` implements `IThreadSafeDataset` (`Query/Datasets/InMemoryDataset.cs:37` to `:39`). Its `Lock` is a `ReaderWriterLockSlim` with the default policy, which refuses recursion (`:113`). Its graph methods take no lock (`:266` to `:397`), nor does its flush (`:404`). The interface remarks that nothing makes a consumer respect the lock (`Query/Datasets/IThreadSafeDataset.cs:32` to `:42`).
- `BaseTransactionalDataset` keeps a `List` of actions and a `TripleStore` of the graphs being modified, with no lock (`Query/Datasets/BaseTransactionalDataset.cs:47`, `:48`). `GetModifiableGraph` is at `:216`, `Flush` at `:245` to `:278` and `Discard` at `:286` to `:332`.
- The graph an update modifies is a `GraphPersistenceWrapper`. Its `Assert` and `Retract` change the underlying graph at once and record an action (`Core/GraphPersistenceWrapper.cs:181`, `:210`), and `Discard` reverses the recorded actions (`:1140` to `:1166`). A failed command set is undone after its earlier commands were already visible in the graph.
- The active and default graphs are kept per thread (`Query/Datasets/BaseDataset.cs:43` to `:59`) in VDS.Common's `ThreadIsolatedReference`, a `Dictionary<int, T>` keyed by the managed thread id (`src/References/ThreadIsolatedReference.cs:48`, `:81`) and guarded by a monitor (`:80`, `:101`).

### The processors

- `LeviathanQueryProcessor` takes the dataset's `Lock` when the dataset is an `IThreadSafeDataset` (`Query/LeviathanQueryProcessor.cs:177`). It enters the read lock inside its `try` (`:178`, `:180`) and exits it in the `finally` (`:318`), so when entering fails, the `finally` exits a hold it never took, which is the caller's. It also has a lock of its own per processor (`:67`).
- `LeviathanUpdateProcessor.ProcessCommandSet` holds the write lock for the whole set (`Update/LeviathanUpdateProcessor.cs:479`, inside the `try`), flushes before (`:484`) and after (`:503`), discards on any exception when `AutoCommit` is on (`:515`), which is the default (`Update/LeviathanUpdateOptions.cs:45`), and exits at `:529`. A single command checks whether the write lock is held (`:386` to `:388`, `:458`). Its `Flush` and `Discard` are at `:95` to `:108`.

### What follows from the source

The engine's lock covers its two processors and nothing else. A query and an update exclude each other, and a merge, a flush and every graph-API read or write take no lock at all. The thread-safe types lock each call and never a batch, so they can stop an exception and cannot stop a reader seeing half a batch. A caller cannot hold the dataset's lock around a processor, since the lock refuses recursion, and the processor then releases the caller's hold. These were the hypotheses the measurements below test.

## Part B, what we measured

### Method

The data is invented, domain neutral and under `example.org`, a pure function of a seed (20261206) and a size. A concept hierarchy has a root and two sides, each five levels of three children, 3,642 triples in the named graph `graph/vocab`. Assets of ten triples each are classified under it in the default graph. At the default size of about 50,000 triples there are 4,615 assets and 49,993 triples.

Each write is a batch that keeps two invariants a reader checks in one read.

- **Generations.** 100 slots carry `genA` with one generation number. A batch retracts all 100 and then asserts all 100 with the next number.
- **Sides.** 50 movers sit together under a leaf of the left side or a leaf of the right side, so the assets under the two sides are (L0, R0) or (L0 - 50, R0 + 50) and nothing else. A batch moves them between the generation numbers' retraction and assertion.

A reader that sees anything else has seen part of a write. Writer B has its own 100 slots on `genB`. With two writers, each batch also increments a shared counter by reading it and writing it back, so a lost update shows as a counter below the number of batches.

| Reader | How |
|---|---|
| lookup | `GetTriplesWithPredicate(genA)`, the count and the generation numbers |
| walk | breadth first down `skos:broader` from each side, counting the assets classified under it |
| copy | every triple, checked against both invariants and against each other |
| sparql-gen | `COUNT`, `MIN` and `MAX` over `genA` |
| sparql-sides | the assets per side, through `GRAPH <graph/vocab>` |

| Writer | How |
|---|---|
| api | the graph API. On a dataset, as `Obrys.Store` did, a retract on the default graph and a merge of a new graph through `TripleStore.Add(g, true)`, then `Flush` |
| sparql | one command set of four operations, `DELETE DATA`, `DELETE DATA`, `INSERT DATA`, `INSERT DATA`, through a new `LeviathanUpdateProcessor`, then `Flush`. With two writers a `DELETE`/`INSERT`/`WHERE` with `BIND` increments the counter in the same set |

| Target | What it is |
|---|---|
| graph | a plain `Graph` |
| tsgraph | a `ThreadSafeGraph` |
| dataset | an `InMemoryDataset` over a `TripleStore`, as `Obrys.Store` held it |
| tsdataset | the same over a `ThreadSafeTripleStore` of `ThreadSafeGraph`s |
| locked | the dataset with a `ReaderWriterLockSlim` of our own around every read and every write, the rule proposed |
| snapshot | a master graph copied into a new graph after each batch and published with a volatile write. Readers read the published copy and take no lock |

After each run, the final state is compared with the state the model gives for the batches the writers report, and the indexes are checked. Six lookups are compared with a full scan, the counts with the scan, and every triple of the model is probed.

Each run is a child process. It has a watchdog that prints `HANG` and exits when a thread is still running 30 seconds after the writing ends, and the parent kills a child that outlives its own timeout.

The run checks its detectors first and stops with `SELF CHECKS FAILED` if one is blind.

- every reader fails on a state half way through a batch, and passes at generations 0 and 1, on every target
- the final-state check catches a lost batch, the SPARQL batch and the increment check pass, and a dropped triple is caught
- the index check finds a subclass of `TreeIndexedTripleCollection` that skips indexing one triple
- a deliberately unsafe toy target (an unlocked list) shows torn reads and a lost update
- a deadlock made on purpose is caught by the watchdog, and a hang with no watchdog is killed by the parent

| File | Holds |
|---|---|
| `World.cs` | the data, the batches, the model state and the SPARQL text |
| `Targets.cs` | the six targets and the toy |
| `Checks.cs` | the readers, the final-state check and the index check |
| `Run.cs` | the cases and one run in a child process, with the watchdog |
| `SelfChecks.cs` | the checks of the detectors |
| `Probes.cs` | four single-thread probes of claims in Part A |
| `Costs.cs` | what each target costs, with no writer and per write |
| `Program.cs` | the harness. It writes `results.txt`, which git ignores |

```bash
DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 mise exec dotnet@10.0 -- dotnet run --project spikes/writer-beside-readers -c Release -- all
```

`all` runs the self-checks, the probes, the matrix (20 runs a cell, 1,000 ms of writing a run and 5,000 for the snapshot, about 50,000 triples) and the costs. It took 1,794 s on 4 cores and ends with `DONE in N s`. Other modes are `selfcheck`, `probes`, `matrix` and `costs`, with `--runs`, `--duration` (ms), `--size` (triples), `--cases` and `--variants`.

### The self-checks

All passed. Every reader failed half way through a batch and passed at generations 0 and 1 on every target. The final-state check caught a lost batch, a dropped triple was caught with 1 missing, and the index check reported "subject lookup for …counter gives 0, the scan 1" on the faulty collection. The toy gave torn reads in 2,325 of 2,351 reads and a lost update, in 3 of 3 runs. The deadlock gave `HANG` through the watchdog, and the hang with no watchdog was killed at 10.0 s.

### The probes

| Probe | Found |
|---|---|
| P1 | The dataset's `Lock` has the policy `NoRecursion`. A query run while the caller holds the read lock, and an update run while it holds the write lock, each raised `LockRecursionException`, and afterwards the caller's lock was no longer held, released by the processor |
| P2 | `BaseDataset._activeGraph` is `VDS.Common.References.ThreadIsolatedReference` from VDS.Common 3.0.1, with the fields `_refs` (a `Dictionary`) and `_init` |
| P3 | four operations followed by a failing `CREATE GRAPH` of an existing graph, a `DROP GRAPH` of a missing one, or an `ADD` from a missing one, each raised `SparqlUpdateException`, and the set was undone to generation 0 |
| P4 | with the dataset's write lock held on another thread, as it is for a whole command set, a graph-API read ran at once and read generation 0, and a SPARQL read waited until the lock was released |

### The matrix

20 runs a cell, about 50,000 triples, 1,000 ms of writing a run, 5,000 ms for the snapshot. Batches are the whole batches the writers applied over the 20 runs. A bad read saw a state no whole batch gives. "None seen" is the absence of a failure in these runs and not a proof.

| Case | Target | Batches | Reads (bad) | Seen |
|---|---|---|---|---|
| api-rw | graph | 2,867 | lookup 3,839,529 (3,603,168), walk 4,815 (1,753), copy 78,249 (0) | exception in 20, torn read in 20 |
| api-rw | tsgraph | 656 | lookup 36,083 (10,475), walk 149 (63), copy 109 (97) | torn read in 20 |
| api-rw | dataset | 1,911 | lookup 845,631 (741,926), walk 630 (368), copy 51,184 (0) | exception in 20, torn read in 20 |
| api-rw | tsdataset | 637 | lookup 92,135 (76,460), walk 88 (50), copy 110 (91) | torn read in 20 |
| api-rw | locked | 529 | lookup 39,526 (0), walk 523 (0), copy 142 (0) | none seen in 20 |
| api-rw | snapshot | 138 | lookup 21,393,274 (0), walk 54,941 (0), copy 661 (0) | none seen in 20 |
| sparql-rw | dataset | 297 | sparql-gen 2,186 (0), sparql-sides 315 (0) | none seen in 20 |
| sparql-rw | tsdataset | 297 | sparql-gen 2,362 (0), sparql-sides 315 (0) | none seen in 20 |
| sparql-rw | locked | 333 | sparql-gen 2,792 (0), sparql-sides 353 (0) | none seen in 20 |
| api-read-sparql-write | dataset | 629 | lookup 607,581 (248,297), walk 805 (362), copy 20,133 (0) | exception in 20, torn read in 20 |
| api-read-sparql-write | tsdataset | 334 | lookup 225,207 (79,238), walk 345 (184), copy 122 (55) | torn read in 20 |
| api-read-sparql-write | locked | 379 | lookup 204,103 (0), walk 542 (0), copy 145 (0) | none seen in 20 |
| sparql-read-api-write | dataset | 2,463 | sparql-gen 19,368 (12,314), sparql-sides 1,899 (35) | exception in 20, torn read in 20 |
| sparql-read-api-write | tsdataset | 2,712 | sparql-gen 14,002 (12,666), sparql-sides 256 (168) | torn read in 20 |
| sparql-read-api-write | locked | 378 | sparql-gen 399 (0), sparql-sides 391 (0) | none seen in 20 |
| api-ww | graph | 386 | none | exception in 20, index disagrees in 19 |
| api-ww | tsgraph | 7,592 | none | lost or extra write in 20 |
| api-ww | dataset | 1,240 | none | exception in 20, index disagrees in 20 |
| api-ww | tsdataset | 4,020 | none | lost or extra write in 20 |
| api-ww | locked | 4,526 | none | none seen in 20 |
| sparql-ww | dataset | 1,701 | none | none seen in 20 |
| sparql-ww | tsdataset | 1,599 | none | none seen in 20 |
| sparql-ww | locked | 1,632 | none | none seen in 20 |
| mixed-ww | dataset | 614 | none | exception in 20, index disagrees in 20 |
| mixed-ww | tsdataset | 2,637 | none | exception in 10, lost or extra write in 10 |
| mixed-ww | locked | 3,382 | none | none seen in 20 |

No hang was seen in any cell. The exceptions, with the frames the run printed.

- **A reader beside a graph-API writer** on the plain graph and the dataset. `InvalidOperationException` ("Collection was modified") from the enumerator of an index's `HashSet`, in the copy (78,238 of 78,249 copies on the graph, 51,173 of 51,184 on the dataset, so a copy that did not throw was rare, and each that finished was whole) and in the lookup (75,423 on the graph, 36,820 on the dataset). `NullReferenceException` in `MultiDictionary.TryGetValue` and `BinaryTree.Find` under `TreeIndexedTripleCollection.WithPredicate`, which is a lookup in a tree being rebalanced.
- **A graph-API reader beside a SPARQL writer** on the dataset. The same, 20,122 copies and 13,163 lookups, since the processor's write lock is not one the graph API takes.
- **A SPARQL reader beside a graph-API writer** on the dataset. `InvalidOperationException` in `SparqlEvaluationContext.Evaluate` under `LeviathanQueryProcessor.ProcessTriplePattern` (5,036 for sparql-gen, 1,603 and 245 for sparql-sides), and one `NullReferenceException` in `TriplePattern.Evaluate`. These escape a caller that catches only `RdfException`, as `runQuery` did.
- **Two graph-API writers** on the graph and the dataset. `IndexOutOfRangeException` in `Dictionary.TryInsert` under `MultiDictionary.Add` in both writers, `ArgumentException` for a duplicate key, and `NullReferenceException` in `BinaryTree.Find` under `UnindexSimple`. Afterwards the indexes disagreed with the triples, for example "the count says 49858 and the scan gives 49857".
- **A graph-API writer and a SPARQL writer** on the dataset. `IndexOutOfRangeException` under `MultiDictionary.Add` from both. On the thread-safe dataset, `NullReferenceException` in `GraphPersistenceWrapper.Flush` under `BaseTransactionalDataset.Flush` from the merge, and in `GraphPersistenceWrapper.Discard` under `ProcessCommandSet`, an `RdfException` "graph … does not exist" in `GetModifiableGraph`, an `ArgumentNullException` "Parent cannot be null", and an `ArgumentOutOfRangeException` in `List.get_Item` under `GraphPersistenceWrapper.Flush`. The merge's flush takes no lock, so it races the processor over the transaction's unlocked list and store.

### The costs

At 49,993 triples. Medians in milliseconds of one thread with no writer, except where stated. The four readers are two threads of lookups and two of walks for two seconds, with no writer. One run, one machine, never a pass condition.

| Target | Load | Lookup | Walk | Copy | sparql-gen | sparql-sides | Lookups a second, four readers | Walks a second, four readers | A batch by the graph API | A batch by SPARQL |
|---|---|---|---|---|---|---|---|---|---|---|
| dataset | 0.46 s | 0.008 | 1.701 | 24.836 | 0.172 | 10.509 | 382,193 | 538 | 0.616 | 2.220 |
| tsdataset | 0.19 s | 0.002 | 2.867 | 26.102 | 0.159 | 9.725 | 318,927 | 360 | 1.033 | 2.365 |
| locked | 0.12 s | 0.003 | 1.707 | 22.931 | 0.186 | 11.506 | 363,592 | 470 | 0.569 | 2.075 |
| snapshot | 0.33 s | 0.002 | 0.340 | 21.931 | | | 1,147,918 | 6,296 | 453.922, the batch and a copy | |

A copy of every triple into a list took 20.368 ms, and into a new indexed graph 384.023 ms, which holds 55 MiB, 1,148 bytes a triple. The snapshot holds every triple in one `Graph`, where the other targets read the union of two graphs through `TripleStore`, which plausibly explains its faster walk. We did not profile it.

### At about a million triples

A subset at 999,993 triples, 3 runs a cell and 3,000 ms of writing a run, with the command below. The matrix took 935 s and the costs 256 s.

```bash
DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 mise exec dotnet@10.0 -- dotnet run --project spikes/writer-beside-readers -c Release -- matrix --runs 3 --duration 3000 --size 1000000 --cases api-rw,sparql-rw,api-read-sparql-write,api-ww --variants dataset,locked
DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 mise exec dotnet@10.0 -- dotnet run --project spikes/writer-beside-readers -c Release -- costs --size 1000000
```

| Case | Target | Batches | Reads (bad) | Seen |
|---|---|---|---|---|
| api-rw | dataset | 1,667 | lookup 482,964 (442,414), walk 288 (153), copy 20,647 (0) | exception in 3, torn read in 3 |
| api-rw | locked | 326 | lookup 32,675 (0), walk 316 (0), copy 9 (0) | none seen in 3 |
| sparql-rw | dataset | 15 | sparql-gen 93 (0), sparql-sides 15 (0) | none seen in 3 |
| sparql-rw | locked | 12 | sparql-gen 51 (0), sparql-sides 15 (0) | none seen in 3 |
| api-read-sparql-write | dataset | 667 | lookup 444,942 (212,537), walk 366 (185), copy 9,061 (0) | exception in 3, torn read in 3 |
| api-read-sparql-write | locked | 199 | lookup 147,994 (0), walk 259 (0), copy 9 (0) | none seen in 3 |
| api-ww | dataset | 1,225 | none | exception in 3, index disagrees in 3 |
| api-ww | locked | 3,783 | none | none seen in 3 |

The verdicts are those at 50,000 triples, with the same exceptions. The SPARQL cases ran few batches, since `sparql-sides` takes about half a second at this size, so they are weaker evidence than at 50,000.

| Target | Load | Lookup | Walk | Copy | sparql-gen | sparql-sides | Lookups a second, four readers | Walks a second, four readers | A batch by the graph API | A batch by SPARQL |
|---|---|---|---|---|---|---|---|---|---|---|
| dataset | 8.42 s | 0.009 | 11.789 | 619.728 | 0.766 | 465.794 | 535,553 | 522 | 1.024 | 4.407 |
| tsdataset | 7.18 s | 0.005 | 10.722 | 770.442 | 0.622 | 382.278 | 283,718 | 166 | 0.931 | 3.286 |
| locked | 9.42 s | 0.002 | 2.362 | 649.093 | 0.945 | 462.366 | 491,648 | 485 | 1.915 | 5.603 |
| snapshot | 14.66 s | 0.002 | 0.678 | 1,236.463 | | | 906,562 | 2,451 | 8,183.464, the batch and a copy | |

A copy of every triple into a list took 425.567 ms, and into a new indexed graph 10,473.306 ms, which holds 1,044 MiB, 1,094 bytes a triple. One run on one machine. The walk of the dataset and of the locked dataset differ by five times on the same graph and code, which says how noisy a single median is here, and the batch costs of the two differ by about two times the other way. So these figures show the order of each cost and not a difference between the dataset and the locked dataset. A snapshot commit costs about 8 s at this size.

## Findings

1. **The plain graph and the dataset are unsafe with one writer beside readers**, by any pairing of the graph API and SPARQL except SPARQL on both sides. A reader raises, sees part of a write, or both, in every run.
2. **SPARQL beside SPARQL is safe in these runs**, for one writer beside readers and for two writers, because both processors take the dataset's lock and an update holds it for a whole command set (P4). That holds only while every reader and writer goes through a processor.
3. **The graph API takes no lock on the dataset**, so a merge, a flush or a read of the graphs beside a processor is unsafe (the cross cases and mixed-ww).
4. **Two graph-API writers corrupt the indexes** on the plain graph and the dataset. The indexes then disagree with the triples, so the damage outlives the run.
5. **The thread-safe types stop the exceptions on one writer and stop nothing else.** A reader still sees half a batch, a read-modify-write still loses updates, and a graph-API writer beside a SPARQL writer still races the transaction.
6. **The dataset's lock cannot be borrowed.** It refuses recursion, and a processor that fails to enter it releases the caller's hold (P1). A caller that wants to hold a lock around a processor call needs its own.
7. **A failed command set is undone, after its earlier operations were visible** to anyone reading by the graph API (P3 with the source of `GraphPersistenceWrapper`).
8. **A lock of our own around every read and write held in every run**, at a cost per call that the runs did not separate from noise, and with readers held off during a write. A snapshot swapped at each commit held too, and reads ran without a lock at about three times the lookups and twelve to thirteen times the walks of the dataset at 50,000 triples, and 1.7 times the lookups and 4.7 times the walks at a million, at the cost of a copy of the whole graph per commit.

## The rule proposed

A write excludes every reader and every other write, and readers run together. `Obrys.Store` keeps it with a `ReaderWriterLockSlim` of its own in `Dataset`, taken by every entry point, and the flush of an update inside the write. The rule and its options are in OB-KDR-006's addendum of 2026-12-06, Proposed.

## Not tested

- Another runtime, Windows, server GC, or more than 4 cores. A race that did not show here may show there.
- A writer through `loadTurtle`, which merges as `addTriples` does and so takes the same path.
- Readers that hold a lookup's live `HashSet` across calls, as a walk of our own over the engine's indexes would. The copy and the walk show what happens when one is enumerated beside a write.
- Fairness and starvation under the lock, a long read holding writers off, and how long a writer waits. The lock is writer-preferring, and no run measured the wait.
- Persistent or remote stores, and `dotNetRdf.Data.*`.

## Pass line

The run ends with `DONE in N s` after the self-checks pass. It is not a verdict by itself. The spike passes when every self-check passed, when the `locked` and `snapshot` rows show none seen, and when every other row shows what the table above shows. Run from the repository root on 2026-12-06 with those results. The spike is not maintained, and what the store must keep is held by `ConcurrencyTests` in `tests/Obrys.Store.Tests`.
