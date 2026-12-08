// SPDX-License-Identifier: MPL-2.0
/// An entry's commit metadata, its hybrid logical clock and its canonical JSON (OB-KDR-008, answers 5, 16, 46, 47, 58 and 63 to 65, the OB-3c sketch's section 2).
///
/// A caller gives the cause's identifier, the principal and the time its host supplied, with its offset. The store adds the cause's kind, the profile and the pack digest in force, the provenance, and the stamp of the clock, which is a pure function of the instant and the head's stamp. No clock is read here or anywhere in the store.
///
/// The metadata is written as canonical JSON by RFC 8785. Every value is a string but the format's version, a small integer, so the canonical form needs only the keys in order of their UTF-16 code units, no white space, and the string escapes of RFC 8785. A text read back is parsed, checked field by field, written again and compared with what was read, so the reader accepts the canonical text and nothing else.
///
/// Two formats are read. Format 1, written before answer 63, has no provenance and a time in UTC to the tick. Format 2 adds the provenance and keeps the time's offset. The door writes format 2 alone, and a format 1 entry is never rewritten. Replay accepts every well-formed pack digest and profile, and the door alone writes the ones in force (answer 65).
module Obrys.Store.Commit

open System
open System.Globalization
open System.Text
open System.Text.Json
open System.Text.RegularExpressions
open Obrys.Store.Log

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

// ---------------------------------------------------------------------------------------------- provenance (answer 63)

/// An entry's authority, by the names of LATTICE's provenance model, ADR-A65 (Proposed). Closed, so a value this build does not know is refused at the door and at replay. Which one an entry holds is given by its patch (`authorityOf`).
type internal Authority =
    /// The entry adds or removes a quad of content, in any graph but the store's control graph. Asserted fact, the staging of it or its removal.
    | Authoritative
    /// The entry adds and removes quads of the control graph alone, the store's bookkeeping of which graphs are staged, live and retired and which imports in place are open.
    | DerivedOperational

let internal authorityText (authority: Authority) : string =
    match authority with
    | Authoritative -> "authoritative"
    | DerivedOperational -> "derived-operational"

let internal parseAuthority (text: string) : Result<Authority, string> =
    match text with
    | "authoritative" -> Ok Authoritative
    | "derived-operational" -> Ok DerivedOperational
    | other -> Error(sprintf "the authority %s is not one this build reads" other)

/// The authority a patch gives, authoritative where it touches a quad outside the store's control graph.
let internal authorityOf (patch: Patch.Patch) : Authority =
    let content (quad: Canonical.LogQuad) = quad.Graph.Text <> Obrys.Domain.Namespaces.ControlGraph
    if List.exists content patch.Added || List.exists content patch.Removed then Authoritative else DerivedOperational

/// How a SHA-256 digest is written where it names its algorithm, the algorithm's name, a colon and the store's form of the digest, 64 lower-case hex digits.
[<Literal>]
let internal Sha256Prefix = "sha256:"

/// Whether a text is a SHA-256 digest that names its algorithm.
let private namedSha256 (text: string) : bool =
    text.StartsWith(Sha256Prefix, StringComparison.Ordinal) && Result.isOk (PatchDigest.create (text.Substring Sha256Prefix.Length))

/// A digest of what an entry's content came from, a SHA-256 digest that names its algorithm.
type internal SourceDigest =
    private
    | SourceDigest of string

    member this.Text =
        let (SourceDigest text) = this
        text

module internal SourceDigest =
    /// A source's text, refused unless it is `sha256:` and 64 lower-case hex digits.
    let create (text: string) : Result<SourceDigest, string> =
        if namedSha256 text then Ok(SourceDigest text)
        else Error(sprintf "the source %s is not %s followed by 64 lower-case hex digits" text Sha256Prefix)

    /// The source of content given as one patch that adds it, the digest of that patch's stored text (answer 57). The patch's parts are sorted and hold no duplicate, so the digest depends on the content alone, never on its order or on how it is cut into entries.
    let ofContent (patch: Patch.Patch) : SourceDigest = SourceDigest(Sha256Prefix + (Patch.digest patch).Hex)

/// An entry's provenance, its authority and, where known, the digest of what its content came from.
type internal Provenance = { Authority: Authority; Source: SourceDigest option }

// ---------------------------------------------------------------------------------------------- the metadata a caller gives

/// What a caller gives of an entry's commit metadata, the cause's identifier, the principal and the time its host supplied, with the source of its content where the store knows it. Made only by `CommitMetadata.create`, which refuses each malformed field.
[<Sealed>]
type CommitMetadata private (cause: string, principal: string, time: DateTimeOffset, source: SourceDigest option) =
    member internal _.Cause = cause
    member internal _.Principal = principal
    member internal _.Time = time
    member internal _.Source = source

    override _.ToString() = sprintf "CommitMetadata(%s, %s, %s)" cause principal (time.ToString("O", CultureInfo.InvariantCulture))

    static member internal Make(cause: string, principal: string, time: DateTimeOffset, source: SourceDigest option) = CommitMetadata(cause, principal, time, source)

module CommitMetadata =
    /// The metadata of a write, or the first reason a field is refused. The cause is an opaque identifier of the request or import that asked for the write, the principal an opaque identifier of who asked, never a name or an address (answer 17), and the time the one the host supplied, with its offset, which is stored as given and never compared (answers 5, 58 and 64).
    let create (cause: string) (principal: string) (time: DateTimeOffset) : Result<CommitMetadata, string> =
        match opaqueRefusal "cause" cause, opaqueRefusal "principal" principal, physicalOf time with
        | Some reason, _, _
        | _, Some reason, _
        | _, _, Error reason -> Error reason
        | None, None, Ok _ -> Ok(CommitMetadata.Make(cause, principal, time, None))

    /// The same metadata with the source of the content it writes. Only the store gives a source today, `initialise` the digest of its content.
    let internal withSource (source: SourceDigest) (metadata: CommitMetadata) : CommitMetadata =
        CommitMetadata.Make(metadata.Cause, metadata.Principal, metadata.Time, Some source)

// ---------------------------------------------------------------------------------------------- the metadata an entry holds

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

/// The pack digest the door writes, until OB-3 pins a release (answers 47 and 65).
let internal packInForce: string = Obrys.Domain.Namespaces.NoPackPinned

/// The profile the door writes, until a persistence profile is declared (answers 16 and 65).
let internal profileInForce: string = Obrys.Domain.Namespaces.NoProfileDeclared

/// The most characters of a declared profile's IRI. A proposal for the maintainer.
[<Literal>]
let internal ProfileLimit = 512

/// Why a pack digest is not well formed, if it is not. Well formed is the value that says no release is pinned, or a SHA-256 digest that names its algorithm, the form OB-3's digest of the pinned release and Obrys's ontology version is to take.
let internal packRefusal (pack: string) : string option =
    if pack = Obrys.Domain.Namespaces.NoPackPinned || namedSha256 pack then None
    else Some(sprintf "the pack digest %s is neither %s nor %s followed by 64 lower-case hex digits" pack Obrys.Domain.Namespaces.NoPackPinned Sha256Prefix)

/// Why a profile is not well formed, if it is not. Well formed is the value that says no profile is declared, or an http or https IRI the store holds as written, of at most 512 characters and outside the store's own namespace, where Obrys coins no other profile.
let internal profileRefusal (profile: string) : string option =
    if profile = Obrys.Domain.Namespaces.NoProfileDeclared then None
    elif profile.Length > ProfileLimit then Some(sprintf "the profile has %d characters, over the limit of %d" profile.Length ProfileLimit)
    elif profile.StartsWith(Obrys.Domain.Namespaces.Store, StringComparison.Ordinal) then Some(sprintf "the profile %s is in the store's namespace and is not %s" profile Obrys.Domain.Namespaces.NoProfileDeclared)
    elif not (profile.StartsWith("https://", StringComparison.Ordinal) || profile.StartsWith("http://", StringComparison.Ordinal)) then Some(sprintf "the profile %s is not an http or https IRI" profile)
    elif Result.isError (Canonical.acceptIri profile) then Some(sprintf "the profile %s is an IRI the store would not hold as written" profile)
    else None

/// A time with the offset its host gave. Equal only where both the instant and the offset are, since the framework's equality compares the instant alone.
[<CustomEquality; NoComparison>]
type internal HostTime =
    | HostTime of DateTimeOffset

    member this.Value =
        let (HostTime time) = this
        time

    override this.Equals(other: obj | null) =
        match other with
        | :? HostTime as time -> this.Value.EqualsExact time.Value
        | _ -> false

    override this.GetHashCode() = HashCode.Combine(this.Value.UtcTicks, this.Value.Offset)

/// The form of an entry's metadata, format 1 with no provenance or format 2 with it.
type internal Form =
    | Format1
    | Format2 of Provenance

let internal formatNumber (form: Form) : int =
    match form with
    | Format1 -> 1
    | Format2 _ -> 2

/// An entry's metadata as held.
type internal Recorded =
    { Form: Form
      Kind: string
      Cause: string
      Principal: string
      Profile: string
      PackDigest: string
      RecordedAt: HostTime
      Stamp: Stamp }

/// The metadata the door writes for an entry of this kind, at this stamp, of this authority: format 2, with the pack digest and the profile in force.
let internal record (kind: string) (metadata: CommitMetadata) (stamp: Stamp) (authority: Authority) : Recorded =
    { Form = Format2 { Authority = authority; Source = metadata.Source }
      Kind = kind
      Cause = metadata.Cause
      Principal = metadata.Principal
      Profile = profileInForce
      PackDigest = packInForce
      RecordedAt = HostTime metadata.Time
      Stamp = stamp }

// ---------------------------------------------------------------------------------------------- the time's text

/// The text of a time in format 1, UTC to the tick.
let internal format1TimeText (time: DateTimeOffset) : string =
    time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture)

/// The text of a time in format 2, XML Schema 1.1's canonical form of an `xsd:dateTime` with the offset the host gave (answer 64). The clock time at that offset, the fraction of a second with no trailing zero and none where it is zero, to the tick, and the offset `Z` where it is zero and `+hh:mm` or `-hh:mm` otherwise.
let internal timeText (time: DateTimeOffset) : string =
    let clock = time.DateTime
    let ticks = clock.Ticks % TimeSpan.TicksPerSecond

    let fraction =
        if ticks = 0L then "" else "." + ticks.ToString("D7", CultureInfo.InvariantCulture).TrimEnd('0')

    let offset =
        if time.Offset = TimeSpan.Zero then
            "Z"
        else
            let size = time.Offset.Duration()
            (if time.Offset < TimeSpan.Zero then "-" else "+") + size.Hours.ToString("D2", CultureInfo.InvariantCulture) + ":" + size.Minutes.ToString("D2", CultureInfo.InvariantCulture)

    clock.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + fraction + offset

/// An `xsd:dateTime` with a fraction of up to seven digits and an offset, in ASCII digits.
let private timePattern =
    Regex(@"^([0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2})(?:\.([0-9]{1,7}))?(?:(Z)|([+-])([0-9]{2}):([0-9]{2}))$", RegexOptions.CultureInvariant)

/// Reads a format 2 time as a value, refused unless it is an `xsd:dateTime` with an offset from -14:00 to +14:00, to the tick, at an instant a stamp can hold. A text that is not canonical, such as `+00:00` for `Z`, reads to its value here and is refused where the metadata is written again and compared.
let internal parseTime (text: string) : Result<DateTimeOffset, string> =
    let refused = Error(sprintf "the time %s is not an xsd:dateTime with its offset" text)
    let found = timePattern.Match text

    if not found.Success then
        refused
    else
        match DateTime.TryParseExact(found.Groups[1].Value, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None) with
        // A year outside these could not be an instant a stamp holds at any offset, and keeping them out keeps the shift by the offset inside the framework's range.
        | true, clock when clock.Year >= 1969 && clock.Year <= 2286 ->
            let ticks =
                if found.Groups[2].Success then Int64.Parse(found.Groups[2].Value.PadRight(7, '0'), CultureInfo.InvariantCulture) else 0L

            let offset =
                if found.Groups[3].Success then
                    Some TimeSpan.Zero
                else
                    let hours = Int32.Parse(found.Groups[5].Value, CultureInfo.InvariantCulture)
                    let minutes = Int32.Parse(found.Groups[6].Value, CultureInfo.InvariantCulture)

                    if minutes > 59 || hours > 14 || (hours = 14 && minutes > 0) then None
                    else
                        let size = TimeSpan(hours, minutes, 0)
                        Some(if found.Groups[4].Value = "-" then size.Negate() else size)

            match offset with
            | None -> refused
            | Some offset ->
                let time = DateTimeOffset(clock.AddTicks ticks, offset)
                physicalOf time |> Result.map (fun _ -> time)
        | _ -> refused

/// Reads a format 1 time, UTC to the tick.
let private parseFormat1Time (text: string) : Result<DateTimeOffset, string> =
    match DateTime.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal ||| DateTimeStyles.AssumeUniversal) with
    | true, parsed -> Ok(DateTimeOffset(parsed, TimeSpan.Zero))
    | _ -> Error(sprintf "the time %s is not of the form a format 1 entry holds" text)

// ---------------------------------------------------------------------------------------------- the canonical text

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

/// The canonical JSON of an entry's metadata, in its own format. The keys are in the order of their UTF-16 code units at each level, which for these ASCII names is the order written here.
let internal write (recorded: Recorded) : string =
    // A builder of the framework's, local to this function.
    let builder = StringBuilder()
    let key (name: string) = appendString builder name; builder.Append ':' |> ignore
    let field (name: string) (value: string) = key name; appendString builder value; builder.Append ',' |> ignore
    builder.Append "{" |> ignore
    key "cause"
    builder.Append "{" |> ignore
    field "identifier" recorded.Cause
    key "kind"
    appendString builder recorded.Kind
    builder.Append "}," |> ignore
    key "format"
    builder.Append((formatNumber recorded.Form).ToString(CultureInfo.InvariantCulture)).Append(',') |> ignore
    field "hlc" (formatStamp recorded.Stamp)
    field "packDigest" recorded.PackDigest
    field "principal" recorded.Principal
    field "profile" recorded.Profile

    match recorded.Form with
    | Format1 -> key "recordedAt"; appendString builder (format1TimeText recorded.RecordedAt.Value)
    | Format2 provenance ->
        key "provenance"
        builder.Append "{" |> ignore
        key "authority"
        appendString builder (authorityText provenance.Authority)

        match provenance.Source with
        | Some source -> builder.Append ',' |> ignore; key "source"; appendString builder source.Text
        | None -> ()

        builder.Append "}," |> ignore
        key "recordedAt"
        appendString builder (timeText recorded.RecordedAt.Value)

    builder.Append "}" |> ignore
    builder.ToString()

/// Each field's own check, the same at the door and at replay. A pack digest and a profile need only be well formed here (answer 65).
let internal check (recorded: Recorded) : Result<Recorded, string> =
    let time = recorded.RecordedAt.Value

    let refusals =
        [ (if List.contains recorded.Kind causeKinds then None else Some(sprintf "the cause's kind %s is not one this build writes" recorded.Kind))
          opaqueRefusal "cause" recorded.Cause
          opaqueRefusal "principal" recorded.Principal
          (match physicalOf time with
           | Error reason -> Some reason
           | Ok _ -> None)
          (match recorded.Form with
           | Format1 when time.Offset <> TimeSpan.Zero -> Some "a format 1 time is in UTC"
           | _ -> None)
          profileRefusal recorded.Profile
          packRefusal recorded.PackDigest ]

    match List.tryPick id refusals with
    | Some reason -> Error reason
    | None -> Ok recorded

/// The door. Gives the text of metadata the store is about to write, or why it refuses it, which is a fault in the store. It writes format 2 alone, every field in its form, with the pack digest and the profile in force (answer 65).
let internal seal (recorded: Recorded) : Result<string, string> =
    match recorded.Form with
    | Format1 -> Error "the door writes format 2 alone"
    | Format2 _ ->
        check recorded
        |> Result.bind (fun checkedRecord ->
            if checkedRecord.Profile <> profileInForce then Error(sprintf "the profile %s is not the one in force" checkedRecord.Profile)
            elif checkedRecord.PackDigest <> packInForce then Error(sprintf "the pack digest %s is not the one in force" checkedRecord.PackDigest)
            else Ok(write checkedRecord))

/// Reads metadata as a value, in either format, from JSON in any order of keys and with any white space. Each field is parsed into its type, and nothing else is checked here.
let internal parse (text: string) : Result<Recorded, string> =
    try
        use document = JsonDocument.Parse(text, JsonDocumentOptions(AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 4))
        let root = document.RootElement

        let text (element: JsonElement) (name: string) : Result<string, string> =
            match element.TryGetProperty name with
            | true, value when value.ValueKind = JsonValueKind.String -> Ok(value.GetString() |> Option.ofObj |> Option.defaultValue "")
            | true, _ -> Error(sprintf "the field %s is not a string" name)
            | _ -> Error(sprintf "the field %s is missing" name)

        let objectOf (name: string) : Result<JsonElement, string> =
            match root.TryGetProperty name with
            | true, value when value.ValueKind = JsonValueKind.Object -> Ok value
            | true, _ -> Error(sprintf "the field %s is not an object" name)
            | _ -> Error(sprintf "the field %s is missing" name)

        let provenanceOf () : Result<Form, string> =
            objectOf "provenance"
            |> Result.bind (fun provenance ->
                let source =
                    match provenance.TryGetProperty "source" with
                    | false, _ -> Ok None
                    | true, _ -> text provenance "source" |> Result.bind SourceDigest.create |> Result.map Some

                match text provenance "authority" |> Result.bind parseAuthority, source with
                | Ok authority, Ok source -> Ok(Format2 { Authority = authority; Source = source })
                | Error reason, _
                | _, Error reason -> Error reason)

        let formOf () : Result<Form, string> =
            match root.TryGetProperty "format" with
            | true, format when format.ValueKind = JsonValueKind.Number ->
                match format.GetRawText() with
                | "1" -> Ok Format1
                | "2" -> provenanceOf ()
                | other -> Error(sprintf "the format %s is not one this build reads" other)
            | true, format -> Error(sprintf "the format %s is not a number" (format.GetRawText()))
            | _ -> Error "the field format is missing"

        if root.ValueKind <> JsonValueKind.Object then
            Error "the metadata is not a JSON object"
        else
            match formOf (), objectOf "cause" with
            | Error reason, _
            | _, Error reason -> Error reason
            | Ok form, Ok cause ->
                let time = text root "recordedAt" |> Result.bind (
                        match form with
                        | Format1 -> parseFormat1Time
                        | Format2 _ -> parseTime
                    )

                match text cause "kind", text cause "identifier", text root "principal", text root "profile", text root "packDigest", time, text root "hlc" |> Result.bind parseStamp with
                | Ok kind, Ok identifier, Ok principal, Ok profile, Ok pack, Ok recordedAt, Ok stamp ->
                    Ok
                        { Form = form
                          Kind = kind
                          Cause = identifier
                          Principal = principal
                          Profile = profile
                          PackDigest = pack
                          RecordedAt = HostTime recordedAt
                          Stamp = stamp }
                | Error reason, _, _, _, _, _, _
                | _, Error reason, _, _, _, _, _
                | _, _, Error reason, _, _, _, _
                | _, _, _, Error reason, _, _, _
                | _, _, _, _, Error reason, _, _
                | _, _, _, _, _, Error reason, _
                | _, _, _, _, _, _, Error reason -> Error reason
    with :? JsonException as error ->
        Error(sprintf "the metadata is not JSON: %s" error.Message)

/// Reads an entry's metadata, refused unless it is the canonical text, in format 1 or 2, of metadata whose every field passes its check.
let internal read (text: string) : Result<Recorded, string> =
    parse text
    |> Result.bind check
    |> Result.bind (fun recorded ->
        let canonical = write recorded
        if String.Equals(canonical, text, StringComparison.Ordinal) then Ok recorded else Error "the metadata is not in its canonical form")

/// Whether an entry's recorded authority is the one its patch gives, checked at replay. A format 1 entry records none.
let internal agrees (recorded: Recorded) (patch: Patch.Patch) : Result<unit, string> =
    match recorded.Form with
    | Format1 -> Ok()
    | Format2 provenance ->
        let given = authorityOf patch

        if provenance.Authority = given then Ok()
        else Error(sprintf "its authority is %s where its patch gives %s" (authorityText provenance.Authority) (authorityText given))
