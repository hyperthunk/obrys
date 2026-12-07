// SPDX-License-Identifier: MPL-2.0
/// SQLite's settings for the log, each set by a constant statement at open and read back, since some fall back in silence (the OB-3c sketch's section 2). A setting that reads back otherwise refuses the open.
module internal Obrys.Store.Sqlite.Settings

/// How the file is locked. A deployment always holds it exclusively, so a second process is refused at open (answer 53). The shared mode exists so the tests can race two connections and two processes at the guard, as a server database would (answer 53, the guard shown on the interface).
type Locking =
    | Exclusive
    | Shared

/// One setting, the statement that sets it, the statement that reads it, and the value it must read back as, in SQLite's own spelling.
type Setting = { Name: string; Set: string option; Read: string; Expected: string }

/// The wait of one statement for the file's lock, in milliseconds. The configured wait of a whole operation is the connection's default timeout, over which the driver retries.
[<Literal>]
let BusyTimeoutMilliseconds = 1000L

/// Each setting in the order it is set. The locking mode comes first, so the write-ahead log never uses shared memory when the file is held exclusively.
let settings (locking: Locking) : Setting list =
    [ match locking with
      | Exclusive -> { Name = "locking_mode"; Set = Some "PRAGMA locking_mode = EXCLUSIVE"; Read = "PRAGMA locking_mode"; Expected = "exclusive" }
      | Shared -> { Name = "locking_mode"; Set = Some "PRAGMA locking_mode = NORMAL"; Read = "PRAGMA locking_mode"; Expected = "normal" }
      { Name = "busy_timeout"; Set = Some "PRAGMA busy_timeout = 1000"; Read = "PRAGMA busy_timeout"; Expected = string BusyTimeoutMilliseconds }
      { Name = "trusted_schema"; Set = Some "PRAGMA trusted_schema = OFF"; Read = "PRAGMA trusted_schema"; Expected = "0" }
      { Name = "foreign_keys"; Set = Some "PRAGMA foreign_keys = ON"; Read = "PRAGMA foreign_keys"; Expected = "1" }
      { Name = "journal_mode"; Set = Some "PRAGMA journal_mode = WAL"; Read = "PRAGMA journal_mode"; Expected = "wal" }
      { Name = "synchronous"; Set = Some "PRAGMA synchronous = FULL"; Read = "PRAGMA synchronous"; Expected = "2" } ]

/// The application identifier, read back after the others. It is set once, by the create command.
let applicationId: Setting = { Name = "application_id"; Set = None; Read = "PRAGMA application_id"; Expected = string Schema.ApplicationId }

/// Each setting whose value read back is not the one expected, as its name, the value expected and the value read. A setting not read is reported with an empty value.
let differences (expected: Setting list) (read: Map<string, string>) : (string * string * string) list =
    expected
    |> List.choose (fun setting ->
        match Map.tryFind setting.Name read with
        | Some value when value = setting.Expected -> None
        | Some value -> Some(setting.Name, setting.Expected, value)
        | None -> Some(setting.Name, setting.Expected, ""))
