<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3m: Validation Pack

**Slice:** OB-3m, a plan built outside the lock, in the [foundations plan](../plans/foundations.md), proposed in the [OB-3c sketch](../sketches/ob-3c-log-of-changes.md), section 6 and section 9.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md) answers 32 and 39, with [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md) and its addenda for the lock and the store's surface, and [OB-KDR-007](../../architecture/decisions/OB-KDR-007-eligibility-evaluated-at-run-time.md) for the plan.
**Run:** 2026-12-07, Linux x64, 4 cores, 16 GiB, .NET SDK 10.0.404 on runtime 10.0.15, workstation GC. Authored by an agent in autonomous mode, so each result below was read in full. The code is at commit `b099905`, the spike and the records at the commit that adds this pack. This checkout's `vyvid.toml` is not trusted on this machine, so `vyd here` and `vyd work build` wrote nothing, the index answered from the files it could read, and no status record was edited.

## What was built

`eligibilityPlan` in `src/Obrys.Store/SparqlEngine.fs` copies the facts a plan reads under one hold of the read lock and builds the plan from the copy with no lock held. Its signature, the store's public surface and every member `SurfaceTests` pins are unchanged, and `SurfaceTests` passes as it stood.

**What is copied, and why it is enough.** The plan cannot name its scheme before it runs, since the scheme comes from resolving the condition's contract for the context's time and scopes, and the store sees the plan only through `Evaluation.plan` and `IGraphReader` (OB-KDR-007 decision 4). So under the hold the plan runs on a reader over the engine's indexes that keeps every answer it gives, until the plan asks for a scheme's members by `skos:inScheme`. That reader then raises, and under the same hold the store keeps:

- the engine's triples of the scheme's membership, from each graph in order,
- every link in the dataset of `skos:broader` and of the relation the condition names by `hierarchyRelation`, if it names one, by one pass of the engine's index of each predicate,
- every fact of the condition, since the plan reads its negation after the scheme. A property of the condition not in the copy holds nothing.

The lock is released, and the plan runs again from its start on a reader over the copy. The answers kept from the first run are given back as they were. The engine's triples are converted to our terms, filtered by our equality, made distinct and sorted as the reader over the indexes does under the lock, with the lookup of a member made by the engine's equality of nodes, which its indexes use. Every answer is therefore the one the reader under the hold would give, a stored node with no term included, so the plan and its refusals are the plan built under the hold at one position of the dataset. A plan that reads no scheme, or is refused or faults before it, ends inside the hold as before. A plan that asks its copy for anything else is built again under the lock, so its result is still right, and the tests count it.

**The seam.** `PlanSeam` and `planSeams` are internal, a table weak by dataset that only tests write. A plan on a dataset with a seam sets `Copied` once its copy is taken and the lock released, records whether its thread still held the lock, waits on `Resume`, and counts whether it was built from its copy, within the hold or again under the lock. A plan on any other dataset pays one lookup of the table.

**Tests.** In `tests/Obrys.Store.Tests`.

| Test | What it holds |
|---|---|
| `ConcurrencyTests`, a write runs to its end while a plan waits between its copy and its build | the plan is paused by the seam, the test thread checks the lock was released, writes an update that moves every toggled concept, resumes the plan, and the plan decides from the facts before the write while a new plan sees it. No sleep and no time, and a plan that kept the lock is reported before the write is tried, so it fails and does not hang |
| `ConcurrencyTests`, a plan beside a writer that rebinds its contract reads its scheme at the position it resolved it at | a writer moves a contract and a member between two schemes in one update beside four planners. A plan that resolved its scheme at one position and read the members at another decides the member outside the scheme |
| `EligibilityReaderTests`, the generated property | as before, every plan the store builds equals the plan over a copy of every quad, for every spelling and graph, and now no plan was rebuilt and every plan was counted. The generated condition names a relation, `skos:broader` or both now and then, with the relation declared a sub-property of `skos:broader` or not |
| `EligibilityReaderTests`, a plan that walks a relation its condition names | an example, since the generator reaches a resolved scheme walked by a named relation in about one run of three. It is built from its copy and decides by the named relation |
| `QuadModel`, the `Plan` command | the reader's model now also fails a plan rebuilt under the lock |

The test that was named "a write waits for a plan being built, which sees none of it" is renamed "a plan built beside a writer that flips its condition reads all of a flip or none of it", since a write no longer waits for the build. Its assertions are unchanged.

## Commands and results

| Command | Result |
|---|---|
| baseline at `f6ac31d`, `mise exec -- dotnet restore --locked-mode`, `mise exec -- dotnet build --no-restore -c Release`, `mise exec -- dotnet test --no-build -c Release` | Build succeeded. Passed, 907 tests, 0 failed, 0 skipped, in 32.7 s |
| `mise exec -- dotnet restore --locked-mode` | All projects are up-to-date for restore. No lock file changed |
| `mise exec -- dotnet build --no-restore -c Release` | Build succeeded, 0 warnings, 0 errors |
| `mise exec -- dotnet test --no-build -c Release` | Passed, 910 tests, 0 failed, 0 skipped, in 39.7 s after the code's commits and 48.9 s at the end, with the records committed |
| `ConcurrencyTests` ten times, `mise exec -- dotnet tests/Obrys.Store.Tests/bin/Release/net10.0/Obrys.Store.Tests.dll --filter "Entry points called together"` | 10 of 10 runs passed 8 of 8, in 7.6 to 11.4 s |
| the store's tests at `OBRYS_PROPERTY_SCALE=10` with seeded fault 1 below | the generated property and the example failed in 2 of 2 runs |
| the contract's `git grep` for the terms that must not be published, over tracked and untracked files | Printed nothing |
| the `plan-copy` spike after and before the slice, `all --share 0.9` | `DONE, every check passed` both times, in 632 s and 355 s |

| Test project | Tests | Passed | Before |
|---|---|---|---|
| Obrys.Domain.Tests | 6 | 6 | 6 |
| Obrys.Store.Tests | 759 | 759 | 756 |
| Obrys.Eligibility.Tests | 121 | 121 | 121 |
| Obrys.Application.Tests | 14 | 14 | 14 |
| Obrys.Publication.Tests | 3 | 3 | 3 |
| Obrys.Web.Tests | 7 | 7 | 7 |

The whole run took 39.7 s and 48.9 s against 32.7 s before. It is bound by Eligibility's tests, which run beside the Store's and took 45.5 s in the last run, against the Store's 38.1 s. Another session was building on the same machine during the last run, so we do not read its time as the slice's cost. The rebinding test took 6.3 to 7.5 s in the runs that report it.

## Seeded faults

Each was applied to `src/Obrys.Store/SparqlEngine.fs` alone, the Store's tests run, and the file restored from a saved copy. FsCheck draws a new seed each run.

| # | Seeded fault | Caught by |
|---|---|---|
| 1 | the IRI of `hierarchyRelation` misspelled, so a named relation's links are not copied | the example, in every run. The generated property in 1 of 3 runs at the default scale and 2 of 2 at scale 10 |
| 2 | the condition's facts not copied, so its negation reads as absent | the fixture's negation example, the flip test, the reader's model and the generated property, 3 to 4 tests in each of two runs |
| 3 | the seam's pause moved inside the hold | the paused-write test, which reports the lock held and does not hang |
| 4 | the lock released and taken again between the plan's first run and the copy of its scheme, so a plan reads two positions | before the rebinding test, nothing. With it, the rebinding test in every run, 5 to 13 plans of 63 wrong in each |
| 5 | a member whose IRI is spelled with a host in capitals not found among the members, so its links are read as none | the reader's model, ordinary tier |

## Measurements

The [`plan-copy` spike](../../../spikes/plan-copy/README.md) compiles the store's own sources before and after the slice and measures them on one machine. It checks memory and disk before each size and sizes itself, and a million members ran at a share of 0.9 of the memory free, above the default of 0.6, since the estimate from the heap measured after a load is 8.7 GiB. The figures are from its second run. Times in milliseconds, each cell before / after.

| Members | Hold of the read lock, median | Hold, max | Writer's worst wait less the collector | Reader's worst stall less the collector | Reader's worst stall | Copy held | Build alone, median |
|---|---|---|---|---|---|---|---|
| 10,000 | 150 / 1.3 | 322 / 2.4 | 182 / 6.4 | 146 / 1.5 | 216 / 131 | 0.2 MiB, 16 bytes a member | 150 / 160 |
| 100,000 | 1,398 / 12.0 | 1,539 / 19.1 | 1,418 / 14.5 | 1,419 / 10.6 | 1,970 / 186 | 1.5 MiB | 1,398 / 1,993 |
| 1,000,000 | 21,334 / 128 | 25,541 / 151 | 16,862 / 378 | 16,857 / 376 | 33,940 / 12,314 | 15.3 MiB | 21,334 / 20,589 |

Before the slice the hold is the build. The lock-cost spike measured the reader's stall behind a build at 251 ms, 1.6 s and 20.5 s, on a copy of the lock rule driving the engine directly, and the figures here agree with it in size. The plan built holds 168 bytes a member, ten times its copy.

- **A write no longer waits for the walk.** The writer's median wait at 10,000 members fell from 91 ms to 0.15 ms, and it wrote 156 times beside 7 builds where it wrote 13.
- **The worst stalls are now the collector's.** With the collector's pauses, the worst read still waited 131 ms, 186 ms and 12.3 s, since a pause stops every thread. Less them, no read at 10,000 or 100,000 members waited over 15 ms. At a million one read and one write waited 376 ms with no full collection beside them, which the copy's hold of at most 151 ms does not explain.
- **A first run did not repeat at a million.** With the same code it gave the same holds within 30 percent, and one stall of 19.8 s for a reader and a writer together, 10.2 s of it outside the collector's counted pauses. We do not know its cause. The heap of 7.4 GiB was near the runtime's limit of 10 GiB, and the counted pauses miss the time to suspend threads, so our hypothesis is the collector under memory load.
- **Two copies were measured and set aside**, at 100,000 members in one run each. The answers converted under the hold held the lock 1,342 ms and 375 bytes a member, and a lookup of each member's links kept unconverted 463 ms and 251 bytes a member. One pass of the relation's index took 3 ms for 99,999 links.
- **The build costs more in all**, by 7 percent at 10,000 members and 43 percent at 100,000, since the copy is converted and indexed after the release and the plan's first steps run twice. At a million the three builds of each were within each other's noise.

**Answer 39.** At 100,000 members readers stalled at most 10.6 ms less the collector and 186 ms with it, under the few hundred milliseconds the answer names. So by this measure the lock rule stands for plans. The answer asks for the measure again once the log is built, which OB-3c6 holds.

## What was not shown

- **Windows, and the workflow.** They run after the push, which is the maintainer's.
- **Long reads other than a plan.** `quads` and a SPARQL query over much of the graph still hold the lock for their length, and nothing measured them. TD-14 is narrowed to them and kept open.
- **A dataset with many hierarchies.** The copy passes the index of the walked relation over the whole dataset, so its hold grows with that relation's links in every scheme. The spike's dataset held one scheme.
- **The plan's reads after the scheme.** The copy holds the condition's facts for them, and the tests show a negation read after the scheme. A later change to `Planning.build` that reads another fact after the scheme would be built again under the lock, which the tests would report as a rebuilt plan.
- **Answer 34.** No plan may be built over a graph whose import in place is open. When OB-3c4 builds it, the check of the marker belongs in the plan's first run under the hold, so it reads the same position as the copy.
- **Server GC**, and core counts other than 4.

## Decisions we need ratified

1. **What the copy holds of the relation.** Every link of the walked relation in the dataset, as references, by one pass of its index.
   - a. As built. The hold costs about 0.13 µs a link of the relation in the whole dataset, and the copy 16 bytes a member here. A small scheme in a dataset of large hierarchies pays for all of them.
   - b. A lookup for each member, bounded to the scheme. The smallest set of facts, and a hold of about 5 µs a member, 463 ms at 100,000, above answer 39's bound.
   - c. Both, by the number of members found, for example lookups under a thousand members and the pass above. Two paths to test.
2. **How the store finds what to copy.** It runs the plan under the hold until it asks for a scheme's members, and names three IRIs, `skos:inScheme`, `skos:broader` and `hierarchyRelation`.
   - a. As built. No surface changes, and the store knows three IRIs of the plan's reads and that it reads the condition again after the scheme. The tests fail if either drifts.
   - b. `Obrys.Eligibility` offers the reads a plan needs as a value, then a build from them. A change to its public surface, which OB-KDR-007 decision 4 holds to one entry.
   - c. A copy taken over several short holds, checked against a count of the dataset's writes and taken again when one ran between. A counter in `Dataset`, which `SurfaceTests` pins.
3. **A lookup outside the copy is built again under the lock**, and the seam counts it. The other answer is a `StoreFault`, which would make a drift in the plan's reads a fault in use rather than a slower plan.
4. **The seam is in the shipped code**, one lookup of a weak table a plan. The other answer is to compile it only into a test build.
5. **The renamed concurrency test**, whose old name stated the rule this slice changes.

## Found in the sketch

- Section 6 and answer 32 have the plan copy "the scheme's members and links". The plan reads its contract and bindings before the scheme, which it cannot name until it has resolved them for the context, and reads its condition's negation after it. A copy bounded to the scheme before the walk starts is not possible through eligibility's public surface, hence decision 2.
- Answer 32 expects the copy's memory to be in proportion to the scheme. Kept as references it is 16 bytes a member, and it is the hold that grows, with the relation's links in the dataset, hence decision 1.
- Section 6 says `ConcurrencyTests` and the reader's model are in place for this slice. Neither caught a copy taken at two positions (fault 4), and one test's name stated the rule the slice changes.

## Records changed

- `docs/developer/technical-debt.md` narrows TD-14 to long reads other than a plan and to the copy's pass over the relation's links, and keeps it open.
- `spikes/plan-copy/` and its row in `spikes/README.md`.
- No status record, plan or decision record was edited.
