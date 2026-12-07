<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3c3: Validation Pack

**Slice:** OB-3c3, in the [sketch of OB-3c](../sketches/ob-3c-log-of-changes.md), sections 4, 5 and 8.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 12, 40, 43 to 47, 49, 55, 56 and 58, with [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md), [OB-KDR-003](../../architecture/decisions/OB-KDR-003-web-layer-and-language-boundary.md) and [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md).
**Run:** 2026-12-07, Linux x64 with 4 cores, .NET SDK 10.0.404 and runtime 10.0.15. Authored by an agent in autonomous mode, so each result below was read in full. `vyvid.toml` is not trusted on this machine, so `vyd here` wrote nothing.

## Commands and results

| Command | Result |
|---|---|
| `mise exec -- dotnet restore --locked-mode` | Restored, no `NU1xxx` report and no audit finding. |
| `mise exec -- dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors, 14.1 s. |
| `mise exec -- dotnet test -c Release --no-build` | Passed. 1,035 tests, 0 failed, 0 skipped, 38.5 s. |
| `mise exec -- dotnet run --project spikes/log-change -c Release` | `DONE in 89 s`, figures below. |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

| Test project | Tests | Before |
|---|---|---|
| Obrys.Domain.Tests | 6 | 6 |
| Obrys.Store.Log.Tests | 8 | 8 |
| Obrys.Store.Sqlite.Tests | 34 | 33 |
| Obrys.Store.Tests | 839 | 810 |
| Obrys.Eligibility.Tests | 121 | 121 |
| Obrys.Application.Tests | 17 | 14 |
| Obrys.Publication.Tests | 3 | 3 |
| Obrys.Web.Tests | 7 | 7 |

The suite held 1,002 before the slice. The Store tests took 33.4 s of the run.

## What was built

| Path | Holds |
|---|---|
| `src/Obrys.Store/Terms.fs` | the store's `Term`, `Triple` and `Quad`, moved out of `SparqlEngine` so the patch and the commit can name them |
| `src/Obrys.Store/Commit.fs` | `CommitMetadata` and its door, the hybrid logical clock, and the canonical JSON of an entry's metadata with its reader |
| `src/Obrys.Store/SparqlEngine.fs` | `change`, `openDataset`, `position`, replay, the disposable `Dataset`, and the refusals of the doors on a dataset with a log |
| `src/Obrys.Store/Replacement.fs` | the IRIs a query's text names, for the query's check |
| `src/Obrys.Domain/Obrys.Domain.fsproj` | the store's coined values in `Namespaces` |
| `src/Obrys.Application/Storage.fs` | the database chosen by configuration, a name and a path and no secret |
| `spikes/log-change` | the measurement below |

**`change`** takes the metadata and the caller's two parts, checks every term and quad at the door, then with the writer mutex held computes the stamp, writes the entry, checks the patch rules under the read lock, appends with no lock of the dataset held, and applies under the write lock only after a committed append. A lost race or a moved epoch changes nothing and leaves the dataset refusing writes until it is reopened. An apply that fails after the commit marks the dataset faulted.

**The metadata** is RFC 8785 text with the keys `cause` (`identifier`, `kind`), `format`, `hlc`, `packDigest`, `principal`, `profile` and `recordedAt`. The cause and principal are opaque, 1 to 256 printable ASCII characters. The time is the one the host gave, written in UTC to the tick. The stamp is `{physicalMillis:013}:{logical:04}:{node}`, a pure function of the given time and the head's stamp, and an exhausted counter borrows a millisecond. Nothing reads a clock.

**Replay** reads the log through its cursor and checks each entry again, its sequence with no gap, its epoch not after the log's, its metadata canonical, its stamp above the one before, its digest, its text canonical and its patch's rules against the state so far, and then that the head is the last row read. The first failure refuses the open with its sequence.

## The done condition

| Brief | Shown by |
|---|---|
| the store with a log agrees with a model on generated sequences, and the live dataset equals a replay of its log after every command | `LogDatasetTests`, the model property in both tiers. Commands are changes with twists that reach every refusal, a race, a failing apply and a reopen, shrunk by a shrinker of our own |
| replay is deterministic on a repeat and a reopen | the replay property, both tiers |
| malformed metadata is refused | `CommitTests`, each field at the door and 16 variants of the text |
| a lost race and a moved epoch change nothing | the race test and the epoch test, and the model |
| the file can be opened by another process after disposal | the disposal test, a second process refused before and opening after |
| each door's refusal | the doors' tests. A default graph, a blank node, a rewritten IRI in each position, a lone surrogate, the patch rules, the old doors on a log, `change` on no log, a query's IRI written, prefixed or under BASE, and a plan's condition |
| the clock's laws | `CommitTests`, rising, pure, a time that goes back, the borrow and the form |
| `synchronous` set explicitly | a new test in `OpenTests` pins every setting's statement in both locking modes |

## Seeded faults

Each was applied to the committed source with the tests of this slice in the tree, the Store suite run (the Sqlite suite for f13), and the source restored. No source file changed after the last of them.

| # | Seeded fault | Caught by |
|---|---|---|
| f1 | replay takes a gap | the damaged-log test |
| f2 | replay takes an epoch after the log's | the damaged-log test |
| f3 | metadata not in canonical form is read | the damaged-log test and the metadata reader's test |
| f4 | a stamp may repeat its predecessor | the damaged-log test |
| f5 | the digest is not compared | the damaged-log test and the patch's sealing test |
| f6 | replay does not check the patch rules | the damaged-log test |
| f7 | the head is not compared with the last row | the damaged-log test |
| f8 | a lost race does not mark the dataset | the model, the race test and the epoch test |
| f9 | a failed apply does not mark the dataset | the model, both tiers, and the fault test |
| f10 | `change` does not check the rules against the dataset | the model and the patch-rule refusals |
| f11 | a query's IRIs are not checked | the query test |
| f12 | disposal leaves the log open | 8 tests, the second-process test among them |
| f13 | `synchronous` not set | the new settings test. OB-3c2's f13 is now caught |
| f14 | no borrow from the physical part | 3 clock tests |
| f15 | an opaque value's characters are not checked | 2 metadata tests |
| f16 | `addTriples` open on a dataset with a log | the old doors' test |
| f17 | the pack check skipped outside development | the pack test |
| f18 | the head set before the apply | nothing. The seeded fault fires before the apply begins, so no test sees an apply that fails partway. The order is held by the code alone |

## Measurements

From `spikes/log-change`, one run. The [spike's README](../../../spikes/log-change/README.md) has the method.

| Change | Median ms | p95 ms |
|---|---|---|
| 1 quad | 0.552 | 0.794 |
| 100 quads | 5.901 | 7.426 |
| 500 quads | 8.422 | 18.075 |

Replay with every check costs 0.19 s for 10,000 quads, 2.96 s for 100,000 and 32.1 s for a million, 19 to 32 µs a quad. The dataset then holds about 3 KiB a quad, more than twice five-million-triples' figure, which is not explained.

## Records changed

- `docs/developer/technical-debt.md`. TD-09 notes the store's term type is public. TD-11 notes `Dataset` is disposable and disposes its lock. TD-16 notes the refusals on a dataset with a log. TD-17 notes that `change` runs no DELETE INSERT and a dataset with a log refuses `runUpdate`. None is closed, since none's condition is fully met.
- `spikes/README.md` has the row for `log-change`.
- The status board and OB-KDR-008 are unchanged.

## What could not be shown

- **Windows and the workflow.** Not run.
- **An apply that fails partway** (f18). A seam inside the apply would show it.
- **Start-up at five million quads.** By the figures above it would take minutes and more memory than the earlier spike measured. OB-3c6's.
- **The web layer.** `Obrys.Application` opens a dataset from configuration, and nothing in the web layer calls it yet.

## Decisions to ratify

Each is the smallest reversible reading where the records were silent.

| Choice | Options |
|---|---|
| the store's namespace `obrys/store#` with prefix `obst`, and the coined `obst:noProfileDeclared`, `obst:noPackPinned`, `obst:change` and the node `obst-single` | these, or other names |
| the metadata's keys as above, with `format` 1 | these, or LATTICE's names when it has them |
| the time written in UTC to the tick, so the offset the host gave is not kept | keep, or keep the offset |
| an opaque value of 1 to 256 printable ASCII characters | keep, or sign-in's own rule when it is known |
| the checks of a query's IRIs and a plan's condition only on a dataset with a log | keep, or on every dataset |
| `StoreRefused` both for a disposed dataset and for a refused condition | keep, or two cases |
| disposal waits for an operation already running | keep, or refuse it |
| `openDataset` owns the log, and disposes it on a refusal | keep, or the caller keeps it |
| replay checks that stamps rise, not that each equals the one the clock would compute | keep, or recompute each from its time |
| no provenance field in the metadata, and no control graph (OB-3c4) | keep for this slice |
| `Obrys.Application` has no create command, and the web layer is not wired to it | keep for this slice, or wire it with OB-3c4 |
| `Obrys.Store.Tests` has an entry point of its own, as `Obrys.Store.Sqlite.Tests` does, for the second process | keep, or a helper project |
