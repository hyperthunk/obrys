<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Backup and restore of the log

How an operator backs up and restores a deployment's log of changes on the file database. The decisions are [OB-KDR-008](../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 9, 22 and 53 to 55, with items T13 and T14 of the [review of 2026-12-08](ratification-2026-12-08.md). The commands are functions of `Obrys.Application.Operations`, and no command-line tool calls them yet. The file store joins the backup and the restore in OB-3e.

## What one process holding the file means

A running deployment holds the log's file exclusively, so a second process is refused at open (answer 53).

- **No tool reads the log beside a running deployment.** The SQLite shell, a copy tool that opens the database and a second instance are all refused or see nothing reliable.
- **A backup of a running deployment goes through the backup command**, which copies the log through SQLite's backup interface on the deployment's own connection. A host that opened through `Storage.openDataset` calls `backupRunning` with its dataset, and a host that holds its log calls `backup` with the log. Either way the copy holds the log's own lock and no lock of the dataset, so readers go on, and a write waits only at its append, as it waits for any other call of the log. That wait is the copy's length, about 2 to 3 ms for each MiB of log ([log-restore](../../spikes/log-restore/README.md)). The copy holds one position of the log, which may be one entry past what readers saw, where an append had committed and its apply had not.
- **A copy of the file is safe only while the deployment is stopped**, and only after a clean stop. After a crash the last commits may be in the write-ahead file beside the log, `<log>-wal`, so a copy of the log alone can lack them. Open and close the log once, or take the backup command's copy, before relying on it. The restore refuses a backup with a write-ahead file beside it.
- **The file belongs on local storage.** A crashed process releases the lock with its file handle, and a network share may not honour the lock at all.
- **A restart has a gap in service of at least a replay**, since a second instance cannot start on the file to take over. Replay costs 20 to 32 µs a quad ([log-change](../../spikes/log-change/README.md)), about 32 s for a million.

## Configuration

| Setting | Holds |
|---|---|
| `StorageSettings.Database` | `sqlite` |
| `StorageSettings.Path` | the log's file, fully qualified, on local storage |
| `OperatorSettings.EpochRecord` | the epoch record's file, fully qualified, on local storage, apart from the log and from every backup |

**The epoch record** is a file of three lines that holds the last epoch a restore allocated and whether it was begun. A restore overwrites the database, so the record is what keeps a second restore of one backup from reusing an epoch (answer 54). It is never read at start-up.

- Never put the record back from a backup or an older copy. A record behind the log or the backup is refused, since it could hand out an epoch twice.
- Keep it on the same machine as the log, outside the folder that backups are restored from.

## Commands

| Function | Does | Refuses |
|---|---|---|
| `createLog` | makes a new, empty log in epoch 1 and its epoch record, with the operator's principal in the record of epoch 1 | a file at either path, a principal or a time an entry's metadata refuses |
| `initialise` | writes the first entries of a new log, each graph adopted in batches within the caps and then published, so readers see it whole, with the release as the cause and the digest of the whole content as each entry's source | a log that holds an entry |
| `backupRunning` | copies the log of a running deployment, through the dataset it opened, to a new file, and gives the position the copy holds | a file at the destination, the log's own files, a dataset with no log, a disposed dataset |
| `backup` | the same for a host that holds the log it opened | a file at the destination, the log's own files |
| `backupStopped` | the same for a stopped deployment, opening the log for the length of the copy | as `backup`, and a log another process holds |
| `restore` | puts a backup in place of the log, in a new epoch at the sequence after the backup's head, with the operator's principal in the record of the epoch | below |

A missing log is never created at start-up. `createLog` is how a new deployment gets one.

## Restoring

1. Stop the deployment.
2. Run `restore` with the backup's path, the operator's principal and the time from the host.
3. Start the deployment. The first open replays every entry and checks each, so a backup that is damaged inside an entry refuses to open there, with its sequence named.

The restore holds the log's file for its length. It copies the backup to a staging file beside the log, `<log>.restoring`, begins the new epoch there, and copies the staging file over the log in one transaction, so the log holds what it held or the backup in its new epoch. It needs free disk for two copies of the backup for that time, and takes 8 to 9 ms a MiB. Entries after the backup's head are gone from the log, and the next entry takes the next sequence in the new epoch. A dataset that was open before the restore refuses every write after it, since the epoch moved. Where the log's file is missing, the restore makes it from the backup.

| Refusal | Means | What to do |
|---|---|---|
| `MetadataRefused` | the principal or the time is one an entry's metadata refuses, an empty principal, one over 256 characters or with a character outside printable ASCII, or a time outside 1970 to 2286. Nothing changed | give an opaque identifier and the host's time |
| `LogInUse` | a process holds the log | stop the deployment, then run the restore again |
| `BackupRefused` | the backup is missing, is not Obrys's log at this build's schema version, fails SQLite's check of its pages, or has a write-ahead file beside it | choose another backup |
| `RecordMissing` | no epoch record at its path | check the configured path. If the record is lost, write one by hand (below) |
| `RecordMalformed` | the record is not in its form | write one by hand (below) |
| `RecordBehind` | the record's epoch is before the log's or the backup's, so it was put back from an older copy, belongs to another log, or lost its last write in a power failure | write one by hand (below) |
| `RecordAhead` | the record says an epoch was begun that the log has not reached, so the log was put back outside the restore, for example by copying a file over it | do not start the deployment on that log. Move it aside and run the restore again with the backup intended |
| `LogRefused` | the log's file is not Obrys's log, or a setting does not read back | move the file aside and run the restore again |

A restore that stopped part way leaves the record at `allocated`. Run it again. It allocates the epoch after, and reports the one skipped, which no entry holds.

**Writing a record by hand.** Find the highest epoch in the log and in every backup that may be restored, with `SELECT max(epoch) FROM log_epoch` on a stopped copy of each, and write the record at that epoch, as allocated. The next restore then begins the epoch after it.

```text
obrys-epoch-record 1
epoch 7
state allocated
```

The file is exactly these three lines, each ending in a line feed, in ASCII.

## The record of each epoch

The log holds a record of each epoch beside it, in `log_epoch`, which says what began the epoch, who ran the command and when. It is not the epoch record above, the file outside the log. It is JSON in RFC 8785's canonical form, as an entry's metadata is. Read it with `SELECT epoch, record FROM log_epoch` on a stopped copy of the log.

```json
{"createdAt":"2026-12-09T14:35:00+05:30","format":2,"kind":"create","principal":"operator-1"}
{"backup":{"epoch":1,"head":4},"format":2,"kind":"restore","principal":"operator-1","restoredAt":"2026-12-09T14:35:00+05:30"}
```

A record written before the principal was added has no `format` field and no principal, and its time is in UTC to the tick, for example `{"createdAt":"2026-12-07T09:00:00.0000000Z","kind":"create"}`. Such a record still reads, and who began that epoch is not recorded. A restore keeps the backup's records as they are, so a restored log can hold both. A restore of a backup that held no entry writes no `head`, where the older form wrote `0`.
