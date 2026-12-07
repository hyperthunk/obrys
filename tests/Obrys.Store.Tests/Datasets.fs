// SPDX-License-Identifier: MPL-2.0
/// Generated datasets for the store's tests, sized by FsCheck's size, with a shrinker of our own (OB-KDR-005, decision 3).
///
/// A dataset has from no triples to 4,000, drawn from the size so that small datasets stay common and the large tier reaches 1,000 to 4,000. Its terms come from a vocabulary that grows with it: IRIs in awkward spellings, predicates, literals that are simple, `xsd:string`, language-tagged in either case and typed, with awkward lexical forms, and blank nodes. Its quads sit in the default graph and in up to twelve named graphs, a share of them stated again in another graph or written twice. Nothing here names a class of dataset, and the classes a dataset falls into are computed from it (`Classes`).
///
/// The vocabulary holds one IRI for each node the engine makes. The engine compares IRIs by their parsed components, so a host in capitals or an encoded unreserved character names the node an earlier spelling made, and the store then gives back the first spelling for both (the graph-api-versus-sparql spike). That collapse is pinned on its own in `DatasetModelTests`, and the generators keep to IRIs the engine and RDF both hold apart.
module internal Obrys.Store.Tests.Datasets

open System
open FsCheck
open FsCheck.FSharp
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Generators

let ns = "https://example.org/obrys/generated/"
let xsd = "http://www.w3.org/2001/XMLSchema#"
let private xsdString = xsd + "string"

// ---------------------------------------------------------------------------------------------- terms

/// A term as RDF 1.1 compares it and as the store gives it back. A language tag is in lower case, which RDF 1.1 allows, and an `xsd:string` literal is a simple one, which it is in RDF 1.1.
let canonical (term: Term) : Term =
    match term with
    | Literal(lexical, Some language, _) -> Literal(lexical, Some(language.ToLowerInvariant()), None)
    | Literal(lexical, None, Some datatype) when datatype = xsdString -> Literal(lexical, None, None)
    | other -> other

let canonicalTriple (triple: Triple) : Triple =
    { Subject = canonical triple.Subject; Predicate = canonical triple.Predicate; Object = canonical triple.Object }

let canonicalQuad (quad: Quad) : Quad = { quad with Triple = canonicalTriple quad.Triple }

/// The key under which the engine holds an IRI's node.
let engineKey (iri: string) : string = Uri(iri).AbsoluteUri

/// Whether the engine's Turtle and SPARQL parsers hold an IRI as it is written. They hold it in its URI form, with characters outside ASCII percent-encoded, the host in lower case, a default port dropped and dot segments removed, where `addTriples` holds it as written. That defect is pinned in `DatasetModelTests` and recorded as technical debt, and the generators give an IRI the parsers rewrite only to writes that do not parse it. The predicate is the store's own, which the log's acceptance check uses (answer 40).
let parserStable (term: Term) : bool =
    match term with
    | Iri iri -> Obrys.Store.Canonical.heldAsWritten iri
    | Literal(_, None, Some datatype) -> Obrys.Store.Canonical.heldAsWritten datatype
    | _ -> true

/// The blank nodes a triple names.
let blanksOf (triple: Triple) : string list =
    [ triple.Subject; triple.Predicate; triple.Object ]
    |> List.choose (function
        | Blank id -> Some id
        | _ -> None)

/// SPARQL and Turtle share the escapes of a string we use: a quote, a backslash and the three line and tab characters. Every other character is written as it is.
let private escape (text: string) : string =
    text
    |> String.collect (fun character ->
        match character with
        | '"' -> "\\\""
        | '\\' -> "\\\\"
        | '\n' -> "\\n"
        | '\r' -> "\\r"
        | '\t' -> "\\t"
        | other -> string other)

/// A term as SPARQL and Turtle write it. The tests build query and update text from generated terms on purpose, since the text is what they test, and every string goes through `escape`.
let written (term: Term) : string =
    match term with
    | Iri iri -> "<" + iri + ">"
    | Blank id -> "_:" + id
    | Literal(lexical, Some language, _) -> "\"" + escape lexical + "\"@" + language
    | Literal(lexical, None, Some datatype) -> "\"" + escape lexical + "\"^^<" + datatype + ">"
    | Literal(lexical, None, None) -> "\"" + escape lexical + "\""

let writtenTriple (triple: Triple) : string =
    written triple.Subject + " " + written triple.Predicate + " " + written triple.Object + " ."

/// A term as a key for comparing, unambiguous for every lexical form, with a blank node written by the function given.
let termKey (blank: string -> string) (term: Term) : string =
    match term with
    | Iri iri -> "<" + iri + ">"
    | Blank id -> blank id
    | Literal(lexical, language, datatype) -> sprintf "L%d:%s@%s^%s" lexical.Length lexical (defaultArg language "") (defaultArg datatype "")

let quadKey (blank: string -> string) (quad: Quad) : string =
    defaultArg quad.Graph "default" + "|" + termKey blank quad.Triple.Subject + " " + termKey blank quad.Triple.Predicate + " " + termKey blank quad.Triple.Object

let private ordinal (items: string list) : string list = List.sortWith (fun a b -> String.CompareOrdinal(a, b)) items

/// What two sets of quads must share when their blank nodes are named differently: every quad with each blank node written alike, and for each blank node the quads that name it, with it marked apart from the others. Two sets that are the same up to the names of their blank nodes have the same snapshot. The converse does not hold for every pair of sets, a limit stated in the Validation Pack.
let snapshot (quads: Quad list) : string list * string list =
    let plain = quads |> List.map (quadKey (fun _ -> "_")) |> ordinal

    let blanks =
        quads
        |> List.collect (fun quad -> blanksOf quad.Triple |> List.distinct |> List.map (fun id -> id, quad))
        |> List.groupBy fst
        |> List.map (fun (id, found) -> found |> List.map (snd >> quadKey (fun other -> if other = id then "*" else "_")) |> ordinal |> String.concat "\n")
        |> ordinal

    plain, blanks

// ---------------------------------------------------------------------------------------------- counts

/// A whole number between two bounds, each order of magnitude about as likely as another.
let logUniform (low: int) (high: int) : Gen<int> =
    if high <= low then
        Gen.constant low
    else
        Gen.choose (0, 10000)
        |> Gen.map (fun step -> int (Math.Round(float low * Math.Pow(float high / float low, float step / 10000.0))) |> max low |> min high)

/// The number of triples, from FsCheck's size. Below the large size it is log-uniform up to ten times the size, with a quarter of cases in the top half and a few empty datasets. At the large size it is 1,000 to 4,000.
let quadCount: Gen<int> =
    Gen.sized (fun size ->
        let ceiling = Math.Clamp(size * 10, 4, 400)

        if size >= largeSize then
            Gen.choose (1000, 4000)
        else
            Gen.frequency [ 1, Gen.constant 0; 30, logUniform 1 ceiling; 9, Gen.choose (max 1 (ceiling / 2), ceiling) ])

// ---------------------------------------------------------------------------------------------- the vocabulary

/// The terms a dataset and the commands over it draw from.
type Vocabulary =
    { Iris: Term list
      Predicates: Term list
      Literals: Term list
      /// The named graphs the dataset uses, then one or two it does not, for writes into a new graph.
      Graphs: string list }

/// The spellings of an IRI, each a node of its own in the engine and in RDF: plain, a path in another case, a trailing slash, characters outside ASCII, encoded reserved characters, a query and a fragment, an empty fragment, a host in capitals, a port, another scheme, and a long path.
let private iriAt (index: int) : Gen<string> =
    Gen.frequency
        [ 12, Gen.constant (sprintf "%st%d" ns index)
          1, Gen.constant (sprintf "%sT%d" ns index)
          1, Gen.constant (sprintf "%st%d/" ns index)
          1, Gen.constant (sprintf "%sé%d" ns index)
          1, Gen.constant (sprintf "%s漢字%d" ns index)
          1, Gen.constant (sprintf "%s😀%d" ns index)
          1, Gen.constant (sprintf "%sa%%20b%d" ns index)
          1, Gen.constant (sprintf "%sa%%2Fb%%25%d" ns index)
          1, Gen.constant (sprintf "%st%d?x=1&y=%%26" ns index)
          1, Gen.constant (sprintf "%st%d#Part" ns index)
          1, Gen.constant (sprintf "%st%d#" ns index)
          1, Gen.constant (sprintf "https://EXAMPLE.org/obrys/generated/h%d" index)
          1, Gen.constant (sprintf "https://example.org:8443/obrys/generated/p%d" index)
          1, Gen.constant (sprintf "http://example.org/obrys/generated/s%d" index)
          1, Gen.constant (sprintf "%s%s%d" ns (String('l', 200)) index)
          1, Gen.constant (sprintf "%st%d~_.-" ns index) ]

/// IRIs, at most one for each node of the engine.
let private irisOf (count: int) (offset: int) : Gen<string list> =
    [ offset .. offset + count - 1 ]
    |> List.map iriAt
    |> Gen.sequenceToList
    |> Gen.map (List.distinctBy engineKey)

/// Lexical forms the store must give back as they were written: empty, spaces at the edges, the characters SPARQL and Turtle escape, an escape written as text, a composed and a decomposed accent, astral characters, a control character, markup, and numbers and booleans in canonical and other forms.
let awkwardLexical: string list =
    [ ""
      " "
      "  leading"
      "trailing  "
      "tab\there"
      "line\nbreak"
      "cr\rand\r\n"
      "quote \" inside"
      "back\\slash"
      "\\u0041 written as text"
      "é composed"
      "é decomposed"
      "😀 astral"
      "漢字"
      "\u0007 bell"
      "<tag>&amp;"
      "# not a comment"
      "'single'"
      "\"\"\""
      String('x', 1000)
      "1"
      "01"
      "+1"
      "-0"
      "1.0"
      "1e0"
      "true"
      "TRUE"
      "2026-12-06T00:00:00Z" ]

/// Language tags in several cases, which name one tag.
let private languages = [ "en"; "EN"; "en-GB"; "en-gb"; "fr"; "de-CH-1996"; "zh-Hant-TW"; "x-private" ]

let private datatypes =
    [ xsd + "integer"; xsd + "decimal"; xsd + "boolean"; xsd + "dateTime"; xsd + "double"; ns + "datatype/d" ]

let private literalAt (index: int) : Gen<Term> =
    gen {
        let! lexical = Gen.frequency [ 3, Gen.constant (sprintf "v%d" index); 2, Gen.elements awkwardLexical ]

        return!
            Gen.frequency
                [ 3, Gen.constant (Literal(lexical, None, None))
                  1, Gen.constant (Literal(lexical, None, Some xsdString))
                  3, Gen.elements languages |> Gen.map (fun language -> Literal(lexical, Some language, None))
                  3, Gen.elements datatypes |> Gen.map (fun datatype -> Literal(lexical, None, Some datatype)) ]
    }

/// A vocabulary for a dataset of a number of quads.
let vocabularyFor (quads: int) : Gen<Vocabulary> =
    gen {
        let! iris = irisOf (max 2 (quads / 3)) 0
        let! predicates = irisOf (1 + int (sqrt (float quads)) / 2) 100000
        let! literals = [ 0 .. max 1 (quads / 3) - 1 ] |> List.map literalAt |> Gen.sequenceToList
        let! named = Gen.frequency [ 3, Gen.constant 0; 4, Gen.choose (1, 3); 2, Gen.choose (4, min 12 (4 + quads / 25)) ]
        let! extra = Gen.choose (1, 2)
        let! graphs = irisOf (named + extra) 200000

        return
            { Iris = iris |> List.map Iri
              Predicates = predicates |> List.map (fun iri -> Iri(iri.Replace("/t", "/p")))
              Literals = literals
              Graphs = graphs |> List.map (fun iri -> iri.Replace("/t", "/graph/g")) |> List.filter (fun graph -> engineKey graph = graph) |> fun found -> if List.isEmpty found then [ ns + "graph/g" ] else found }
    }

/// The vocabulary less what the parsers rewrite, for a write that parses its text.
let parsed (vocabulary: Vocabulary) : Vocabulary =
    let stable (terms: Term list) (fallback: Term) =
        match List.filter parserStable terms with
        | [] -> [ fallback ]
        | found -> found

    { vocabulary with
        Iris = stable vocabulary.Iris (Iri(ns + "stable"))
        Predicates = stable vocabulary.Predicates (Iri(ns + "stable-p"))
        Literals = stable vocabulary.Literals (Literal("v", None, None)) }

/// One term of a list, a few of them more often than the rest, so some terms recur in many quads.
let private skewed (terms: 'a list) : Gen<'a> =
    let hot = List.truncate 3 terms
    Gen.frequency [ 3, Gen.elements terms; 1, Gen.elements hot ]

// ---------------------------------------------------------------------------------------------- the dataset

/// A triple of the vocabulary, with blank nodes named with a tag of the write, so no two writes share one.
let tripleOf (vocabulary: Vocabulary) (tag: string) (blanks: int) : Gen<Triple> =
    let blank = Gen.choose (0, max 0 (blanks - 1)) |> Gen.map (fun index -> Blank(sprintf "%sb%d" tag index))
    let iri = skewed vocabulary.Iris

    gen {
        let! subject = if blanks > 0 then Gen.frequency [ 6, iri; 1, blank ] else iri
        let! predicate = skewed vocabulary.Predicates
        let! object = Gen.frequency [ yield 3, iri; yield 5, skewed vocabulary.Literals; if blanks > 0 then yield 1, blank ]
        return { Subject = subject; Predicate = predicate; Object = object }
    }

/// A dataset of a vocabulary. Each quad sits in the default graph or a named one, a share of triples is stated again in another graph, and a share of quads is written twice.
let datasetOf (vocabulary: Vocabulary) (count: int) : Gen<Quad list> =
    gen {
        let! named = Gen.choose (max 0 (List.length vocabulary.Graphs - 2), max 0 (List.length vocabulary.Graphs - 1))
        let graphs = List.truncate named vocabulary.Graphs
        let graph = if List.isEmpty graphs then Gen.constant None else Gen.frequency [ 2, Gen.constant None; 3, Gen.elements graphs |> Gen.map Some ]
        let! blanks = Gen.frequency [ 1, Gen.constant 0; 3, Gen.constant (count / 10) ]
        let! triples = Gen.listOfLength count (tripleOf vocabulary "d" blanks)
        let! placed = Gen.listOfLength count graph
        let quads = List.map2 (fun graph triple -> { Graph = graph; Triple = triple }) placed triples
        let! againShare = Gen.elements [ 0; 0; 5; 20; 40 ]
        let! moved = quads |> List.map (fun quad -> Gen.zip (Gen.choose (1, 100)) graph |> Gen.map (fun (roll, other) -> if roll <= againShare && other <> quad.Graph then Some { quad with Graph = other } else None)) |> Gen.sequenceToList
        let! twiceShare = Gen.elements [ 0; 0; 3; 10 ]
        let! twice = quads |> List.map (fun quad -> Gen.choose (1, 100) |> Gen.map (fun roll -> if roll <= twiceShare then Some quad else None)) |> Gen.sequenceToList
        return quads @ List.choose id moved @ List.choose id twice
    }

/// A vocabulary and a dataset of it, sized.
let sizedDataset: Gen<Vocabulary * Quad list> =
    gen {
        let! count = quadCount
        let! vocabulary = vocabularyFor count
        let! quads = datasetOf vocabulary count
        return vocabulary, quads
    }

// ---------------------------------------------------------------------------------------------- the shrinker

let without (index: int) (items: 'a list) : 'a list =
    items |> List.indexed |> List.filter (fun (at, _) -> at <> index) |> List.map snd

/// A list cut into a number of runs of about equal length, in order.
let runs (parts: int) (items: 'a list) : 'a list list =
    let length = List.length items
    let size = max 1 ((length + parts - 1) / parts)
    List.chunkBySize size items

/// The list with each run removed in turn, a half, then a quarter, an eighth and a sixteenth.
let dropRuns (items: 'a list) : 'a list seq =
    seq {
        for parts in [ 2; 4; 8; 16 ] do
            if List.length items >= 2 * parts then
                let pieces = runs parts items

                for index in 0 .. List.length pieces - 1 do
                    yield pieces |> without index |> List.concat
    }

/// The shrinker removes quads first, then graphs, then simplifies terms, so a failure is reported as a short dataset. It drops everything, then a half, a quarter, an eighth and a sixteenth of the quads, then each named graph whole, then each named graph moved into the default graph, then single quads, and then puts a plain literal in place of each other one, an IRI in place of each blank node, and a plain name in place of each graph's and each IRI's, so a failure on 4,000 quads shrinks in tens of steps and names only the terms that show it. Each step leaves fewer quads, graphs, literals other than the plain one, blank nodes or names other than plain ones, so shrinking ends.
let shrinkDataset (quads: Quad list) : Quad list seq =
    seq {
        if not (List.isEmpty quads) then
            yield []

        yield! dropRuns quads

        let named = quads |> List.choose (fun quad -> quad.Graph) |> List.distinct

        for graph in named do
            yield quads |> List.filter (fun quad -> quad.Graph <> Some graph)

        for graph in named do
            yield quads |> List.map (fun quad -> if quad.Graph = Some graph then { quad with Graph = None } else quad) |> List.distinct

        if List.length quads <= 400 then
            for index in List.length quads - 1 .. -1 .. 0 do
                yield without index quads

        let plain = Literal("x", None, None)

        let replaced (from: Term) (into: Term) =
            let swap term = if term = from then into else term
            quads |> List.map (fun quad -> { quad with Triple = { Subject = swap quad.Triple.Subject; Predicate = quad.Triple.Predicate; Object = swap quad.Triple.Object } }) |> List.distinct

        let literals = quads |> List.map (fun quad -> quad.Triple.Object) |> List.filter (fun term -> term <> plain && (match term with Literal _ -> true | _ -> false)) |> List.distinct

        for literal in List.truncate 16 literals do
            yield replaced literal plain

        let blanks = quads |> List.collect (fun quad -> blanksOf quad.Triple) |> List.distinct

        for id in List.truncate 16 blanks do
            yield replaced (Blank id) (Iri(ns + "was-blank/" + id))

        // A plain name for each named graph and each IRI, so a report keeps only the spellings that matter. A plain name is one the vocabulary never makes, numbered after those already taken, so no rename meets a term already there.
        let isPlain (name: string) = name.StartsWith(ns + "plain/")

        let plainGraphs, otherGraphs = List.partition isPlain named

        for index, graph in otherGraphs |> List.truncate 16 |> List.indexed do
            let renamed = sprintf "%splain/g%d" ns (List.length plainGraphs + index)
            yield quads |> List.map (fun quad -> if quad.Graph = Some graph then { quad with Graph = Some renamed } else quad) |> List.distinct

        let plainIris, otherIris =
            quads
            |> List.collect (fun quad -> [ quad.Triple.Subject; quad.Triple.Predicate; quad.Triple.Object ])
            |> List.choose (function
                | Iri iri -> Some iri
                | _ -> None)
            |> List.distinct
            |> List.partition isPlain

        for index, iri in otherIris |> List.truncate 16 |> List.indexed do
            let renamed = Iri(sprintf "%splain/t%d" ns (List.length plainIris + index))
            let swap term = if term = Iri iri then renamed else term
            yield quads |> List.map (fun quad -> { quad with Triple = { Subject = swap quad.Triple.Subject; Predicate = swap quad.Triple.Predicate; Object = swap quad.Triple.Object } }) |> List.distinct
    }

/// A sized dataset, shrunk by our own shrinker.
let datasetArb: Arbitrary<Quad list> = Arb.fromGenShrink (sizedDataset |> Gen.map snd, shrinkDataset)

// ---------------------------------------------------------------------------------------------- classes

/// The classes a dataset falls into, computed from its quads and never from how it was generated.
module Classes =
    let sizeBands = [ "no quad"; "1 to 9 quads"; "10 to 99 quads"; "100 to 999 quads"; "1,000 quads or more" ]

    let sizeBand (quads: Quad list) : string =
        match List.length (List.distinct quads) with
        | 0 -> "no quad"
        | n when n < 10 -> "1 to 9 quads"
        | n when n < 100 -> "10 to 99 quads"
        | n when n < 1000 -> "100 to 999 quads"
        | _ -> "1,000 quads or more"

    let graphBands = [ "the default graph alone"; "one named graph"; "2 to 4 named graphs"; "5 named graphs or more" ]

    let graphBand (quads: Quad list) : string =
        match quads |> List.choose (fun quad -> quad.Graph) |> List.distinct |> List.length with
        | 0 -> "the default graph alone"
        | 1 -> "one named graph"
        | n when n <= 4 -> "2 to 4 named graphs"
        | _ -> "5 named graphs or more"

    /// The kind of a term as written, before it is made canonical.
    let termKind (term: Term) : string =
        match term with
        | Iri _ -> "IRI"
        | Blank _ -> "blank node"
        | Literal(_, Some _, _) -> "language-tagged literal"
        | Literal(_, None, Some datatype) when datatype = xsdString -> "xsd:string literal"
        | Literal(_, None, Some _) -> "typed literal"
        | Literal(_, None, None) -> "simple literal"

    let termKinds = [ "IRI"; "blank node"; "language-tagged literal"; "xsd:string literal"; "typed literal"; "simple literal" ]

    let private awkwardIri (iri: string) : bool =
        iri |> Seq.exists (fun character -> int character > 0x7E || character = '%' || character = '?' || character = '#' || character = '~')
        || iri.StartsWith "https://EXAMPLE"
        || iri.StartsWith "http:"
        || iri.Contains ":8443"
        || iri.EndsWith "/"
        || iri.Length > 150

    let private awkward = Set.ofList awkwardLexical

    let private languageCase (term: Term) : bool =
        match term with
        | Literal(_, Some language, _) -> language <> language.ToLowerInvariant()
        | _ -> false

    /// The labels of a dataset: its size band, its graphs, each kind of term in it, and what makes it hard.
    let labels (quads: Quad list) : string list =
        let distinct = List.distinct quads
        let terms = distinct |> List.collect (fun quad -> [ quad.Triple.Subject; quad.Triple.Object ]) |> List.distinct

        [ sizeBand distinct
          graphBand distinct
          yield! terms |> List.map termKind |> List.distinct
          if distinct |> List.exists (fun quad -> quad.Graph.IsNone) then
              "quads in the default graph"
          if distinct |> List.countBy (fun quad -> quad.Triple) |> List.exists (fun (_, n) -> n > 1) then
              "a triple in several graphs"
          if List.length distinct < List.length quads then
              "a quad written twice"
          if terms |> List.exists (function
                 | Iri iri -> awkwardIri iri
                 | _ -> false) then
              "an awkward IRI"
          if terms |> List.exists (function
                 | Literal(lexical, _, _) -> awkward.Contains lexical
                 | _ -> false) then
              "an awkward lexical form"
          if terms |> List.exists languageCase then
              "a language tag in capitals" ]

// ---------------------------------------------------------------------------------------------- the log's quads

/// Generated quads for the log (OB-KDR-008, answers 43 and 44). They come from the same vocabulary as a dataset, less what the log refuses, so no blank node, no default graph and no IRI the engine would rewrite. The datasets above keep all three, since a dataset with no log is still written with them.
module Log =
    open Obrys.Store.Canonical

    /// Lexical forms where the order of UTF-16 code units and the order of UTF-8 bytes disagree, a character between U+E000 and U+FFFF beside an astral one, with the same text before each so the two lines differ only there.
    let orderLexical: string list = [ "a"; "a�"; "a￿"; "a😀"; "a\U0010FFFD"; ""; "😀" ]

    /// A quad the log accepts, or a failure of the test that drew it.
    let accepted (quad: Quad) : LogQuad =
        match acceptQuad quad with
        | Ok found -> found
        | Error refusal -> failwithf "The generator made a quad the log refuses (%A): %A" refusal quad

    let private acceptable (term: Term) : bool =
        match acceptObject term with
        | Ok _ -> true
        | Error _ -> false

    /// The vocabulary less what the log refuses, with the lexical forms whose order matters added to its literals.
    let vocabulary (vocabulary: Vocabulary) : Vocabulary =
        let keep (terms: Term list) (fallback: string) =
            match List.filter acceptable terms with
            | [] -> [ Iri(ns + fallback) ]
            | found -> found

        { Iris = keep vocabulary.Iris "log/t"
          Predicates = keep vocabulary.Predicates "log/p"
          Literals = (vocabulary.Literals |> List.filter acceptable) @ (orderLexical |> List.map (fun lexical -> Literal(lexical, None, None))) @ [ Literal("a", Some "EN", None); Literal("a😀", None, Some(xsd + "string")) ]
          Graphs =
            match vocabulary.Graphs |> List.filter (fun graph -> acceptable (Iri graph)) with
            | [] -> [ ns + "log/graph" ]
            | found -> found }

    /// A quad of a log's vocabulary, in a named graph.
    let quadOf (vocabulary: Vocabulary) : Gen<LogQuad> =
        Gen.zip (tripleOf vocabulary "log" 0) (Gen.elements vocabulary.Graphs)
        |> Gen.map (fun (triple, graph) -> accepted { Graph = Some graph; Triple = triple })

    /// A set of quads and a patch over it that obeys the rules, as the lists a caller would give, in no order.
    type Case = { State: LogQuad list; Added: LogQuad list; Removed: LogQuad list; Fresh: LogQuad list }

    /// A quad no vocabulary makes, numbered, for a patch that would otherwise be empty.
    let unique (index: int) : LogQuad =
        accepted { Graph = Some(ns + "log/graph"); Triple = { Subject = Iri(sprintf "%slog/unique/%d" ns index); Predicate = Iri(ns + "log/p"); Object = Literal("unique", None, None) } }

    let caseGen: Gen<Case> =
        gen {
            let! count = quadCount
            let! words = vocabularyFor count |> Gen.map vocabulary
            let! state = Gen.listOfLength count (quadOf words) |> Gen.map List.distinct
            let inState = Set.ofList state
            let! removeShare = Gen.elements [ 0; 10; 50; 100 ]
            let! removed = state |> List.map (fun quad -> Gen.choose (1, 100) |> Gen.map (fun roll -> if roll <= removeShare then Some quad else None)) |> Gen.sequenceToList |> Gen.map (List.choose id)
            let! candidates = Gen.listOfLength (count / 2 + 2) (quadOf words)
            let fresh = candidates |> List.filter (inState.Contains >> not) |> List.distinct
            let! addShare = Gen.elements [ 0; 50; 100 ]
            let! added = fresh |> List.map (fun quad -> Gen.choose (1, 100) |> Gen.map (fun roll -> if roll <= addShare then Some quad else None)) |> Gen.sequenceToList |> Gen.map (List.choose id)
            let added = if List.isEmpty added && List.isEmpty removed then [ unique 0 ] else added
            let! addedOrder = Gen.shuffle (List.toArray added)
            let! removedOrder = Gen.shuffle (List.toArray removed)
            let spare = fresh |> List.filter (fun quad -> not (List.contains quad added))
            return { State = state; Added = List.ofArray addedOrder; Removed = List.ofArray removedOrder; Fresh = (if List.isEmpty spare then [ unique 1 ] else spare) }
        }

    /// Drops added and removed quads, then quads of the state that no part names, so a failure is reported as a short case. Every step keeps at least one quad in a part and the rules obeyed.
    let shrinkCase (case: Case) : Case seq =
        let valid (next: Case) = not (List.isEmpty next.Added && List.isEmpty next.Removed)

        seq {
            for added in Seq.append (dropRuns case.Added) (if List.length case.Added <= 64 then Seq.init (List.length case.Added) (fun index -> without index case.Added) else Seq.empty) do
                yield { case with Added = added }

            for removed in Seq.append (dropRuns case.Removed) (if List.length case.Removed <= 64 then Seq.init (List.length case.Removed) (fun index -> without index case.Removed) else Seq.empty) do
                yield { case with Removed = removed }

            let named = Set.ofList case.Removed
            let idle = case.State |> List.filter (named.Contains >> not)

            if not (List.isEmpty idle) then
                yield { case with State = List.filter named.Contains case.State }

            for index in 0 .. min 15 (List.length idle - 1) do
                let dropped = idle[index]
                yield { case with State = List.filter ((<>) dropped) case.State }

            if List.length case.Fresh > 1 then
                yield { case with Fresh = List.truncate 1 case.Fresh }
        }
        |> Seq.filter valid

    let caseArb: Arbitrary<Case> = Arb.fromGenShrink (caseGen, shrinkCase)

    /// Candidate IRIs for the check that agrees with the engine. Most are refused, and those accepted must each be a node of their own to the engine. The parts are the ones that the platform's URI type rewrites or compares loosely: the case of a scheme, a host and a percent-encoding, a default or an empty port, dot segments, user information, an empty path, a query and a fragment, and characters outside ASCII.
    let iriCandidate: Gen<string> =
        let pick (items: string list) = Gen.elements items

        gen {
            let! scheme = pick [ "https"; "http"; "HTTPS"; "urn"; "ftp"; "file"; "mailto" ]
            let! host = pick [ "example.org"; "EXAMPLE.org"; "Example.Org"; "example.org."; "user@example.org"; "127.0.0.1"; "[::1]"; "xn--bcher-kva.example"; "bücher.example"; "" ]
            let! port = pick [ ""; ""; ":443"; ":80"; ":8443"; ":"; ":0080" ]
            let! segments = Gen.listOfLength 3 (pick [ "a"; "A"; "."; ".."; ""; "%7e"; "%7E"; "~"; "%41"; "%2f"; "%2F"; "%20"; "é"; "a:b"; "a;b"; "a,b"; "a=b"; "a+b"; "a!b"; "a$b"; "a'b"; "a(b)"; "a*b"; "%"; "%zz" ])
            let! segmentCount = Gen.choose (0, 3)
            let! query = pick [ ""; ""; "?"; "?x=1"; "?X=1"; "?x=%41"; "?x=a b" ]
            let! fragment = pick [ ""; ""; "#"; "#f"; "#F"; "#%41"; "#a#b" ]
            let path = segments |> List.truncate segmentCount |> List.map (fun segment -> "/" + segment) |> String.concat ""

            return
                match scheme with
                | "urn" -> "urn:example:" + (segments |> List.truncate (max 1 segmentCount) |> String.concat ":") + fragment
                | "mailto" -> "mailto:" + host
                | _ -> scheme + "://" + host + port + path + query + fragment
        }
