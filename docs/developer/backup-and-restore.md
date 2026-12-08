<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Backup and restore of the log

How an operator backs up and restores a deployment's log of changes on the file database. The decisions are [OB-KDR-008](../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 9, 22 and 53 to 55. The commands are functions of `Obrys.Application.Operations`, and no command-line tool calls them yet. The file store joins the backup and the restore in OB-3e.

## What one process holding the file means

A running deployment holds the log's file exclusively, so a second process is refused at open (answer 53).

- **No tool reads the log beside a running deployment.** The SQLite shell, a copy tool that opens the database and a second instance are all refused or see nothing reliable.
- **A backup of a running deployment goes through the backup command**, which copies the log through SQLite's backup interface on the deployment's own connection. Appends wait while it runs, about 2 to 3 ms for each MiB of log ([log-restore](../../spikes/log-restore/README.md)).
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
| `createLog` | makes a new, empty log in epoch 1 and its epoch record | a file at either path |
| `initialise` | writes the first entries of a new log, each graph adopted in batches within the caps and then published, so readers see it whole, with the release as the cause | a log that holds an entry |
| `backup` | copies the log a running deployment holds to a new file, and gives the position the copy holds | a file at the destination, the log's own files |
| `backupStopped` | the same for a stopped deployment, opening the log for the length of the copy | as `backup`, and a log another process holds |
| `restore` | puts a backup in place of the log, in a new epoch at the sequence after the backup's head | below |

A missing log is never created at start-up. `createLog` is how a new deployment gets one.

## Restoring

1. Stop the deployment.
2. Run `restore` with the backup's path and the time from the host.
3. Compare the head the restore reports for the backup with the head the backup command gave when it took it. Nothing in the file shows entries removed from its end, so a backup cut at an entry boundary restores as a backup of an earlier head.
4. Start the deployment.

The restore holds the log's file for its length. It copies the backup to a staging file beside the log, `<log>.restoring`, and checks the copy there before it reads the epoch record or touches the log, by SQLite's check of its pages, as Obrys's log at this schema version, and by the replay with every check opening a dataset applies, each entry's sequence, epoch, metadata, stamp, caps, digest, text and patch rules and the control graph. A backup that would not open is refused with the sequence of the entry that fails, and the log, the record and the folder are as they were. It then begins the new epoch in the staging file and copies that over the log in one transaction, so the log holds what it held or the backup in its new epoch. Entries after the backup's head are gone from the log, and the next entry takes the next sequence in the new epoch. A dataset that was open before the restore refuses every write after it, since the epoch moved. Where the log's file is missing, the restore makes it from the backup.

**What a restore needs.** Free disk for two copies of the backup for its length. The replay builds the backup's graph in memory and drops it, so a restore needs the memory and the time of a start-up over the backup, about 2.4 to 2.7 KiB of heap and 30 µs a quad, about 3 GiB at its peak and 30 s for a million quads ([log-costs](../../spikes/log-costs/README.md)), with the copy's 8 to 9 ms a MiB on top. The deployment is stopped while it runs, and it needs this memory to start on the restored log in any case.

| Refusal | Means | What to do |
|---|---|---|
| `LogInUse` | a process holds the log | stop the deployment, then run the restore again |
| `BackupRefused` | the backup is missing, is not Obrys's log at this build's schema version, fails SQLite's check of its pages, has a write-ahead file beside it, or does not replay, with the sequence of the entry that fails and the check | choose another backup. The log is unchanged |
| `RecordMissing` | no epoch record at its path | check the configured path. If the record is lost, write one by hand (below) |
| `RecordMalformed` | the record is not in its form | write one by hand (below) |
| `RecordBehind` | the record's epoch is before the log's or the backup's, so it was put back from an older copy, belongs to another log, or lost its last write in a power failure | write one by hand (below) |
| `RecordAhead` | the record says an epoch was begun that the log has not reached, so the log was put back outside the restore, for example by copying a file over it | do not start the deployment on that log. Move it aside and run the restore again with the backup intended |
| `LogRefused` | the log's file is not Obrys's log, or a setting does not read back | move the file aside and run the restore again |

A restore that stopped part way leaves the record at `allocated`. Run it again. It allocates the epoch after, and reports the one skipped, which no entry holds.

A record is written to `<record>.pending` first and then renamed over the record. A write that stopped between the two leaves that file, and every command that writes the record then refuses with a `CommandFault` that names it, rather than overwrite it or follow a link there. Check that the record reads as expected, remove the pending file, and run the command again. No command takes a path that is one of the files the commands manage, the log, its companions, `<log>.restoring`, the record and `<record>.pending`. The backup command does not know the record's path, so do not name `<record>.pending` as a backup's destination.

**Writing a record by hand.** Find the highest epoch in the log and in every backup that may be restored, with `SELECT max(epoch) FROM log_epoch` on a stopped copy of each, and write the record at that epoch, as allocated. The next restore then begins the epoch after it.

```text
obrys-epoch-record 1
epoch 7
state allocated
```

The file is exactly these three lines, each ending in a line feed, in ASCII.
