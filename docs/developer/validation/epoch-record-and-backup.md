<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# The record of an epoch and a backup of a running host: Validation Pack

**Branch:** `epoch-record-and-backup`, from `main` at `857b223`, built ahead of the ratification of 2026-12-08, its T13 and T14.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 9, 17, 53 to 55 and 64. The answers to T13 and T14 are recorded elsewhere, as answers 73 and 74.
**Run:** 2026-12-09, Linux x64 with 4 cores and 16 GiB of memory, .NET SDK 10.0.404 and runtime 10.0.15. Authored by an agent in autonomous mode, so each result below was read in full.

## What was built

### T13, the record of an epoch

- **`Obrys.Store.Sqlite.EpochMetadata`**, a module of its own, writes and reads the JSON `log_epoch` holds beside each epoch. `create beginning principal time` makes a record in format 2, `read text` reads either format, and `principal record` gives the principal, or none for format 1. The writer and the reader are internal to the module and its tests.
- **Format 2** has `"format":2` and the operator's principal. Its time keeps the offset the host gave, in the canonical text an entry's metadata uses (answer 64), and a restore of a backup that held no entry writes no `head`. For example `{"backup":{"epoch":1,"head":4},"format":2,"kind":"restore","principal":"operator-1","restoredAt":"2026-12-07T09:00:00Z"}`.
- **Format 1** is what the commands wrote before, with no `format` key, no principal, a UTC time to the tick and a `head` of 0 for an empty backup. It reads as the case `Format1`, which states that no principal was recorded and supplies none. A format 1 record is never rewritten, and a restore keeps the backup's records as they are, so a log can hold both.
- **Both are canonical JSON by RFC 8785**, written with the writer of strings and times the commit metadata uses. That writer moved from `Commit.fs` to a public module of `Obrys.Store.Log`, `MetadataText`, since `Obrys.Store.Sqlite` does not reference `Obrys.Store`. The reader parses, checks each field as `create` does, writes the record again and compares the bytes, so it reads the canonical text and nothing else.
- **The principal is a parameter** of `Restore.create`, `Restore.restore` and `Restore.restoreHolding`, and of `Operations.createLog` and `Operations.restore`. It is checked as the metadata's principal is, opaque, 1 to 256 characters of printable ASCII, and the time as the metadata's time is. Both are checked before the commands hold or make anything, and a refusal is the new `CommandFailure.MetadataRefused`. The restore seals its record before it marks the epoch allocated in the epoch record, so a refusal there cannot strand an allocated epoch.

### T14, a backup of a running host

- **`SparqlEngine.backup dataset destination`** gives `Result<Captured, DatasetFailure>`. It refuses a dataset with no log as `NotBackedByLog`, a disposed dataset, or one disposed during the copy, as `Closed`, and gives every other refusal as the new case `DatasetFailure.BackupFailed of BackupFailure`.
- **`Operations.backupRunning dataset destination`** calls it, in the style of the other commands. `Operations.backup` on an `ILog` stays for a host that holds its log, and `backupStopped` is unchanged.
- **The log copies itself.** `Obrys.Store.Log` gains the interface `ILogBackup` with one member, `Backup destination`, the record `Captured`, moved there from `Restore`, and the union `BackupFailure`. `SqliteLog` implements it with the copy that was in `Restore.backup`, which now calls it, so both backups are the same code.
- **The runbook**, [backup-and-restore.md](../backup-and-restore.md), describes `backupRunning`, the principal of create and restore, the refusal `MetadataRefused`, and a new section on the record of each epoch.
- **The log-restore spike** passes a principal and runs a writer beside the backup, so the wait an append meets is measured.

### What the running backup holds, and for how long

The dataset takes none of its own locks for the copy. It takes the read lock for a moment before the copy to see it is open, and again after a refusal of the log to tell a disposal from another failure. The log runs the whole backup under its own lock, the one every call of the log takes, which is what `Restore.backup` held before: the copy through SQLite's backup interface, the change of the copy's journal mode, and the read of the copy's position. So readers go on, a write is applied and published as before, and a writer waits only at its append, for at most the length of the copy. The position the copy holds is one the log held. It may be one entry past what readers saw, where an append had committed and its apply had not.

## Commands and results

Every command from the repository root, each under the lock that keeps measurements apart.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | exit 0, all projects up to date |
| `dotnet build -c Release` | 0 warnings, 0 errors |
| `dotnet test -c Release --no-build` | 1,121 passed, 0 failed. `main` at `857b223`, built and run the same way, passed 1,106, so 15 are new |
| `dotnet fsi tools/coverage.fsx --no-build` | 1,121 passed. Line coverage 90.6 percent, 3,022 of 3,332, against the gate of 88, branch 79.8 percent. `EpochMetadata` 96.2, `MetadataText` 90.7, `Restore` 90.2, `SqliteLog` 89.6, `SparqlEngine` 90, `Operations` 100 |
| `dotnet run --project spikes/log-restore -c Release` | exit 0 in 45 s, every check passed, figures below |

The first run of the suite failed one test, the store's surface, since it lacked the property `DatasetFailure.BackupFailed`. The pin was added. A first run of the coverage was stopped by its time limit and is not counted. Its test folders and output were made in its last minute, so it had waited for the lock. The build, the suite and the coverage were run again after the case f3 added below, with the results in this table.

### The tests

| Test | Where | Holds |
|---|---|---|
| the reader reads back what the writer wrote, in both formats, and the text is RFC 8785's | `EpochMetadataTests.fs`, property | a round trip, checked against the framework's own serialiser of the parsed text |
| the canonical text is the same whatever the order of keys and the white space of a text read, and only the canonical text is read | the same, property | a reordered or spaced text is refused, and its canonical text read |
| a record is the same bytes for equal inputs, whatever the order it was built in, on a repeat and under a permutation | the same, property | bytes equal under a repeat, a permutation of a batch, and a time built from UTC ticks or from clock and offset |
| a record written before T13 reads, in format 1, with no principal stated, and writes back to the same text | the same, property | old texts made by the old `sprintf`, copied into the test |
| the records the commands wrote before T13 read | the same | the texts OB-3c5's tests pinned, an empty backup's head of 0 among them |
| a format 2 record is written as these texts | the same | pinned texts, an offset of `+05:30` with half a second among them |
| a principal or a time the metadata refuses is refused, and so is a number RFC 8785 cannot write exactly | the same | each refusal of `create` |
| each text that is not a record's canonical text is refused | the same | malformed texts, a missing or extra key, wrong types, a format marker of 1 or 3, a principal in the wrong format, a time in the other format's form or not canonical, an unknown kind, white space and keys out of order |
| create and restore write format 2 with the operator's principal, and the backup's format 1 records still read after a restore | the same | a log made with a format 1 record of its creation, then restored |
| create and restore refuse a principal or a time the metadata refuses, before anything is made or held | the same | no file made, nothing staged, the epoch record and the log unchanged, and the refusal given ahead of `LogInUse` while another holder has the log open |
| a backup taken while a writer changes the dataset holds a position the log held, and restores to the state at that position, through every check of replay | `RestoreDatasetTests.fs`, property | the restored state equals the model's state at the captured head, which lies between the head before the backup and the last |
| a backup is refused as a value for a dataset with no log, a disposed one, one whose log cannot copy itself, and a destination it does not take | the same | each refusal, and no file for a disposed dataset |
| a backup raced with the dataset's disposal gives the copy or Closed, and leaves no file when it gives Closed | the same | 20 rounds |
| a principal or a time the metadata refuses is refused by create and restore, and nothing is made or changed | `OperationsTests.fs` | through `Operations` |
| a host that opened through Storage.openDataset backs up while running, and the backup restores | the same | `backupRunning`, its refusals, then a restore and a reopen at the copy's head |

The existing restore tests now pass a principal and pin the format 2 texts of the create and the restore.

### The surface

The surface test of `Obrys.Store` was changed on purpose, with these names added and none removed:

- `SparqlEngine.backup`
- `DatasetFailure.BackupFailed`, its class `DatasetFailure+BackupFailed` with `Item` and `get_Item`, `Tags.BackupFailed`, `IsBackupFailed`, `get_IsBackupFailed` and `NewBackupFailed`

`Obrys.Store.Log` gains `MetadataText`, `Captured`, `BackupFailure` and `ILogBackup`. `Obrys.Store.Sqlite` gains `EpochMetadata` with `Beginning`, `EpochForm`, `EpochMetadata`, `create`, `read` and `principal`, and the case `CommandFailure.MetadataRefused`, and loses `Restore.Captured`, now `Obrys.Store.Log.Captured`. `Obrys.Application` gains `Operations.backupRunning`, and `createLog` and `restore` take a principal. Neither of those two assemblies has a surface test.

## Seeded faults

Each fault was built into the branch alone, the test projects named were built and run, and the file was restored.

| Fault | Caught by |
|---|---|
| f1, the writer leaves the principal out of format 2 | eight tests of `Obrys.Store.Sqlite.Tests`, the three properties of the writer and the reader among them, the pinned texts, the refusal of non-canonical texts, and two restore tests. The 21 tests of `Obrys.Application.Tests` did not catch it, since they do not read the record |
| f2, a log refusal after a disposal reported as `BackupFailed` and not `Closed` | the race of a backup with disposal. The refusal of a backup of a disposed dataset did not, since the dataset refuses it as `Closed` before it asks the log |
| f3, the restore no longer checks the principal and the time before it claims the log | at first nothing, since the record is checked again before anything is changed, and the outcome is the same. A case was added, a restore with an empty principal while another holder has the log open, which must give `MetadataRefused` and not `LogInUse`, and it caught f3 |

## The wait an append meets

`spikes/log-restore`, one run each, a backup of a held log through `Restore.backup`, which runs the same copy as `SparqlEngine.backup`, with a thread beside it appending without pause and timing each round of the epoch, the head and the append.

| Entries | File MiB | Backup ms | Appends beside it | Longest write beside it ms |
|---|---|---|---|---|
| 10,000 | 19 | 41.5 | 3 | 39.6 |
| 40,000 | 79 | 117.2 | 6 | 116.4 |
| 160,000 | 317 | 604.9 | 6 | 604.2 |

A writer waits for the whole copy at its append, about 2 to 3 ms a MiB, and no longer, as the runbook said. At five million triples, about 75 MiB, that is 0.15 to 0.2 s. A reader of the dataset waits for none of it, since the dataset takes none of its locks for the copy. The spike's README holds the whole table, with the restores.

## Choices for ratification

Each is a choice the brief left open, with the alternatives considered.

1. **A record without a principal reads as `Format1`.** The absence of the `format` key marks format 1, and the case states that no principal was recorded, so a reader never sees a principal that was not written. Otherwise, an option of the principal on one record type, which loses the format and so the other differences of format 1, or a placeholder principal such as `unknown`, which the brief rules out as a guess.
2. **The marker is `"format":2`**, as the entry metadata's format 2, with no marker on format 1 since those records exist. Otherwise, a version string, or a new `kind`.
3. **The keys `createdAt` and `restoredAt` stay**, so a format 2 record differs from format 1 by its marker, its principal, its time's text and an empty backup's head. Otherwise, one key `time` for both, as the metadata names it, at the cost of a third difference between the formats.
4. **An empty backup writes no `head`** in format 2, where format 1 wrote 0, which is not a sequence. Otherwise, keep 0, or write `null`.
5. **Numbers over 2^53−1 are refused**, the largest whole number RFC 8785 writes exactly. An epoch or a head that large is not reachable in practice. Otherwise, write such numbers as strings.
6. **`MetadataText` is public in `Obrys.Store.Log`**, so the store and the SQLite log share one writer of strings and times. Otherwise, `InternalsVisibleTo` between the two assemblies, or a copy of the writer, which could drift.
7. **`EpochMetadata` is in `Obrys.Store.Sqlite`**, beside the commands that write it and the table that holds it. Otherwise, in `Obrys.Store.Log`, where a second log's commands could use it.
8. **The principal and the time are checked before anything is held**, and the restore seals its record before the epoch record marks the epoch allocated. Otherwise, check at the write of the record, where a refusal would leave an allocated epoch the log never began.
9. **The log copies itself through `ILogBackup`, which `SqliteLog` implements.** Otherwise, a function `backup dataset (copy: ILog -> ...)` that lends the log to a callback, which the surface rule against public members that take a function forbids, and which lends out the log the dataset owns. Or `InternalsVisibleTo` from the store to the SQLite assembly. Or T14's own alternative, the host keeping its log and calling `SparqlEngine.openDataset` itself.
10. **The dataset holds no lock of its own for the copy**, so readers and the apply of writes go on, and the backup holds what `Restore.backup` held before. Otherwise, the writer mutex for the copy, which would give a position no reader is behind, at the cost of stopping every writer for the whole copy, not only its append.
11. **`Closed` only where the dataset was disposed.** A log refusal while the dataset is open is `BackupFailed(BackupLogFailed Closed)`, which should not happen, since the dataset owns its log.
12. **A new case, `DatasetFailure.BackupFailed`**, carries the log's reason. Otherwise, the existing `LogFault` with a string, which loses the cases an operator acts on, such as `DestinationExists`.
13. **The name `backupRunning`**, with `backup` on an `ILog` kept for a host that holds its log. Otherwise, rename `backup` to `backupLog` and call the new one `backup`, which changes a public function.
14. **`Captured` moved to `Obrys.Store.Log`**, as the result of `ILogBackup`. `Restore.Captured` is gone, which is a change of the SQLite assembly's surface.
15. **`SqliteLog.Run` was removed**, an internal member with no caller once the backup moved into the log.
16. **"The record of an epoch"** names the JSON in `log_epoch`, and "the epoch record" stays the file of three lines outside the log, as the runbook and OB-3c5 use it. The two names are close, and the runbook says which is which.

## Found in passing

- **Record inference.** `Captured` and `Expectation` share the labels `Epoch` and `Head`, and F# infers the type declared last for a record literal. `Captured` is declared before `Expectation`, so the existing literals still infer `Expectation`, and each place that builds a `Captured` states its type. A later edit that moves either type could change what a literal means and compile.
- **`ILog.BeginEpoch` and `SqliteLog.create` take any text as a record.** Only the commands write the canonical record, and a caller of the log could write another. The record's reader would refuse such a text.
- **No command reads the record of an epoch.** The reader is used by the tests alone until a command shows an epoch's history.
- **The runbook's wait for a running backup was inferred** from the backup's length alone. The spike now measures it with a writer beside the backup.
- **The threat model was not revised**, though the log now holds an operator's principal beside each epoch. It is an opaque identifier, as an entry's principal is.
- **The work board could not be marked.** `vyvid.toml` is not trusted on this machine, so `vyd` wrote nothing for the mark before touching.
- **Build servers held the lock.** The MSBuild node and the compiler server started under the lock inherit its descriptor and keep it after the build. Each command here ran with `--disable-build-servers`, `MSBUILDDISABLENODEREUSE=1` and `UseSharedCompilation=false`.
- **The index answered weakly** for "record of an epoch canonical json principal attribution of a restore" and "format marker for an old record without a field, reader states absence". The format 1 and 2 rule of the commit metadata lives only in OB-KDR-008's answers and the code, so a pattern for formats of a record would carry both.
