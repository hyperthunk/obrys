// SPDX-License-Identifier: MPL-2.0
/// An entry's commit metadata, its hybrid logical clock and its canonical JSON (OB-KDR-008, answers 5, 16, 46, 47 and 58, the OB-3c sketch's section 2).
///
/// A caller gives the cause's identifier, the principal and the time its host supplied. The store adds the cause's kind, the profile and the pack digest, which are values coined under Obrys's namespace, and the stamp of the clock, which is a pure function of the time and the head's stamp. No clock is read here or anywhere in the store.
///
/// The metadata is written as canonical JSON by RFC 8785. Every value is a string but the format's version, a small integer, so the canonical form needs only the keys in order of their UTF-16 code units, no white space, and the string escapes of RFC 8785. A text read back is parsed, checked field by field, written again and compared with what was read, so the reader accepts the canonical text and nothing else.
module Obrys.Store.Commit

open System
open System.Globalization
open System.Text
open System.Text.Json

/// Where the host runs. A log is opened outside development only once a LATTICE release is pinned (answer 47).
type HostEnvironment =
    | Development
    | OutsideDevelopment

/// The most characters of an opaque identifier, a cause's or a principal's. A proposal for the maintainer.
[<Literal>]
let internal OpaqueLimit = 256

/// An opaque identifier holds 1 to 256 printable ASCII characters and no space (a hypothesis to be confirmed with sign-in's record, the sketch's section 2).
let internal opaqueRefusal (field: string) (value: string) : string option =
    if String.IsNullOrEmpty value then Some(sprintf "the %s is empty" field)
    elif value.Length > OpaqueLimit then Some(sprintf "the %s has %d characters, over the limit of %d" field value.Length OpaqueLimit)
    else
        match Seq.tryFindIndex (fun (c: char) -> c < '!' || c > '~') value with
        | Some index -> Some(sprintf "the %s holds U+%04X at %d, where only printable ASCII is taken" field (int value[index]) index)
        | None -> None

// ---------------------------------------------------------------------------------------------- the clock

/// The largest physical time a stamp can hold, thirteen digits of milliseconds since 1970, which is in the year 2286.
[<Literal>]
let internal MaxPhysical = 9_999_999_999_999L

/// The largest logical counter a stamp can hold, four digits.
[<Literal>]
let internal MaxLogical = 9999

/// A stamp of the hybrid logical clock, as LATTICE's Persistence has it, `{physicalMillis:013}:{logical:04}:{node}` (answer 58). Its text sorts as the stamps do for one node.
type internal Stamp = { Physical: int64; Logical: int; Node: string }

/// The node's rule, 1 to 64 characters of lower-case ASCII letters, digits and hyphens.
let private nodeAccepted (node: string) : bool =
    node.Length >= 1 && node.Length <= 64 && String.forall (fun c -> (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c = '-') node

/// The node of this deployment's one writer.
let internal node: string = Obrys.Domain.Namespaces.SingleWriterNode

let internal formatStamp (stamp: Stamp) : string =
    String.Join(':', stamp.Physical.ToString("D13", CultureInfo.InvariantCulture), stamp.Logical.ToString("D4", CultureInfo.InvariantCulture), stamp.Node)

/// Reads a stamp's text, refused unless it is the text `formatStamp` writes for some stamp.
let internal parseStamp (text: string) : Result<Stamp, string> =
    let digits (part: string) (count: int) = part.Length = count && String.forall Char.IsAsciiDigit part

    match text.Split(':', 3) with
    | [| physical; logical; node |] when digits physical 13 && digits logical 4 && nodeAccepted node ->
        Ok { Physical = Int64.Parse(physical, CultureInfo.InvariantCulture); Logical = Int32.Parse(logical, CultureInfo.InvariantCulture); Node = node }
    | _ -> Error(sprintf "the stamp %s is not of the form physical:logical:node" text)

/// The milliseconds since 1970 of a time, refused outside what a stamp can hold.
let internal physicalOf (time: DateTimeOffset) : Result<int64, string> =
    let millis = time.ToUnixTimeMilliseconds()

    if millis < 0L then Error(sprintf "the time %O is before 1970, which a stamp cannot hold" time)
    elif millis > MaxPhysical then Error(sprintf "the time %O is after what thirteen digits of milliseconds hold" time)
    else Ok millis

/// The stamp of a write at a supplied time after the head's stamp. It is the time's own when that is later than the head's physical part, and otherwise the head's with the counter raised, borrowing one millisecond from the physical part when the counter is exhausted. Pure, and strictly greater than the head's.
let internal nextStamp (time: DateTimeOffset) (head: Stamp option) : Result<Stamp, string> =
    physicalOf time
    |> Result.bind (fun physical ->
        match head with
        | None -> Ok { Physical = physical; Logical = 0; Node = node }
        | Some previous when physical > previous.Physical -> Ok { Physical = physical; Logical = 0; Node = node }
        | Some previous when previous.Logical < MaxLogical -> Ok { Physical = previous.Physical; Logical = previous.Logical + 1; Node = node }
        | Some previous when previous.Physical < MaxPhysical -> Ok { Physical = previous.Physical + 1L; Logical = 0; Node = node }
        | Some _ -> Error "the clock is exhausted, since the head's stamp is the last a stamp can hold")

// ---------------------------------------------------------------------------------------------- the metadata a caller gives

/// What a caller gives of an entry's commit metadata, the cause's identifier, the principal and the time its host supplied. Made only by `CommitMetadata.create`, which refuses each malformed field.
[<Sealed>]
type CommitMetadata private (cause: string, principal: string, time: DateTimeOffset) =
    member internal _.Cause = cause
    member internal _.Principal = principal
    member internal _.Time = time

    override _.ToString() = sprintf "CommitMetadata(%s, %s, %s)" cause principal (time.ToString("O", CultureInfo.InvariantCulture))

    static member internal Make(cause: string, principal: string, time: DateTimeOffset) = CommitMetadata(cause, principal, time)

module CommitMetadata =
    /// The metadata of a write, or the first reason a field is refused. The cause is an opaque identifier of the request or import that asked for the write, the principal an opaque identifier of who asked, never a name or an address (answer 17), and the time the instant the host supplied, which is stored as given and never compared (answers 5 and 58).
    let create (cause: string) (principal: string) (time: DateTimeOffset) : Result<CommitMetadata, string> =
        match opaqueRefusal "cause" cause, opaqueRefusal "principal" principal, physicalOf time with
        | Some reason, _, _
        | _, Some reason, _
        | _, _, Error reason -> Error reason
        | None, None, Ok _ -> Ok(CommitMetadata.Make(cause, principal, time))

// ---------------------------------------------------------------------------------------------- the metadata an entry holds

/// The version of the metadata's form this build writes and reads.
[<Literal>]
let internal Format = 1

/// The kinds of cause this build writes. OB-3c4 and OB-3c5 add theirs.
let internal causeKinds: string list =
    [ Obrys.Domain.Namespaces.ChangeCause
      // OB-3c4's imports.
      Obrys.Domain.Namespaces.StageCause
      Obrys.Domain.Namespaces.AdoptCause
      Obrys.Domain.Namespaces.PublishCause
      Obrys.Domain.Namespaces.RetireCause
      Obrys.Domain.Namespaces.OpenInPlaceCause
      Obrys.Domain.Namespaces.BatchInPlaceCause
      Obrys.Domain.Namespaces.CloseInPlaceCause
      Obrys.Domain.Namespaces.RollBackInPlaceCause
      // OB-3c5's first entries.
      Obrys.Domain.Namespaces.InitialiseCause ]

/// The text of a time as an entry holds it, UTC to the tick, which is every digit the host's value holds.
let internal timeText (time: DateTimeOffset) : string =
    time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture)

/// An entry's metadata as held.
type internal Recorded =
    { Kind: string
      Cause: string
      Principal: string
      Profile: string
      PackDigest: string
      RecordedAt: string
      Stamp: Stamp }

let internal record (kind: string) (metadata: CommitMetadata) (stamp: Stamp) : Recorded =
    { Kind = kind
      Cause = metadata.Cause
      Principal = metadata.Principal
      Profile = Obrys.Domain.Namespaces.NoProfileDeclared
      PackDigest = Obrys.Domain.Namespaces.NoPackPinned
      RecordedAt = timeText metadata.Time
      Stamp = stamp }

/// A JSON string as RFC 8785 writes it. Quote and backslash are escaped, the control characters with a short form take it, the others take `\u` with lower-case hex, and every other character is written as itself.
let private appendString (builder: StringBuilder) (value: string) : unit =
    builder.Append '"' |> ignore

    for c in value do
        match c with
        | '"' -> builder.Append "\\\"" |> ignore
        | '\\' -> builder.Append "\\\\" |> ignore
        | '\b' -> builder.Append "\\b" |> ignore
        | '\f' -> builder.Append "\\f" |> ignore
        | '\n' -> builder.Append "\\n" |> ignore
        | '\r' -> builder.Append "\\r" |> ignore
        | '\t' -> builder.Append "\\t" |> ignore
        | other when other < ' ' -> builder.Append("\\u").Append((int other).ToString("x4", CultureInfo.InvariantCulture)) |> ignore
        | other -> builder.Append other |> ignore

    builder.Append '"' |> ignore

/// The canonical JSON of an entry's metadata. The keys are in the order of their UTF-16 code units at each level, which for these ASCII names is the order written here.
let internal write (recorded: Recorded) : string =
    // A builder of the framework's, local to this function.
    let builder = StringBuilder()
    let key (name: string) = appendString builder name; builder.Append ':' |> ignore
    builder.Append "{" |> ignore
    key "cause"
    builder.Append "{" |> ignore
    key "identifier"
    appendString builder recorded.Cause
    builder.Append "," |> ignore
    key "kind"
    appendString builder recorded.Kind
    builder.Append "}," |> ignore
    key "format"
    builder.Append(Format.ToString(CultureInfo.InvariantCulture)).Append(',') |> ignore
    key "hlc"
    appendString builder (formatStamp recorded.Stamp)
    builder.Append "," |> ignore
    key "packDigest"
    appendString builder recorded.PackDigest
    builder.Append "," |> ignore
    key "principal"
    appendString builder recorded.Principal
    builder.Append "," |> ignore
    key "profile"
    appendString builder recorded.Profile
    builder.Append "," |> ignore
    key "recordedAt"
    appendString builder recorded.RecordedAt
    builder.Append "}" |> ignore
    builder.ToString()

/// Each field's own check, the same at the door and at replay.
let internal check (recorded: Recorded) : Result<Recorded, string> =
    let time =
        match DateTime.TryParseExact(recorded.RecordedAt, "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal ||| DateTimeStyles.AssumeUniversal) with
        | true, parsed -> physicalOf (DateTimeOffset(parsed, TimeSpan.Zero)) |> Result.map ignore
        | _ -> Error(sprintf "the time %s is not of the form an entry holds" recorded.RecordedAt)

    if not (List.contains recorded.Kind causeKinds) then Error(sprintf "the cause's kind %s is not one this build writes" recorded.Kind)
    else
        match opaqueRefusal "cause" recorded.Cause, opaqueRefusal "principal" recorded.Principal, time with
        | Some reason, _, _
        | _, Some reason, _
        | _, _, Error reason -> Error reason
        | None, None, Ok() ->
            if recorded.Profile <> Obrys.Domain.Namespaces.NoProfileDeclared then Error(sprintf "the profile %s is not the one in force" recorded.Profile)
            elif recorded.PackDigest <> Obrys.Domain.Namespaces.NoPackPinned then Error(sprintf "the pack digest %s is not the one in force" recorded.PackDigest)
            else Ok recorded

/// Reads an entry's metadata, refused unless it is the canonical text of metadata whose every field passes its check.
let internal read (text: string) : Result<Recorded, string> =
    let parsed =
        try
            use document = JsonDocument.Parse(text, JsonDocumentOptions(AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 4))
            let root = document.RootElement

            let text (element: JsonElement) (name: string) : Result<string, string> =
                match element.TryGetProperty name with
                | true, value when value.ValueKind = JsonValueKind.String -> Ok(value.GetString() |> Option.ofObj |> Option.defaultValue "")
                | true, _ -> Error(sprintf "the field %s is not a string" name)
                | _ -> Error(sprintf "the field %s is missing" name)

            if root.ValueKind <> JsonValueKind.Object then
                Error "the metadata is not a JSON object"
            else
                match root.TryGetProperty "format", root.TryGetProperty "cause" with
                | (true, format), _ when not (format.ValueKind = JsonValueKind.Number && format.GetRawText() = Format.ToString(CultureInfo.InvariantCulture)) ->
                    Error(sprintf "the format is not %d, the one this build reads" Format)
                | (false, _), _ -> Error "the field format is missing"
                | _, (false, _) -> Error "the field cause is missing"
                | _, (true, cause) when cause.ValueKind <> JsonValueKind.Object -> Error "the field cause is not an object"
                | _, (true, cause) ->
                    match text cause "kind", text cause "identifier", text root "principal", text root "profile", text root "packDigest", text root "recordedAt", text root "hlc" with
                    | Ok kind, Ok identifier, Ok principal, Ok profile, Ok pack, Ok recordedAt, Ok hlc ->
                        parseStamp hlc
                        |> Result.map (fun stamp ->
                            { Kind = kind
                              Cause = identifier
                              Principal = principal
                              Profile = profile
                              PackDigest = pack
                              RecordedAt = recordedAt
                              Stamp = stamp })
                    | Error reason, _, _, _, _, _, _
                    | _, Error reason, _, _, _, _, _
                    | _, _, Error reason, _, _, _, _
                    | _, _, _, Error reason, _, _, _
                    | _, _, _, _, Error reason, _, _
                    | _, _, _, _, _, Error reason, _
                    | _, _, _, _, _, _, Error reason -> Error reason
        with :? JsonException as error ->
            Error(sprintf "the metadata is not JSON: %s" error.Message)

    parsed
    |> Result.bind check
    |> Result.bind (fun recorded ->
        let canonical = write recorded
        if String.Equals(canonical, text, StringComparison.Ordinal) then Ok recorded else Error "the metadata is not in its canonical form")
