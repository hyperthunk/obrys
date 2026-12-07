<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-2d: Validation Pack

**Slice:** OB-2d, code coverage of the F# and C# code from the test suite, a merged report, a command for it, a run in continuous integration and a gate that fails the build.
**Decisions:** [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md), its addendum of 2026-12-07, Proposed, with [OB-KDR-002](../../architecture/decisions/OB-KDR-002-repository-layout-and-toolchain.md).
**Run:** 2026-12-07, Linux x64 with 4 cores, .NET SDK 10.0.404 and runtime 10.0.15. Authored by an agent in autonomous mode, so each result below was read in full. Another session ran builds and tests on the same machine for part of the time, with a load average of 3 to 8, so each time below is one run and a comparison holds only between runs taken one after the other. `vyvid.toml` is not trusted on this machine, so `vyd here` wrote nothing.

## Commands and results

On the final tree, with every `bin` and `obj` under `src/` and `tests/` deleted first.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | Restored all sixteen projects from the regenerated lock files, no `NU1xxx` report and no audit finding. |
| `dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors, 20.3 s. |
| `dotnet test -c Release --no-build`, twice | Passed. 1,066 tests, 0 failed, 0 skipped, 37 s and 39 s. |
| `dotnet fsi tools/coverage.fsx --no-build`, twice | Passed. 1,066 tests, line coverage 89.6%, branch 79.0% and 78.8%, gate met, 41 s and 44 s. |
| `dotnet fsi tools/coverage.fsx` | Built, then as above, line 89.6%, gate met, 46 s. Left the lock files unchanged. |
| the same with `lineGate` set to 90 | Exit code 1, the summary and the HTML report written, `Gate: line coverage of at least 90%, NOT MET`. Set back to 88. |
| the same with `Asset.create` not trimming, the domain's tests rebuilt | Exit code 2, two properties failed, no report written. Source restored. |
| `reuse lint` 6.3.0, before and after | Not compliant before and after, with the same 342 files lacking licence information, all outside this change. Each new file carries a licence. See below. |
| the contract's terms that must not be published | Searched the changed files, none found. |

`PackageTests`, the check of OB-KDR-005's decision 6, ran in each test run above and passed with `coverlet.MTP` in every test project. Its list of test packages already held `coverlet` and `Microsoft.Testing.`.

## What was built

| Path | Holds |
|---|---|
| `Directory.Packages.props` | `coverlet.MTP` 10.1.1 |
| `Directory.Build.targets` | new, the one reference to `coverlet.MTP`, for every project that sets `IsTestProject` |
| `tests/*/packages.lock.json` | regenerated. The F# test projects now resolve the testing platform at 2.5.2 rather than 2.3.3 |
| `dotnet-tools.json` | new, at the root, ReportGenerator 5.6.3 as a local tool |
| `tools/coverage.fsx` | new, the command, and the gate `lineGate = 88` |
| `tools/coverage.testconfig.json` | new, what is measured and what is excluded |
| `.github/workflows/ci.yml` | three steps on the Linux leg, coverage, its summary to the job page, and the report as the artifact `coverage-report` |
| `REUSE.toml` | the two JSON files annotated |
| `README.md` | a section on coverage under Build and test |
| `docs/architecture/decisions/OB-KDR-005-testing.md` | the addendum, Proposed |
| `docs/developer/pending-design-decisions.md` | row 1, the mise task |

**The command** deletes `artifacts/coverage/`, runs `dotnet test -c Release` with `--results-directory artifacts/coverage/results --results-directory-layout per-module --coverlet --config-file tools/coverage.testconfig.json`, restores the local tools, and runs ReportGenerator over every Cobertura file into `artifacts/coverage/report/` as HTML, a text summary and a summary for the job page, with `minimumCoverageThresholds:lineCoverage=88`. It prints the text summary and the gate's verdict and exits with the first failing step's code. The per-module layout gives each test application its own folder, since coverlet names a report by a time stamp to the millisecond and eight applications run in parallel.

**The settings.** A configuration file is the only way to stop coverlet excluding compiler-generated code, since on the command line its default attributes are merged with ours. With a file, coverlet's defaults and its exclusions found at run time are dropped, so the file states the include `[Obrys.*]*`, the exclude `[Obrys.*.Tests]*`, the attributes `ExcludeFromCodeCoverage` and `GeneratedCode`, the file `src/Obrys.Web/Program.cs`, assemblies without sources, single hits and Cobertura. Single hits record whether a point ran and not how often, which is all a line figure needs, and took the store's tests from 113 s to 37 s.

**Continuous integration.** The coverage step runs after the ordinary test step on `ubuntu-latest` alone, so both systems keep a plain run as evidence and Linux runs the suite twice, about 45 s more. The summary and upload steps run when the report exists, also after a missed gate. The upload uses `actions/upload-artifact` at `cf430e030ddbb5b0abf93d22962f4752f3646cd9`, which `git ls-remote` showed as the tag `v7.0.2`, a commit of 2026-10-07. The workflow was not run, since nothing was pushed.

## The comparison

Each tool was run against a copy of this tree on 2026-12-07.

| Tool | Licence | Runs as Obrys runs tests | Both languages | Separate process | Cost on the suite | Where its F# figures mislead | Needs | Maintenance |
|---|---|---|---|---|---|---|---|---|
| `coverlet.MTP` 10.1.1, chosen | MIT | yes, an extension of Microsoft.Testing.Platform, `--coverlet` | yes, Expecto and MSTest | through `coverlet.console`, shown below | 41 to 45 s against 37 to 42 s plain, with single hits. 99 to 118 s without | its defaults drop compiler-generated code, which in F# holds closures and split-off function halves. Fixed by the configuration file | a package in each test project, and the console tool for a separate process | releases 2026-09-27 and 2026-11-15, a further one with branch fixes being prepared |
| `coverlet.msbuild` 10.1.1 | MIT | no. `dotnet test /p:CollectCoverage=true` passed and wrote nothing | not shown | no | none, since it measured nothing | none, since it measured nothing | a package in each test project | its own documentation says it does not work under the testing platform |
| `coverlet.collector` 10.1.1 | MIT | no. `--collect "XPlat Code Coverage"` refused as an unknown VSTest option, exit code 5 | not shown | no | none | none | a package in each test project | as above |
| `Microsoft.Testing.Extensions.CodeCoverage` 18.12.0 and `dotnet-coverage` 18.12.0 | Microsoft .NET Library terms, closed source | yes, `--coverage`. Already in both MSTest projects through the MSTest package | yes | yes, `dotnet-coverage collect` with a session, stopped by `shutdown`, shown below | 44 to 45 s against 42 s plain | each closure is reported as a class, 220 classes against 43, and it counted 2,880 branches where coverlet counted 1,892 | a package in each F# test project, and the tool for a separate process | Microsoft's, 18.12.0 released 2026-10-06 |
| AltCover 9.0.189 | MIT | its `dotnet test` integration reaches VSTest alone in this release. Instrumenting the built folder and `altcover runner` works | F# shown, C# not tried | yes, by instrumenting the host's folder, not tried | the store's tests 120 s | the instrumented assembly references AltCover's recorder, which failed `Obrys.Eligibility`'s surface test, and the store's tests reported 21% of points visited, unexplained | a global or local tool | 9.0.189 released 2026-11-18, its support for the testing platform on its main branch, unreleased and marked experimental |
| ReportGenerator 5.6.3, chosen to merge | Apache-2.0 | reads Cobertura from either tool | yes | merges any Cobertura file | under 1 s | it leaves out classes named `<StartupCode$...>`, which hold an F# module's top-level values, so `Terms.fs` and `Schema.fs` are absent and the overall figure is about 0.5 points under a count of unique lines | a local tool | released 2026-12-05, two days before this run. The job page's method row links to its paid edition |

**Where the F# figures mislead**, from real files in the reports.

- **Split functions and closures.** The F# compiler moves the rest of a long function into a method named like `single$cont@14` and lambdas into closure classes, and marks both compiler-generated. With coverlet's default, `Evaluator.fs` counted 19 lines where Microsoft's tool counted 53, and `LogCompression.compress` and `decompress` were absent past their first lines, so a file looked 100% covered while most of its logic was unmeasured. With the configuration file, coverlet and Microsoft's tool find the same 2,975 coverable lines over all files.
- **Branches.** On the same lines the two tools disagree. In `SqliteLog.fs` the `if` and `elif` tests at lines 174 to 188, inside a lambda, have no branch in coverlet's report and two each in Microsoft's, while the match on three results at line 190 has 28 in coverlet's and 8 in Microsoft's. In `Plan.fs` the literal patterns at lines 307 and 308 have 10 branches each in Microsoft's and none in coverlet's. Neither count follows the source's cases, so branch coverage is reported and not gated.
- **Generated input.** Property tests draw new cases each run, so covered lines moved between 2,536 and 2,538 across six runs of the same build. The gate is 1.6 points under the baseline, which absorbs this many times over.
- **Inline functions, `task` and `async`.** None is in `src/`, so none was examined. The one asynchronous member, `AssetCatalogue.ListAssets`, returns `Task.FromResult`.
- **A computation expression.** `result { }` in `Plan.fs` is measured through closures, `readBinding@104-1` and the like, and is counted once the closures are measured.

## The baseline

From the final tree's runs, all eight test projects merged, as ReportGenerator counts. Covered lines vary by a line or two between runs.

| Assembly | Line | Branch |
|---|---|---|
| Obrys.Application | 100% (35 of 35) | 86.6% (26 of 30) |
| Obrys.Domain | 100% (4 of 4) | 100% (2 of 2) |
| Obrys.Eligibility | 97.7% (305 of 312) | 93.5% (216 of 231) |
| Obrys.Publication | 100% (6 of 6) | 100% (2 of 2) |
| Obrys.Store | 88.3% (1,605 of 1,816) | 78.2% (985 of 1,259) |
| Obrys.Store.Log | 84.7% (50 of 59) | 97.8% (45 of 46) |
| Obrys.Store.Sqlite | 89.2% (529 of 593) | 67.5% (216 of 320) |
| Obrys.Web | 100% (4 of 4) | 100% (2 of 2) |
| **Overall** | **89.6% to 89.7% (2,536 to 2,538 of 2,829)** | **78.8% to 79.0%** |

The least covered files, by unique lines over the raw reports.

| File | Line | Lines | Uncovered | Branches |
|---|---|---|---|---|
| `src/Obrys.Store.Sqlite/EpochFile.fs` | 71.1% | 32 of 45 | 13 | 51 of 70 |
| `src/Obrys.Store/Check.fs` | 72.2% | 65 of 90 | 25 | 37 of 65 |
| `src/Obrys.Store/EncodeForUri.fs` | 79.3% | 46 of 58 | 12 | 45 of 60 |
| `src/Obrys.Eligibility/Walk.fs` | 83.3% | 15 of 18 | 3 | 10 of 12 |
| `src/Obrys.Store.Log/Log.fs` | 85.2% | 52 of 61 | 9 | 45 of 46 |
| `src/Obrys.Store/Imports.fs` | 85.5% | 100 of 117 | 17 | 46 of 58 |
| `src/Obrys.Store/Patch.fs` | 87.5% | 147 of 168 | 21 | 131 of 157 |
| `src/Obrys.Store/SparqlEngine.fs` | 89.2% | 856 of 960 | 104 | 349 of 474 |

`SparqlEngine.fs` holds the most uncovered lines, 104, then `SqliteLog.fs` with 30 and `Check.fs` with 25.

**One figure or one for each assembly.** One overall figure is gated. A gate for each assembly would stop a small assembly from falling behind a large one, but three assemblies hold four to six lines each, where one line moves the figure by 17 to 25 points, and `Obrys.Store` holds 64% of the lines and sets the overall figure almost alone. ReportGenerator gates the overall figure only, so a gate for each assembly would be code of ours in the script reading its JSON summary.

## Integration and browser tests

What exists today. No test drives a browser, starts `Obrys.Web` or uses an in-process test server. `Obrys.Web.Tests` renders the page with `HtmlRenderer` and checks the project's references, and `Obrys.Publication.Tests` does the same for the document. The tests that reach beyond one process are the SQLite and store tests, which open real database files and start the test program again as a second process to hold or race a log. They are measured with the rest. Whether the second process's hits are counted was not checked.

**A host started apart.** In a throwaway folder outside the repository, the built `Obrys.Web` was started under `coverlet.console` 10.1.1 with `--include "[Obrys.*]*"` and `ASPNETCORE_URLS` set, driven by Playwright's Chromium to `/` and to a missing page, and stopped with `SIGTERM` to the host process alone. Coverlet wrote a Cobertura report on the host's exit with `Assets.razor` and `Program.cs` at 100%, and ReportGenerator merged it with the suite's reports, raising `Obrys.Web` to 100% with `Program.cs` included. The same host under `dotnet-coverage collect --session-id` and `dotnet-coverage shutdown` gave `Program.cs` 11 of 12 lines, since the shutdown ends the process before `app.Run` returns. Stopping the console's own process instead of the host loses the report, which happened once in the experiment.

**How a browser suite would plug in.** A test project that starts the host and drives it, by Playwright for .NET or by plain HTTP, adds `coverlet.console` to `dotnet-tools.json`, starts the host under `dotnet coverlet <host folder> --target dotnet --targetargs "exec <host folder>/Obrys.Web.dll"` with the include of `tools/coverage.testconfig.json` and its exclusions as options, stops the host with `SIGTERM`, and writes its Cobertura file under `artifacts/coverage/results/`, where the script's ReportGenerator call already reads it. `Program.cs` then leaves the exclusions. Coverlet's console takes options and not the configuration file, so the two lists would need to be kept equal, or the script made to pass both from one list.

## Run time

One run each, taken in sequence, on the loaded machine.

| Run | Seconds |
|---|---|
| plain, before this change | 63, then the other session's load fell. Not compared |
| plain, final tree | 37, 39 |
| coverlet, single hits, the script with its report | 41, 44, 46 with the build |
| coverlet, every hit | 99, 110, 118 |
| Microsoft's extension | 44, 45 |
| AltCover, the store's tests alone | 120, against 40 for the store's tests plain |

The store's tests dominate every run, 37 to 41 s of a plain run.

## What could not be shown

- **Windows and the workflow.** Not run. On Windows coverlet rewrites each test project's copies of our assemblies before the run and puts them back after, and a file another process holds, such as the second process of the SQLite tests, could stop the put-back. The exclusion of `Program.cs` is a glob with forward slashes, which coverlet was not seen to match against a Windows path. The workflow runs coverage on Linux alone, so these would meet a developer on Windows and not the build.
- **Dependabot and the tool manifest.** Whether Dependabot's NuGet updater reads `dotnet-tools.json` at the root, rather than in `.config/`, was not checked. The manifest pins an exact version with no content hash, and the tools' restore is not audited as the projects' restore is.
- **Second processes.** Whether coverlet counts what a test's second process runs was not checked.
- **`vyd misses --near`** listed no near answer from this slice. The asks on code coverage and on a gate in continuous integration answered weakly, best OB-KDR-005 at 0.70, and would be carried by a standard for coverage, which the index does not hold.

## Found outside the slice

- **REUSE.** `reuse lint` 6.3.0 reports the repository not compliant at the slice's base commit, with no file carrying copyright information, 338 files under `.claude/skills/` and four others without licence information, and the text of MIT missing from `LICENSES/`.
- **MSTest brings Microsoft's coverage extension** into both C# test projects transitively, so a package under closed-source terms is already in the test graph.
- **`REUSE.toml` names `.config/dotnet-tools.json`**, which no file has used.

## Decisions to ratify

| # | Choice | Options |
|---|---|---|
| 1 | coverlet through `coverlet.MTP` in every test project | keep, or Microsoft's extension and `dotnet-coverage`, faster for a separate process and closed source |
| 2 | compiler-generated code measured, by a configuration file that replaces coverlet's defaults | keep, or coverlet's defaults with F#'s split functions and closures unmeasured |
| 3 | single hits | keep, or every hit at about three times the run time, which only a report of hit counts needs |
| 4 | ReportGenerator as a local tool in `dotnet-tools.json` at the root, at 5.6.3 | keep, or `.config/dotnet-tools.json`, a new root folder, or 5.6.1, released 2026-11-20, for a version that has aged |
| 5 | the command as `dotnet fsi tools/coverage.fsx` and no `mise` task, by OB-KDR-002 | keep, or a `mise` task, pending decision 1 |
| 6 | a gate on overall line coverage at 88, with the baseline at 89.6 | keep, or a figure the maintainer sets, or a gate for each assembly |
| 7 | branch coverage reported and not gated | keep, or a branch gate at 77 on coverlet's count |
| 8 | the exclusions, test assemblies, other packages, `ExcludeFromCodeCoverage`, `GeneratedCode` and `src/Obrys.Web/Program.cs` | keep, or measure `Program.cs` and accept `Obrys.Web` at 25% until a suite starts the host |
| 9 | coverage on the Linux leg after the ordinary test step, the summary and report kept also after a missed gate, retained 14 days | keep, or coverage in place of the ordinary step on Linux, saving about 40 s, or on both legs |
| 10 | `coverlet.MTP` as the sixth third-party test package, with the testing platform raised to 2.5.2 in the F# test projects | the maintainer's word, as AGENTS.md asks of a test package |
| 11 | the report in `artifacts/coverage/`, which `.gitignore` already ignored | keep, or `TestResults/` |

**Technical debt proposed**, not written to the register. A gate for each assembly once the small assemblies grow. The second processes' coverage unchecked. The coverage settings for a separate process kept apart from `tools/coverage.testconfig.json`. The local tools restored without a content hash or an audit.
