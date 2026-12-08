// SPDX-License-Identifier: MPL-2.0
/// The terms a log's patch may hold, the checks that accept them, and the canonical line of a quad (OB-KDR-008, answers 40, 41, 43, 44 and 45). The line rules are LATTICE's canonical N-Triples, written from its persistence contract and sharing no code with the engine's writers, with the graph's IRI added before the full stop.
///
/// A line is `<s> <p> o <g> .`, one quad in a named graph, with one space between terms. A literal escapes backslash, quote, line feed and carriage return as `\\`, `\"`, `\n` and `\r` and writes every other character as itself. `xsd:string` is written plain, a typed literal keeps its lexical form, and a language tag is lower case. No blank node and no default graph enter (answers 43 and 44). An IRI is written as held, and an IRI the engine would rewrite, or that holds a character canonical lines forbid, is refused by `acceptIri` (answer 40). Every value of the types below has passed these checks, so the serialiser never meets a term it cannot write.
module internal Obrys.Store.Canonical

open System
open System.Text
open Obrys.Store.Terms

let xsdString = "http://www.w3.org/2001/XMLSchema#string"

let rdfLangString = "http://www.w3.org/1999/02/22-rdf-syntax-ns#langString"

/// Why an IRI is refused.
type IriRefusal =
    /// It has no characters.
    | EmptyIri
    /// It holds a character canonical lines forbid, one of `< > " { } | \ ^` and a grave accent, a space, a control character or delete, at this index.
    | ForbiddenCharacter of index: int * code: int
    /// The engine would hold it in another form, given where there is one, or not as an absolute IRI at all (answer 40).
    | Rewritten of heldAs: string option

/// Why a term or a quad is refused.
type TermRefusal =
    | IriRefused of iri: string * reason: IriRefusal
    /// A literal holding a lone surrogate, which has no UTF-8 form.
    | LoneSurrogate of lexical: string
    /// A language tag that is not letters, then groups of letters and digits after hyphens.
    | MalformedLanguageTag of tag: string
    /// A literal with a language tag and a datatype other than `rdf:langString`, or `rdf:langString` with no tag.
    | DatatypeAndTagDisagree of lexical: string
    /// A blank node (answer 43).
    | BlankNode of id: string
    /// A quad in the default graph (answer 44).
    | DefaultGraph
    /// A literal as a subject or a predicate.
    | LiteralNotObject of lexical: string

/// An IRI the store accepts. It is non-empty, holds no character canonical lines forbid, and is held by the engine as written.
[<Struct>]
type LogIri =
    private
    | LogIri of string

    member this.Text =
        let (LogIri text) = this
        text

/// A literal the store accepts, as it is written. The lexical form is well formed, a tag is in lower case and of the form a line can hold, and a datatype is never `xsd:string` or `rdf:langString`.
type LogLiteral =
    private
    | Plain of string
    | Tagged of lexical: string * language: string
    | Typed of lexical: string * datatype: LogIri

type LogObject =
    | ObjectIri of LogIri
    | ObjectLiteral of LogLiteral

/// A quad the store accepts, always in a named graph.
type LogQuad = { Subject: LogIri; Predicate: LogIri; Object: LogObject; Graph: LogIri }

/// The characters canonical lines forbid in an IRI. LATTICE names a control character, and delete is one, so it is refused with the rest.
let private forbidden (c: char) : bool =
    c <= ' ' || c = '\u007F' || c = '<' || c = '>' || c = '"' || c = '{' || c = '}' || c = '|' || c = '\\' || c = '^' || c = '`'

/// Whether the engine holds an IRI as it is written. The engine's parsers make an IRI into the platform URI type's absolute form before any code of ours sees it, and a node's equality uses that form, so an IRI is held as written exactly when that form is the IRI itself (answer 40, the iri-as-written spike).
let heldAsWritten (iri: string) : bool =
    match Uri.TryCreate(iri, UriKind.Absolute) with
    | true, NonNull made -> String.Equals(made.AbsoluteUri, iri, StringComparison.Ordinal)
    | _ -> false

/// Accepts an IRI as held, or refuses it with the reason.
let acceptIri (iri: string) : Result<LogIri, TermRefusal> =
    if String.IsNullOrEmpty iri then
        Error(IriRefused(iri, EmptyIri))
    else
        match Seq.tryFindIndex forbidden iri with
        | Some index -> Error(IriRefused(iri, ForbiddenCharacter(index, int iri[index])))
        | None ->
            if heldAsWritten iri then
                Ok(LogIri iri)
            else
                let heldAs =
                    match Uri.TryCreate(iri, UriKind.Absolute) with
                    | true, NonNull made -> Some made.AbsoluteUri
                    | _ -> None

                Error(IriRefused(iri, Rewritten heldAs))

let private isAsciiLetter (c: char) = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')

let private isAsciiDigit (c: char) = c >= '0' && c <= '9'

/// A language tag as N-Quads' grammar has it, letters, then groups of letters and digits each after a hyphen.
let private wellFormedTag (tag: string) : bool =
    match tag.Split '-' |> List.ofArray with
    | [] -> false
    | first :: rest ->
        first.Length > 0
        && String.forall isAsciiLetter first
        && rest |> List.forall (fun group -> group.Length > 0 && String.forall (fun c -> isAsciiLetter c || isAsciiDigit c) group)

/// Accepts a literal through the acceptance of IRIs given, writing `xsd:string` plain and a tag in lower case, or refuses it with the reason.
let private acceptLiteralWith (accept: string -> Result<LogIri, TermRefusal>) (lexical: string) (language: string option) (datatype: string option) : Result<LogLiteral, TermRefusal> =
    if not (Obrys.Store.Log.Utf8Text.wellFormed lexical) then
        Error(LoneSurrogate lexical)
    else
        match language, datatype with
        | Some tag, (None | Some _) when not (wellFormedTag tag) -> Error(MalformedLanguageTag tag)
        | Some tag, None -> Ok(Tagged(lexical, tag.ToLowerInvariant()))
        | Some tag, Some found when found = rdfLangString -> Ok(Tagged(lexical, tag.ToLowerInvariant()))
        | Some _, Some _ -> Error(DatatypeAndTagDisagree lexical)
        | None, Some found when found = rdfLangString -> Error(DatatypeAndTagDisagree lexical)
        | None, Some found when found = xsdString -> Ok(Plain lexical)
        | None, Some found -> accept found |> Result.map (fun iri -> Typed(lexical, iri))
        | None, None -> Ok(Plain lexical)

/// Accepts a literal, writing `xsd:string` plain and a tag in lower case, or refuses it with the reason.
let acceptLiteral (lexical: string) (language: string option) (datatype: string option) : Result<LogLiteral, TermRefusal> =
    acceptLiteralWith acceptIri lexical language datatype

let private acceptObjectWith (accept: string -> Result<LogIri, TermRefusal>) (term: Term) : Result<LogObject, TermRefusal> =
    match term with
    | Iri iri -> accept iri |> Result.map ObjectIri
    | Literal(lexical, language, datatype) -> acceptLiteralWith accept lexical language datatype |> Result.map ObjectLiteral
    | Blank id -> Error(BlankNode id)

/// Accepts a term as an object.
let acceptObject (term: Term) : Result<LogObject, TermRefusal> = acceptObjectWith acceptIri term

/// Accepts a term as a subject or a predicate, which is an IRI.
let private acceptNode (accept: string -> Result<LogIri, TermRefusal>) (term: Term) : Result<LogIri, TermRefusal> =
    match term with
    | Iri iri -> accept iri
    | Literal(lexical, _, _) -> Error(LiteralNotObject lexical)
    | Blank id -> Error(BlankNode id)

/// Accepts a quad of the store through the acceptance of IRIs given, which must give what `acceptIri` gives for every IRI, or refuses it with the first reason found, in the order graph, subject, predicate, object.
let acceptQuadWith (accept: string -> Result<LogIri, TermRefusal>) (quad: Quad) : Result<LogQuad, TermRefusal> =
    match quad.Graph with
    | None -> Error DefaultGraph
    | Some graph ->
        accept graph
        |> Result.bind (fun graph ->
            acceptNode accept quad.Triple.Subject
            |> Result.bind (fun subject ->
                acceptNode accept quad.Triple.Predicate
                |> Result.bind (fun predicate ->
                    acceptObjectWith accept quad.Triple.Object
                    |> Result.map (fun object -> { Subject = subject; Predicate = predicate; Object = object; Graph = graph }))))

/// Accepts a quad of the store, or refuses it with the first reason found, in the order graph, subject, predicate, object.
let acceptQuad (quad: Quad) : Result<LogQuad, TermRefusal> = acceptQuadWith acceptIri quad

/// The most IRIs an `OnceAcceptance` remembers in the publish's check. An entry holds a reference to the IRI's text, which the graph being checked holds already, and takes 28 bytes of the table, which may be twice the entries it holds while it grows, so the limit costs at most about 60 MiB. A graph needs at least a third as many quads as it has distinct IRIs, so a graph that reaches the limit holds about 350,000 quads or more, 800 MiB or more at the store's 2,454 bytes a quad.
let onceLimit: int = 1 <<< 20

/// An acceptance of IRIs for one check, which runs `acceptIri` once for each distinct IRI it accepts and gives the accepted IRI again for each later occurrence, keyed on the IRI's whole text by ordinal equality. `acceptIri` reads no state and depends on its argument alone, so the answer for a later occurrence is the one `acceptIri` would give. A refused IRI is never remembered and is checked again at each occurrence. At most `limit` IRIs are remembered, and an IRI beyond them is checked at each occurrence. The table lives as long as the value, so a caller makes one for each check and drops it after. Not safe for two threads at once.
[<Sealed>]
type OnceAcceptance(limit: int) =
    // A table mutated in place, local to this value, since it is the hot path of the publish's check (2.5 s to 0.5 s at a million quads in OB-3c6's measure).
    let accepted = Collections.Generic.Dictionary<string, LogIri>(StringComparer.Ordinal)

    /// What `acceptIri` gives for the IRI.
    member _.Accept(iri: string) : Result<LogIri, TermRefusal> =
        if String.IsNullOrEmpty iri then
            acceptIri iri
        else
            match accepted.TryGetValue iri with
            | true, found -> Ok found
            | _ ->
                let result = acceptIri iri

                match result with
                | Ok found when accepted.Count < limit -> accepted[iri] <- found
                | _ -> ()

                result

    /// How many IRIs it remembers.
    member _.Held: int = accepted.Count

/// A quad of the log as a quad of the store, as the store gives a term back.
let toQuad (quad: LogQuad) : Quad =
    let object =
        match quad.Object with
        | ObjectIri iri -> Iri iri.Text
        | ObjectLiteral(Plain lexical) -> Literal(lexical, None, None)
        | ObjectLiteral(Tagged(lexical, language)) -> Literal(lexical, Some language, None)
        | ObjectLiteral(Typed(lexical, datatype)) -> Literal(lexical, None, Some datatype.Text)

    { Graph = Some quad.Graph.Text
      Triple = { Subject = Iri quad.Subject.Text; Predicate = Iri quad.Predicate.Text; Object = object } }

// ---------------------------------------------------------------------------------------------- writing

// A builder of the framework's, local to each function that writes a line, since a line is written for every quad of a patch.

let private appendIri (builder: StringBuilder) (iri: LogIri) : unit =
    builder.Append('<').Append(iri.Text).Append('>') |> ignore

let private appendLexical (builder: StringBuilder) (lexical: string) : unit =
    builder.Append '"' |> ignore

    for c in lexical do
        match c with
        | '\\' -> builder.Append "\\\\" |> ignore
        | '"' -> builder.Append "\\\"" |> ignore
        | '\n' -> builder.Append "\\n" |> ignore
        | '\r' -> builder.Append "\\r" |> ignore
        | other -> builder.Append other |> ignore

    builder.Append '"' |> ignore

/// The canonical line of a quad, with no line break.
let line (quad: LogQuad) : string =
    let builder = StringBuilder()
    appendIri builder quad.Subject
    builder.Append ' ' |> ignore
    appendIri builder quad.Predicate
    builder.Append ' ' |> ignore

    match quad.Object with
    | ObjectIri iri -> appendIri builder iri
    | ObjectLiteral(Plain lexical) -> appendLexical builder lexical
    | ObjectLiteral(Tagged(lexical, language)) ->
        appendLexical builder lexical
        builder.Append('@').Append(language) |> ignore
    | ObjectLiteral(Typed(lexical, datatype)) ->
        appendLexical builder lexical
        builder.Append "^^" |> ignore
        appendIri builder datatype

    builder.Append ' ' |> ignore
    appendIri builder quad.Graph
    builder.Append " ." |> ignore
    builder.ToString()

// ---------------------------------------------------------------------------------------------- reading

/// Why a line is not canonical. The reader of a patch adds where the line is.
type LineFault =
    /// A quad with no graph, `<s> <p> o .` (answer 44).
    | DefaultGraphLine
    /// A blank node in any position (answer 43).
    | BlankNodeInLine
    /// An escape the rule does not use, such as `\t` or `A`.
    | UnusedEscape of escape: string
    /// A character the rule escapes, written as itself.
    | MissingEscape of code: int
    /// A language tag with a capital letter.
    | UpperCaseTag of tag: string
    /// `^^<xsd:string>`, which is written plain.
    | ExplicitXsdString
    /// A term the acceptance checks refuse.
    | TermInLine of TermRefusal
    /// Text that is not a line of the form at all, at this index of the line.
    | NotALine of index: int * reason: string
    /// A line that reads as a quad and is not that quad's canonical line.
    | NotCanonical of expected: string
    /// A line that is not after the one before it in the order of UTF-8 bytes.
    | OutOfOrder
    /// A line equal to the one before it.
    | Duplicate
    /// A line whose bytes are not UTF-8 on their own, since a length cut a character.
    | NotUtf8

/// Reads one IRI in angle brackets at an index, giving the IRI accepted and the index after it.
let private readIri (text: string) (at: int) : Result<LogIri * int, LineFault> =
    if at >= text.Length then
        Error(NotALine(at, "an IRI is expected and the line ends"))
    elif text[at] <> '<' then
        Error(NotALine(at, "an IRI in angle brackets is expected"))
    else
        match text.IndexOf('>', at + 1) with
        | -1 -> Error(NotALine(at, "an IRI has no closing bracket"))
        | close ->
            match acceptIri (text.Substring(at + 1, close - at - 1)) with
            | Ok iri -> Ok(iri, close + 1)
            | Error refusal -> Error(TermInLine refusal)

let private expect (text: string) (at: int) (expected: string) (reason: string) : Result<int, LineFault> =
    if at + expected.Length <= text.Length && String.CompareOrdinal(text, at, expected, 0, expected.Length) = 0 then
        Ok(at + expected.Length)
    else
        Error(NotALine(at, reason))

/// Reads the lexical form of a literal from the index after its opening quote, giving it unescaped and the index after its closing quote.
let private readLexical (text: string) (start: int) : Result<string * int, LineFault> =
    // A builder of the framework's, local to this function.
    let builder = StringBuilder()

    let rec from (at: int) =
        if at >= text.Length then
            Error(NotALine(at, "a literal has no closing quote"))
        else
            match text[at] with
            | '"' -> Ok(builder.ToString(), at + 1)
            | '\n'
            | '\r' -> Error(MissingEscape(int text[at]))
            | '\\' when at + 1 < text.Length ->
                match text[at + 1] with
                | '\\' -> builder.Append '\\' |> ignore; from (at + 2)
                | '"' -> builder.Append '"' |> ignore; from (at + 2)
                | 'n' -> builder.Append '\n' |> ignore; from (at + 2)
                | 'r' -> builder.Append '\r' |> ignore; from (at + 2)
                | other -> Error(UnusedEscape("\\" + string other))
            | '\\' -> Error(NotALine(at, "a backslash ends the line"))
            | other ->
                builder.Append other |> ignore
                from (at + 1)

    from start

/// Reads the object at an index.
let private readObject (text: string) (at: int) : Result<LogObject * int, LineFault> =
    if at < text.Length && text[at] = '"' then
        readLexical text (at + 1)
        |> Result.bind (fun (lexical, after) ->
            if not (Obrys.Store.Log.Utf8Text.wellFormed lexical) then
                Error(TermInLine(LoneSurrogate lexical))
            elif after < text.Length && text[after] = '@' then
                let close = match text.IndexOf(' ', after) with | -1 -> text.Length | found -> found
                let tag = text.Substring(after + 1, close - after - 1)

                if tag |> String.exists (fun c -> c >= 'A' && c <= 'Z') then
                    Error(UpperCaseTag tag)
                else
                    acceptLiteral lexical (Some tag) None |> Result.mapError TermInLine |> Result.map (fun literal -> ObjectLiteral literal, close)
            elif after + 1 < text.Length && text[after] = '^' && text[after + 1] = '^' then
                readIri text (after + 2)
                |> Result.bind (fun (datatype, close) ->
                    if datatype.Text = xsdString then Error ExplicitXsdString
                    else acceptLiteral lexical None (Some datatype.Text) |> Result.mapError TermInLine |> Result.map (fun literal -> ObjectLiteral literal, close))
            elif after < text.Length && text[after] <> ' ' then
                // Only a quote written as itself can end a literal before more of it.
                Error(MissingEscape(int '"'))
            else
                Ok(ObjectLiteral(Plain lexical), after))
    else
        readIri text at |> Result.map (fun (iri, after) -> ObjectIri iri, after)

/// Reads a canonical line into its quad, or names what makes it not canonical. A line that reads as a quad is then compared with that quad's line, so the reader accepts the canonical line and nothing else.
let readLine (text: string) : Result<LogQuad, LineFault> =
    let space (at: int) = expect text at " " "one space is expected between terms"

    let blank (at: int) = at < text.Length - 1 && text[at] = '_' && text[at + 1] = ':'

    let iriAt (at: int) = if blank at then Error BlankNodeInLine else readIri text at

    iriAt 0
    |> Result.bind (fun (subject, at) ->
        space at
        |> Result.bind iriAt
        |> Result.bind (fun (predicate, at) ->
            space at
            |> Result.bind (fun at -> if blank at then Error BlankNodeInLine else readObject text at)
            |> Result.bind (fun (object, at) ->
                space at
                |> Result.bind (fun at ->
                    if at = text.Length - 1 && text[at] = '.' then Error DefaultGraphLine
                    else iriAt at)
                |> Result.bind (fun (graph, at) ->
                    expect text at " ." "a line ends with a space and a full stop"
                    |> Result.bind (fun at ->
                        if at <> text.Length then
                            Error(NotALine(at, "text follows the full stop"))
                        else
                            let quad = { Subject = subject; Predicate = predicate; Object = object; Graph = graph }
                            let written = line quad
                            if String.Equals(written, text, StringComparison.Ordinal) then Ok quad else Error(NotCanonical written))))))
