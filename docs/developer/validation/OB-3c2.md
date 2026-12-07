<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3c2: Validation Pack

**Slice:** OB-3c2, in the [sketch of OB-3c](../sketches/ob-3c-log-of-changes.md), section 9.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 29, 30, 37, 42, 53, 54 and 56, with [OB-KDR-003](../../architecture/decisions/OB-KDR-003-web-layer-and-language-boundary.md) and [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md).
**Run:** 2026-12-07, Linux x64 with 4 cores, .NET SDK 10.0.404 and runtime 10.0.15, on a tree with every `bin` and `obj` outside `spikes/` deleted. Authored by an agent in autonomous mode, so each result below was read in full. `vyd` ran, and its index was rebuilt on the first ask since `vyvid.toml` is not trusted on this machine, so `vyd here` wrote nothing.

## Commands and results

| Command | Result |
|---|---|
| `mise exec -- dotnet restore --locked-mode` | Restored all sixteen projects, no `NU19xx` report and no audit finding. |
| `mise exec -- dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors, 19.7 s. Warnings are errors in every project. |
| `mise exec -- dotnet test -c Release --no-build` | Passed. 958 tests, 0 failed, 0 skipped, 50.9 s. |
| `mise exec -- dotnet run --project spikes/log-append -c Release` | `DONE in 20 s`, figures below. |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

| Test project | Framework | Tests | Before |
|---|---|---|---|
| Obrys.Domain.Tests | Expecto, FsCheck 3 | 6 | 6 |
| Obrys.Store.Log.Tests | Expecto, FsCheck 3 | 8 | new |
| Obrys.Store.Sqlite.Tests | Expecto, FsCheck 3 | 33 | new |
| Obrys.Store.Tests | Expecto, FsCheck 3 | 766 | 756 |
| Obrys.Eligibility.Tests | Expecto, FsCheck 3 | 121 | 121 |
| Obrys.Application.Tests | Expecto, FsCheck 3 | 14 | 14 |
| Obrys.Publication.Tests | MSTest | 3 | 3 |
| Obrys.Web.Tests | MSTest | 7 | 7 |

The counts are from `--list-tests` on each assembly and add up to the run's 958. The suite held 907 before the slice. The Sqlite tests took 11.1 s of the run, since several start a second process.

## What was built

| Path | Holds |
|---|---|
| `src/Obrys.Store.Log/Log.fs` | the interface `ILog` and its cursor `IRowCursor`, and the values it takes, `Epoch`, `Sequence`, `Position`, `Caps`, `LogText`, `PatchDigest`, `CompressedPatch`, `Entry`, `Row`, `Expectation` and `LogFailure`. No reference, so FSharp.Core alone |
| `src/Obrys.Store.Sqlite/Schema.fs` | the schema of answer 30 and every statement, each a constant with its values as parameters |
| `src/Obrys.Store.Sqlite/Settings.fs` | the six settings, each set and read back, and the application identifier |
| `src/Obrys.Store.Sqlite/SqliteLog.fs` | the create command, the open with its refusals, the guarded append, the cursor, the epoch and the native version |
| `src/Obrys.Store/LogCompression.fs` | gzip of a patch's text with its caps, internal to the store |
| `spikes/log-append` | the measurement below |

**The schema.** `log_entry(epoch, sequence, metadata, patch, patch_digest)` with `sequence` unique on its own and primary key `(epoch, sequence)`, `log_epoch(epoch, began_at, record)` and `log_dataset(id = 1, application, schema_version, epoch)`. Each is STRICT, and the file carries the application identifier `OBLG`. The metadata and the patch are opaque here. The digest is taken as given, 64 characters of lower-case hex, and nothing in this slice computes one.

**The settings**, set at open and read back, a difference refusing the open with the setting, the value expected and the value read: `locking_mode` EXCLUSIVE, `busy_timeout` 1000, `trusted_schema` OFF, `foreign_keys` ON, `journal_mode` WAL, `synchronous` FULL. The connection is not pooled, so disposal releases the file.

**The guard.** An append opens an IMMEDIATE transaction, reads the current epoch and head, compares them with the caller's expectation, epoch first, and inserts. A unique or primary key violation is reported as `HeadMoved` after a rollback.

**The cursor** reads one row at a time with two statements, its shape and sizes first and then its content, holds no statement between calls, and ends at the head it met when it was opened. A row over a cap, out of epoch order or with a digest that is not hex is refused at its sequence, and the rows before it have been read.

**Room for OB-3c5.** `BeginEpoch` records a new epoch, greater than the current one, with the position it begins at and an opaque record, and moves the dataset's epoch. Every later append guards on it. The epoch record outside the database and the restore command are not built.

## The done condition

| Sketch | Shown by |
|---|---|
| the log agrees with a model of an append-only sequence | `ModelTests`, both tiers. Commands append, append over the head, read from a position, head, epoch, begin an epoch and reopen, generated with relative choices and shrunk |
| a race has one winner and changes nothing | `GuardTests`, four threads 50 times, two connections 100 times, two processes 30 times, and a moved epoch |
| the isolation tests of section 7 with a second process | `IsolationTests`. A second process is refused while this one holds the file and opens it after, and the reverse. A second connection is refused. A cursor reads to the head it met while appends commit beside it. After disposal everything is refused |
| a wrong setting or version is refused | `OpenTests`, each of the six settings by `openExpecting`, a schema at version 2, another application identifier and name, a file that is not SQLite, a missing file |
| the five safeguards of answer 29 | below |

### The safeguards of answer 29

| Safeguard | Shown by |
|---|---|
| 1. a size cap checked before the driver | `Entry.checkCaps` before the transaction opens, and the reader's sizes before a row's bytes. `CapsTests` and the laws in `Obrys.Store.Log.Tests` |
| 2. the build audits direct and transitive packages and fails on a finding | `PinTests` asserts `NuGetAudit`, mode all, level low and `TreatWarningsAsErrors` in the build's properties. The restore above reported nothing. A restore with a vulnerable package was not run |
| 3. the transitive packages with a history of advisories are pinned centrally | the four `SQLitePCLRaw` packages at 2.1.13 in `Directory.Packages.props`. `PinTests` asserts each resolves at its pin in the lock file |
| 4. the native SQLite version is pinned and a test asserts it | `PinTests` asserts `sqlite_version()` is 3.53.3 |
| 5. a server connection verifies the certificate | not applicable to a file database. Due with the server databases, OB-3f |

## Seeded faults

Each was applied to a committed tree, the Sqlite and Store suites were run, and the tree was restored. No source file changed after the last of them.

| # | Seeded fault | Caught by |
|---|---|---|
| f01 | the head is not compared | the guard tests on threads, connections and processes, and both model tiers |
| f02 | the epoch is not compared | the moved-epoch test and both model tiers |
| f03 | the caps are not checked on append | the caps property and both model tiers |
| f04 | the cursor reads to the current head | the cursor's prefix property and the reader beside the writer |
| f05 | the connection is pooled | 11 tests, the isolation ones among them, several taking 30 s |
| f06 | the open creates a missing file | the missing-file test |
| f07 | no explicit exclusive transaction at open | nothing, since an open's own reads take the lock in WAL with exclusive locking. The statement was removed |
| f08 | the read-back is skipped | the `openExpecting` test over each setting, added for it after the first run caught nothing |
| f09 | epoch order is not checked on read | the epoch-order test |
| f10 | sizes are not checked on read | the reader's caps test |
| f11 | a busy file is not told from a fault | 3 isolation tests |
| f12 | a deferred transaction for the append | the two-connection and two-process races |
| f13 | `synchronous` not set | nothing, since FULL is this build's default. The read-back would catch a build whose default differs |
| f14 | locking mode NORMAL | 4 tests |
| f15 | decompression without a cap | the bomb test, 256 MiB at a cap of 1 MiB |
| f16 | the text cap not checked before compressing | the cap test |
| f17 | NUL accepted in log text | the law of `LogText` |

## Measurements

From `spikes/log-append`, one run, on the machine above with an ext4 disk. Each patch is incompressible, so a size is the stored size. The fuller tables are in the [spike's README](../../../spikes/log-append/README.md).

| Entry | Append median ms | p95 ms | Read a row ms |
|---|---|---|---|
| 1 KiB | 0.375 | 0.580 | 0.050 |
| 64 KiB | 0.713 | 4.083 | 0.123 |
| 1 MiB | 4.053 | 26.513 | 2.123 |
| 4 MiB | 34.810 | 46.322 | 7.007 |
| 18 MiB, the bound at the 16 MiB ceiling | 118.302 | 149.337 | 27.689 |

A log of 40,000 entries of 1,330 bytes, log-schema's mean at five million triples, filled in 11.3 s with an append median of 0.198 ms, reopened in 2.1 ms, and read whole, 103 MiB, in 0.75 to 0.82 s, 19 to 21 µs a row. Appends on top of it cost what they cost on an empty log. These back the proposed caps, 4 MiB of text by default with a ceiling of 16 MiB, and 16 KiB of metadata with a ceiling of 64 KiB.

## Records changed

- `docs/architecture/threat-model.md` has a boundary for the log's database file and T15, a tampered or hostile log file, with the gap that the log is not tamper-evident. T6 and T12 are unchanged, since nothing in the application writes the log yet.
- OB-KDR-008 has the package's line for `Microsoft.Data.Sqlite`, as the sketch's row asks. No answer was edited.
- `spikes/README.md` has the row for `log-append`.
- The status board and the plan are unchanged.

## What could not be shown

- **Windows and the workflow.** Not run. The package's native binaries for Linux and Windows both carry 3.53.3, read from their strings, and the test that asserts it has run on Linux alone.
- **Safeguard 5.** Applies to the server databases.
- **A restore that fails on a vulnerable package.** The audit's settings are asserted, and the failure is not demonstrated.
- **f13.** The default hides the setting's effect on this build.
- **The time guard of answer 48.** The metadata is opaque here, so it is OB-3c3's.
- **`vyd misses --near`** reported two near answers from this slice, on SQLite's exclusive locking with WAL settings read back, and on a store method that returns a cursor. Each would be carried by a standard or a store finding for SQLite, which the index does not hold.

## Decisions to ratify

Each is the smallest reversible reading where the records were silent.

| Choice | Options |
|---|---|
| gzip in `Obrys.Store` as an internal module, from OB-3c1's row | keep, or move it to OB-3c1's files when that slice lands |
| the compressed cap derived from the text cap, text + text/8 + 1 KiB | keep, or a cap of its own in configuration |
| caps of 4 MiB and 16 KiB by default, ceilings 16 MiB and 64 KiB | these, or other values from the measurement |
| `busy_timeout` a constant 1000 ms, the configured wait of 1 to 60 s set as the driver's command timeout | keep, or set `busy_timeout` from the configuration |
| internal `openShared` and `openExpecting` for the tests | keep, or a test-only build |
| log text refuses NUL, since SQLite's `length()` stops at one | keep, or store text as a blob |
| `log_entry.epoch` references `log_epoch`, and the create command records epoch 1 with a record | keep, or no foreign key and epoch 1 implicit |
| `BeginEpoch` minimal, with no truncation | keep for OB-3c5 to extend, or drop it until then |
| application identifier `OBLG` and name `obrys-log` | these, or others |
| `Obrys.Application.Tests` references `Obrys.Store.Sqlite` for the nullability and package tests | keep, or a test of its own |
| no addendum to OB-KDR-002 for the two projects | write one, or rest on answer 42 |
