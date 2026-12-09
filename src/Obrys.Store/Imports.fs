// SPDX-License-Identifier: MPL-2.0
/// Imports and the control graph, apart from the engine (OB-KDR-008, answers 31, 33, 50, 51, 52, 56 and 59, the OB-3c sketch's section 4).
///
/// An import has a unit, stage then publish or batches in place. A deployment's configuration names the default unit, an import may name its own, and the store never changes unit on its own (answer 33). An import by stage then publish states its quad count, and one that does not is refused (answer 56).
///
/// Which graphs are staged, live and retired, and which imports in place are open, are triples of the store's control graph, written by entries' patches alone, so replay rebuilds them with no rule of its own (answer 50). A staged graph is named from its logical name and the sequence of its first batch, and a publish maps the logical name to it and retires the graph it replaces. Readers see logical names and skip every graph that is not live. This module reads the control graph's quads into a state and writes the control quads an entry adds or removes. The engine is reached only by `SparqlEngine`.
module Obrys.Store.Imports

open System
open System.Globalization
open System.Numerics
open System.Security.Cryptography
open System.Text
open Obrys.Store.Canonical

/// The unit of an import (answer 31). Stage then publish shows readers nothing of the import until one small entry makes it live. Batches in place show readers each batch as it is applied, between a marker that opens the import and one that closes it.
type ImportUnit =
    | StageThenPublish
    | BatchesInPlace

/// What a deployment's configuration says of imports: the unit an import takes when it names none, the bytes a quad is estimated to hold in memory, and the share of the memory reported as available that a replacement by stage then publish may take, in percent. Made only by `Create`, which refuses each value out of range.
[<Sealed>]
type ImportSettings private (defaultUnit: ImportUnit, bytesPerQuad: int64, memoryPercent: int) =
    member internal _.DefaultUnit = defaultUnit
    member internal _.BytesPerQuad = bytesPerQuad
    member internal _.MemoryPercent = memoryPercent

    /// Settings at the values given, refused when the bytes a quad are under 1 or over 1 MiB, or the share is outside 1 to 100 percent.
    static member Create(defaultUnit: ImportUnit, bytesPerQuad: int64, memoryPercent: int) : Result<ImportSettings, string> =
        if bytesPerQuad < 1L || bytesPerQuad > 1024L * 1024L then Error(sprintf "the bytes a quad are 1 to 1048576, and %d is not" bytesPerQuad)
        elif memoryPercent < 1 || memoryPercent > 100 then Error(sprintf "the share of memory is 1 to 100 percent, and %d is not" memoryPercent)
        else Ok(ImportSettings(defaultUnit, bytesPerQuad, memoryPercent))

    /// Stage then publish by default (answer 31), 3,072 bytes a quad, and 60 percent of the memory available, the lock-cost spike's share. After a replay the store held 2,454 bytes a quad on data like five-million-triples' and 2,766 on data of distinct terms (OB-3c6), and an adoption of 100,000 to a million quads held 2,416 to 2,456 on the first and 2,799 to 2,823 on the second. 3,072 is 9 percent over the highest, for data whose literals run somewhat longer than the spikes'. Data with much longer literals holds more, about two bytes a character, and its deployment configures its own figure. Each value is a proposal for the maintainer.
    static member Default: ImportSettings = ImportSettings(StageThenPublish, 3072L, 60)

    override _.ToString() = sprintf "ImportSettings(%A, %d bytes a quad, %d%%)" defaultUnit bytesPerQuad memoryPercent

/// What an import says of itself: the logical graph it writes, the count of quads it will write where it knows it, and its unit where it names one.
type ImportRequest = { Graph: string; QuadCount: int64 option; Unit: ImportUnit option }

/// Why an import's operation was refused. Nothing changed.
type ImportRefusal =
    /// The import's unit, named or the configured default, is this one, which the operation does not take. The store never changes unit on its own (answer 33).
    | UnitDiffers of unit: ImportUnit
    /// A replacement by stage then publish would hold the old graph and the new together in more memory than the share allowed, in bytes, so it is refused and the unit that fits is named (answer 31).
    | DoesNotFit of needed: int64 * allowed: int64 * fits: ImportUnit
    /// An import by stage then publish that does not state its quad count (answer 56).
    | CountNotStated
    /// A batch that would take the quads staged over the count the import stated at its first batch, which the memory estimate read. The import stays open with what it staged before.
    | MoreThanStated of stated: int64 * staged: int64
    /// An adoption into a graph that readers see quads of, since adoption makes a whole new graph live.
    | GraphShowsQuads of graph: string
    /// Another import is open on the graph.
    | ImportOpen of graph: string
    /// The import is not open, since it was published, closed or rolled back, or never begun on this dataset.
    | NotOpen of graph: string
    /// No graph retired from this logical name holds anything left to remove.
    | NothingRetired of graph: string
    /// The staged graph about to be made live differs from what its batches recorded, in count or in digest (answer 59).
    | StagedDiffers of reason: string
    /// A value the import gave is malformed, for this reason.
    | RequestRefused of reason: string

/// What an open import is, as the control graph holds it.
type internal Held =
    /// By stage then publish, its logical graph and the staged graph its batches write.
    | Staged of logical: LogIri * staged: LogIri
    /// In place, its logical graph and the sequence of its opening marker.
    | InPlace of logical: LogIri * since: int64

/// An open import, given by the operation that begins it and by `openImports`. It holds no state of its own, and each operation checks it against the control graph, so one given before a reopen is good after it.
[<Sealed>]
type Import internal (held: Held) =
    member internal _.Held = held

    /// The logical graph the import writes.
    member _.Graph =
        match held with
        | Staged(logical, _)
        | InPlace(logical, _) -> logical.Text

    member _.Unit =
        match held with
        | Staged _ -> StageThenPublish
        | InPlace _ -> BatchesInPlace

    override this.ToString() = sprintf "Import(%A, %s)" this.Unit this.Graph

/// Which import a batch of stage then publish belongs to.
type ImportBatch =
    /// A new import, begun by this batch, with the deployment's settings, the import's request, and the memory the host reports as available in bytes, which the estimate before a replacement reads (answer 31).
    | Begin of settings: ImportSettings * request: ImportRequest * available: int64
    /// An import begun earlier.
    | Next of Import

// ---------------------------------------------------------------------------------------------- the control graph's state

/// The control graph read into maps, each keyed by a graph's IRI as written.
type internal ControlState =
    { /// The logical names a publish mapped, each to the graph it is read from.
      LiveAs: Map<string, string>
      /// The reverse of `LiveAs`, each mapped graph to its logical name.
      ReadAs: Map<string, string>
      /// Each staged graph's logical name.
      StagedFor: Map<string, string>
      /// Each staged graph's count of quads, as its batches recorded it.
      Counts: Map<string, int64>
      /// Each staged graph's digest of quads, as its batches recorded it.
      Digests: Map<string, string>
      /// Each staged graph's count of quads stated at its first batch. A graph staged before the count was recorded has none, and its batches are not compared.
      Stated: Map<string, int64>
      /// Each retired graph's logical name.
      RetiredFrom: Map<string, string>
      /// Each logical graph with an import in place open, and the sequence of its opening marker.
      InPlace: Map<string, int64> }

let internal emptyControl: ControlState =
    { LiveAs = Map.empty
      ReadAs = Map.empty
      StagedFor = Map.empty
      Counts = Map.empty
      Digests = Map.empty
      Stated = Map.empty
      RetiredFrom = Map.empty
      InPlace = Map.empty }

let private xsdInteger = "http://www.w3.org/2001/XMLSchema#integer"

/// Whether an IRI is in the store's own namespace, the control graph's and every staged graph's, which no caller writes or names as a logical graph.
let internal ownIri (iri: string) : bool = iri.StartsWith(Obrys.Domain.Namespaces.Store, StringComparison.Ordinal)

/// An IRI the store coins, which the acceptance checks always take. A refusal is a fault of the coined values.
let internal coined (text: string) : LogIri =
    match acceptIri text with
    | Ok iri -> iri
    | Error refusal -> invalidOp (sprintf "A coined IRI is refused: %A" refusal)

let internal controlGraph: LogIri = coined Obrys.Domain.Namespaces.ControlGraph

let private integer (value: int64) : LogObject =
    match acceptLiteral (value.ToString(CultureInfo.InvariantCulture)) None (Some xsdInteger) with
    | Ok literal -> ObjectLiteral literal
    | Error refusal -> invalidOp (sprintf "An integer literal is refused: %A" refusal)

let private plain (text: string) : LogObject =
    match acceptLiteral text None None with
    | Ok literal -> ObjectLiteral literal
    | Error refusal -> invalidOp (sprintf "A plain literal is refused: %A" refusal)

let private control (subject: LogIri) (predicate: string) (object: LogObject) : LogQuad =
    { Subject = subject; Predicate = coined predicate; Object = object; Graph = controlGraph }

let internal stagedForQuad (staged: LogIri) (logical: LogIri) : LogQuad = control staged Obrys.Domain.Namespaces.StagedFor (ObjectIri logical)

let internal countQuad (staged: LogIri) (count: int64) : LogQuad = control staged Obrys.Domain.Namespaces.StagedCount (integer count)

let internal digestQuad (staged: LogIri) (digest: string) : LogQuad = control staged Obrys.Domain.Namespaces.StagedDigest (plain digest)

let internal statedQuad (staged: LogIri) (count: int64) : LogQuad = control staged Obrys.Domain.Namespaces.StatedCount (integer count)

let internal liveAsQuad (logical: LogIri) (physical: LogIri) : LogQuad = control logical Obrys.Domain.Namespaces.LiveAs (ObjectIri physical)

let internal retiredQuad (retired: LogIri) (logical: LogIri) : LogQuad = control retired Obrys.Domain.Namespaces.RetiredFrom (ObjectIri logical)

let internal inPlaceQuad (logical: LogIri) (since: int64) : LogQuad = control logical Obrys.Domain.Namespaces.InPlaceSince (integer since)

/// Reads the control graph's quads into its state, refused at the first quad the store does not write.
let internal controlOf (quads: LogQuad seq) : Result<ControlState, string> =
    let iriObject (quad: LogQuad) =
        match quad.Object with
        | ObjectIri iri -> Ok iri.Text
        | ObjectLiteral _ -> Error(sprintf "the control quad %s has a literal where an IRI belongs" (line quad))

    let literalObject (quad: LogQuad) =
        match quad.Object with
        | ObjectLiteral _ ->
            match (toQuad quad).Triple.Object with
            | Terms.Literal(lexical, _, _) -> Ok lexical
            | _ -> Error(sprintf "the control quad %s is not read back as written" (line quad))
        | ObjectIri _ -> Error(sprintf "the control quad %s has an IRI where a literal belongs" (line quad))

    let number (quad: LogQuad) =
        literalObject quad
        |> Result.bind (fun lexical ->
            match Int64.TryParse(lexical, NumberStyles.None, CultureInfo.InvariantCulture) with
            | true, value -> Ok value
            | _ -> Error(sprintf "the control quad %s does not hold a count" (line quad)))

    let once (key: string) (map: Map<string, 'v>) (value: 'v) (quad: LogQuad) =
        if map.ContainsKey key then Error(sprintf "the control graph says twice what %s is, at %s" key (line quad)) else Ok(Map.add key value map)

    quads
    |> Seq.fold
        (fun (state: Result<ControlState, string>) quad ->
            state
            |> Result.bind (fun state ->
                let subject = quad.Subject.Text

                if quad.Graph <> controlGraph then
                    Error(sprintf "the quad %s is not in the control graph" (line quad))
                else
                    match quad.Predicate.Text with
                    | p when p = Obrys.Domain.Namespaces.LiveAs ->
                        iriObject quad
                        |> Result.bind (fun physical ->
                            once subject state.LiveAs physical quad
                            |> Result.bind (fun live ->
                                once physical state.ReadAs subject quad |> Result.map (fun readAs -> { state with LiveAs = live; ReadAs = readAs })))
                    | p when p = Obrys.Domain.Namespaces.StagedFor ->
                        iriObject quad |> Result.bind (fun logical -> once subject state.StagedFor logical quad |> Result.map (fun m -> { state with StagedFor = m }))
                    | p when p = Obrys.Domain.Namespaces.StagedCount ->
                        number quad |> Result.bind (fun count -> once subject state.Counts count quad |> Result.map (fun m -> { state with Counts = m }))
                    | p when p = Obrys.Domain.Namespaces.StagedDigest ->
                        literalObject quad |> Result.bind (fun digest -> once subject state.Digests digest quad |> Result.map (fun m -> { state with Digests = m }))
                    | p when p = Obrys.Domain.Namespaces.StatedCount ->
                        number quad |> Result.bind (fun count -> once subject state.Stated count quad |> Result.map (fun m -> { state with Stated = m }))
                    | p when p = Obrys.Domain.Namespaces.RetiredFrom ->
                        iriObject quad |> Result.bind (fun logical -> once subject state.RetiredFrom logical quad |> Result.map (fun m -> { state with RetiredFrom = m }))
                    | p when p = Obrys.Domain.Namespaces.InPlaceSince ->
                        number quad |> Result.bind (fun since -> once subject state.InPlace since quad |> Result.map (fun m -> { state with InPlace = m }))
                    | _ -> Error(sprintf "the control quad %s has a predicate the store does not write" (line quad))))
        (Ok emptyControl)

/// The graph a logical name is read from, its mapped graph or else the graph of that name.
let internal physicalOf (state: ControlState) (logical: string) : string = state.LiveAs |> Map.tryFind logical |> Option.defaultValue logical

/// The logical name readers read a graph by, or none where they skip it: the control graph, a staged or retired graph, a logical graph read from another, and any other graph of the store's own namespace.
let internal readAs (state: ControlState) (physical: string) : string option =
    match Map.tryFind physical state.ReadAs with
    | Some logical -> Some logical
    | None ->
        if ownIri physical || state.StagedFor.ContainsKey physical || state.RetiredFrom.ContainsKey physical || state.LiveAs.ContainsKey physical then
            None
        else
            Some physical

/// Whether an import, of either unit, is open on a logical graph.
let internal importOpenOn (state: ControlState) (logical: string) : bool =
    state.InPlace.ContainsKey logical || state.StagedFor |> Map.exists (fun _ named -> named = logical)

/// Every open import, staged ones first, each in the order of its graph's IRI.
let internal openOf (state: ControlState) : Import list =
    let staged =
        state.StagedFor |> Map.toList |> List.map (fun (staged, logical) -> Import(Staged(coined logical, coined staged)))

    let inPlace = state.InPlace |> Map.toList |> List.map (fun (logical, since) -> Import(InPlace(coined logical, since)))
    staged @ inPlace

// ---------------------------------------------------------------------------------------------- staged names, the digest and the estimate

let private sha256Hex (text: string) : string = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes text))

/// A staged graph's name, from the logical name and the sequence of the import's first batch: the store's prefix, the sequence, a hyphen and the first 16 hex digits of the SHA-256 of the logical name.
let internal stagedName (logical: LogIri) (sequence: int64) : LogIri =
    coined (Obrys.Domain.Namespaces.StagedGraph + sequence.ToString(CultureInfo.InvariantCulture) + "-" + (sha256Hex logical.Text).Substring(0, 16))

/// The digest of no quads.
let internal emptyDigest: string = String('0', 64)

/// A sum modulo 2^256 as four 64-bit words, `High` the most significant. The digest's text is these words in big-endian order, so it is the 64 hex digits the sum as one number gave before (answer 59).
[<Struct>]
type private Sum256 = { High: uint64; Upper: uint64; Lower: uint64; Low: uint64 }

/// The sum a digest's text holds. It takes the forms the sum as one number read, up to 64 hex digits in either case, read as a big-endian number, and the empty text as zero. Any other text is a fault, since the store writes only 64 lower-case digits and the control graph is written by entries' patches alone.
let private sumOfHex (digest: string) : Sum256 =
    if digest.Length > 64 then
        raise (FormatException(sprintf "a digest has at most 64 hex digits, and this one has %d" digest.Length))

    let bytes = Convert.FromHexString(digest.PadLeft(64, '0'))
    let word (index: int) = Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(ReadOnlySpan<byte>(bytes, index * 8, 8))

    { High = word 0; Upper = word 1; Lower = word 2; Low = word 3 }

/// A sum's text, 64 lower-case hex digits.
let private hexOfSum (sum: Sum256) : string =
    let bytes = Array.zeroCreate<byte> 32
    Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(Span<byte>(bytes, 0, 8), sum.High)
    Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(Span<byte>(bytes, 8, 8), sum.Upper)
    Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(Span<byte>(bytes, 16, 8), sum.Lower)
    Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(Span<byte>(bytes, 24, 8), sum.Low)
    Convert.ToHexStringLower bytes

/// A sum with a 32-byte big-endian value added, modulo 2^256. Each word adds with the carry of the word below it, and the carry out of the highest word is dropped, which is the modulus.
let private addHash (sum: Sum256) (hash: byte array) : Sum256 =
    let word (index: int) = Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(ReadOnlySpan<byte>(hash, index * 8, 8))

    // A word's sum with the carry in, and the carry out. At most one of the two additions wraps, since x + y wraps only to at most 2^64 - 2.
    let inline add (x: uint64) (y: uint64) (carry: uint64) =
        let partial = x + y
        let total = partial + carry
        struct (total, (if partial < x || total < partial then 1UL else 0UL))

    let struct (low, c0) = add sum.Low (word 3) 0UL
    let struct (lower, c1) = add sum.Lower (word 2) c0
    let struct (upper, c2) = add sum.Upper (word 1) c1
    let struct (high, _) = add sum.High (word 0) c2
    { High = high; Upper = upper; Lower = lower; Low = low }

/// The sum of a digest's text and 32-byte values, as a digest's text. `addToDigest` adds the hashes of quads through it, and the tests hold it to the sum as one number, which it replaced.
let internal addHashes (digest: string) (hashes: byte array seq) : string =
    hashes |> Seq.fold addHash (sumOfHex digest) |> hexOfSum

/// The order-independent digest of a digest and more quads: the sum, modulo 2^256, of the SHA-256 of each quad's canonical line, in 64 lower-case hex digits (answer 59). A sum and not an exclusive or, so a quad counted twice is not cancelled. The sum is made in four 64-bit words.
let internal addToDigest (digest: string) (quads: LogQuad seq) : string =
    quads |> Seq.map (fun quad -> SHA256.HashData(Encoding.UTF8.GetBytes(line quad))) |> addHashes digest

/// The unit an import takes, its own or the configured default.
let internal unitOf (settings: ImportSettings) (request: ImportRequest) : ImportUnit = request.Unit |> Option.defaultValue settings.DefaultUnit

/// The estimate before a replacement by stage then publish: the old graph and the new held together, at the configured bytes a quad, against the configured share of the memory available. Where it does not fit, the refusal names batches in place as the unit that fits (answer 31).
let internal estimate (settings: ImportSettings) (oldCount: int64) (newCount: int64) (available: int64) : Result<unit, ImportRefusal> =
    let needed = (BigInteger oldCount + BigInteger newCount) * BigInteger settings.BytesPerQuad
    let allowed = BigInteger available * BigInteger settings.MemoryPercent / BigInteger 100
    let clamp (value: BigInteger) = if value > BigInteger Int64.MaxValue then Int64.MaxValue else int64 value

    if needed <= allowed then Ok() else Error(DoesNotFit(clamp needed, clamp allowed, BatchesInPlace))

/// Whether a batch of this many quads may follow the quads already staged, against the count stated at the import's first batch, where one was recorded (answer 56). Refused where the staged count would exceed the stated one, so the memory estimate, which read the stated count, cannot be passed by a low count and then exceeded.
let internal withinStated (stated: int64 option) (staged: int64) (batch: int64) : Result<unit, ImportRefusal> =
    match stated with
    | Some limit when staged + batch > limit -> Error(MoreThanStated(limit, staged + batch))
    | _ -> Ok()

/// A request checked on receipt: its graph an IRI the store accepts and not of the store's own namespace, its count not negative.
let internal acceptRequest (request: ImportRequest) : Result<LogIri, ImportRefusal> =
    match acceptIri request.Graph with
    | Error refusal -> Error(RequestRefused(sprintf "the graph is refused, %A" refusal))
    | Ok _ when ownIri request.Graph -> Error(RequestRefused(sprintf "the graph <%s> is the store's own" request.Graph))
    | Ok graph ->
        match request.QuadCount with
        | Some count when count < 0L -> Error(RequestRefused(sprintf "the count %d is negative" count))
        | _ -> Ok graph
