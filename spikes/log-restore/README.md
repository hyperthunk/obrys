<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: what a backup and a restore cost on the log as built

Run on 2026-12-07 with Microsoft.Data.Sqlite 10.0.15 (SQLite 3.53.3), .NET runtime 10.0.15, on Linux with 4 cores, 16 GiB of memory and an ext4 disk. Written by an agent.

For OB-3c5, which builds the restore command and the epoch record of [OB-KDR-008](../../docs/architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 53 to 55. It measures the commands through the public surface of `Obrys.Store.Sqlite`, as an operator would run them.

## Question

How long does a backup of a held log keep appends waiting, and how long does a restore take, on logs up to a few hundred MiB.

## Method

For each size, a log made by the create command and filled with entries of 1,330 bytes of seeded random bytes, the mean of log-schema's gzip blocks at five million triples. Then, timed one run each, a backup through SQLite's backup interface while the log is held, a restore of that backup with the log closed, a second restore of the same backup, and a reopen that reads every row through the cursor. A size is skipped when its estimate passes 60 percent of the free disk. The program fails on a wrong result, the row count, the backup's head or the two epochs, never on a time. Every file is in a fresh temporary folder, deleted at the end.

```bash
mise exec -- dotnet run --project spikes/log-restore -c Release
```

## Found

| Entries | File MiB | Backup while held ms | Restore ms | Second restore ms | Reopen and read whole ms |
|---|---|---|---|---|---|
| 10,000 | 19 | 49.7 | 170.5 | 156.7 | 233.3 |
| 40,000 | 79 | 197.8 | 670.0 | 711.2 | 743.7 |
| 160,000 | 317 | 617.7 | 2,519.1 | 2,723.2 | 2,527.6 |

The whole run took 68 s. Each figure is one run.

- A backup costs 2 to 3 ms a MiB, and holds the log's lock for its length, so an append waits up to that long. At five million triples, about 75 MiB by log-schema's figures, that is 0.15 to 0.2 s.
- A restore costs 8 to 9 ms a MiB, about four times the backup, since it copies the backup to a staging file, begins the epoch there, and copies the staging file over the log in one transaction. Both copies fsync.
- A second restore of the same backup costs what the first did, and gives the next epoch.
- None of this includes the replay at the first open after a restore, which the log-change spike measured at 20 to 32 µs a quad.

## Not measured

A restore beside a running deployment, which the command refuses. A file on any disk but this one. The collector's mode.
