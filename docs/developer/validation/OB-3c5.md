<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3c5: Validation Pack

**Slice:** OB-3c5, in the [sketch of OB-3c](../sketches/ob-3c-log-of-changes.md), sections 2, 5, 8 and 9.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 1, 9, 15, 22, 53, 54, 55, 56 and 61, with [OB-KDR-003](../../architecture/decisions/OB-KDR-003-web-layer-and-language-boundary.md) and [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md).
**Run:** 2026-12-07, Linux x64 with 4 cores, .NET SDK 10.0.404 and runtime 10.0.15, on a tree with every `bin` and `obj` under `src/` and `tests/` deleted. Authored by an agent in autonomous mode, so each result below was read in full. `vyvid.toml` is not trusted on this machine, so `vyd here` wrote nothing. Built beside OB-3c4 from the same commit, so nothing of OB-3c4's is here.

## Commands and results

| Command | Result |
|---|---|
| `mise exec -- dotnet restore --locked-mode` | Restored all sixteen projects, no `NU1xxx` report and no audit finding. |
| `mise exec -- dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors, 23.2 s. |
| `mise exec -- dotnet test -c Release --no-build` | Passed. 1,056 tests, 0 failed, 0 skipped, 41.5 s. |
| `mise exec -- dotnet run --project spikes/log-restore -c Release` | `DONE in 68 s`, figures below. |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

| Test project | Tests | Before |
|---|---|---|
| Obrys.Domain.Tests | 6 | 6 |
| Obrys.Store.Log.Tests | 8 | 8 |
| Obrys.Store.Sqlite.Tests | 47 | 34 |
| Obrys.Store.Tests | 845 | 839 |
| Obrys.Eligibility.Tests | 121 | 121 |
| Obrys.Application.Tests | 19 | 17 |
| Obrys.Publication.Tests | 3 | 3 |
| Obrys.Web.Tests | 7 | 7 |

The suite held 1,035 before the slice. The Store tests took 39.5 s of the run and the Sqlite tests 10.9 s.

## What was built

| Path | Holds |
|---|---|
| `src/Obrys.Store.Sqlite/EpochFile.fs` | the epoch record, internal, its form, its reader and its atomic write |
| `src/Obrys.Store.Sqlite/Restore.fs` | the create, backup and restore commands and their refusals |
| `src/Obrys.Store.Sqlite/SqliteLog.fs` | helpers made internal for the commands, and `Run`, which runs a backup on the log's connection under its lock |
| `src/Obrys.Store/Initialise.fs` | `initialise` over `change`, in batches within the caps |
| `src/Obrys.Store/SparqlEngine.fs` | `change` writes through `changeOfKind`, and two internal helpers, `logCaps` and `holdingWriter` |
| `src/Obrys.Store/Commit.fs`, `src/Obrys.Domain/Obrys.Domain.fsproj` | the cause kind `obst:initialise`, accepted at replay |
| `src/Obrys.Application/Operations.fs` | the operator's commands, with the epoch record named in configuration |
| `docs/developer/backup-and-restore.md` | the runbook |
| `spikes/log-restore` | the measurement below |

**The epoch record** is a file of three ASCII lines, `obrys-epoch-record 1`, `epoch <n>` and `state allocated|begun`, refused in any other form or over 128 bytes. It is written to `<record>.pending`, flushed, and renamed over the record. `createLog` writes it at epoch 1, begun.

**Restore** validates its three paths and refuses one that is another's or one of the log's companion files. It holds the log's file exclusively, or makes it where it is missing, copies the backup to `<log>.restoring`, opens it there, and checks it by `quick_check` and as Obrys's log at this schema version. It reads the record and allocates the record's epoch plus one, after refusing a record that is missing, malformed, behind the larger of the log's and the backup's epochs, or begun and ahead of the log's. It writes the record as allocated, begins the epoch in the staging file through `BeginEpoch`, copies the staging file over the log through SQLite's backup interface in one transaction, checks the log's epoch, and writes the record as begun. A record left at allocated by a restore that stopped lets the next restore run, and that epoch is reported as skipped.

**Backup** runs SQLite's backup interface on the connection that holds the log, under the log's lock, into a new file it claims with `CreateNew`, puts the copy in rollback journal mode, checks it as Obrys's log, and gives its epoch and head.

**`initialise`** refuses content the doors refuse, a quad twice and empty content, cuts the canonical order of the quads into batches whose patch text fits the cap, and with the writer mutex held across every batch refuses a log that holds an entry and writes each batch through `change` under the cause kind `obst:initialise`, whose identifier is the release. It moves onto `adopt` when OB-3c4 is merged, so readers see each graph whole at its publish. Until then readers see each batch as it is applied, a failure part way leaves the batches before it, and a second `initialise` is refused, so the operator creates a new log.

## The done condition

| Brief | Shown by |
|---|---|
| a restore bumps the epoch and records it, and the sequence continues | `RestoreTests`, a model of appends, backups, restores and restores after the log is lost, comparing the rows, the epoch, the `log_epoch` table and the record after each command, and an append in the new epoch at the next sequence |
| a second restore of the same backup gets a further epoch | the model, and an example of three restores of one backup, the third with the log lost |
| a restore is refused while the log is open | a second process holding the log, this process holding it, and a dataset holding it. Nothing changes |
| a stale dataset refuses to write after a real restore | `RestoreDatasetTests`, a dataset over the file shared, a restore beside it, `LostRace(EpochMoved(1, 2))` then `Stale`, and a reopen in epoch 2 |
| replay across an epoch boundary equals the model | a property of changes before a backup, between, and after its restore, reopened and compared |
| the record's failure cases are each refused with a reason | missing, twelve malformed texts, behind the log, allocated behind the log, begun ahead of the log, ahead after a copy put back, behind a backup with the log lost. The log and the record are unchanged by each |
| create refuses an existing file | an existing log, an existing record, the record at the log's path |
| `initialise` on a non-empty log is refused | an example, and nothing written |
| `initialise` | a property over 1 to 60 quads at a cap of 1 KiB, each batch within the cap under its cause, the same entries for a permutation and a repeat, and a replay that shows the content. Refusals of each door |
| the application's commands | `OperationsTests`, create, initialise, backup while open, restore refused while open, two restores and a stopped backup through configuration |

## Seeded faults

Each was applied to the committed source with the slice's tests in the tree, the named suite built and run, and the source restored. No source file changed after the last of them.

| # | Seeded fault | Caught by |
|---|---|---|
| f01 | the restore does not begin the epoch | 9 Sqlite tests, the model among them, and 3 Store tests |
| f02 | the epoch allocated from the databases' epochs, not the record's | at first two tests, neither the model, since the log was always there. The model gained a restore after the log is lost, and then four tests caught it |
| f03 | the record not written as begun | the model and two others |
| f04 | a missing record taken as epoch 1 | the record test |
| f05 | a record behind not refused | the record test and the backup test |
| f06 | a record ahead not refused | the record test and the copy test |
| f07 | the restore holds the log shared, not exclusively | nothing. The refusal while another holds it comes from the holder's lock, and what exclusive holding adds, that no deployment starts during a restore, no test times |
| f07b | a held log reported as a fault, not `LogInUse` | three tests, the second process among them |
| f08 | an epoch recorded as beginning at sequence 1 | the model and the second-restore test |
| f09 | an append that does not compare the epoch | the stale dataset test, and OB-3c3's epoch test |
| f10 | replay refuses an entry of an earlier epoch | the boundary property and two others |
| f11 | create overwrites a record | the create test |
| f12 | create overwrites a log | the create test and OB-3c2's |
| f13 | `initialise` does not check the log is empty | the non-empty test |
| f14 | `initialise` in one batch | the batch property and the refusals test |
| f15 | replay does not accept the initialise kind | the batch property |
| f16 | the backup does not claim its destination | 10 tests |
| f17 | the backup left in write-ahead mode | 10 tests |
| f18 | a backup beside a write-ahead file accepted | the backup test |
| f19 | batches in the content's order, not canonical | the permutation in the batch property |

## Measurements

From `spikes/log-restore`, one run each, with entries of 1,330 bytes. The [spike's README](../../../spikes/log-restore/README.md) has the method.

| Entries | File MiB | Backup while held ms | Restore ms | Second restore ms |
|---|---|---|---|---|
| 10,000 | 19 | 49.7 | 170.5 | 156.7 |
| 40,000 | 79 | 197.8 | 670.0 | 711.2 |
| 160,000 | 317 | 617.7 | 2,519.1 | 2,723.2 |

## Records changed

- `docs/developer/backup-and-restore.md` is new, the runbook of answer 22 with answer 53's consequences for an operator.
- `spikes/README.md` has the row for `log-restore`.
- The status board, OB-KDR-008, the threat model and the registers are unchanged.

## What could not be shown

- **Windows and the workflow.** Not run. The rename over the record replaces a file on Windows through the framework's `File.Move`, which no test has run there.
- **f07.** No test shows a deployment refused while a restore runs.
- **A backup whose pages fail `quick_check`.** No test damages a page, so the check is held by the code alone.
- **A power failure after the rename of the record.** The folder is not flushed, so the older record may return. The restore then refuses it as behind, and the runbook says how to write one by hand.
- **The threat model.** Not revised. The restore takes a backup file, an input of T15's kind, which replay checks at the first open, and adds the epoch record, whose tampering can make a restore refuse or, set behind by someone who can write it, allocate an epoch twice. The maintainer decides whether that is a new threat or part of T15.
- **The provenance of `initialise`.** The sketch has the cause name the static file's digest, and the metadata has no provenance field yet, so only the release is recorded.
- **`vyd misses --near`** listed no near answer from this slice, and `vyd misses` recorded its two asks as misses, on an epoch allocated outside the database it restores and on an operator's runbook for SQLite's backup interface. The first would be carried by a mechanism entry for LATTICE's epoch (MEC-64 and PAT-37), the second by a standard for operator documentation, neither of which the index holds.

## Decisions to ratify

Each is the smallest reversible reading where the records were silent.

| Choice | Options |
|---|---|
| the epoch record a three-line file, named by `OperatorSettings.EpochRecord`, written by a flushed file renamed over it, holding the last epoch and its state | keep, or a record of every epoch allocated, or a small database of its own, or a second copy in the file store when OB-3e exists |
| a record missing, malformed, behind, or begun and ahead, refused. Allocated and ahead accepted, the epoch reported skipped | keep, or refuse allocated and ahead too, so an operator must look after every stopped restore |
| a hand-written record as the way back from a lost record | keep, or a command that writes one from the log and the backups |
| the restore makes a missing log from the backup | keep, or refuse and ask for `createLog` first |
| the restore stages a copy beside the log, `<log>.restoring`, and copies it over in one transaction, needing two copies' disk | keep, or begin the epoch in the log after the copy, one copy and a window where the log holds the backup in an old epoch |
| a backup accepted from a stopped file copy, refused with a write-ahead file beside it, and checked by `quick_check` | keep, or the backup command's copies alone |
| the backup put in rollback journal mode, refusing an existing destination, run under the log's lock | keep, or write-ahead mode beside a write-ahead file |
| the record of each epoch in `log_epoch` as JSON, `{"backup":{"epoch","head"},"kind":"restore","restoredAt"}`, and epoch 1's `{"createdAt","kind":"create"}`, with the time the host supplied | these, or canonical JSON with the principal |
| the commands as functions in `Obrys.Application.Operations`, with no command-line project. A backup of a running deployment takes the `ILog` the host opened, which `Storage.openDataset` does not give | keep, or a host command, or a backup operation on the dataset |
| `OperatorSettings` apart from `StorageSettings`, so OB-3c4's edits do not meet these | keep, or one record |
| the runbook in `docs/developer/`, since the repository has no place for an operator's guide | keep, or a decision for one |
| `initialise` over `change` with the writer mutex held across its batches by an internal `holdingWriter`, which takes a function and is listed among the owner's members in `SurfaceTests` | keep until it moves onto `adopt`, or write the loop inside `SparqlEngine` |
| the coined cause kind `obst:initialise`, `Namespaces.InitialiseCause`, with the release as the cause's identifier and the principal from the caller | these, or a principal of the application's own coined now |
| `InternalsVisibleTo` from `Obrys.Store.Sqlite` to `Obrys.Store.Tests`, for the restore beside a shared dataset | keep, or a test seam of another kind |

**Public additions.** `Obrys.Store`, the module `Initialise` with `InitialiseFailure` (`InputRefused`, `LogNotEmpty`, `WriteFailed`) and `initialise`, pinned in `SurfaceTests`. `Obrys.Store.Sqlite`, the module `Restore` with `CommandFailure` (`InvalidPath`, `LogRefused`, `LogInUse`, `BackupExists`, `BackupRefused`, `RecordExists`, `RecordMissing`, `RecordMalformed`, `RecordBehind`, `RecordAhead`, `CommandFault`), `Captured`, `Restored`, `create`, `backup` and `restore`. `Obrys.Application`, `OperatorSettings` and `Operations` with `createLog`, `backup`, `backupStopped`, `restore` and `initialise`. `Obrys.Domain`, `Namespaces.InitialiseCause`.
