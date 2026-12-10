// SPDX-License-Identifier: MPL-2.0
/// The log of changes as a database sees it (OB-KDR-008, answers 30, 42 and 54). A database sees rows, never quads. A row is a position, the commit metadata as text, the patch as compressed bytes and the digest of the patch's text. What the metadata and the patch hold, and what the digest covers, is the store's, so each database stores the same bytes and none needs a codec.
///
/// Every value here is parsed at the edge and trusted inside. A database validates what it receives by shape alone, positions positive, the digest 64 characters of lower-case hex, the metadata non-empty and well formed, and each size under its cap (PRI-75), and it does so again for every row it reads.
namespace Obrys.Store.Log

open System

/// A field of an entry, named by a refusal.
type Field =
    | Metadata
    | Patch
    | PatchText
    | EpochRecord

/// Why the log refused, or a fault of the database beneath it. A refusal says the caller's input or expectation was wrong and nothing changed. A fault says the database failed, and the operation's transaction rolled back.
type LogFailure =
    /// The head was not where the writer expected, so another append won, or the writer is behind or ahead.
    | HeadMoved of expected: int64 option * actual: int64 option
    /// The log's epoch was not the writer's, so a restore has happened since the writer opened, or the writer names an epoch that is not the log's.
    | EpochMoved of expected: int64 * actual: int64
    /// A value is over its cap. The size is in bytes, as UTF-8 for text.
    | TooLarge of field: Field * size: int64 * cap: int64
    /// A value is not of the shape the log takes.
    | Malformed of field: string * reason: string
    /// A row the database gave back is not of the shape the log takes, so the log is damaged at that sequence.
    | RowMalformed of sequence: int64 * reason: string
    /// A new epoch must come after the log's current one.
    | EpochNotAfter of offered: int64 * current: int64
    /// The log, or the cursor, has been disposed.
    | Closed
    /// The database failed. The operation's transaction rolled back.
    | Fault of reason: string

/// Checks of text the log and the store share.
module Utf8Text =
    /// True when the text holds no lone surrogate, so it has a UTF-8 form that reads back as the same text.
    let wellFormed (text: string) : bool =
        let rec from (index: int) =
            if index >= text.Length then
                true
            elif Char.IsHighSurrogate text[index] then
                index + 1 < text.Length && Char.IsLowSurrogate text[index + 1] && from (index + 2)
            elif Char.IsLowSurrogate text[index] then
                false
            else
                from (index + 1)

        from 0

    /// The length of well-formed text in UTF-8 bytes.
    let length (text: string) : int64 = int64 (Text.Encoding.UTF8.GetByteCount text)

/// An epoch, one unbroken history of the log. The first is 1, and an epoch moves only by a restore or a migration that rewrites entries (answer 54).
[<Struct>]
type Epoch =
    private
    | Epoch of int64

    member this.Value =
        let (Epoch value) = this
        value

module Epoch =
    /// The epoch of a log that has never been restored.
    let first: Epoch = Epoch 1L

    let create (value: int64) : Result<Epoch, LogFailure> =
        if value >= 1L then Ok(Epoch value) else Error(Malformed("epoch", sprintf "an epoch is 1 or more, and %d is not" value))

/// A sequence, the order of entries. It is 1 or more, it continues across an epoch, and it is unique on its own (answer 54).
[<Struct>]
type Sequence =
    private
    | Sequence of int64

    member this.Value =
        let (Sequence value) = this
        value

    /// The sequence after this one.
    member this.Next = Sequence(this.Value + 1L)

module Sequence =
    let first: Sequence = Sequence 1L

    let create (value: int64) : Result<Sequence, LogFailure> =
        if value >= 1L then Ok(Sequence value) else Error(Malformed("sequence", sprintf "a sequence is 1 or more, and %d is not" value))

/// The position of an entry, its epoch and its sequence. Order is by the sequence alone.
type Position = { Epoch: Epoch; Sequence: Sequence }

/// The size caps of an entry (answers 29 and 56). A configuration names the cap on a patch's text and on the metadata, each at most its ceiling, which no configuration can raise. The cap on the compressed bytes follows from the text's, as the most gzip can give for text at that cap, so the two cannot disagree.
[<Sealed>]
type Caps private (patchText: int, metadata: int) =
    /// The cap on a patch's text before compression, in UTF-8 bytes.
    member _.PatchText = patchText
    /// The cap on a patch's compressed bytes.
    member _.Patch = Caps.CompressedBound patchText
    /// The cap on the metadata, in UTF-8 bytes. An epoch's record has the same cap.
    member _.Metadata = metadata

    /// The most gzip gives for this many bytes of input, with room to spare. Deflate stores an incompressible block with 5 bytes of framing for each 65,535 bytes, and gzip adds 18 bytes around the whole.
    static member CompressedBound(text: int) : int = text + text / 8 + 1024

    /// The ceiling of the cap on a patch's text, 16 MiB. A proposal for the maintainer (answer 56).
    static member PatchTextCeiling = 16 * 1024 * 1024

    /// The ceiling of the cap on the metadata, 64 KiB. A proposal for the maintainer.
    static member MetadataCeiling = 64 * 1024

    /// Caps at the values given, refused when one is under 1 byte or over its ceiling.
    static member Create(patchText: int, metadata: int) : Result<Caps, LogFailure> =
        if patchText < 1 || patchText > Caps.PatchTextCeiling then
            Error(Malformed("caps", sprintf "the cap on a patch's text is 1 to %d bytes, and %d is not" Caps.PatchTextCeiling patchText))
        elif metadata < 1 || metadata > Caps.MetadataCeiling then
            Error(Malformed("caps", sprintf "the cap on the metadata is 1 to %d bytes, and %d is not" Caps.MetadataCeiling metadata))
        else
            Ok(Caps(patchText, metadata))

    /// The caps a deployment has unless its configuration says otherwise, 4 MiB of patch text and 16 KiB of metadata. A proposal for the maintainer (answer 56).
    static member Default: Caps = Caps(4 * 1024 * 1024, 16 * 1024)

    override this.ToString() = sprintf "Caps(text %d, compressed %d, metadata %d)" this.PatchText this.Patch this.Metadata

/// Text the log stores and does not read, either an entry's commit metadata or an epoch's record. It is non-empty, well formed and free of NUL, so its UTF-8 form reads back as the same text.
[<Struct>]
type LogText =
    private
    | LogText of string

    member this.Text =
        let (LogText text) = this
        text

    /// Its length in UTF-8 bytes, the size its cap is checked against.
    member this.Size = Utf8Text.length this.Text

module LogText =
    let create (field: string) (text: string) : Result<LogText, LogFailure> =
        if String.IsNullOrEmpty text then Error(Malformed(field, "it is empty"))
        elif not (Utf8Text.wellFormed text) then Error(Malformed(field, "it holds a lone surrogate, so it has no UTF-8 form"))
        // SQLite's text functions, the length of a CHECK among them, end at a NUL, and canonical JSON writes one escaped.
        elif text.Contains '\000' then Error(Malformed(field, "it holds a NUL character"))
        else Ok(LogText text)

/// The SHA-256 digest of a patch's text before compression, in lower-case hex (answer 30). The log takes it as given, and what it covers is the store's.
[<Struct>]
type PatchDigest =
    private
    | PatchDigest of string

    member this.Hex =
        let (PatchDigest hex) = this
        hex

module PatchDigest =
    let private isLowerHex (c: char) = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')

    let create (hex: string) : Result<PatchDigest, LogFailure> =
        if hex.Length <> 64 then
            Error(Malformed("digest", sprintf "a digest is 64 characters, and this one is %d" hex.Length))
        elif not (String.forall isLowerHex hex) then
            Error(Malformed("digest", "a digest is lower-case hex"))
        else
            Ok(PatchDigest hex)

/// A patch's compressed bytes. They are copied when the value is made, so no caller can change them after, and they are read as a read-only span.
[<Sealed>]
type CompressedPatch private (bytes: byte array) =
    /// The bytes, read only.
    member _.Bytes: ReadOnlyMemory<byte> = ReadOnlyMemory bytes
    member _.Length: int = bytes.Length

    /// A patch from a copy of the bytes, refused when there are none.
    static member Create(source: ReadOnlySpan<byte>) : Result<CompressedPatch, LogFailure> =
        if source.IsEmpty then Error(Malformed("patch", "it is empty")) else Ok(CompressedPatch(source.ToArray()))

    override _.Equals(other: obj | null) =
        match other with
        | :? CompressedPatch as patch -> ReadOnlySpan<byte>(bytes).SequenceEqual(patch.Bytes.Span)
        | _ -> false

    override _.GetHashCode() =
        let hash = HashCode()
        hash.AddBytes(ReadOnlySpan<byte> bytes)
        hash.ToHashCode()

    override _.ToString() = sprintf "CompressedPatch(%d bytes)" bytes.Length

/// What an entry holds, apart from its position.
type Entry = { Metadata: LogText; Patch: CompressedPatch; Digest: PatchDigest }

module Entry =
    /// Each size of the entry against the caps, before any database sees it (answer 29).
    let checkCaps (caps: Caps) (entry: Entry) : Result<Entry, LogFailure> =
        if entry.Metadata.Size > int64 caps.Metadata then Error(TooLarge(Metadata, entry.Metadata.Size, int64 caps.Metadata))
        elif int64 entry.Patch.Length > int64 caps.Patch then Error(TooLarge(Patch, int64 entry.Patch.Length, int64 caps.Patch))
        else Ok entry

/// An entry at its position, as a database gives it back.
type Row = { Position: Position; Entry: Entry }

/// The position a copy of a log holds, its epoch and its head, none for an empty log. Declared before `Expectation`, which has fields of the same names, so a record written with those names is an expectation unless its type is given.
type Captured = { Epoch: Epoch; Head: Position option }

/// What a writer expects of the log when it appends, the epoch it opened under and the head it last saw, none for an empty log.
type Expectation = { Epoch: Epoch; Head: Sequence option }

/// A cursor over rows in sequence order (PRI-57). It reads one row at a time and holds none between calls, and it ends at the head the log had when it was opened, so an append after that is not seen. Disposing it ends it.
type IRowCursor =
    inherit IDisposable
    /// The next row, or none once the cursor has passed the last row.
    abstract Next: unit -> Result<Row option, LogFailure>

/// The log as a database implements it. Every operation gives a value, a refusal or a fault, and never raises for either. Several threads may call one log at once, and the log serialises them.
type ILog =
    inherit IDisposable
    /// The caps this log checks each entry against.
    abstract Caps: Caps
    /// The position of the last entry, or none for an empty log.
    abstract Head: unit -> Result<Position option, LogFailure>
    /// The current epoch.
    abstract Epoch: unit -> Result<Epoch, LogFailure>
    /// Appends one entry at the next sequence, in the current epoch, when the log's epoch and head are what the writer expects. Otherwise refuses and changes nothing.
    abstract Append: expected: Expectation * entry: Entry -> Result<Position, LogFailure>
    /// A cursor over the rows from this sequence to the head as it is now.
    abstract ReadFrom: first: Sequence -> Result<IRowCursor, LogFailure>
    /// Begins an epoch the restore command allocated, recording its record. Used only by that command (OB-3c5). The epoch must come after the current one, and the next entry takes it with the next sequence.
    abstract BeginEpoch: epoch: Epoch * record: LogText -> Result<unit, LogFailure>

/// Why a log gave no copy of itself. Nothing the copy made is left at the destination.
type BackupFailure =
    /// The destination is not a path the copy takes, for this reason, for example since it is not fully qualified or is one of the log's own files.
    | DestinationRefused of reason: string
    /// A file is already at the destination, and it is left as it was.
    | DestinationExists of path: string
    /// The log refused, for example since it is closed, or the database failed.
    | BackupLogFailed of LogFailure
    /// The log has no way to copy itself, as a log of a server database, which that database's own tools back up.
    | BackupUnsupported

/// A log that copies itself while it is held, whole and at one position between two appends, to a new file, as a database with a backup interface can (OB-KDR-008, answer 53, item T14 of the review of 2026-12-08). Apart from `ILog`, since a server database is backed up by its own tools and a test's log need not copy itself.
type ILogBackup =
    /// Copies the log to a new file at the destination, a fully qualified path that is not one of the log's files, and gives the position the copy holds. Appends wait while it runs, as they wait for any other call of the log.
    abstract Backup: destination: string -> Result<Captured, BackupFailure>
