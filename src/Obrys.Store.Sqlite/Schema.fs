// SPDX-License-Identifier: MPL-2.0
/// The log's schema on SQLite and every statement the log runs (OB-KDR-008, answers 30, 53 and 54, the OB-3c sketch's section 2). Each statement is a constant, and every value reaches one as a parameter (PRI-55). A PRAGMA takes no parameter, so each setting is a constant statement of its own.
module internal Obrys.Store.Sqlite.Schema

/// The version of the schema this build reads and writes. A log at any other version is refused at open, and a migration is an operator's command (answer 56).
[<Literal>]
let Version = 1L

/// The value of `log_dataset.application`, which names the file as Obrys's log.
[<Literal>]
let Application = "obrys-log"

/// The file's application identifier, the ASCII of "OBLG", so a file that is not Obrys's log is refused at open.
[<Literal>]
let ApplicationId = 0x4F424C47L

/// The tables, created once by the create command. `log_epoch` holds one row for each epoch, written by the restore command (OB-3c5), and every entry's epoch is one of them. `log_dataset` holds one row, the current epoch every append guards on and the schema's version. Each table is STRICT, so a column holds only its declared type.
let create: string list =
    [ "CREATE TABLE log_epoch (epoch INTEGER PRIMARY KEY CHECK (epoch >= 1), began_at INTEGER NOT NULL CHECK (began_at >= 1), record TEXT NOT NULL CHECK (length(record) >= 1)) STRICT"
      "CREATE TABLE log_dataset (id INTEGER PRIMARY KEY CHECK (id = 1), application TEXT NOT NULL, schema_version INTEGER NOT NULL CHECK (schema_version >= 1), epoch INTEGER NOT NULL REFERENCES log_epoch (epoch)) STRICT"
      "CREATE TABLE log_entry (epoch INTEGER NOT NULL CHECK (epoch >= 1) REFERENCES log_epoch (epoch), sequence INTEGER NOT NULL UNIQUE CHECK (sequence >= 1), metadata TEXT NOT NULL CHECK (length(metadata) >= 1), patch BLOB NOT NULL CHECK (length(patch) >= 1), patch_digest TEXT NOT NULL CHECK (length(patch_digest) = 64 AND patch_digest NOT GLOB '*[^0-9a-f]*'), PRIMARY KEY (epoch, sequence)) STRICT" ]

[<Literal>]
let SetApplicationId = "PRAGMA application_id = 1329744967"

[<Literal>]
let InsertFirstEpoch = "INSERT INTO log_epoch (epoch, began_at, record) VALUES (1, 1, $record)"

[<Literal>]
let InsertDataset = "INSERT INTO log_dataset (id, application, schema_version, epoch) VALUES (1, $application, $version, 1)"

[<Literal>]
let SelectDataset = "SELECT application, schema_version, epoch FROM log_dataset WHERE id = 1"

[<Literal>]
let SelectEpoch = "SELECT epoch FROM log_dataset WHERE id = 1"

[<Literal>]
let SelectHead = "SELECT epoch, sequence FROM log_entry ORDER BY sequence DESC LIMIT 1"

[<Literal>]
let InsertEntry = "INSERT INTO log_entry (epoch, sequence, metadata, patch, patch_digest) VALUES ($epoch, $sequence, $metadata, $patch, $digest)"

/// The shape of the next row, its sizes read before its bytes, so a row over a cap is refused unread.
[<Literal>]
let SelectNextShape = "SELECT epoch, sequence, octet_length(metadata), length(patch), patch_digest FROM log_entry WHERE sequence > $after AND sequence <= $last ORDER BY sequence LIMIT 1"

[<Literal>]
let SelectContent = "SELECT metadata, patch FROM log_entry WHERE sequence = $sequence"

[<Literal>]
let InsertEpoch = "INSERT INTO log_epoch (epoch, began_at, record) VALUES ($epoch, $began, $record)"

[<Literal>]
let UpdateEpoch = "UPDATE log_dataset SET epoch = $epoch WHERE id = 1"

[<Literal>]
let SelectNativeVersion = "SELECT sqlite_version()"

/// Takes the file's lock at open, so a second process is refused there and not at its first write (answer 53).
[<Literal>]
let BeginExclusive = "BEGIN EXCLUSIVE"

[<Literal>]
let Commit = "COMMIT"
