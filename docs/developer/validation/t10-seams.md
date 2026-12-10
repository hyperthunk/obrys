<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# The store's test seams after T10: Validation Pack

**Work:** T10 of [the review of 2026-12-08](../ratification-2026-12-08.md), built as the maintainer answered it.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answer 70, with [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md).
**Run:** 2026-12-09, Linux x64, .NET SDK 10.0.404. Authored by an agent in autonomous mode, so each result below was read in full. Every restore, build, test run and coverage run held a lock shared with other agents on the same machine, so none overlapped. `vyvid.toml` is not trusted on this machine, so `vyd here` wrote nothing, and T10 has no row on a slice board to mark.

**Invariant.** The Release build holds no path that fails an apply or drops a quad on request. The observing seams, `PlanSeam` and `ImportSeam`'s `KeptReference` and `CheckedIris`, are in every build, so the test that a plan releases the read lock runs against the released binary. No stopwatch is read in the store.

## What was built

| Path | Holds |
|---|---|
| `Directory.Build.targets` | the one statement of `OBRYS_FAULT_INJECTION`, appended to `DefineConstants` where `Configuration` is `Debug`. In the targets file, since the SDK sets `Configuration`'s default after `Directory.Build.props` is read, so a plain `dotnet build` would not see it there |
| `src/Obrys.Store/SparqlEngine.fs` | `ApplySeam` and `applySeams` under `#if OBRYS_FAULT_INJECTION`, its check moved from `commit` into `applyEntry`'s `try`, so the seeded fault gives the same `Faulted` message as before and `applyEntry` loses its `failNext` parameter. `ImportSeam` split, `DropNext` moved to a new `ImportFault` record and `importFaults` table under the same symbol. `LastHold` and its stopwatch removed. The import seam is now looked up only when an adoption's publish adds its graph, where before every apply looked it up |
| `tests/Obrys.Store.Tests/LogDatasetModel.fs`, `LogDatasetTests.fs` | the model's `FailApply` command, its step, its generator entry and its run under the symbol, and the example of an apply that fails after its commit under it |
| `tests/Obrys.Store.Tests/ImportTests.fs` | the seeded fault of answer 59 under the symbol, through `importFaults`. The two other import tests build the seam with its two fields |
| `tests/Obrys.Store.Tests/SurfaceTests.fs` | STD-2's check, a search of the `Obrys.Store` assembly for a type or member named as an injector. In Release it must find none. In Debug it must find each, which shows the search sees them where they are compiled. The test of members outside the owner now lists what it found when it fails, as its neighbour does |
| `.github/workflows/ci.yml` | a `debug` job on `ubuntu-latest` that restores in locked mode, builds and tests in Debug, with the same actions pinned by the same commits. The Release legs and the coverage steps are as they were |
| `docs/developer/standards.md` | STD-1, an observing test seam, and STD-2, fault injectors stay out of the release, the register's first rows |
| `docs/developer/pending-design-decisions.md` | row 2, the surface test that fails in Debug (below) |
| `docs/developer/validation/OB-3c4.md` | its Measurements now say the stopwatch stayed in the code from commit `2bfd29f` until answer 70 removed it |
| `spikes/log-costs/Program.fs`, `README.md` | the seam built with its two fields, and the `writeLockHoldMs` column dropped, since the spike read `LastHold`. The README says the column of the hold was measured with the sources before T10 |

**Absent, not skipped.** The two injector tests, and the model's `FailApply` command, are compiled out of the Release test assembly. Expecto could report a test as skipped with `skiptest`, but every Release run would then report skips that are by design, against `AGENTS.md`'s rule that no test is skipped, and the skip would read the same as one left to pass a run. In their place the Release run holds STD-2's check, a test that fails if the injectors are there. The model property runs in both builds, over a generator that in Release never seeds a failed apply.

## Commands and results

From the worktree's root, with the SDK on the path. The branch's runs are of the final source. The figures before are from a worktree at `main`, commit `1dce0ab`.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | All projects up to date for restore, no `NU1xxx` report and no audit finding. |
| `dotnet build --no-restore -c Release` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet build --no-restore -c Debug` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet test --no-build -c Release` | Passed. 1,099 tests, 0 failed, 0 skipped. `main` held 1,100 in Release. The two injector tests left and STD-2's Release check came in. |
| `dotnet test --no-build -c Debug` | Failed, 1 of 1,101. 1,100 passed, 0 skipped. The two injector tests and STD-2's Debug check passed. The failure is the surface test of members outside the owner, on two closures of `Initialise`. It fails the same way at `main` in Debug (883 tests of `Obrys.Store.Tests`, 1 failed), so this change did not bring it. See below. |
| `dotnet fsi tools/coverage.fsx` at `main` | Passed, 1,100 tests. Line coverage 90.3 %, 2,753 of 3,047 lines. Gate of 88 % met. |
| `dotnet fsi tools/coverage.fsx --no-build` on the branch | Passed, 1,099 tests. Line coverage 90.1 %, 2,729 of 3,028 lines. Gate of 88 % met. `SparqlEngine` 89.3 % before, 88.5 % after. |
| `dotnet fsi injectors.fsx <Obrys.Store.dll>`, a script outside the repository that reads the assembly's metadata with `System.Reflection.Metadata` and loads nothing | Release, 534 types: no type, field, method or property whose name holds `FailNext`, `DropNext`, `ApplySeam`, `applySeams`, `ImportFault`, `importFaults`, `LastHold` or `Stopwatch`, and no reference to `GetTimestamp` or `GetElapsedTime`. `PlanSeam`, `ImportSeam` with `KeptReference` and `CheckedIris`, `planSeams` and `importSeams` are there. Debug, 797 types: each injector name found, 4 to 10 entries each, and no `LastHold`. |
| `dotnet build spikes/log-costs -c Release` | Build succeeded, 0 warnings, 0 errors. Not run. |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

**The coverage figure.** 19 coverable lines left with the injectors and the stopwatch, and the covered lines fell by 24, so 5 more lines are uncovered in Release. Comparing the two runs' merged line hits by source text, the lines newly uncovered are `applyEntry`'s `with` and its `Error`, `commit`'s marking of the dataset faulted, its refusal of a write to a faulted dataset, and the publish's refusal of a staged graph whose count or digest differs, each reached only through an injector. One line of `Canonical` became uncovered and one of `Patch` covered, which the generated inputs of each run decide. The CI coverage step runs in Release and stays the gate, so those lines count as uncovered there, though the Debug leg runs them.

**The Debug failure.** The test that, outside the module that owns the engine, no member takes a function beside a dataset, reads `Obrys.Store.Initialise+adoptGraph@106..ctor` and `Obrys.Store.Initialise+next@109..ctor`. In Debug the compiler makes closures for `Initialise`'s adoption whose constructors capture the dataset and the operation to run. Release compiles them otherwise and passes. The suite had never run in Debug, so the new leg is the first to show it. Leaving the compiler's types out of the test would loosen a test to get a passing run, and the leg must pass, so the two rules conflict and the choice is the maintainer's. It is pending design decision 2, and until it is answered the workflow's Debug leg fails on this one test.

## Seeded faults

| # | Seeded fault | Caught by |
|---|---|---|
| f1 | the injectors compiled into Release | STD-2's Debug half is that fault in effect. The Debug build is the Release source with the symbol defined, and the same search finds every injector name there, so the Release half's empty answer is a finding and not a blind spot. Not seeded separately into a Release build |

## What was not shown

- **Windows and the workflow.** Not run. The Debug leg runs on Linux alone, as decided.
- **The spike's measurements.** Built, not run. `LogCosts publish` no longer reports the hold of the write lock.
- **R10 and R33.** `openShared`, `openExpecting` and the two `InternalsVisibleTo` of `Obrys.Store.Sqlite` follow T10's answer in the review. They neither fail an apply nor drop a quad, and they are not observing seams in STD-1's sense, since they open a log in a mode no deployment uses. They are unchanged, and neither standard names them.
- **The index.** `vyd find` for test seams in shipped code answered with nothing that bears on it, as the review found. STD-1 and STD-2 would carry it once the index is built from a trusted `vyvid.toml`.

## Choices for the maintainer

| Choice | Options |
|---|---|
| the symbol's name, `OBRYS_FAULT_INJECTION`, and its home in `Directory.Build.targets`, which every project and spike under the root reads | keep, or define it in `Obrys.Store` and `Obrys.Store.Tests` alone |
| the injector tests absent from Release, with STD-2's check in their place | keep, or report them as skipped with `skiptest` and a reason |
| the model's `FailApply` absent from Release, so the property's generator differs between the builds and a seed pinned in one gives another scenario in the other | keep, or keep the command in Release as a step that does nothing |
| STD-1 enforced by review alone | keep, or a check that a seam's table is read only through `TryGetValue` and never written outside tests |
| the spike's hold column dropped | keep, or measure the hold in the spike by compiling a copy of the write path under a spike-only symbol, as `plan-copy` does with `Seam` |
| pending design decision 2 | as its row lists |

## Addendum, 2026-12-10, the Debug failure closed

The maintainer chose that the surface test passes over the types the compiler makes (OB-KDR-008, answer 75), and pending design decision 2 left with it. The test tells such a type by the compiler's marker or by a name no source can write. This branch then took in `main`, with the plan's own collections and the record of an epoch, and one conflict in `src/Obrys.Store/SparqlEngine.fs` was resolved by keeping both sides without the stopwatch. On the merged tree, `dotnet build` gave 0 warnings and 0 errors in Release and in Debug, `dotnet test -c Release` passed 1,130 of 1,130, and `dotnet test -c Debug` passed 1,132 of 1,132. Coverage was not run again on the merged tree. The model's `FailApply` command stays compiled out of Release, so a pinned seed gives a different sequence of commands in the two builds, which stands as built until someone asks for one seed to mean one sequence.
