<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3b: Validation Pack

**Slice:** OB-3b, in the [foundations plan](../plans/foundations.md).
**Decisions:** [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md) and its addendum of 2026-12-06, which is Proposed, with [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md) and [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), which is Proposed.
**Run:** 2026-12-06, Linux x64, 4 cores, .NET SDK 10.0.404 on runtime 10.0.15. Authored by an agent in autonomous mode, so each result below was read in full. This checkout's `vyvid.toml` is not trusted on this machine, so `vyd` wrote nothing and the status record was edited by hand.

## The question and the answer

Whether dotNetRDF 3.5.2's in-memory graph and dataset are safe with a writer beside readers and with two writers, and what rule `Obrys.Store` must keep. They are not, by every pairing of the graph API and SPARQL but SPARQL on both sides, and `Obrys.Store` as it stood was unsafe as soon as two threads called it. The [writer beside readers spike](../../../spikes/writer-beside-readers/README.md) holds the evidence, with the source read and the runs.

| Entry points called together, as the store stood | What the spike's matching case showed, 20 of 20 runs |
|---|---|
| `quads`, or the eligibility reader's snapshot, beside `runUpdate` | `InvalidOperationException` from an index's set, and torn reads |
| `quads` beside `addTriples` or `loadTurtle` | the same |
| `runQuery` beside `addTriples` or `loadTurtle` | `InvalidOperationException` and `NullReferenceException` from the evaluator, which escape `runQuery` since it caught only `RdfException`, and torn reads |
| `addTriples` beside `runUpdate` | exceptions in the index's dictionaries, and indexes that disagree with the triples afterwards |
| `addTriples` beside `addTriples` | the same |
| `runQuery` beside `runUpdate`, and `runUpdate` beside `runUpdate` | none seen, since both processors take the dataset's own lock |

The rule proposed is that a write excludes every reader and every other write, and readers run together, in OB-KDR-006's addendum of 2026-12-06 with its options and their cost. It is built as an interim guard pending the maintainer's acceptance (TD-11).

## Commands and results

| Command | Result |
|---|---|
| baseline, before any change, `dotnet build -c Release` then `dotnet test -c Release --no-build` | Build succeeded, 0 warnings, 0 errors. 832 tests passed, 0 failed, 0 skipped |
| `dotnet restore --locked-mode` | Restored all twelve projects, no `NU19xx` report, run on a tree with every `bin` and `obj` outside `spikes/` deleted |
| `dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors |
| `dotnet test -c Release --no-build` | Passed. 836 tests, 0 failed, 0 skipped |
| the four tests of `ConcurrencyTests`, run twenty times in a loop with `dotnet Obrys.Store.Tests.dll --filter "Entry points called together"` | 20 of 20 runs passed 4 of 4, each in 2.3 to 3.9 s |
| the spike, `all` | `DONE in 1794 s`, every self-check passed, and the matrix and costs as its README gives |
| the spike at about a million triples, a subset | `matrix` at 999,993 triples, 3 runs a cell, for api-rw, sparql-rw, api-read-sparql-write and api-ww on the dataset and the locked dataset, then `costs` | `DONE in 935 s` and `DONE in 256 s`. The same verdicts as at 50,000 triples, every locked cell none seen in 3 runs |
| the contract's `git grep` for the terms that must not be published | Printed nothing |

| Test project | Tests | Passed | Before |
|---|---|---|---|
| Obrys.Domain.Tests | 6 | 6 | 6 |
| Obrys.Store.Tests | 731 | 731 | 727 |
| Obrys.Eligibility.Tests | 76 | 76 | 76 |
| Obrys.Application.Tests | 13 | 13 | 13 |
| Obrys.Publication.Tests | 3 | 3 | 3 |
| Obrys.Web.Tests | 7 | 7 | 7 |

No package was added to a source or test project, and no lock file changed. The spike pins `dotNetRdf.Core` 3.5.2 and AngleSharp 1.11.0 in its own project, as the other spikes do, and is not in the solution.

## What was built

- **`src/Obrys.Store/SparqlEngine.fs`.** `Dataset` holds a `ReaderWriterLockSlim` of its own that refuses recursion, with an internal `Read` and `Write` that take it around a function. `runQuery` and `quads` read under it. `runUpdate` writes under it with the update's flush inside, and the merge behind `addTriples` and `loadTurtle` writes under it. The engine's own lock still covers its processors inside ours, always taken after ours, so the two cannot be taken in opposite orders. The public surface did not change.
- **Why a lock of our own and not the engine's.** The engine's lock refuses recursion, and a processor that fails to enter it releases the caller's hold (probe P1 of the spike), so holding it around a processor call breaks at run time.
- **`tests/Obrys.Store.Tests/ConcurrencyTests.fs`**, four tests through the store's entry points alone.

| Test | Holds |
|---|---|
| a query's result is not changed by a later write | a property over generated triples in two graphs. A `CLEAR ALL` and a new triple after the query leave the result given unchanged, and a new query sees the write |
| the eligibility reader's snapshot is not changed by a later write | the same for `EligibilityReader.snapshot`, asking `Objects` and `Subjects` of every pair of terms before and after |
| readers with no writer agree with one reader alone | six queries of the seeded dataset (a SELECT, a GROUP BY over named graphs, an ASK, a `+` path, a BIND of our `ENCODE_FOR_URI` and a CONSTRUCT), each answered alone, then eight threads asking each 40 times. Every answer equals the one alone and none raised |
| two writers and four readers on one dataset see no part of a write, and lose none | `runUpdate` moves 40 slots to the next generation 150 times, deleting all and inserting all in one update, and `addTriples` adds 150 batches of 25 members. `runQuery` twice, `quads` and the eligibility reader's snapshot read beside them and check that the slots share one generation and that a batch has all its members or none. Afterwards the quads equal the state every write gives |

Each test's threads start together from an event and are bounded at two minutes, after which the test fails with "The threads had not finished after 2 minutes, so a call hung or deadlocked." A reader that raises is recorded and keeps reading. The properties run 60 cases each (`enginePropertyConfig`).

## Seeded faults

| # | Seeded fault | What failed |
|---|---|---|
| 1 | `Read` and `Write` in `Dataset` take no lock, which is the store as it stood | `two writers and four readers ...` in 5 of 5 runs, with 1,197 to 1,612 findings a run, for example `quads raised System.InvalidOperationException: Collection was modified`, `the eligibility reader's snapshot raised System.NullReferenceException`, `the eligibility reader's snapshot saw part of a write: batch 87 has 17 members, where 25 hold` and `40 slots with generations [None; Some 0]`. The other three tests passed, as expected, since none of them writes beside a reader |

The fault was applied, the tests were run, and the change was reverted from a saved copy. The totals above come from the run after the revert. Before the fault was seeded the test reported only a count, and a reader that raised stopped, so it now names the first five findings and a reader keeps reading after an exception.

The first two tests and the third were not seeded. They hold what the store already gave, a result of our own types copied out of the engine, and readers of the engine's processors that share its lock.

## Records changed

- OB-KDR-006 has an addendum of 2026-12-06, Proposed, with the rule, the options and their cost, and the guard as interim.
- OB-KDR-008 says under "Writer beside readers" in its Open section that OB-3b answered and where the rule is proposed.
- `docs/developer/technical-debt.md` has TD-05 updated, since the snapshot is now made under the read lock, and TD-11, the interim guard.
- `docs/developer/status/foundations.md` has the OB-3b row at `built 2026-12-06` and a history line.
- `spikes/README.md` has a row for the spike.
- `docs/architecture/threat-model.md` is unchanged. No statement in it about the store became false, since it says nothing of concurrent calls.

## What could not be shown

- **Windows, and the workflow.** They run after the push. A race that did not show on Linux may show on another system.
- **That the guard is enough.** The tests and the spike show no failure in their runs, which is not a proof. The spike's cases at 20 runs a cell, and the twenty runs of the tests, are the evidence.
- **How long a reader or a writer waits** under the lock. No run measured it, and a long read holds every writer off.
- **`loadTurtle` beside a reader.** It merges through the same `Merge` as `addTriples`, and no test calls it beside a reader.
- **The cost of the lock at the store's entry points.** The spike measured it on its own targets, and the tests do not time anything.

## Choices the records did not make

- **Where the rule is written.** The brief put it in OB-KDR-006's addendum. OB-KDR-008's decision 4 says the rule is decided "in an addendum to this record", so the maintainer may want it moved there when either is accepted.
- **Whether `Dataset` becomes disposable.** It would change a public type's shape, which the slice did not allow, so the lock is never disposed (TD-11).
