<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: what a backup and a restore cost on the log as built

Run on 2026-12-07, and again on 2026-12-09 with a writer beside the backup, with Microsoft.Data.Sqlite 10.0.15 (SQLite 3.53.3), .NET runtime 10.0.15, on Linux with 4 cores, 16 GiB of memory and an ext4 disk. Written by an agent.

For OB-3c5, which builds the restore command and the epoch record of [OB-KDR-008](../../docs/architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 53 to 55. It measures the commands through the public surface of `Obrys.Store.Sqlite`, as an operator would run them.

## Question

How long does a backup of a held log keep appends waiting, and how long does a restore take, on logs up to a few hundred MiB.

## Method

For each size, a log made by the create command and filled with entries of 1,330 bytes of seeded random bytes, the mean of log-schema's gzip blocks at five million triples. Then, timed one run each, a backup through SQLite's backup interface while the log is held, with a thread beside it that appends without pause until the backup returns and times each of its rounds, the reads of the epoch and the head and the append, a restore of that backup with the log closed, a second restore of the same backup, and a reopen that reads every row through the cursor. A size is skipped when its estimate passes 60 percent of the free disk. The program fails on a wrong result, never on a time: a restored row count other than the backup's head, a head before the entries made or past the appends beside it, or epochs other than 2 and 3. Every file is in a fresh temporary folder, deleted at the end.

```bash
mise exec -- dotnet run --project spikes/log-restore -c Release
```

## Found

The run of 2026-12-09, with a writer beside the backup:

| Entries | File MiB | Backup while held ms | Appends beside it | Longest write beside it ms | Restore ms | Second restore ms | Reopen and read whole ms |
|---|---|---|---|---|---|---|---|
| 10,000 | 19 | 41.5 | 3 | 39.6 | 290.3 | 157.0 | 336.5 |
| 40,000 | 79 | 117.2 | 6 | 116.4 | 512.5 | 707.4 | 915.3 |
| 160,000 | 317 | 604.9 | 6 | 604.2 | 2,059.4 | 2,282.3 | 3,288.3 |

The run of 2026-12-07, with no writer:

| Entries | File MiB | Backup while held ms | Restore ms | Second restore ms | Reopen and read whole ms |
|---|---|---|---|---|---|
| 10,000 | 19 | 49.7 | 170.5 | 156.7 | 233.3 |
| 40,000 | 79 | 197.8 | 670.0 | 711.2 | 743.7 |
| 160,000 | 317 | 617.7 | 2,519.1 | 2,723.2 | 2,527.6 |

The runs took 45 s and 68 s. Each figure is one run.

- A backup costs 2 to 3 ms a MiB, and holds the log's lock for its length. The writer beside it shows the wait: its longest round was within 2 ms of the backup's length at each size, so one append waits for the whole copy, and the appends beside it were the few made before the copy took the lock and the one that waited for it. At five million triples, about 75 MiB by log-schema's figures, that is 0.15 to 0.2 s.
- A restore costs 8 to 9 ms a MiB, about four times the backup, since it copies the backup to a staging file, begins the epoch there, and copies the staging file over the log in one transaction. Both copies fsync.
- A second restore of the same backup costs what the first did, and gives the next epoch.
- None of this includes the replay at the first open after a restore, which the log-change spike measured at 20 to 32 µs a quad.

## Not measured

A restore beside a running deployment, which the command refuses. A file on any disk but this one. The collector's mode.
