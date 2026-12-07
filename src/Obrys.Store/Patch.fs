// SPDX-License-Identifier: MPL-2.0
/// A log entry's patch, the quads it adds and the quads it removes, with its canonical text, its digest and its rules (OB-KDR-008, answers 41 and 57).
///
/// Each part is its canonical lines (`Canonical.line`), sorted by their UTF-8 bytes with no duplicate. The stored text is LATTICE's tuple encoding of the two parts, added then removed, `enc([enc(added lines), enc(removed lines)])`, where `enc` writes each component as its UTF-8 length in decimal, a colon and its bytes. So an empty part is still a component, and a quad added and the same quad removed give different text. The digest is SHA-256 of the text's UTF-8 bytes in lower-case hex. The reader accepts that text and nothing else, and names the part, the line and the byte offset of what it refuses.
///
/// The rules: the two parts are disjoint, neither holds a duplicate once canonical, and both are not empty, which a value of `Patch` always obeys. Against a set of quads, each removed quad is present and each added quad absent (`checkAgainst`).
module internal Obrys.Store.Patch

open System
open System.Security.Cryptography
open System.Text
open System.Text.Unicode
open Obrys.Store.Canonical
open Obrys.Store.Log

/// A part of a patch.
type Part =
    | Added
    | Removed

/// A quad and the UTF-8 bytes of its canonical line, made once.
[<NoEquality; NoComparison>]
type Line = { Quad: LogQuad; Bytes: byte array }

/// Why a patch is refused.
type PatchRefusal =
    /// A quad of a part that the acceptance checks refuse.
    | TermRefused of part: Part * refusal: TermRefusal
    /// Both parts are empty.
    | EmptyPatch
    /// A part holds this line twice once canonical.
    | DuplicateInPart of part: Part * line: string
    /// This line is in both parts.
    | InBothParts of line: string
    /// A removed quad that the set does not hold.
    | RemovedAbsent of line: string
    /// An added quad that the set already holds.
    | AddedPresent of line: string

/// Where a refused line sits, its part, its number within the part from 1, and the byte offset of its first byte in the text.
type LinePosition = { Part: Part; Index: int; Offset: int }

/// Why a text is not a canonical patch.
type ReadRefusal =
    /// The tuple encoding is wrong at this byte offset.
    | Framing of offset: int * reason: string
    /// A line is not canonical.
    | LineRefused of at: LinePosition * line: string * fault: LineFault
    /// The lines are canonical and the patch breaks a rule a patch always obeys.
    | RuleBroken of PatchRefusal

/// A patch whose parts are canonical, disjoint and not both empty. Equal patches have equal text.
[<CustomEquality; NoComparison>]
type Patch =
    private
        { AddedLines: Line array
          RemovedLines: Line array }

    /// The added quads, in canonical order.
    member this.Added: LogQuad list = this.AddedLines |> Array.map (fun line -> line.Quad) |> List.ofArray

    /// The removed quads, in canonical order.
    member this.Removed: LogQuad list = this.RemovedLines |> Array.map (fun line -> line.Quad) |> List.ofArray

    override this.Equals(other: obj | null) =
        let same (one: Line array) (two: Line array) =
            one.Length = two.Length && Array.forall2 (fun (a: Line) (b: Line) -> ReadOnlySpan<byte>(a.Bytes).SequenceEqual(ReadOnlySpan<byte> b.Bytes)) one two

        match other with
        | :? Patch as patch -> same this.AddedLines patch.AddedLines && same this.RemovedLines patch.RemovedLines
        | _ -> false

    override this.GetHashCode() =
        let hash = HashCode()

        for line in Array.append this.AddedLines this.RemovedLines do
            hash.AddBytes(ReadOnlySpan<byte> line.Bytes)

        hash.ToHashCode()

    override this.ToString() = sprintf "Patch(%d added, %d removed)" this.AddedLines.Length this.RemovedLines.Length

/// The order of lines, by their UTF-8 bytes, which is the order of their code points and not of their UTF-16 code units.
let private compareBytes (one: byte array) (two: byte array) : int =
    ReadOnlySpan<byte>(one).SequenceCompareTo(ReadOnlySpan<byte> two)

let private lineText (line: Line) : string = Encoding.UTF8.GetString line.Bytes

let private toLine (quad: LogQuad) : Line = { Quad = quad; Bytes = Encoding.UTF8.GetBytes(Canonical.line quad) }

/// A part's lines in canonical order, or the first duplicate.
let private sortPart (part: Part) (quads: LogQuad seq) : Result<Line array, PatchRefusal> =
    let sorted = quads |> Seq.map toLine |> Array.ofSeq |> Array.sortWith (fun a b -> compareBytes a.Bytes b.Bytes)

    match Seq.pairwise sorted |> Seq.tryFind (fun (a, b) -> compareBytes a.Bytes b.Bytes = 0) with
    | Some(_, twice) -> Error(DuplicateInPart(part, lineText twice))
    | None -> Ok sorted

/// The first line two sorted parts share, found by walking both once.
let private firstShared (one: Line array) (two: Line array) : Line option =
    let rec walk (i: int) (j: int) =
        if i >= one.Length || j >= two.Length then
            None
        else
            match compareBytes one[i].Bytes two[j].Bytes with
            | 0 -> Some one[i]
            | order when order < 0 -> walk (i + 1) j
            | _ -> walk i (j + 1)

    walk 0 0

/// A patch from sorted parts, refused when both are empty or they share a line.
let private ofSorted (added: Line array) (removed: Line array) : Result<Patch, PatchRefusal> =
    if added.Length = 0 && removed.Length = 0 then
        Error EmptyPatch
    else
        match firstShared added removed with
        | Some shared -> Error(InBothParts(lineText shared))
        | None -> Ok { AddedLines = added; RemovedLines = removed }

/// A patch of accepted quads, in any order, refused when a part holds a duplicate, the parts share a quad, or both are empty.
let create (added: LogQuad seq) (removed: LogQuad seq) : Result<Patch, PatchRefusal> =
    sortPart Added added
    |> Result.bind (fun added -> sortPart Removed removed |> Result.bind (ofSorted added))

/// A patch of the store's quads, each passed through the acceptance checks first.
let ofQuads (added: Terms.Quad seq) (removed: Terms.Quad seq) : Result<Patch, PatchRefusal> =
    let accept (part: Part) (quads: Terms.Quad seq) =
        quads
        |> Seq.map (fun quad -> acceptQuad quad |> Result.mapError (fun refusal -> TermRefused(part, refusal)))
        |> Seq.fold
            (fun collected next ->
                match collected, next with
                | Ok found, Ok quad -> Ok(quad :: found)
                | Error refusal, _
                | _, Error refusal -> Error refusal)
            (Ok [])

    accept Added added |> Result.bind (fun added -> accept Removed removed |> Result.bind (fun removed -> create added removed))

/// The patch that undoes this one, its parts swapped.
let inverse (patch: Patch) : Patch = { AddedLines = patch.RemovedLines; RemovedLines = patch.AddedLines }

/// The rules against a set of quads, given by its membership: each removed quad is present and each added quad absent. The first quad that breaks one is named, removed quads first, each part in canonical order.
let checkAgainst (contains: LogQuad -> bool) (patch: Patch) : Result<unit, PatchRefusal> =
    match patch.RemovedLines |> Array.tryFind (fun line -> not (contains line.Quad)) with
    | Some absent -> Error(RemovedAbsent(lineText absent))
    | None ->
        match patch.AddedLines |> Array.tryFind (fun line -> contains line.Quad) with
        | Some present -> Error(AddedPresent(lineText present))
        | None -> Ok()

/// The set after the patch, the removed quads taken out and the added ones put in, when the patch obeys the rules against it.
let apply (state: Set<LogQuad>) (patch: Patch) : Result<Set<LogQuad>, PatchRefusal> =
    checkAgainst state.Contains patch
    |> Result.map (fun () ->
        let without = patch.RemovedLines |> Array.fold (fun found line -> Set.remove line.Quad found) state
        patch.AddedLines |> Array.fold (fun found line -> Set.add line.Quad found) without)

// ---------------------------------------------------------------------------------------------- the text

let private digits (value: int) : int = (string value).Length

/// The bytes `enc` gives for one component of this length.
let private framed (length: int) : int = digits length + 1 + length

let private partLength (lines: Line array) : int = lines |> Array.sumBy (fun line -> framed line.Bytes.Length)

/// The stored text's bytes, written into one array sized beforehand. The array and the position are local to this function, which runs over every line of a patch.
let encode (patch: Patch) : byte array =
    let added = partLength patch.AddedLines
    let removed = partLength patch.RemovedLines
    let output = Array.zeroCreate<byte> (framed added + framed removed)

    let prefix (length: int) (at: int) : int =
        let text = string length

        for index in 0 .. text.Length - 1 do
            output[at + index] <- byte text[index]

        output[at + text.Length] <- byte ':'
        at + text.Length + 1

    let part (length: int) (lines: Line array) (at: int) : int =
        lines
        |> Array.fold
            (fun at line ->
                let start = prefix line.Bytes.Length at
                Buffer.BlockCopy(line.Bytes, 0, output, start, line.Bytes.Length)
                start + line.Bytes.Length)
            (prefix length at)

    let afterAdded = part added patch.AddedLines 0
    part removed patch.RemovedLines afterAdded |> ignore
    output

/// The stored text.
let text (patch: Patch) : string = Encoding.UTF8.GetString(encode patch)

/// The digest of a text's UTF-8 bytes, SHA-256 in lower-case hex.
let digestOfBytes (bytes: byte array) : PatchDigest =
    match PatchDigest.create (Convert.ToHexStringLower(SHA256.HashData bytes)) with
    | Ok digest -> digest
    | Error failure -> invalidOp (sprintf "SHA-256 gave a digest the log refuses: %A" failure)

/// The digest of a patch's stored text.
let digest (patch: Patch) : PatchDigest = digestOfBytes (encode patch)

/// One component of the tuple encoding at an offset, within an end, giving where its bytes start, how many there are, and the offset after them. A length is decimal digits with no leading zero, then a colon.
let private field (bytes: byte array) (at: int) (stop: int) : Result<int * int * int, ReadRefusal> =
    let rec digitsFrom (index: int) (value: int64) =
        if index >= stop then
            Error(Framing(index, "a length runs to the end with no colon"))
        else
            match bytes[index] with
            | colon when colon = byte ':' && index > at -> Ok(value, index + 1)
            | colon when colon = byte ':' -> Error(Framing(index, "a length has no digits"))
            | digit when digit >= byte '0' && digit <= byte '9' ->
                if index > at && bytes[at] = byte '0' then Error(Framing(at, "a length has a leading zero"))
                elif value > int64 Int32.MaxValue then Error(Framing(at, "a length is too large"))
                else digitsFrom (index + 1) (value * 10L + int64 (digit - byte '0'))
            | _ -> Error(Framing(index, "a length holds a character other than a digit"))

    digitsFrom at 0L
    |> Result.bind (fun (length, start) ->
        if int64 start + length > int64 stop then Error(Framing(at, sprintf "a component of %d bytes runs past the end of what holds it" length))
        else Ok(start, int length, start + int length))

/// Reads one part's lines between two offsets, each canonical and after the one before it.
let private readPart (bytes: byte array) (part: Part) (start: int) (stop: int) : Result<Line array, ReadRefusal> =
    let rec from (at: int) (index: int) (previous: Line option) (found: Line list) =
        if at = stop then
            Ok(found |> List.rev |> Array.ofList)
        else
            field bytes at stop
            |> Result.bind (fun (first, length, next) ->
                let slice = ReadOnlySpan<byte>(bytes, first, length)
                let position = { Part = part; Index = index; Offset = first }

                if not (Utf8.IsValid slice) then
                    Error(LineRefused(position, Encoding.UTF8.GetString slice, NotUtf8))
                else
                    let text = Encoding.UTF8.GetString slice
                    let lineBytes = slice.ToArray()

                    match readLine text with
                    | Error fault -> Error(LineRefused(position, text, fault))
                    | Ok quad ->
                        let line = { Quad = quad; Bytes = lineBytes }

                        match previous |> Option.map (fun before -> compareBytes before.Bytes lineBytes) with
                        | Some 0 -> Error(LineRefused(position, text, Duplicate))
                        | Some order when order > 0 -> Error(LineRefused(position, text, OutOfOrder))
                        | _ -> from next (index + 1) (Some line) (line :: found))

    from start 1 None []

/// Reads a stored text into its patch. It accepts the text `text` writes for some patch and nothing else.
let read (stored: string) : Result<Patch, ReadRefusal> =
    let parts (bytes: byte array) =
        field bytes 0 bytes.Length
        |> Result.bind (fun (addedStart, addedLength, afterAdded) ->
            if afterAdded = bytes.Length then
                Error(Framing(afterAdded, "the removed part is missing"))
            else
                field bytes afterAdded bytes.Length
                |> Result.bind (fun (removedStart, removedLength, afterRemoved) ->
                    if afterRemoved <> bytes.Length then
                        Error(Framing(afterRemoved, "text follows the removed part"))
                    else
                        readPart bytes Added addedStart (addedStart + addedLength)
                        |> Result.bind (fun added ->
                            readPart bytes Removed removedStart (removedStart + removedLength)
                            |> Result.bind (fun removed -> ofSorted added removed |> Result.mapError RuleBroken))))

    if Utf8Text.wellFormed stored then
        parts (Encoding.UTF8.GetBytes stored)
    else
        Error(Framing(0, "the text holds a lone surrogate, so it has no UTF-8 form"))

// ---------------------------------------------------------------------------------------------- an entry's patch

/// Why a stored patch could not be read back.
type UnsealRefusal =
    /// gzip or a cap refused the bytes.
    | Unreadable of LogFailure
    /// The digest of the text is not the one stored with it.
    | DigestDiffers of stored: string * computed: string
    /// The text is not a canonical patch.
    | NotAPatch of ReadRefusal

/// A patch as an entry stores it, its text compressed and the digest of its text before compression (answer 30).
let seal (caps: Caps) (patch: Patch) : Result<CompressedPatch * PatchDigest, LogFailure> =
    let bytes = encode patch
    LogCompression.compress caps (Encoding.UTF8.GetString bytes) |> Result.map (fun compressed -> compressed, digestOfBytes bytes)

/// A patch read back from an entry, its bytes decompressed within the caps, its digest compared and its text read.
let unseal (caps: Caps) (compressed: CompressedPatch) (stored: PatchDigest) : Result<Patch, UnsealRefusal> =
    LogCompression.decompress caps compressed
    |> Result.mapError Unreadable
    |> Result.bind (fun text ->
        let computed = digestOfBytes (Encoding.UTF8.GetBytes text)

        if computed.Hex <> stored.Hex then Error(DigestDiffers(stored.Hex, computed.Hex))
        else read text |> Result.mapError NotAPatch)

// ---------------------------------------------------------------------------------------------- what a refusal says

let private partName (part: Part) : string =
    match part with
    | Added -> "added"
    | Removed -> "removed"

/// A term's refusal as a caller reads it, naming the term.
let describeTerm (refusal: TermRefusal) : string =
    match refusal with
    | IriRefused(iri, EmptyIri) -> sprintf "the IRI <%s> is empty" iri
    | IriRefused(iri, ForbiddenCharacter(index, code)) -> sprintf "the IRI <%s> holds U+%04X at %d, which canonical lines forbid" iri code index
    | IriRefused(iri, Rewritten(Some heldAs)) -> sprintf "the IRI <%s> would be held by the engine as <%s>" iri heldAs
    | IriRefused(iri, Rewritten None) -> sprintf "the IRI <%s> is not an absolute IRI the engine holds" iri
    | LoneSurrogate lexical -> sprintf "the literal \"%s\" holds a lone surrogate" lexical
    | MalformedLanguageTag tag -> sprintf "the language tag %s is malformed" tag
    | DatatypeAndTagDisagree lexical -> sprintf "the literal \"%s\" has a language tag and a datatype that disagree" lexical
    | BlankNode id -> sprintf "the blank node _:%s, since no blank node enters a dataset with a log" id
    | DefaultGraph -> "a quad in the default graph, since every quad of a dataset with a log is in a named graph"
    | LiteralNotObject lexical -> sprintf "the literal \"%s\" as a subject or a predicate" lexical

/// A patch's refusal as a caller reads it, naming the part and the line or term.
let describe (refusal: PatchRefusal) : string =
    match refusal with
    | TermRefused(part, term) -> sprintf "in the %s part, %s" (partName part) (describeTerm term)
    | EmptyPatch -> "the patch adds nothing and removes nothing"
    | DuplicateInPart(part, line) -> sprintf "the %s part holds %s twice" (partName part) line
    | InBothParts line -> sprintf "both parts hold %s" line
    | RemovedAbsent line -> sprintf "the removed quad %s is not in the dataset" line
    | AddedPresent line -> sprintf "the added quad %s is already in the dataset" line

/// Why a stored patch could not be read back, as a reason for a damaged log.
let describeUnseal (refusal: UnsealRefusal) : string =
    match refusal with
    | Unreadable failure -> sprintf "its patch is unreadable, %A" failure
    | DigestDiffers(stored, computed) -> sprintf "its patch's digest is %s where its text's is %s" stored computed
    | NotAPatch(Framing(offset, reason)) -> sprintf "its patch's framing is wrong at byte %d, %s" offset reason
    | NotAPatch(LineRefused(at, line, fault)) -> sprintf "line %d of its %s part, at byte %d, is refused (%A): %s" at.Index (partName at.Part) at.Offset fault line
    | NotAPatch(RuleBroken rule) -> describe rule
