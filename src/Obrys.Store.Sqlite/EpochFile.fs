// SPDX-License-Identifier: MPL-2.0
/// The epoch record, a small file kept outside the log's database, which holds the last epoch the restore command allocated and whether that epoch was begun (OB-KDR-008, answer 54). A restore overwrites the database, so an epoch kept in the database alone would be allocated again by a second restore of one backup. The record is what the restore command reads to allocate the next epoch, and it is never read at start-up.
///
/// The file is three lines of ASCII, written whole and in one form, and refused in any other.
///
/// ```text
/// obrys-epoch-record 1
/// epoch 2
/// state begun
/// ```
///
/// It is written atomically, to a file beside it that is flushed to the disk and then renamed over it, so a reader finds the old record or the new one and never a part of either. The rename itself is not flushed, since the framework has no call that flushes a folder, so a power failure just after a restore can leave the older record in place. The restore then finds the record behind the log's epoch and refuses (the runbook says what to do).
module internal Obrys.Store.Sqlite.EpochFile

open System
open System.Globalization
open System.IO
open System.Text
open Obrys.Store.Log

/// Where the last epoch allocated stands.
type EpochState =
    /// The restore command allocated it and had not yet begun it in the log when the record was written.
    | Allocated
    /// The log began it.
    | Begun

/// What the file records.
type EpochRecord = { Epoch: Epoch; State: EpochState }

/// The first line, naming the file and the version of its form.
[<Literal>]
let Header = "obrys-epoch-record 1"

/// The most bytes a record's file may hold. A larger file is refused unread.
[<Literal>]
let MaxBytes = 128L

let private stateText (state: EpochState) : string =
    match state with
    | Allocated -> "allocated"
    | Begun -> "begun"

/// The text of a record.
let format (record: EpochRecord) : string =
    String.Join("\n", Header, "epoch " + record.Epoch.Value.ToString(CultureInfo.InvariantCulture), "state " + stateText record.State) + "\n"

/// A record from its text, refused unless the text is the one `format` writes for some record.
let parse (text: string) : Result<EpochRecord, string> =
    let number (digits: string) =
        if digits.Length >= 1 && digits.Length <= 18 && String.forall Char.IsAsciiDigit digits && digits[0] <> '0' then
            Some(Int64.Parse(digits, CultureInfo.InvariantCulture))
        else
            None

    match text.Split '\n' with
    | [| header; epochLine; stateLine; "" |] when header = Header && epochLine.StartsWith("epoch ", StringComparison.Ordinal) && stateLine.StartsWith("state ", StringComparison.Ordinal) ->
        let state =
            match stateLine.Substring 6 with
            | "allocated" -> Some Allocated
            | "begun" -> Some Begun
            | _ -> None

        match number (epochLine.Substring 6) |> Option.map Epoch.create, state with
        | Some(Ok epoch), Some state -> Ok { Epoch = epoch; State = state }
        | _, None -> Error(sprintf "its state is not allocated or begun: %s" (stateLine.Substring 6))
        | _ -> Error(sprintf "its epoch is not a whole number of 1 or more: %s" (epochLine.Substring 6))
    | _ -> Error(sprintf "it is not three lines in the form %s, epoch, state" Header)

/// Why a record could not be read.
type ReadFailure =
    /// No file is at the path.
    | Missing
    /// The file is not a record.
    | Malformed of reason: string
    /// The file could not be read.
    | Unreadable of reason: string

/// Reads the record at a path.
let read (path: string) : Result<EpochRecord, ReadFailure> =
    try
        let info = FileInfo path

        if not info.Exists then Error Missing
        elif info.Length > MaxBytes then Error(Malformed(sprintf "it holds %d bytes, over the %d a record holds" info.Length MaxBytes))
        else
            let bytes = File.ReadAllBytes path

            if bytes |> Array.exists (fun b -> b > 127uy) then
                Error(Malformed "it holds a byte that is not ASCII")
            else
                parse (Encoding.ASCII.GetString bytes) |> Result.mapError Malformed
    with
    | :? IOException as e -> Error(Unreadable e.Message)
    | :? UnauthorizedAccessException as e -> Error(Unreadable e.Message)

/// The file beside a record's path that a write goes to first.
let pending (path: string) : string = path + ".pending"

/// Writes the record atomically, to the pending file flushed to the disk and then renamed over the path. With `replace` false a file already at the path is refused, and the pending file is removed. A file or a link already at the pending file's path is refused and left as it is, since the write makes the pending file new and never follows a link there or overwrites what another hand put there.
let write (path: string) (replace: bool) (record: EpochRecord) : Result<unit, string> =
    let temporary = pending path

    try
        // CreateNew refuses any file, directory or link at the path, a dangling link included, and follows none.
        (use stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)
         let bytes = Encoding.ASCII.GetBytes(format record)
         stream.Write(bytes, 0, bytes.Length)
         stream.Flush true)

        try
            File.Move(temporary, path, replace)
            Ok()
        with :? IOException when not replace && File.Exists path ->
            File.Delete temporary
            Error(sprintf "a record is already at %s" path)
    with
    | :? IOException as e -> Error e.Message
    | :? UnauthorizedAccessException as e -> Error e.Message
