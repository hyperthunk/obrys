// SPDX-License-Identifier: MPL-2.0
/// The function of our own that stands in for the engine's ENCODE_FOR_URI, and its one registration (OB-KDR-006, decision 5).
module internal Obrys.Store.EncodeForUri

open System
open System.Collections.Generic
open System.Globalization
open System.Text
open VDS.RDF
open VDS.RDF.Nodes
open VDS.RDF.Parsing
open VDS.RDF.Query
open VDS.RDF.Query.Expressions
open VDS.RDF.Query.Expressions.Functions

/// The IRI of our function, which is under Obrys's namespace and is read from the generated module of Obrys.Domain.
[<Literal>]
let FunctionIri = Obrys.Domain.Namespaces.EncodeForUri

/// The IRI the engine reads as the XPath form of the built-in.
[<Literal>]
let XPathIri = "http://www.w3.org/2005/xpath-functions#encode-for-uri"

/// The engine's built-in factory also reads this IRI, in any letter case, as the built-in.
[<Literal>]
let SparqlNamespaceIri = "http://www.w3.org/ns/sparql#ENCODE_FOR_URI"

/// Whether an IRI is one the engine reads as the built-in.
let isBuiltInIri (iri: string) : bool =
    iri = XPathIri || String.Equals(iri, SparqlNamespaceIri, StringComparison.OrdinalIgnoreCase)

let private isUnreserved (c: char) : bool =
    (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c = '-' || c = '_' || c = '.' || c = '~'

/// fn:encode-for-uri over a string. The text is encoded as UTF-8 and every byte outside A-Z a-z 0-9 - _ . ~ becomes %XX with upper-case hex. A lone surrogate becomes U+FFFD.
let encode (text: string) : string =
    let bytes = UTF8Encoding(false, false).GetBytes text
    // Called once for each solution a query evaluates, so one local builder stands in for a string for each byte.
    let builder = StringBuilder(bytes.Length * 3)

    for b in bytes do
        if isUnreserved (char b) then
            builder.Append(char b) |> ignore
        else
            builder.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture)) |> ignore

    builder.ToString()

let private xsdString = "http://www.w3.org/2001/XMLSchema#string"
let private rdfLangString = "http://www.w3.org/1999/02/22-rdf-syntax-ns#langString"

/// The text of an argument, or why it is not a string. A string is a simple literal, an xsd:string literal or a language-tagged one.
let argumentText (argument: INode | null) : Result<string, string> =
    match argument with
    | null -> Error "encode-for-uri of an unbound value"
    | :? ILiteralNode as literal ->
        // The engine's own ENCODE_FOR_URI gives a literal with no text, and that may reach a nested call.
        match Option.ofObj literal.Value, Option.ofObj literal.DataType |> Option.map (fun datatype -> datatype.AbsoluteUri) with
        | None, _ -> Error "encode-for-uri of a literal with no text"
        | Some text, None -> Ok text
        | Some text, Some datatype when datatype = xsdString || datatype = rdfLangString -> Ok text
        | Some _, Some datatype -> Error("encode-for-uri needs a string literal, got datatype " + datatype)
    | _ -> Error "encode-for-uri needs a literal"

/// The function as an expression. The engine has no processor method for an extension function, so Accept evaluates the argument through the processor it is given and computes the result here. That serves any processor whose result is an IValuedNode, which the engine's own is.
[<Sealed>]
type EncodeForUriFunction(inner: ISparqlExpression) =
    member _.Inner: ISparqlExpression = inner

    interface ISparqlExpression with
        member _.Accept<'TResult, 'TContext, 'TBinding>(processor: ISparqlExpressionProcessor<'TResult, 'TContext, 'TBinding>, context: 'TContext, binding: 'TBinding) : 'TResult =
            match box processor with
            | :? ISparqlExpressionProcessor<IValuedNode, 'TContext, 'TBinding> as valued ->
                let argument = inner.Accept(valued, context, binding)

                // A type error is how the engine learns an expression has no value. BIND turns it into unbound and FILTER drops the row.
                match argumentText (box argument :?> INode | null) with
                | Ok text -> unbox<'TResult> (box (StringNode(encode text)))
                | Error reason -> raise (RdfQueryException reason)
            | _ -> raise (NotSupportedException("The function needs a processor that returns IValuedNode, got " + processor.GetType().FullName))

        // A visitor has no hook for an extension function either, and UnknownFunction is the node that carries a function IRI and its arguments.
        member _.Accept<'T>(visitor: ISparqlExpressionVisitor<'T>) : 'T =
            visitor.VisitUnknownFunction(UnknownFunction(Uri FunctionIri, inner))

        // The engine reads the variables to place filters and binds. An empty list passes 158 of 262 cases.
        member _.Variables: IEnumerable<string> = inner.Variables
        member _.Type: SparqlExpressionType = SparqlExpressionType.Function
        member _.Functor: string = FunctionIri
        member _.Arguments: IEnumerable<ISparqlExpression> = Seq.singleton inner
        member _.Transform(transformer: IExpressionTransformer) : ISparqlExpression = EncodeForUriFunction(transformer.Transform inner)
        member _.CanParallelise: bool = inner.CanParallelise

    override _.ToString() : string = "<" + FunctionIri + ">(" + string inner + ")"

/// The factory a parser asks for the function's IRI.
[<Sealed>]
type EncodeForUriFactory() =
    interface ISparqlCustomExpressionFactory with
        member _.TryCreateExpression(iri: Uri, arguments: List<ISparqlExpression>, _scalarArguments: Dictionary<string, ISparqlExpression>, expression: byref<ISparqlExpression>) : bool =
            if iri.AbsoluteUri <> FunctionIri then
                // An out parameter must be given a value. The engine does not read it when the result is false.
                expression <- Unchecked.defaultof<ISparqlExpression>
                false
            elif arguments.Count <> 1 then
                raise (RdfParseException("Incorrect number of arguments for <" + FunctionIri + ">, expected 1"))
            else
                expression <- EncodeForUriFunction(arguments[0])
                true

        member _.AvailableExtensionFunctions: IEnumerable<Uri> = Seq.singleton (Uri FunctionIri)
        member _.AvailableExtensionAggregates: IEnumerable<Uri> = Seq.empty

let private gate = obj ()
let mutable private registered = false

/// Registers the function with the engine, once for the process. The engine's list of factories has no lock and no removal, and a factory given to one parser is not passed on to an update's parser or to an EXISTS parsed inside an expression, so the registration is global. Every caller that parses must call this first, and the first call finishes before any other parse starts.
let ensureRegistered () : unit =
    lock gate (fun () ->
        if not registered then
            SparqlExpressionFactory.AddCustomFactory(EncodeForUriFactory())
            registered <- true)

/// How many of the engine's global factories are ours. One, once the function is registered, and never more.
let registeredFactoryCount () : int =
    SparqlExpressionFactory.Factories |> Seq.filter (fun factory -> factory :? EncodeForUriFactory) |> Seq.length
