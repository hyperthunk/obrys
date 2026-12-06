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

## Addendum, 2026-12-06: the eligibility reader over the engine's indexes, closing TD-05

**Run:** 2026-12-06, Linux x64, 4 cores, .NET SDK 10.0.404 on runtime 10.0.15, workstation GC. Authored by an agent in autonomous mode, so each result below was read in full. The code is at commit `1bc2361`.

**What was built.** The eligibility reader's copy of every quad for each plan is replaced by a reader over the engine's own indexes, used under the dataset's read lock.

- `SparqlEngine.reading` runs a function over lookups of each graph's index, the default graph and each named one, with the read lock held for the whole of the function. A lookup copies what the index holds into a list at once, since the index returns its live set, converts each triple to our terms, and keeps a triple only where its terms equal the ones asked for, so the engine's wider equality of a node never reaches an answer. A lookup used after the function has returned raises `InvalidOperationException`. A stored node with no term gives an error from `reading`, as the copy gave one from `quads`.
- `EligibilityReader.withReader` gives an `IGraphReader` over those lookups to a function and returns what it returns, each answer distinct and sorted as the copy's were. A plan is built inside the function, and `decide` reads only the plan.
- `EligibilityReader.snapshot` is removed. Its code is kept in the test project as `CopyingReader`, the oracle, which costs a copy of the whole dataset each time it is made.
- The lock refuses recursion. Nothing inside `reading` takes it again, and a call of another entry point inside the function raises `LockRecursionException` at once, which a test holds.

| Signature | Change |
|---|---|
| `EligibilityReader.snapshot : Dataset -> Result<IGraphReader, string>` | removed |
| `EligibilityReader.withReader : Dataset -> (IGraphReader -> 'a) -> Result<'a, string>` | new |
| `SparqlEngine.reading : Dataset -> (Lookups -> 'a) -> Result<'a, string>`, with the interface `Lookups` and the exception `Unrepresentable` | new |

Each is internal to `Obrys.Store` and its tests, as the snapshot was, so the public surface did not change (TD-08).

**Commands and results.**

| Command | Result |
|---|---|
| baseline, before any change, `mise exec -- dotnet build --configuration Release` then `mise exec -- dotnet test --no-build --configuration Release` | Build succeeded, 0 warnings, 0 errors. 848 tests passed, 0 failed, 0 skipped |
| `mise exec -- dotnet restore --locked-mode`, on a tree with every `bin` and `obj` under `src` and `tests` deleted | Restored all twelve projects, no `NU19xx` report |
| `mise exec -- dotnet build --configuration Release --no-restore` | Build succeeded, 0 warnings, 0 errors |
| `mise exec -- dotnet test --no-build --configuration Release` | Passed. 852 tests, 0 failed, 0 skipped |
| the seven tests of `ConcurrencyTests`, twenty times in a loop with `mise exec -- dotnet tests/Obrys.Store.Tests/bin/Release/net10.0/Obrys.Store.Tests.dll --filter "Entry points called together"` | 20 of 20 runs passed 7 of 7, each in 6.5 to 12.9 s |

| Test project | Tests | Passed | Before |
|---|---|---|---|
| Obrys.Domain.Tests | 6 | 6 | 6 |
| Obrys.Store.Tests | 737 | 737 | 733 |
| Obrys.Eligibility.Tests | 86 | 86 | 86 |
| Obrys.Application.Tests | 13 | 13 | 13 |
| Obrys.Publication.Tests | 3 | 3 | 3 |
| Obrys.Web.Tests | 7 | 7 | 7 |

The run of `Obrys.Store.Tests` took 15.9 s, where it took 6.9 s before, most of it in the test of plans beside writers. No package was added and no lock file changed.

**Tests.** The examples of `EligibilityReaderTests` run through `withReader` with their expectations unchanged, but one. The test that a snapshot does not see a later write now holds that the answer given before the write stands, that a new reader sees the write, and that a reader kept past its function raises, since a detached reader no longer exists. In `ConcurrencyTests` the reader beside the two writers and the property that a later write does not change an answer run through `withReader`.

| New test | Holds |
|---|---|
| each lookup agrees with a copy of every quad, for every kind of term and spelling | a property over triples in the default graph and three named ones, with duplicates across graphs, blank nodes, plain, `xsd:string`, language-tagged and datatyped literals, two spellings of one IRI and of one language tag. Every `Objects` and `Subjects` of every pair of stored and generated terms equals the oracle's |
| a call of another entry point inside the reader's function fails at once, and leaves the dataset usable | `quads`, `runQuery`, `runUpdate`, `addTriples`, `loadTurtle` and `withReader` inside the function each raise `LockRecursionException`, within the two-minute bound, and a write and a read succeed afterwards |
| a write waits for a reader in progress, which sees none of it | a reader holds the function open while a writer adds a batch. The write has not finished a quarter of a second later, the reader sees the same answer before and after, and the write finishes once the reader ends. The verdict rests on the order of events, since the write cannot finish while the lock holds, whatever the time |
| plans built through the reader beside two writers never raise and never see part of a write | `runUpdate` moves 40 concepts between two roots of a scheme 150 times in one update each, and `addTriples` adds 150 batches of 25 members beneath the required concept. Four threads build the plan of a hierarchical condition through `withReader` and decide every concept. The moved concepts all decide alike, and so does each batch. Afterwards every concept is Permitted |

**Seeded faults.** Each was applied, the tests were run, and the change was reverted from a saved copy. The totals above come from the run after the last revert.

| # | Seeded fault | What failed |
|---|---|---|
| 1 | `reading` takes no lock | in 3 of 3 runs, 4 of the 7 `ConcurrencyTests`. A nested `quads` gave a value where `LockRecursionException` holds. The write finished while a reader held the dataset. The reader beside the writers saw part of a write, 11 to 38 findings a run, for example `batch 1 has 10 members, where 25 hold`. Plans raised `InvalidOperationException: Collection was modified` and saw part of a write, 1 to 9 findings a run, for example `the toggled concepts decide ["Denied"; "Permitted"]` and `batch 62 decides ["Permitted"; "Denied"]` |
| 2 | a lookup keeps every triple the index gives, with no test of our terms' equality | the oracle property, with `Subjects(Iri ".../q", Iri "https://EXAMPLE.org/obrys/generated/a")` giving `[Blank "b1"]` where the copy gives `[]`. The existing property of the union did not fail, since it asks no second spelling |
| 3 | `reading` reads the default graph alone | 18 of the 21 tests of the reader, among them both properties and every decision over the fixtures |

**The measurement**, an observation and never a pass condition. A one-off program, not committed, loaded the fixtures and then filler triples in a named graph, ten per invented asset, and built the plan of the fixtures' hierarchical condition `ex:relational` through the copy and through the reader. The two plans were equal at each size. Medians of a run after a warm-up, with the bytes allocated on the measuring thread.

| Quads | Plan through | Runs | Median | Range | Allocated, median |
|---|---|---|---|---|---|
| 49,991 | the reader | 50 | 0.366 ms | 0.259 to 0.685 ms | 0.08 MiB |
| 49,991 | a copy | 50 | 115.6 ms | 86.0 to 186.8 ms | 79.9 MiB |
| 999,991 | the reader | 50 | 0.342 ms | 0.238 to 0.675 ms | 0.08 MiB |
| 999,991 | a copy | 5 | 4,911.7 ms | 4,476.1 to 5,385.4 ms | 1,570.4 MiB |

A plan through the reader costs what its lookups find and not the size of the graph, and the read lock is held for that long. The copy grows with the graph. One run on one machine, so the figures show orders of magnitude.

**What could not be shown.**

- Windows and the workflow, which run after the push.
- That the lock is enough, beyond the runs above. A race that did not show here may show elsewhere.
- How long a writer waits behind plans of a scheme of real size, which BL-07 measures. TD-06's cycle check grows with the members times the members, and the lock is held for all of it.
- A stored node with no term. None can enter through the entry points, so the error path of `reading` is not exercised.

**Records changed.** `docs/developer/technical-debt.md` closes TD-05 and brings TD-11 up to date. OB-KDR-006's addendum of 2026-12-06 says what the eligibility reader now does under the rule and in its consequences.

## Addendum, 2026-12-06: the store's surface is named operations, closing TD-08's reader

**Run:** 2026-12-06, Linux x64, 4 cores, .NET SDK 10.0.404 on runtime 10.0.15. Authored by an agent in autonomous mode, so each result below was read in full. The code is at commit `79f4db8`.

**What was built.** The maintainer decided on 2026-12-06 that the store's surface is named operations, each taking the lock inside, and that nothing the store protects leaves the module that protects it (OB-KDR-006, addendum of that date).

- `SparqlEngine` is a public module whose declarations are internal but for three. `Dataset` is a record whose representation is private to the module, holding the engine's store and dataset and the lock. `read`, `write`, `graphs` and `merge` are private functions of the module, and only its operations call them.
- `eligibilityPlan` builds a plan under the read lock through a private reader over the engine's indexes, which keeps the conversion, the equality of our terms, and each term once and sorted. It gives the plan, `EligibilityRefused` with eligibility's refusal, or `StoreFault` where a stored node has no term.
- `EligibilityReader.fs` is removed. `toEligibility` and `toStore` move into `SparqlEngine`, internal.
- `runQuery` is unchanged. `runUpdate`, `addTriples` and `loadTurtle` stay internal, and their comments say that named writes arrive with OB-3c.

| Signature | Accessibility | Change |
|---|---|---|
| `SparqlEngine.Dataset`, with `static member Create : unit -> Dataset` | public, representation private | was a class with internal `Engine`, `Flush`, `Graphs`, `Read`, `Write` and `Merge` |
| `SparqlEngine.PlanFailure = EligibilityRefused of Refusal \| StoreFault of reason: string` | public | new |
| `SparqlEngine.eligibilityPlan : Dataset -> ResolutionContext -> Obrys.Eligibility.Term -> Result<Plan, PlanFailure>` | public | new |
| `runQuery : Dataset -> string -> Result<QueryResult, Failure>` | internal | unchanged |
| `runUpdate : Dataset -> string -> Result<unit, Failure>` | internal | unchanged |
| `addTriples : Dataset -> string option -> Triple list -> Result<unit, string>` | internal | unchanged |
| `loadTurtle : Dataset -> string option -> string -> Result<unit, Failure>` | internal | unchanged |
| `quads : Dataset -> Result<Quad list, string>` | internal | unchanged |
| `inspectQuery`, `inspectUpdate`, `replaceCalls`, `upstreamEncodeForUri`, `toEligibility`, `toStore`, and the types `Term`, `Triple`, `Quad`, `QueryResult`, `Failure`, `UpstreamLiteral` | internal | unchanged, or moved from `EligibilityReader` |
| `EligibilityReader.withReader`, `SparqlEngine.reading`, the interface `Lookups` | | removed |

**What F#'s accessibility cannot express.** F# compiles a private function, a private type and a record's private representation to IL `internal`, so another file of `Obrys.Store`, and `Obrys.Store.Tests` through `InternalsVisibleTo`, could reach `read`, `write`, the reader and the dataset's fields by reflection. The F# compiler refuses them in source outside the module, and the reflection test pins them by name. The parse-level modules `EncodeForUri`, `Replacement` and `Check` compile before `SparqlEngine` and name the parser's types and nodes, which the maintainer allows, and the test holds that they name no store, graph, dataset, lock or reader.

**Tests.**

- `SurfaceTests` has five tests over the compiled assembly. Outside `SparqlEngine` and the parse-level modules, no reachable member names a type of the engine, the lock or `IGraphReader`, and none takes a function beside a dataset. Inside `SparqlEngine`, the members that name one of those or take a function are 29 private ones, listed. The public surface is listed whole and names none of them. The dataset declares the members listed, and only `Create` and `ToString` are public.
- The two per-lookup properties of the reader become one, that the plan `eligibilityPlan` builds is the plan over a copy of every quad, `CopyingReader`, at two times and scopes. It runs over generated datasets shaped as eligibility reads them, with a condition in every strategy and defect, contracts, bound schemes and bindings with closures, members and links of the relation to any term, noise, and every kind of term and spelling, placed in the default graph and three named ones, some triples in two. Of 400 plans in a sample of 200 datasets, 163 were built and the rest refused for each kind of refusal. No per-lookup door was kept.
- The examples over the fixtures read their candidates from a copy of the fixtures and decide from the plan `eligibilityPlan` gives. The test that a reader kept past its function fails is gone with the reader, and in its place a plan given before a write decides as before and a new plan sees the write.
- In `ConcurrencyTests` the reader beside the two writers and the property that a later write does not change what the reader gave are removed, since plans and queries hold both. The nested-call test is removed, since no operation runs a caller's function. The test that a write waits for a reader in progress becomes "a write waits for a plan being built, which sees none of it". A writer flips a condition between requiring A and not negated and requiring B and negated, in one update each, over a scheme of 2,004 members, while four threads build plans. Both forms decide a beneath A Permitted and b beneath B Denied, and a plan that read the required concept before a flip and the negation after it decides them the other way. It runs until 60 plans and 40 flips. "Plans built beside two writers" builds through `eligibilityPlan`.
- `Obrys.Application.Tests` gains a test that an empty dataset's plan is refused `NoMatchStrategy`, which shows the operation is public to the application.

**Commands and results.**

| Command | Result |
|---|---|
| baseline, before any change of the day, `mise exec -- dotnet build --configuration Release` then `mise exec -- dotnet test --no-build --configuration Release` | Build succeeded, 0 warnings, 0 errors. 884 tests passed |
| `mise exec -- dotnet restore --locked-mode` | Restored all twelve projects, no `NU19xx` report, no lock file changed |
| `mise exec -- dotnet build --configuration Release` | Build succeeded, 0 warnings, 0 errors |
| `mise exec -- dotnet test --no-build --configuration Release` | Passed. 889 tests, 0 failed, 0 skipped, in 28.3 s |
| the five tests of `ConcurrencyTests`, ten times with `mise exec -- dotnet tests/Obrys.Store.Tests/bin/Release/net10.0/Obrys.Store.Tests.dll --filter "Entry points called together"` | 10 of 10 runs passed 5 of 5, each in 6.5 to 10.4 s |

| Test project | Tests | Passed | Before | Time alone |
|---|---|---|---|---|
| Obrys.Domain.Tests | 6 | 6 | 6 | 0.5 s |
| Obrys.Eligibility.Tests | 120 | 120 | 118 | 23.9 s |
| Obrys.Store.Tests | 739 | 739 | 737 | 15.2 s |
| Obrys.Application.Tests | 14 | 14 | 13 | 0.5 s |
| Obrys.Publication.Tests | 3 | 3 | 3 | 0.2 s |
| Obrys.Web.Tests | 7 | 7 | 7 | 0.3 s |

The Store count is six tests removed and eight added. No package was added, no lock file changed, `Obrys.Eligibility` still references no package and no project, and only `Obrys.Store` names a dotNetRDF type.

**Seeded faults.** Each was applied, the tests were run, and the change was reverted from a saved copy. The totals above come from the run after the last revert.

| # | Seeded fault | What failed |
|---|---|---|
| 1 | `eligibilityPlan` takes no lock | in 3 of 3 runs, "a write waits for a plan being built", 48 to 104 plans of 63 deciding a or b the other way beside 1,563 to 2,362 flips, and in 2 of 3 runs "plans built beside two writers", 5 and 10 findings |
| 2 | a lookup keeps every triple the index gives, with no test of our terms' equality | the plan property, the store's plan differing from the copy's at the first time |
| 3 | the reader reads the default graph alone | the plan property |
| 4 | an `internal withReader` taking a dataset and a function of a reader, in a module of its own after `SparqlEngine` | the surface test outside the owner |
| 5 | an `internal reading` inside `SparqlEngine` that runs a caller's function of a reader under the lock | the surface test inside the owner, naming `SparqlEngine.reading` |
| 6 | `read` made public | the public surface test, naming `SparqlEngine.read` |
| 7 | the reader gives a term once for each graph that holds it, with no `distinct` | nothing. The plan reads every answer distinct itself, so a duplicate changes no plan. The reader's promise to give each term once is no longer tested on its own, and is now private to the plan's build |

**What could not be shown.** Windows and the workflow, which run after the push. That the lock is enough, beyond the runs above. The fault path `StoreFault`, since no node without a term can enter through the operations. How long a writer waits behind plans of a scheme of real size, which BL-07 measures.

**Records changed.** OB-KDR-006 gains an addendum on the store's surface, and its rule of the earlier addendum names `eligibilityPlan` for `withReader`. OB-KDR-007's consequence on the consistent view says the store builds the plan. `docs/developer/technical-debt.md` closes TD-08's second half and keeps its first, L13, open, and brings TD-09 and TD-11 up to date.
