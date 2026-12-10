<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3c4: Validation Pack

**Slice:** OB-3c4, in the [sketch of OB-3c](../sketches/ob-3c-log-of-changes.md), sections 4, 5, 7 and 8 and the list added on 2026-12-07.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 31 to 34 and 42 to 61, of which 50, 51, 52, 56, 59 and 60 govern, with [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md) and [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md).
**Run:** 2026-12-07, Linux x64 with 4 cores, .NET SDK 10.0.404. Authored by an agent in autonomous mode, so each result below was read in full. `vyvid.toml` is not trusted on this machine, so `vyd here` wrote nothing.

## Commands and results

| Command | Result |
|---|---|
| `mise exec -- dotnet restore --locked-mode` | All projects up to date, no `NU1xxx` report. |
| `mise exec -- dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors. |
| `mise exec -- dotnet test -c Release --no-build` | Passed. 1,045 tests, 0 failed, 0 skipped, 42.8 s. |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

`Obrys.Store.Tests` has 849 tests, 839 before. Every other project is unchanged.

## What was built

| Path | Holds |
|---|---|
| `src/Obrys.Store/Imports.fs` | the public types of an import (`ImportUnit`, `ImportSettings`, `ImportRequest`, `ImportRefusal`, `Import`, `ImportBatch`), the control graph read into a state, the control quads, the staged name, the order-independent digest and the memory estimate |
| `src/Obrys.Store/SparqlEngine.fs` | a view of the live graphs under their logical names, which the engine, `quads` and the plan's reader read, the one write path `commit` that `change` and every import operation take, the named operations, the plan's refusal while an import in place is open, and the seams tests read |
| `src/Obrys.Store/Commit.fs` | the cause kinds an entry may carry |
| `src/Obrys.Domain/Obrys.Domain.fsproj` | the coined values in `Namespaces` |
| `tests/Obrys.Store.Tests/ImportModel.fs`, `ImportTests.fs` | the model of imports, its generator and shrinker, the property, and the examples |

The control graph is written by entries' patches alone, and after every apply, and at open after replay, the store reads it into a state. So replay rebuilds which graphs are staged, live and retired and which imports in place are open with no rule of its own. A publish is one entry of at most seven control quads. An adoption's batches go to a graph built apart with the writer mutex held and no lock of the dataset, and its publish adds that graph to the store by reference under the write lock.

## The done condition

| Brief | Shown by |
|---|---|
| generated sequences mixing every operation agree with a model | the model property in both tiers. Commands are edits, a write to the control graph, stage and adopt with their batches, publish, retire, open, batch, close and roll back in place, a plan and a reopen, shrunk by a shrinker of our own |
| readers never see staged or retired quads | the property after every command, which compares readers' quads with the model's and finds none of the store's namespace, and the staged replacement example, by `quads`, `GRAPH ?g` and a query for the old quads |
| the answer 59 law at every position | the property compares every quad the dataset holds, in its store and its graphs built apart, with a replay after every command, the control graph among them |
| replay equal to live, control state included | the same comparison, and a replay's readers against the dataset's, and the open imports against the model's |
| a reopen mid-stage and mid-import in place | the reopen example, a staged import and an adoption found open and continued to their publish, the restart example for an import in place, and the property's reopens |
| the refusals | the refusals example, unit both ways, a count not stated, the estimate with its figures, the settings, a negative count and memory, the control graph by `change` and as an import's graph, a rewritten IRI, an adoption into a graph readers see, an import over an open one, a publish and a batch after the publish. The plan over an open import is in the restart example and the property |
| a publish mismatch | the seeded-fault example, a graph built apart that lost a quad, refused with nothing written |
| an edit between adoption batches | the adoption example, and the property |
| answer 60 | the test named `ENGINE ASSUMPTION (answer 60)`, which says what fails if an upgrade breaks it, and the adoption example, which checks the store holds the very graph built apart |
| an operator's roll back | the restart example, two inverses and a closing marker, and a roll back an edit made impossible, refused with nothing written |

## Seeded faults

Each was applied to the source alone, the import tests run, and the source restored.

| # | Seeded fault | Caught by |
|---|---|---|
| f1 | readers read staged graphs | the property in both tiers and the staged replacement example |
| f2 | the publish's check is not made | the seeded-fault example |
| f3 | no plan is refused | the restart example and the property |
| f4 | the estimate inverted | the property, the staged replacement example and the refusals example |
| f5 | `change` writes the control graph | the property in both tiers and the refusals example |
| f6 | an adoption's batch is not applied to its graph built apart | the property in both tiers and the adoption example |
| f7 | a roll back writes no inverse | the restart example |
| f8 | readers read retired graphs | nothing. A retired graph is either a logical name a publish mapped, which readers skip for that, or a staged name in the store's namespace, which they skip for that, so the check of the retired marker is a second guard that no state reaches alone |

## Measurements

One run, with a test seam that reads a stopwatch inside the write lock. The stopwatch was not removed after the run, as this pack first said. It stayed in the committed code, added in commit `2bfd29f`, until OB-KDR-008's answer 70 removed it (T10 of the review of 2026-12-08, the t10-seams pack). An adoption in batches of 20,000 triples, the size the log's cap on a patch's text allows.

| Triples | Publish's hold of the write lock | Publish in all |
|---|---|---|
| 100,000 | 1.5 ms | 1.9 s |
| 500,000 | 0.24 ms | 2.7 s |

The two ran at once, so the figures are not compared. The hold is in the range the lock-cost spike measured. The rest of the publish is the answer 59 check, a count and a SHA-256 of every quad of the graph, made with the writer mutex held and no lock of the dataset, so readers do not wait for it and writers do.

## Records changed

- `docs/developer/technical-debt.md`. TD-15 is closed, since an import can now be staged in batches and published by one small entry, and adoption is built.
- The status board and OB-KDR-008 are unchanged.

## What could not be shown

- **Windows and the workflow.** Not run.
- **Resume of an import in place.** Not built, as answered. A restart leaves the import open and an operator rolls it back.
- **Five million triples.** OB-3c6's.
- **A reader during an adoption's batch.** No test holds a reader while a batch is applied apart. The code takes no lock of the dataset for it, and the measurement above shows the publish's hold.

## Decisions to ratify

Each is the smallest reversible reading where the records were silent.

| Choice | Options |
|---|---|
| the coined `obst:control`, `obst:staged/`, `obst:stagedFor`, `obst:stagedCount`, `obst:stagedDigest`, `obst:liveAs`, `obst:retiredFrom`, `obst:inPlaceSince` and the cause kinds `obst:stage`, `obst:adopt`, `obst:publish`, `obst:retire`, `obst:openInPlace`, `obst:batchInPlace`, `obst:closeInPlace` and `obst:rollBackInPlace` | these, or other names |
| a staged graph named by the prefix, the sequence of its first batch, a hyphen and 16 hex digits of the SHA-256 of the logical name | keep, or the whole digest, or no digest |
| the count and digest kept as control triples of the staged graph, so they survive a reopen | keep, or kept in memory and recomputed at open |
| the digest a sum modulo 2^256 of the SHA-256 of each canonical line | keep, or another order-independent digest |
| settings passed with each import's first batch, and the memory available as a value the caller gives | keep, or settings at open and memory read from the host |
| the estimate counts the old and new graphs at 1,288 bytes a quad against 60 percent of the memory available, the sketch read literally | keep, or count only the new graph if "available" means memory free with the old graph already held |
| the stated count is required and not compared with what is staged | keep, or refuse a publish whose count differs |
| one import open on a graph at a time, of either unit | keep, or several staged imports on one graph |
| an adoption refused where readers see quads of its graph | keep, or adopt over a graph and retire it |
| a further batch of an import may be sent by `stage` or `adopt`, its place fixed by where its graph is | keep, or refuse the other operation |
| after a reopen an adoption continues in the store, since replay puts its graph there | keep, or rebuild graphs apart at open |
| retire removes up to a limit in the order the engine gives, and removes a graph's marker when it empties | keep, or an order of our own |
| readers skip every graph of the store's namespace | keep, or only the graphs the control graph names |
| every plan refused while any import in place is open, naming the first by IRI | keep, or only plans that read its graph |
| `openImports` and `rollBackInPlace` public, beyond the operations the brief named | keep, or internal until an operator's command exists |
| `ImportBatch` as a union of `Begin` and `Next` | keep, or two operations for each unit |
| 1,288 bytes a quad and 60 percent as the default settings | these, or OB-3c6's figures |
| the publish's check made with the writer mutex held | keep, or check each batch as it is applied |
