<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# A restore replays the backup first: Validation Pack

**Work:** TD-21 and TD-23 of the [debt register](../technical-debt.md), built ahead of ratification item T21 of [the review of 2026-12-08](../ratification-2026-12-08.md), so a "no" costs a deleted branch.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 22, 54 and 55, [OB-KDR-002](../../architecture/decisions/OB-KDR-002-repository-layout-and-toolchain.md)'s addendum of 2026-12-07 on the projects, and [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md).
**Run:** 2026-12-08, Linux x64 with 4 cores, .NET SDK 10.0.404. Authored by an agent in autonomous mode, so each result below was read in full. Every full-suite and coverage run held a lock shared with other agents measuring on the same machine. `vyvid.toml` is not trusted on this machine, so `vyd here` wrote nothing.

**Invariant.** A restore never replaces a log with a backup that would not open. A backup is checked with every check opening a dataset applies before the epoch record is read or the log touched, and a refused restore leaves the log, the record and the folder as they were, with no staging file and no epoch allocated (answer 55, TD-21). No command takes a path that is a file the commands manage, and the record's write never follows a link or overwrites a file it did not make (TD-23).

## The design

`Obrys.Store.Sqlite` does not know the store's replay, and a layer test keeps it so. So `Restore.restore` takes the check as a function, `ILog -> Result<unit, string>`, and runs it over the staged copy, after SQLite's page check and the log's identity and before the record is read. `Operations.restore` in `Obrys.Application` gives it `SparqlEngine.checkReplay`, which replays the log through the code `openDataset` now shares, `rebuild` and the control graph's check, and gives the refusal opening gives. The public surface grows by one function, `checkReplay`, and one parameter of `Restore.restore`. The SQLite project's tests pass a check that accepts every log, or one that refuses, since their entries are not patches.

**The other design.** The restore split into two public halves, the first staging and checking the copy and giving a handle, the second allocating the epoch and copying over the log, with the application running the replay between them. It keeps `Restore.restore`'s signature but adds a handle type that owns the held log and the staging file, its disposal, and an order of calls a caller can get wrong. It has more public surface for the same checks, so it was not built.

**Memory.** The replay is the one opening runs, so it builds the backup's graph in memory and drops it after. A restore then needs what a start-up over the backup needs, about 2.4 to 2.7 KiB of heap a quad and about 3 GiB at its peak for a million quads, and takes about as long, 30 s for a million ([OB-3c6](OB-3c6.md)). These are start-up's figures, and a restore with the replay was not timed. A replay that keeps only a digest of each quad's line in place of the graph would need about 60 bytes a quad by our estimate, but it holds the patch rules to the line's equality and not the engine's, which no property here shows to agree, so it was not built.

## What was built

| Path | Holds |
|---|---|
| `src/Obrys.Store/SparqlEngine.fs` | `replayed`, the replay with the control graph's check, which `openDataset` and the new public `checkReplay` share |
| `src/Obrys.Store.Sqlite/Restore.fs` | `restore` and `restoreHolding` take the check of a replay and run it over the staged copy before the record is read. `logFiles` and `recordFiles` name every file the commands manage, and each path a command takes is checked against those it knows |
| `src/Obrys.Store.Sqlite/EpochFile.fs` | the pending file made with `CreateNew` |
| `src/Obrys.Application/Operations.fs` | `restore` gives `checkReplay` to the restore, with the refusal written as text |
| `docs/developer/backup-and-restore.md`, `docs/architecture/threat-model.md` | the runbook and T16 and T18 for what now holds |
| `spikes/log-restore/Program.fs` | a check that accepts every log, since the spike's entries are random bytes |

## Commands and results

From the worktree's root, with the SDK on the path.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | Restored every project, no `NU1xxx` report and no audit finding. |
| `dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet build spikes/log-restore -c Release` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet test -c Release --no-build` | Passed. 1,076 tests, 0 failed, 0 skipped. The suite held 1,068 before. `Obrys.Application.Tests` gained 5 and `Obrys.Store.Sqlite.Tests` 3 |
| `dotnet fsi tools/coverage.fsx` | Passed, 1,076 tests. Line coverage 89.9 %, 2,601 of 2,893 lines, gate of 88 % met. Of the 37 new coverable lines 2 are not covered, the text for a log that could not be read in `Operations.replays` and the line of `stagingOf`, which the compiler inlines |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

The first full run failed one test, the layer test that forbids naming a database driver outside the database projects, since the application's restore tests then damaged a backup through SQLite's driver. They were rewritten to write each damaged backup through the log's interface, in the branch's first commit, and the run above is after that.

**The failing test first.** At the branch's first commit, which adds only the test of the operator's restore, `Obrys.Application.Tests` ran its 24 tests and 4 failed, each with "The damaged backup was restored, in epoch 2.", one for each damage of R1 to R4. At the next commit all pass.

## Tests

| ID | Given, when, then | Level | Positive or negative |
|---|---|---|---|
| R1 to R4 | a log of three entries and a backup of it damaged by a byte changed inside an entry's text, a digest that is not the entry's, a stamp that does not rise, or a patch the rules refuse, when restored through `Operations.restore`, then it is refused naming the sequence that fails, the log's bytes, the record's text and the folder's files are as they were, and the log opens as before | L4 | negative |
| R5 | a backup cut to half its file is refused and changes nothing. A backup holding the log's first 38 of 40 entries restores, reporting head 38 | L4 | both |
| S1 | a check that refuses, when given to the restore, then `BackupRefused` carries its reason, the check saw the staged backup in its own epoch with the log's caps, and the log, the record and the folder are unchanged. With the record missing the refusal is still the backup's, so the check runs before the record is read. With the log lost no log is left. A file that is not a database never reaches the check | L4 | negative |
| S2 | a backup's destination at the staging file or its write-ahead file, a restore of a backup or a log at the record's pending file, a record at the staging file or the backup's write-ahead file, and a create of a log at the pending file or a record at the staging file, then each is `InvalidPath` and nothing changes | L8 | negative |
| S3 | a link at the record's pending file to a file outside the folder, when a restore or a create runs, then each refuses, the link's target is unchanged and nothing is left. A plain file left there is refused and kept, and the restore runs once it is removed | L8 | negative |
| L1 | every damaged log of the replay tests, a sequence missing and a control quad the store does not write among them, then `checkReplay` gives what `openDataset` gives and does not dispose the log | L2 | both |

R1 to R5 write each damaged backup as a new log through the log's interface, since the application's tests may not name a database driver. That interface cannot write a log with a sequence missing, so the restore of one is not shown end to end. L1 shows the replay refusing it, and S1 shows any refusal of the replay refusing the restore.

The restore tests in the store's project now restore with `checkReplay`, so the model of restores across an epoch boundary runs every replay check on each backup.

## Seeded faults

Each was applied to the committed source, the solution built and the three test projects run, the store's restricted to its restore, replay and import tests, and the source restored, checked by comparing `git diff` before and after. g1, g2, g4 and g5 were seeded again after the application's tests were rewritten without a driver, against the final commit.

| # | Seeded fault | Caught by |
|---|---|---|
| g1 | the restore ignores the check's refusal | R1 to R4, S1 |
| g2 | the application gives a check that accepts every log | R1 to R4 |
| g3 | the check skips the control graph's check | L1, once its control quad case was added. Before that, nothing |
| g4 | the check disposes the log | L1, three restore tests of the store, and R5 and the operator's round trip |
| g5 | a refused restore leaves the staging file | R1 to R5, S1, S3 |
| g6 | the pending file written with `Create`, through what is there | S3 |
| g7 | a backup's destination at the staging file accepted | S2 |
| g8 | a log at the record's pending file accepted by a restore | S2 |
| g9 | a restore that made the log keeps it when refused | S1 and an earlier restore test |

## A truncated tail

A backup cut short as a file is refused by SQLite's checks or by the replay, which R5 shows for a cut at half the file. A backup whose last entries are removed whole, at an entry boundary, is a well-formed log of an earlier head. Nothing in the file records the head the backup was taken at, so it is not detectable from the file, and R5 shows it restored. The restore reports the head it restored, and the runbook now has the operator compare it with the head the backup command gave.

## What was not shown

- **Windows and the workflow.** Not run. S3 creates symbolic links, which a Windows runner allows only with the privilege to create them, so it may fail there and not for the reason it tests.
- **A restore's time and memory with the replay.** Not measured. They are taken from start-up's figures, since the replay is start-up's code.
- **A backup whose pages fail SQLite's check while its rows read.** No test damages a page alone, as in OB-3c5.
- **The backup command and the record's pending file.** `backup` does not know the record's path, so a destination at `<record>.pending` is accepted. The record's next write then refuses rather than overwrite it, and the runbook says not to name it.
- **`vyd misses --near`.** The index answered "restore checks backup replays before replacing log" with OB-KDR-008 at 0.69 and nothing nearer. A mechanism entry for a restore that verifies before it replaces would carry it.

## Proposed wording for the debt register

Not written to the register, which is the maintainer's to change.

| Row | Proposed |
|---|---|
| TD-21 | Remove the row, closed by this work. If kept as a narrower row: "A restore replays the backup in memory before it replaces the log, so it needs the memory of a start-up over the backup, about 3 GiB for a million quads. A replay that keeps a digest of each line in place of the graph would need about 60 bytes a quad by our estimate, and needs a property holding the line's equality to the engine's first." |
| TD-23 | "The backup command does not know the epoch record's path, so a destination at `<record>.pending` is accepted, and the record's next write then refuses rather than overwrite it. The permissions of the files the commands make are the process's defaults." The second sentence moves from T18 if TD-24 does not already hold it |

## Choices for the maintainer

| Choice | Options |
|---|---|
| the check given to `Restore.restore` as a function | keep, or the two public halves described above |
| the replay builds the graph in memory | keep, so the checks are opening's own, or the replay over a digest of each line, after a property that the two equalities agree |
| a refused replay reported as `BackupRefused` with text | keep, or a case of its own carrying the sequence |
| a file at the record's pending file refused and kept | keep, or removed when it is not a link, since a stopped write is the likely cause |
| the backup command and the record's pending file | leave, or give `backup` the operator's settings so it knows the record |
