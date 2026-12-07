// SPDX-License-Identifier: MPL-2.0
/// Replaces each call of the built-in ENCODE_FOR_URI in query or update text with a call of our function (OB-KDR-006, decision 5).
///
/// The engine's own tokeniser says where each call is, so the same word in a string or a comment is left alone. Each span is compared with the text it should hold before it is cut. A relative IRI resolved against a BASE is not found, and the check refuses a query that holds one.
module internal Obrys.Store.Replacement

open System
open System.IO
open VDS.RDF.Parsing
open VDS.RDF.Parsing.Tokens
open Obrys.Store.EncodeForUri

/// What replacing did to a text.
type Outcome =
    /// The text with each call replaced, and how many calls were replaced.
    | Replaced of text: string * calls: int
    /// The engine's tokeniser refused the text.
    | NotTokenised of message: string
    /// A token's position did not hold the text it should, so nothing was cut.
    | SpanMismatch of message: string

/// A half-open range of characters in the text.
type private Span = { From: int; To: int }

/// The offset of the first character of each line, counting lines from one. Index zero is not a line.
let private lineStarts (text: string) : int[] =
    [| yield 0
       yield 0
       for index in 0 .. text.Length - 1 do
           if text[index] = '\n' then
               yield index + 1 |]

/// The span a token covers, or the reason it does not hold the text it should.
let private checkedSpan (text: string) (starts: int[]) (token: IToken) (isExpected: string -> bool) : Result<Span, string> =
    let offset line position = starts[line] + position - 1
    let from = offset token.StartLine token.StartPosition
    let until = offset token.EndLine token.EndPosition

    if from < 0 || until > text.Length || from >= until || not (isExpected (text.Substring(from, until - from))) then
        Error(sprintf "token span [%d,%d) does not hold the expected text" from until)
    else
        Ok { From = from; To = until }

/// Prefixes declared so far, the prefix whose IRI the next IRI token gives, and the span of a built-in IRI or QName waiting for the token after it. The span is cut only if that token opens an argument list, since anywhere else it is a term and not a call. A CALL is not followed, since the parser reads SPARQL 1.1 and refuses it, so no text holding one runs.
type private Scan =
    { Pending: string option
      Prefixes: Map<string, string>
      Spans: Span list
      Candidate: Span option }

/// The text a token holds, which is empty where the tokeniser gave none.
let private valueOf (token: IToken) : string = defaultArg (Option.ofObj token.Value) ""

/// Takes a token into the scan, or stops with the reason a span is wrong.
let private scanToken (text: string) (starts: int[]) (scan: Scan) (token: IToken) : Result<Scan, string> =
    let add (span: Result<Span, string>) = span |> Result.map (fun found -> { scan with Spans = found :: scan.Spans })
    let wait (span: Result<Span, string>) = span |> Result.map (fun found -> { scan with Candidate = Some found })

    let kind = token.TokenType
    let value' = valueOf token

    match scan.Pending with
    | _ when kind = Token.PREFIX -> Ok { scan with Pending = Some value' }
    | Some prefix when kind = Token.URI -> Ok { scan with Pending = None; Prefixes = Map.add prefix value' scan.Prefixes }
    | _ when kind = Token.ENCODEFORURI ->
        checkedSpan text starts token (fun found -> found.Equals("ENCODE_FOR_URI", StringComparison.OrdinalIgnoreCase))
        |> add
    | _ when kind = Token.URI && isBuiltInIri value' ->
        // The token positions cover the IRI without its angle brackets, so the cut is widened to take them.
        checkedSpan text starts token (fun found -> found = value')
        |> Result.bind (fun inner ->
            if inner.From > 0 && text[inner.From - 1] = '<' && inner.To < text.Length && text[inner.To] = '>' then
                wait (Ok { From = inner.From - 1; To = inner.To + 1 })
            else
                Error "IRI token not enclosed in angle brackets")
    | _ when kind = Token.QNAME ->
        let colon = value'.IndexOf ':'

        match (if colon >= 0 then Map.tryFind (value'.Substring(0, colon + 1)) scan.Prefixes else None) with
        | Some ns when isBuiltInIri (ns + value'.Substring(colon + 1)) -> checkedSpan text starts token (fun found -> found = value') |> wait
        | _ -> Ok scan
    | _ -> Ok scan

/// Takes the next token into the scan. A comment is skipped, so that one between an IRI and its bracket changes nothing. A waiting span is kept when this token opens an argument list, and dropped otherwise.
let private step (text: string) (starts: int[]) (scan: Scan) (token: IToken) : Result<Scan, string> =
    let kind = token.TokenType

    if kind = Token.COMMENT then
        Ok scan
    else
        let resolved =
            match scan.Candidate with
            | Some span when kind = Token.LEFTBRACKET -> { scan with Candidate = None; Spans = span :: scan.Spans }
            | _ -> { scan with Candidate = None }

        scanToken text starts resolved token

/// The spans of every call of the built-in, in the order the tokeniser met them.
let private findSpans (text: string) (syntax: SparqlQuerySyntax) : Result<Span list, string> =
    use reader = new StringReader(text)
    let tokeniser = SparqlTokeniser(reader, syntax)
    let starts = lineStarts text

    let rec loop (scan: Scan) =
        let token = tokeniser.GetNextToken()

        if token.TokenType = Token.EOF then
            Ok(List.rev scan.Spans)
        else
            match step text starts scan token with
            | Ok next -> loop next
            | Error reason -> Error reason

    loop { Pending = None; Prefixes = Map.empty; Spans = []; Candidate = None }

/// The text with each span cut out and a call of our function put in its place.
let private cut (text: string) (spans: Span list) : string =
    let pieces, last =
        spans
        |> List.sortBy (fun span -> span.From)
        |> List.mapFold (fun at span -> text.Substring(at, span.From - at) + "<" + FunctionIri + ">", span.To) 0

    String.concat "" (pieces @ [ text.Substring last ])

/// Replaces each call of the built-in in the text. The syntax is the one the text will be parsed in.
let apply (syntax: SparqlQuerySyntax) (text: string) : Outcome =
    let found =
        try
            // The tokeniser reports a malformed text by raising its own exception.
            Choice1Of2(findSpans text syntax)
        with :? RdfParseException as error ->
            Choice2Of2 error.Message

    match found with
    | Choice2Of2 message -> NotTokenised message
    | Choice1Of2(Error message) -> SpanMismatch message
    | Choice1Of2(Ok spans) -> Replaced(cut text spans, spans.Length)

/// Every IRI a query or an update names, as written, from the engine's own tokens and before its parser makes any IRI into another form. An IRI in angle brackets is taken as it stands and a prefixed name with its prefix's IRI, and the IRI a prefix declares is not itself listed. A BASE is refused, since resolving a relative IRI is not designed (the OB-3c sketch's section 4).
let iris (syntax: SparqlQuerySyntax) (text: string) : Result<string list, string> =
    try
        use reader = new StringReader(text)
        let tokeniser = SparqlTokeniser(reader, syntax)

        let rec loop (pending: string option) (prefixes: Map<string, string>) (found: string list) =
            let token = tokeniser.GetNextToken()
            let kind = token.TokenType
            let value' = valueOf token

            if kind = Token.EOF then
                Ok(List.rev found)
            elif kind = Token.BASEDIRECTIVE then
                Error "a BASE is refused, since resolving a relative IRI is not designed"
            elif kind = Token.PREFIX then
                loop (Some value') prefixes found
            else
                match pending with
                | Some prefix when kind = Token.URI -> loop None (Map.add prefix value' prefixes) found
                | _ when kind = Token.URI -> loop None prefixes (value' :: found)
                | _ when kind = Token.QNAME ->
                    let colon = value'.IndexOf ':'

                    match (if colon >= 0 then Map.tryFind (value'.Substring(0, colon + 1)) prefixes else None) with
                    | Some ns -> loop None prefixes ((ns + value'.Substring(colon + 1)) :: found)
                    // A prefix never declared is left to the parser, which refuses it.
                    | None -> loop None prefixes found
                | _ -> loop pending prefixes found

        loop None Map.empty []
    with :? VDS.RDF.Parsing.RdfParseException as error ->
        Error error.Message
