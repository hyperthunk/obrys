// SPDX-License-Identifier: MPL-2.0
/// The patch, its canonical text, its digest and its rules (OB-KDR-008, answers 41, 45 and 57, the OB-3c sketch's sections 3 and 8). The laws are the round trip both ways, the reader's refusal of every text that is not canonical, the order of lines by UTF-8 bytes, a text and digest that depend on the patch alone and not the order or the run that made it, the rules against a model over a set, and the inverse that undoes a patch. The tuple encoding, the order and the digest are recomputed here by code of the test's own, which shares nothing with the store's, and three texts are pinned with digests taken by another tool.
module Obrys.Store.Tests.PatchTests

open System
open System.Security.Cryptography
open System.Text
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store
open Obrys.Store.Canonical
open Obrys.Store.Patch
open Obrys.Store.Log
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Generators
open Obrys.Store.Tests.Datasets

// ---------------------------------------------------------------------------------------------- the test's own reading of the rules

let private utf8 (text: string) : byte array = Encoding.UTF8.GetBytes text

/// The order of two byte strings, a byte at a time, then the shorter first.
let private byteOrder (one: byte array) (two: byte array) : int =
    let rec from (index: int) =
        if index = one.Length || index = two.Length then compare one.Length two.Length
        elif one[index] <> two[index] then compare one[index] two[index]
        else from (index + 1)

    from 0

/// LATTICE's tuple encoding, each component its UTF-8 length in decimal, a colon and its bytes.
let private enc (components: byte array list) : byte array =
    components |> List.collect (fun bytes -> List.ofArray (Encoding.ASCII.GetBytes(string bytes.Length + ":")) @ List.ofArray bytes) |> Array.ofList

let private framed (added: string list) (removed: string list) : string =
    let part (lines: string list) = enc (lines |> List.map utf8)
    Encoding.UTF8.GetString(enc [ part added; part removed ])

/// The components of an encoding, read by the test's own code. It trusts its input, which is always text the store wrote.
let private components (bytes: byte array) : byte array list =
    let rec from (at: int) (found: byte array list) =
        if at = bytes.Length then
            List.rev found
        else
            let colon = Array.IndexOf(bytes, byte ':', at)
            let length = int (Encoding.ASCII.GetString(bytes, at, colon - at))
            from (colon + 1 + length) (bytes[colon + 1 .. colon + length] :: found)

    from 0 []

/// The added and removed lines of a stored text.
let private unframe (stored: string) : string list * string list =
    match components (utf8 stored) with
    | [ added; removed ] -> components added |> List.map Encoding.UTF8.GetString, components removed |> List.map Encoding.UTF8.GetString
    | other -> failtestf "The store wrote %d parts." (List.length other)

let private sha256Hex (bytes: byte array) : string = SHA256.HashData bytes |> Array.map (sprintf "%02x") |> String.concat ""

let private ascending (lines: string list) : bool =
    lines |> List.pairwise |> List.forall (fun (a, b) -> byteOrder (utf8 a) (utf8 b) < 0)

let private patchOf (case: Log.Case) : Patch =
    match create case.Added case.Removed with
    | Ok patch -> patch
    | Error refusal -> failtestf "The generator made a patch the rules refuse: %A" refusal

let private shuffled (seed: int) (items: 'a list) : 'a list =
    let random = Random seed
    items |> List.map (fun item -> random.Next(), item) |> List.sortBy fst |> List.map snd

// ---------------------------------------------------------------------------------------------- mutations of canonical text

let private s = "https://example.org/s"
let private p = "https://example.org/p"
let private g = "https://example.org/g"

/// What the reader must say of a mutated text.
type private Expected =
    | AtLine of part: Part * index: int * line: string * fault: (LineFault -> bool)
    | AnyFraming

/// Lines that are each not canonical in one way, with the fault the reader must name.
let private crafted: (string * (LineFault -> bool)) list =
    let base' = sprintf "<%s> <%s> " s p
    let graph' = sprintf " <%s> ." g

    [ base' + "\"x\" .", (fun fault -> fault = DefaultGraphLine)
      sprintf "_:b0 <%s> \"x\"%s" p graph', (fun fault -> fault = BlankNodeInLine)
      base' + "_:b0" + graph', (fun fault -> fault = BlankNodeInLine)
      base' + "\"x\" _:g .", (fun fault -> fault = BlankNodeInLine)
      base' + "\"a\\tb\"" + graph', (fun fault -> fault = UnusedEscape "\\t")
      base' + "\"\\u0041\"" + graph', (fun fault -> fault = UnusedEscape "\\u")
      base' + "\"\\U0001F600\"" + graph', (fun fault -> fault = UnusedEscape "\\U")
      base' + "\"a\nb\"" + graph', (fun fault -> fault = MissingEscape 10)
      base' + "\"a\rb\"" + graph', (fun fault -> fault = MissingEscape 13)
      base' + "\"a\"b\"" + graph', (fun fault -> fault = MissingEscape 34)
      base' + "\"x\"@en-GB" + graph', (function UpperCaseTag "en-GB" -> true | _ -> false)
      base' + "\"x\"^^<http://www.w3.org/2001/XMLSchema#string>" + graph', (fun fault -> fault = ExplicitXsdString)
      sprintf "<https://EXAMPLE.org/s> <%s> \"x\"%s" p graph', (function TermInLine(IriRefused(_, Rewritten _)) -> true | _ -> false)
      sprintf "<https://example.org/s t> <%s> \"x\"%s" p graph', (function TermInLine(IriRefused(_, ForbiddenCharacter _)) -> true | _ -> false)
      base' + " \"x\"" + graph', (function NotALine _ -> true | _ -> false)
      base' + "\"x\"" + graph' + " ", (function NotALine _ -> true | _ -> false) ]

type private Mutation =
    | Swap
    | Twice
    | Crafted of int
    | DropGraph
    | BlankSubject
    | LeadingZero
    | LongerAdded
    | Trailing
    | ThirdPart
    | NoRemoved

let private mutationGen: Gen<Mutation * bool * int> =
    Gen.zip3
        (Gen.frequency
            [ 2, Gen.constant Swap
              2, Gen.constant Twice
              8, Gen.choose (0, List.length crafted - 1) |> Gen.map Crafted
              1, Gen.constant DropGraph
              1, Gen.constant BlankSubject
              1, Gen.elements [ LeadingZero; LongerAdded; Trailing; ThirdPart; NoRemoved ] ])
        (Gen.elements [ true; false ])
        (Gen.choose (0, Int32.MaxValue))

let private mutationArb: Arbitrary<Log.Case * (Mutation * bool * int)> =
    Arb.fromGenShrink (Gen.zip Log.caseGen mutationGen, fun (case, mutation) -> Log.shrinkCase case |> Seq.map (fun smaller -> smaller, mutation))

let private insertAt (index: int) (item: 'a) (items: 'a list) : 'a list = List.take index items @ [ item ] @ List.skip index items

/// A canonical text mutated, and what the reader must say of it.
let private mutate (patch: Patch) (mutation: Mutation, preferAdded: bool, roll: int) : string * Expected =
    let added, removed = unframe (text patch)

    let part, lines =
        match preferAdded, added, removed with
        | true, _ :: _, _
        | false, _, [] -> Added, added
        | _ -> Removed, removed

    let rebuild (changed: string list) = if part = Added then framed changed removed else framed added changed
    let n = List.length lines

    let twice () =
        let k = roll % n
        rebuild (insertAt (k + 1) lines[k] lines), AtLine(part, k + 2, lines[k], (fun fault -> fault = Duplicate))

    let inPlace (change: string -> string) (ok: LineFault -> bool) =
        let k = roll % n
        let changed = change lines[k]
        rebuild (List.updateAt k changed lines), AtLine(part, k + 1, changed, ok)

    let stored = text patch

    match mutation with
    | Swap when n >= 2 ->
        let k = roll % (n - 1)
        rebuild (lines |> List.updateAt k lines[k + 1] |> List.updateAt (k + 1) lines[k]), AtLine(part, k + 2, lines[k], (fun fault -> fault = OutOfOrder))
    | Swap
    | Twice -> twice ()
    | Crafted index ->
        let line, ok = crafted[index]
        let at = lines |> List.filter (fun found -> byteOrder (utf8 found) (utf8 line) < 0) |> List.length
        rebuild (insertAt at line lines), AtLine(part, at + 1, line, ok)
    | DropGraph -> inPlace (fun line -> line.Substring(0, line.LastIndexOf(" <", StringComparison.Ordinal)) + " .") (fun fault -> fault = DefaultGraphLine)
    | BlankSubject -> inPlace (fun line -> "_:b0" + line.Substring(line.IndexOf('>') + 1)) (fun fault -> fault = BlankNodeInLine)
    | LeadingZero -> "0" + stored, AnyFraming
    | LongerAdded ->
        let colon = stored.IndexOf ':'
        string (int (stored.Substring(0, colon)) + 1) + stored.Substring colon, AnyFraming
    | Trailing -> stored + "0", AnyFraming
    | ThirdPart -> stored + "0:", AnyFraming
    | NoRemoved -> Encoding.UTF8.GetString(enc [ (components (utf8 stored)).Head ]), AnyFraming

let private refusedAsExpected (mutated: string) (expected: Expected) : bool =
    match read mutated, expected with
    | Error(Framing _), AnyFraming -> true
    | Error(LineRefused(at, line, fault)), AtLine(part, index, expectedLine, ok) ->
        let bytes = utf8 mutated
        let lineBytes = utf8 line
        at.Part = part && at.Index = index && line = expectedLine && ok fault && at.Offset + lineBytes.Length <= bytes.Length && byteOrder bytes[at.Offset .. at.Offset + lineBytes.Length - 1] lineBytes = 0
    | _ -> false

// ---------------------------------------------------------------------------------------------- the model of the rules

/// A patch's lists given against a set, and a fault put in them, or none.
type private Fault =
    | Obeys
    | AbsentRemoved
    | PresentAdded
    | InBoth
    | Repeated
    | Empty

let private faulted (case: Log.Case) (fault: Fault) : LogQuad list * LogQuad list =
    match fault with
    | Obeys -> case.Added, case.Removed
    | AbsentRemoved -> case.Added, case.Removed @ [ case.Fresh.Head ]
    | PresentAdded when not (List.isEmpty case.State) -> case.Added @ [ case.State.Head ], case.Removed
    | PresentAdded -> case.Added, case.Removed @ [ case.Fresh.Head ]
    | InBoth ->
        match case.Added, case.Removed with
        | quad :: _, removed -> case.Added, removed @ [ quad ]
        | [], quad :: _ -> [ quad ], case.Removed
        | [], [] -> failtest "A case has a quad in a part."
    | Repeated ->
        match case.Added with
        | quad :: _ -> case.Added @ [ quad ], case.Removed
        | [] -> case.Added, case.Removed @ [ case.Removed.Head ]
    | Empty -> [], []

/// The verdict of the rules on lists given against a set, as the kind of refusal and the quads that break it, or the set after.
let private model (state: Set<LogQuad>) (added: LogQuad list) (removed: LogQuad list) : Result<Set<LogQuad>, string * Set<LogQuad>> =
    let repeated (quads: LogQuad list) = quads |> List.countBy id |> List.filter (fun (_, n) -> n > 1) |> List.map fst |> Set.ofList
    let both = Set.intersect (Set.ofList added) (Set.ofList removed)
    let absent = removed |> List.filter (state.Contains >> not) |> Set.ofList
    let present = added |> List.filter state.Contains |> Set.ofList

    if not (repeated added).IsEmpty then Error("DuplicateInPart", repeated added)
    elif not (repeated removed).IsEmpty then Error("DuplicateInPart", repeated removed)
    elif List.isEmpty added && List.isEmpty removed then Error("EmptyPatch", Set.empty)
    elif not both.IsEmpty then Error("InBothParts", both)
    elif not absent.IsEmpty then Error("RemovedAbsent", absent)
    elif not present.IsEmpty then Error("AddedPresent", present)
    else Ok(Set.union (Set.difference state (Set.ofList removed)) (Set.ofList added))

let private verdict (state: Set<LogQuad>) (added: LogQuad list) (removed: LogQuad list) : Result<Set<LogQuad>, string * string option> =
    create added removed
    |> Result.bind (apply state)
    |> Result.mapError (fun refusal ->
        match refusal with
        | DuplicateInPart(_, line) -> "DuplicateInPart", Some line
        | EmptyPatch -> "EmptyPatch", None
        | InBothParts line -> "InBothParts", Some line
        | RemovedAbsent line -> "RemovedAbsent", Some line
        | AddedPresent line -> "AddedPresent", Some line
        | TermRefused _ -> "TermRefused", None)

let private faultArb: Arbitrary<Log.Case * Fault> =
    Arb.fromGenShrink (
        Gen.zip Log.caseGen (Gen.frequency [ 4, Gen.constant Obeys; 1, Gen.elements [ AbsentRemoved; PresentAdded; InBoth; Repeated; Empty ] ]),
        fun (case, fault) -> Log.shrinkCase case |> Seq.map (fun smaller -> smaller, fault)
    )

// ---------------------------------------------------------------------------------------------- examples

let private accept (subject: string) (object: Term) : LogQuad =
    match acceptQuad { Graph = Some g; Triple = { Subject = Iri subject; Predicate = Iri p; Object = object } } with
    | Ok quad -> quad
    | Error refusal -> failtestf "%A" refusal

let private one = accept s (Literal("a", None, None))

let private caps =
    match Caps.Create(64 * 1024 * 1024 / 4, 1024) with
    | Ok made -> made
    | Error failure -> failtestf "%A" failure

let private orderArb: Arbitrary<string list> = Arb.fromGen (Gen.nonEmptyListOf encodeInput)

[<Tests>]
let tests =
    testList
        "The log's patch"
        [ // Three texts pinned, each written by hand from LATTICE's rules as its persistence contract states them, and each digest taken by another tool. An example, since the laws below check the text against the test's own encoding and not against a text fixed outside both.
          testCase "one added quad, the same quad removed, and a patch of every escape and order case give the texts and digests pinned"
          <| fun () ->
              let check (patch: Patch) (expected: string) (digestHex: string) =
                  Expect.equal (text patch) expected "The text."
                  Expect.equal (digest patch).Hex digestHex "The digest."
                  Expect.equal (read expected) (Ok patch) "The text read back."

              let added = create [ one ] [] |> Result.defaultWith (fun refusal -> failtestf "%A" refusal)
              check added "80:77:<https://example.org/s> <https://example.org/p> \"a\" <https://example.org/g> .0:" "5eaab9dc27e5eeeeb2c424c7239da18ab1a3b9bee3f37aa30cea002fb5744ba9"
              check (inverse added) "0:80:77:<https://example.org/s> <https://example.org/p> \"a\" <https://example.org/g> ." "3a83a5101cac7594e8cb293d0b38bde5315db125e89351297ebb1c9662754bc9"

              let every =
                  create
                      [ accept s (Literal("tab\there \"q\" back\\slash \\u0041 line\nfeed cr\r é😀\uE000", Some "EN-GB", None))
                        accept s (Literal("01", None, Some(xsd + "integer")))
                        accept s (Literal("x", None, Some(xsd + "string")))
                        accept s (Literal("a😀", None, None))
                        accept s (Literal("a\uE000", None, None)) ]
                      [ accept s (Iri "https://example.org/o") ]
                  |> Result.defaultWith (fun refusal -> failtestf "%A" refusal)

              check
                  every
                  "519:122:<https://example.org/s> <https://example.org/p> \"01\"^^<http://www.w3.org/2001/XMLSchema#integer> <https://example.org/g> .80:<https://example.org/s> <https://example.org/p> \"a\uE000\" <https://example.org/g> .81:<https://example.org/s> <https://example.org/p> \"a\U0001F600\" <https://example.org/g> .142:<https://example.org/s> <https://example.org/p> \"tab\u0009here \\\"q\\\" back\\\\slash \\\\u0041 line\\nfeed cr\\r \u00E9\U0001F600\uE000\"@en-gb <https://example.org/g> .77:<https://example.org/s> <https://example.org/p> \"x\" <https://example.org/g> .100:97:<https://example.org/s> <https://example.org/p> <https://example.org/o> <https://example.org/g> ."
                  "487fd8de54386414ff088e375733010b6205c8aa222baff41ef40f9b94ca8c70"

          testTiers "the reader reads back what the writer wrote, and the writer writes back what the reader read" Log.caseArb (fun case ->
              let patch = patchOf case
              let stored = text patch

              match read stored with
              | Ok back -> back = patch && text back = stored && back.Added = (patch.Added) && List.sort back.Removed = List.sort (List.distinct case.Removed)
              | Error _ -> false)

          testTiers "the text is the tuple encoding of the two parts, each its lines sorted by UTF-8 bytes, and the digest is SHA-256 of the text" Log.caseArb (fun case ->
              let patch = patchOf case
              let stored = text patch
              let added, removed = unframe stored
              let expectedLines (quads: LogQuad list) = quads |> List.map Canonical.line |> List.sortWith (fun a b -> byteOrder (utf8 a) (utf8 b))

              ascending added && ascending removed
              && added = expectedLines case.Added
              && removed = expectedLines case.Removed
              && framed added removed = stored
              && (digest patch).Hex = sha256Hex (utf8 stored))

          testPropertyWithConfig propertyConfig "lines are ordered by their UTF-8 bytes where UTF-16 code units order them otherwise" (Prop.forAll orderArb (fun lexicals ->
              let quads = lexicals |> List.distinct |> List.mapi (fun index lexical -> accept s (Literal(lexical + Log.orderLexical[index % Log.orderLexical.Length], None, None))) |> List.distinct

              match create quads [] with
              | Ok patch ->
                  let added, _ = unframe (text patch)
                  ascending added && List.length added = List.length quads
              | Error _ -> false))

          testTiers "the text and digest depend on the patch alone, not the order its quads were given in or the run" Log.caseArb (fun case ->
              let first = patchOf case
              let again = patchOf { case with Added = shuffled 1 case.Added; Removed = shuffled 2 case.Removed }
              let reversed = patchOf { case with Added = List.rev case.Added; Removed = List.rev case.Removed }
              text first = text again && text first = text reversed && digest first = digest again && digest first = digest (patchOf case) && text first = text (patchOf case))

          testTiers "the reader refuses every mutation of canonical text and names the part, the line and its offset" mutationArb (fun (case, mutation) ->
              let mutated, expected = mutate (patchOf case) mutation
              refusedAsExpected mutated expected |> Prop.label (sprintf "%A gave %A" mutation (read mutated)))

          testPropertyWithConfig propertyConfig "a text one character away from canonical text is refused, or is the canonical text of the patch it reads as" (Prop.forAll (Arb.fromGen (Gen.zip3 (Log.caseGen |> Gen.resize 10) (Gen.choose (0, Int32.MaxValue)) (Gen.elements [ '\\'; '"'; '\n'; '\t'; 'A'; 'a'; ' '; '<'; '>'; ':'; '0'; '9'; '@'; '^'; '.'; '_'; '\uE000' ]))) (fun (case, roll, c) ->
              let stored = text (patchOf case)
              let at = roll % stored.Length

              [ stored.Insert(at, string c); stored.Remove(at, 1); stored.Remove(at, 1).Insert(at, string c) ]
              |> List.filter (fun mutated -> mutated <> stored)
              |> List.forall (fun mutated ->
                  match read mutated with
                  | Ok patch -> text patch = mutated
                  | Error _ -> true)))

          testCase "an empty text, an empty patch and a patch with a quad in both parts are refused"
          <| fun () ->
              Expect.isTrue (match read "" with Error(Framing _) -> true | _ -> false) "Empty text."
              Expect.equal (read "0:0:") (Error(RuleBroken EmptyPatch)) "No quad."
              let line = Canonical.line one
              Expect.equal (read (framed [ line ] [ line ])) (Error(RuleBroken(InBothParts line))) "In both parts."
              Expect.equal (create [] []) (Error EmptyPatch) "No quad, made."

          testTiers "the rules agree with a model over a set" faultArb (fun (case, fault) ->
              let state = Set.ofList case.State
              let added, removed = faulted case fault

              match model state added removed, verdict state added removed with
              | Ok expected, Ok found -> expected = found
              | Error(kind, quads), Error(found, line) -> kind = found && (line |> Option.forall (fun line -> quads |> Set.exists (fun quad -> Canonical.line quad = line)))
              | _ -> false
              |> Prop.classify (fault <> Obeys) "a fault")

          testTiers "a patch and then its inverse leave the set as it was" Log.caseArb (fun case ->
              let state = Set.ofList case.State
              let patch = patchOf case

              match apply state patch |> Result.bind (fun after -> apply after (inverse patch)) with
              | Ok back -> back = state && inverse (inverse patch) = patch
              | Error _ -> false)

          testTiers "a sealed patch is gzip of its text with the digest of the text, and reads back as itself" Log.caseArb (fun case ->
              let patch = patchOf case

              match seal caps patch with
              | Ok(compressed, sealedDigest) ->
                  let decompressed = LogCompression.decompress caps compressed
                  decompressed = Ok(text patch) && sealedDigest.Hex = sha256Hex (utf8 (text patch)) && unseal caps compressed sealedDigest = Ok patch
              | Error _ -> false)

          testCase "a sealed patch with another digest, or with its bytes damaged, is refused"
          <| fun () ->
              let patch = create [ one ] [] |> Result.defaultWith (fun refusal -> failtestf "%A" refusal)
              let other = create [] [ one ] |> Result.defaultWith (fun refusal -> failtestf "%A" refusal)
              let compressed, _ = seal caps patch |> Result.defaultWith (fun failure -> failtestf "%A" failure)
              let _, otherDigest = seal caps other |> Result.defaultWith (fun failure -> failtestf "%A" failure)
              Expect.equal (unseal caps compressed otherDigest) (Error(DigestDiffers(otherDigest.Hex, (digest patch).Hex))) "Another digest."

              let damaged = compressed.Bytes.ToArray()
              damaged[damaged.Length / 2] <- damaged[damaged.Length / 2] ^^^ 0xFFuy
              let damagedPatch = CompressedPatch.Create(ReadOnlySpan damaged) |> Result.defaultWith (fun failure -> failtestf "%A" failure)
              Expect.isError (unseal caps damagedPatch (digest patch)) "Damaged bytes." ]
