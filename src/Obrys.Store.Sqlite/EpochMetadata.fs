// SPDX-License-Identifier: MPL-2.0
/// The record of an epoch, the JSON that `log_epoch` holds beside each epoch the create and restore commands begin (OB-KDR-008, answers 9, 54 and 64, item T13 of the review of 2026-12-08). It says what began the epoch, who ran the command and when, as an entry's metadata says it of a write. It is not the epoch record, the file of three lines outside the database (`EpochFile`).
///
/// Two formats are read. Format 1, written before T13, has no `format` field and no principal, its time is in UTC to the tick, and a restore's backup holds a head of 0 where the backup held no entry. Format 2 has `"format":2` and the operator's principal, its time keeps the offset the host gave, in the canonical text an entry's metadata uses, and a backup that held no entry has no head. The commands write format 2 alone, and a format 1 record is never rewritten. Both are canonical JSON by RFC 8785, written with the writer of strings and times the metadata uses (`MetadataText`). A text read back is parsed, checked field by field, written again and compared with what was read, so the reader accepts the canonical text and nothing else.
module Obrys.Store.Sqlite.EpochMetadata

open System
open System.Text
open System.Text.Json
open Obrys.Store.Log
open Obrys.Store.Log.MetadataText

/// What began an epoch.
type Beginning =
    /// The create command made the log, in its first epoch.
    | Creation
    /// The restore command put in place of the log a backup at this epoch and this head, none where the backup held no entry.
    | Restoration of backupEpoch: Epoch * backupHead: Sequence option

/// The form of a record, and the principal where the form has one.
type EpochForm =
    /// Written before T13. The record names no principal, so who began the epoch is not recorded, and the time is in UTC. A reader states this case and never supplies a principal for it.
    | Format1
    /// The opaque identifier of the operator's principal, as an entry's metadata holds a principal (answer 17).
    | Format2 of principal: string

/// The record of an epoch as held. Equal only where the time's instant and offset both are, since the framework's equality of a time compares the instant alone.
[<CustomEquality; NoComparison>]
type EpochMetadata =
    { Form: EpochForm
      Beginning: Beginning
      /// The time the operator's host supplied.
      Time: DateTimeOffset }

    override this.Equals(other: obj | null) =
        match other with
        | :? EpochMetadata as that -> this.Form = that.Form && this.Beginning = that.Beginning && this.Time.EqualsExact that.Time
        | _ -> false

    override this.GetHashCode() = HashCode.Combine(this.Form, this.Beginning, this.Time.UtcTicks, this.Time.Offset)

/// The principal a record names, or none for a format 1 record, which names none.
let principal (record: EpochMetadata) : string option =
    match record.Form with
    | Format1 -> None
    | Format2 principal -> Some principal

/// Why a whole number of a backup is not one the record holds, if it is not.
let private numberRefusal (field: string) (value: int64) : string option =
    if value > MaxExactInteger then Some(sprintf "the backup's %s %d is over %d, the largest whole number RFC 8785 writes exactly" field value MaxExactInteger)
    else None

/// Each field's own check, the same where a record is made and where it is read.
let internal check (record: EpochMetadata) : Result<EpochMetadata, string> =
    let refusals =
        [ (match record.Form with
           | Format2 principal -> opaqueRefusal "principal" principal
           | Format1 when record.Time.Offset <> TimeSpan.Zero -> Some "a format 1 time is in UTC"
           | Format1 -> None)
          (match physicalOf record.Time with
           | Error reason -> Some reason
           | Ok _ -> None)
          (match record.Beginning with
           | Creation -> None
           | Restoration(epoch, head) ->
               match numberRefusal "epoch" epoch.Value with
               | Some reason -> Some reason
               | None -> head |> Option.bind (fun sequence -> numberRefusal "head" sequence.Value)) ]

    match List.tryPick id refusals with
    | Some reason -> Error reason
    | None -> Ok record

/// The record of an epoch an operator's command begins, in format 2, or the first reason a field is refused. The principal is an opaque identifier, never a name or an address (answer 17), and the time is the one the host supplied, with its offset, which is written as given (answer 64).
let create (beginning: Beginning) (principal: string) (time: DateTimeOffset) : Result<EpochMetadata, string> =
    check { Form = Format2 principal; Beginning = beginning; Time = time }

/// The canonical JSON of a record, in its own format. The keys are in the order of their UTF-16 code units at each level, which for these ASCII names is the order written here.
let internal write (record: EpochMetadata) : string =
    // A builder of the framework's, local to this function.
    let builder = StringBuilder()
    let key (name: string) = appendString builder name; builder.Append ':' |> ignore

    let time =
        match record.Form with
        | Format1 -> format1TimeText record.Time
        | Format2 _ -> timeText record.Time

    builder.Append '{' |> ignore

    match record.Beginning with
    | Creation -> ()
    | Restoration(epoch, head) ->
        key "backup"
        builder.Append '{' |> ignore
        key "epoch"
        appendInteger builder epoch.Value

        match record.Form, head with
        | Format1, _ ->
            builder.Append ',' |> ignore
            key "head"
            appendInteger builder (head |> Option.map (fun sequence -> sequence.Value) |> Option.defaultValue 0L)
        | Format2 _, Some sequence ->
            builder.Append ',' |> ignore
            key "head"
            appendInteger builder sequence.Value
        | Format2 _, None -> ()

        builder.Append "}," |> ignore

    match record.Beginning with
    | Creation -> key "createdAt"; appendString builder time; builder.Append ',' |> ignore
    | Restoration _ -> ()

    match record.Form with
    | Format1 -> ()
    | Format2 _ -> key "format"; builder.Append "2," |> ignore

    key "kind"

    appendString
        builder
        (match record.Beginning with
         | Creation -> "create"
         | Restoration _ -> "restore")

    match record.Form with
    | Format1 -> ()
    | Format2 principal -> builder.Append ',' |> ignore; key "principal"; appendString builder principal

    match record.Beginning with
    | Creation -> ()
    | Restoration _ -> builder.Append ',' |> ignore; key "restoredAt"; appendString builder time

    builder.Append '}' |> ignore
    builder.ToString()

/// The text the commands write in `log_epoch`, or why the record is refused, which is a fault in the command. It writes format 2 alone, every field in its form.
let internal seal (record: EpochMetadata) : Result<LogText, string> =
    match record.Form with
    | Format1 -> Error "the commands write format 2 alone"
    | Format2 _ ->
        check record
        |> Result.bind (fun record -> LogText.create "record" (write record) |> Result.mapError (sprintf "%A"))

/// Reads a record as a value, in either format, from JSON in any order of keys and with any white space. Each field is parsed into its type, and nothing else is checked here.
let internal parse (text: string) : Result<EpochMetadata, string> =
    try
        use document = JsonDocument.Parse(text, JsonDocumentOptions(AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 3))
        let root = document.RootElement

        let textOf (name: string) : Result<string, string> =
            match root.TryGetProperty name with
            | true, value when value.ValueKind = JsonValueKind.String -> Ok(value.GetString() |> Option.ofObj |> Option.defaultValue "")
            | true, _ -> Error(sprintf "the field %s is not a string" name)
            | _ -> Error(sprintf "the field %s is missing" name)

        let wholeOf (element: JsonElement) (name: string) : Result<int64 option, string> =
            match element.TryGetProperty name with
            | false, _ -> Ok None
            | true, value when value.ValueKind = JsonValueKind.Number ->
                match value.TryGetInt64() with
                | true, number -> Ok(Some number)
                | _ -> Error(sprintf "the field %s is not a whole number" name)
            | true, _ -> Error(sprintf "the field %s is not a number" name)

        let formOf () : Result<EpochForm, string> =
            match root.TryGetProperty "format" with
            | false, _ -> Ok Format1
            | true, format when format.ValueKind = JsonValueKind.Number ->
                match format.GetRawText() with
                | "2" -> textOf "principal" |> Result.map Format2
                | other -> Error(sprintf "the format %s is not one this build reads" other)
            | true, format -> Error(sprintf "the format %s is not a number" (format.GetRawText()))

        let backupOf (form: EpochForm) : Result<Beginning, string> =
            match root.TryGetProperty "backup" with
            | true, backup when backup.ValueKind = JsonValueKind.Object ->
                match wholeOf backup "epoch", wholeOf backup "head" with
                | Error reason, _
                | _, Error reason -> Error reason
                | Ok None, _ -> Error "the backup's epoch is missing"
                | Ok(Some epoch), Ok head ->
                    let head =
                        match form, head with
                        | Format1, None -> Error "the backup's head is missing"
                        | Format1, Some 0L -> Ok None
                        | _, None -> Ok None
                        | _, Some value -> Sequence.create value |> Result.map Some |> Result.mapError (fun _ -> sprintf "the backup's head %d is not a sequence" value)

                    match Epoch.create epoch, head with
                    | Error _, _ -> Error(sprintf "the backup's epoch %d is not an epoch" epoch)
                    | _, Error reason -> Error reason
                    | Ok epoch, Ok head -> Ok(Restoration(epoch, head))
            | true, _ -> Error "the field backup is not an object"
            | _ -> Error "the field backup is missing"

        if root.ValueKind <> JsonValueKind.Object then
            Error "the record is not a JSON object"
        else
            formOf ()
            |> Result.bind (fun form ->
                let readTime (name: string) =
                    textOf name
                    |> Result.bind (
                        match form with
                        | Format1 -> parseFormat1Time
                        | Format2 _ -> parseTime
                    )

                match textOf "kind" with
                | Error reason -> Error reason
                | Ok "create" -> readTime "createdAt" |> Result.map (fun time -> { Form = form; Beginning = Creation; Time = time })
                | Ok "restore" ->
                    match backupOf form, readTime "restoredAt" with
                    | Error reason, _
                    | _, Error reason -> Error reason
                    | Ok beginning, Ok time -> Ok { Form = form; Beginning = beginning; Time = time }
                | Ok other -> Error(sprintf "the kind %s is not one this build reads" other))
    with :? JsonException as error ->
        Error(sprintf "the record is not JSON: %s" error.Message)

/// Reads the record of an epoch, refused unless it is the canonical text, in format 1 or 2, of a record whose every field passes its check. A format 1 record reads with `Format1`, which states that it names no principal.
let read (text: string) : Result<EpochMetadata, string> =
    parse text
    |> Result.bind check
    |> Result.bind (fun record ->
        if String.Equals(write record, text, StringComparison.Ordinal) then Ok record else Error "the record is not in its canonical form")
