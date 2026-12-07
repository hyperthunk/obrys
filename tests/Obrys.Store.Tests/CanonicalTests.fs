// SPDX-License-Identifier: MPL-2.0
/// The acceptance checks for an IRI and a literal, and the canonical line of a quad (OB-KDR-008, answers 40, 43, 44 and 45). The laws are that the checks agree with the engine, so no two IRIs they accept are one node to it and its parser holds each as written, that an accepted quad reads back as the store gives a term back, and that each fault a line can have is named.
module Obrys.Store.Tests.CanonicalTests

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store.Canonical
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Generators
open Obrys.Store.Tests.Datasets

let private s = "https://example.org/s"
let private p = "https://example.org/p"
let private g = "https://example.org/g"

let private quad (subject: Term) (predicate: Term) (object: Term) (graph: string option) : Quad =
    { Graph = graph; Triple = { Subject = subject; Predicate = predicate; Object = object } }

let private refusalOf (result: Result<'a, TermRefusal>) : TermRefusal option =
    match result with
    | Ok _ -> None
    | Error refusal -> Some refusal

let private candidatesArb: Arbitrary<string list> = Arb.fromGen (Gen.listOfLength 200 Log.iriCandidate)

[<Tests>]
let tests =
    testList
        "The log's acceptance checks and canonical line"
        [ testCase "each spelling the engine would rewrite, and each character canonical lines forbid, is refused with its reason"
          <| fun () ->
              let rewritten =
                  [ "https://EXAMPLE.org/s"
                    "HTTPS://example.org/s"
                    "https://example.org:443/s"
                    "http://example.org:80/s"
                    "https://example.org/a/../s"
                    "https://example.org/./s"
                    "https://example.org/é"
                    "https://example.org/%7e"
                    "https://example.org"
                    "relative/s" ]

              for iri in rewritten do
                  match acceptIri iri with
                  | Error(IriRefused(found, Rewritten _)) when found = iri -> ()
                  | other -> failtestf "%s gave %A" iri other

              for c in [ '<'; '>'; '"'; '{'; '}'; '|'; '\\'; '^'; '`'; ' '; '\000'; '\t'; '\n'; '\u001F'; '\u007F' ] do
                  let iri = "https://example.org/a" + string c + "b"
                  Expect.equal (refusalOf (acceptIri iri)) (Some(IriRefused(iri, ForbiddenCharacter(21, int c)))) (sprintf "U+%04X" (int c))

              Expect.equal (refusalOf (acceptIri "")) (Some(IriRefused("", EmptyIri))) "Empty."

          testCase "a blank node, the default graph, a literal as subject, a lone surrogate and a malformed tag are refused, and xsd:string and a tag's case are made canonical"
          <| fun () ->
              let lone = String [| 'a'; char 0xD800 |]
              Expect.equal (refusalOf (acceptQuad (quad (Blank "b0") (Iri p) (Iri s) (Some g)))) (Some(BlankNode "b0")) "A blank subject."
              Expect.equal (refusalOf (acceptQuad (quad (Iri s) (Iri p) (Blank "b1") (Some g)))) (Some(BlankNode "b1")) "A blank object."
              Expect.equal (refusalOf (acceptQuad (quad (Iri s) (Iri p) (Iri s) None))) (Some DefaultGraph) "The default graph."
              Expect.equal (refusalOf (acceptQuad (quad (Literal("x", None, None)) (Iri p) (Iri s) (Some g)))) (Some(LiteralNotObject "x")) "A literal subject."
              Expect.equal (refusalOf (acceptLiteral lone None None)) (Some(LoneSurrogate lone)) "A lone surrogate."
              Expect.equal (refusalOf (acceptLiteral "x" (Some "en_GB") None)) (Some(MalformedLanguageTag "en_GB")) "A tag with an underscore."
              Expect.equal (refusalOf (acceptLiteral "x" (Some "") None)) (Some(MalformedLanguageTag "")) "An empty tag."
              Expect.equal (refusalOf (acceptLiteral "x" None (Some rdfLangString))) (Some(DatatypeAndTagDisagree "x")) "rdf:langString with no tag."
              Expect.equal (refusalOf (acceptLiteral "x" (Some "en") (Some(xsd + "integer")))) (Some(DatatypeAndTagDisagree "x")) "A tag and another datatype."

              let line' (object: Term) =
                  acceptQuad (quad (Iri s) (Iri p) object (Some g)) |> Result.map line |> Result.defaultWith (fun refusal -> failtestf "%A" refusal)

              Expect.equal (line' (Literal("x", None, Some xsdString))) (line' (Literal("x", None, None))) "xsd:string is written plain."
              Expect.equal (line' (Literal("x", Some "EN-gb", None))) (line' (Literal("x", Some "en-GB", None))) "A tag is written in lower case."
              Expect.stringEnds (line' (Literal("x", Some "EN-gb", None))) "\"x\"@en-gb <https://example.org/g> ." "The line."

          testPropertyWithConfig propertyConfig "no two IRIs the check accepts are one node to the engine, and the graph API, the Turtle parser and SPARQL update each hold every one as written" (Prop.forAll candidatesArb (fun candidates ->
              let accepted = candidates |> List.filter (fun iri -> Result.isOk (acceptIri iri)) |> List.distinct
              let expected = accepted |> List.map (fun iri -> quad (Iri iri) (Iri p) (Iri iri) (Some g)) |> Set.ofList

              let held (write: Dataset -> Result<unit, string>) =
                  let dataset = Dataset.Create()

                  match write dataset |> Result.bind (fun () -> quads dataset) with
                  | Ok found -> List.length found = List.length accepted && Set.ofList found = expected
                  | Error _ -> false

              let api = held (fun dataset -> addTriples dataset (Some g) (accepted |> List.map (fun iri -> { Subject = Iri iri; Predicate = Iri p; Object = Iri iri })))
              let turtle = held (fun dataset -> loadTurtle dataset (Some g) (accepted |> List.map (fun iri -> sprintf "<%s> <%s> <%s> ." iri p iri) |> String.concat "\n") |> Result.mapError string)
              let update = held (fun dataset -> runUpdate dataset (sprintf "INSERT DATA { GRAPH <%s> { %s } }" g (accepted |> List.map (fun iri -> sprintf "<%s> <%s> <%s> ." iri p iri) |> String.concat " ")) |> Result.mapError string)

              (api && turtle && update)
              |> Prop.label (sprintf "accepted %A, graph API %b, Turtle %b, update %b" accepted api turtle update)
              |> Prop.classify (List.length accepted >= 20) "20 or more accepted"))

          testCase "the candidates give both verdicts, so the agreement above is not vacuous"
          <| fun () ->
              let sample = Gen.sampleWithSeed (Rnd 20261207UL) 10 2000 Log.iriCandidate |> List.ofArray |> List.distinct
              let accepted = sample |> List.filter (fun iri -> Result.isOk (acceptIri iri))
              Expect.isGreaterThan (List.length accepted) 100 "Accepted."
              Expect.isGreaterThan (List.length sample - List.length accepted) 100 "Refused."

          testTiers "a quad of a dataset is accepted exactly when it has no blank node, a named graph and IRIs held as written, and then reads back as the store gives its terms back" datasetArb (fun quads ->
              quads
              |> List.forall (fun found ->
                  let terms = [ found.Triple.Subject; found.Triple.Predicate; found.Triple.Object ]
                  let datatypes = terms |> List.choose (function Literal(_, None, Some datatype) -> Some datatype | _ -> None)
                  let iris = (terms |> List.choose (function Iri iri -> Some iri | _ -> None)) @ datatypes @ Option.toList found.Graph
                  let blank = terms |> List.exists (function Blank _ -> true | _ -> false)
                  let expected = not blank && found.Graph.IsSome && iris |> List.forall (fun iri -> Result.isOk (acceptIri iri))

                  match acceptQuad found with
                  | Ok accepted -> expected && toQuad accepted = canonicalQuad found
                  | Error _ -> not expected))

          testList
              "a line that is not canonical is refused with its fault"
              [ let base' = sprintf "<%s> <%s> " s p
                let graph' = sprintf " <%s> ." g

                for name, text, expected in
                    [ "a default-graph line", base' + "\"x\" .", DefaultGraphLine
                      "a blank subject", sprintf "_:b0 <%s> \"x\"%s" p graph', BlankNodeInLine
                      "a blank object", base' + "_:b0" + graph', BlankNodeInLine
                      "a blank graph", base' + "\"x\" _:g .", BlankNodeInLine
                      "a tab escaped", base' + "\"a\\tb\"" + graph', UnusedEscape "\\t"
                      "a code point escaped", base' + "\"\\u0041\"" + graph', UnusedEscape "\\u"
                      "a line feed written as itself", base' + "\"a\nb\"" + graph', MissingEscape 10
                      "a carriage return written as itself", base' + "\"a\rb\"" + graph', MissingEscape 13
                      "a quote written as itself", base' + "\"a\"b\"" + graph', MissingEscape 34
                      "an upper-case tag", base' + "\"x\"@EN" + graph', UpperCaseTag "EN"
                      "an explicit xsd:string", base' + "\"x\"^^<" + xsdString + ">" + graph', ExplicitXsdString
                      "an IRI the engine would rewrite", sprintf "<https://EXAMPLE.org/s> <%s> \"x\"%s" p graph', TermInLine(IriRefused("https://EXAMPLE.org/s", Rewritten(Some "https://example.org/s")))
                      "two spaces", sprintf "<%s>  <%s> \"x\"%s" s p graph', NotALine(24, "an IRI in angle brackets is expected")
                      "no space before the full stop", base' + sprintf "\"x\" <%s>." g, NotALine(75, "a line ends with a space and a full stop")
                      "a space after the full stop", base' + "\"x\"" + graph' + " ", NotALine(77, "text follows the full stop") ] do
                    testCase name <| fun () -> Expect.equal (readLine text) (Error expected) text

                testCase "a canonical line reads back as its quad"
                <| fun () ->
                    let found = acceptQuad (quad (Iri s) (Iri p) (Literal("a\tb\\u0041\"\n", Some "en", None)) (Some g)) |> Result.defaultWith (fun refusal -> failtestf "%A" refusal)
                    Expect.equal (readLine (line found)) (Ok found) (line found) ] ]
