// SPDX-License-Identifier: MPL-2.0
/// The check that refuses a parsed query or update still holding the built-in, an unknown function, a call chosen at run time, a SERVICE, a LOAD, or a property path form the engine evaluates wrongly (OB-KDR-006, decision 6).
///
/// It reads the parsed object, which is what the engine evaluates from, through public members alone. It depends on no option of the engine, since an extension function that is not registered evaluates to unbound with no error, and so does a replacement that was forgotten.
module internal Obrys.Store.Check

open VDS.RDF
open VDS.RDF.Query
open VDS.RDF.Query.Aggregates
open VDS.RDF.Query.Expressions
open VDS.RDF.Query.Expressions.Functions
open VDS.RDF.Query.Expressions.Functions.Sparql
open VDS.RDF.Query.Expressions.Functions.Sparql.Boolean
open VDS.RDF.Query.Expressions.Primary
open VDS.RDF.Query.Paths
open VDS.RDF.Query.Patterns
open VDS.RDF.Update
open VDS.RDF.Update.Commands
open Obrys.Store.EncodeForUri

type private SparqlBuiltIn = VDS.RDF.Query.Expressions.Functions.Sparql.String.EncodeForUriFunction
type private XPathBuiltIn = VDS.RDF.Query.Expressions.Functions.XPath.String.EncodeForUriFunction

/// What a residual hit is. Each refuses the run.
type Reason =
    /// The built-in keyword form, which the engine gets wrong.
    | BuiltInKeyword
    /// The built-in in its XPath form, which the engine also gets wrong.
    | BuiltInXPath
    /// A function the engine does not know, which evaluates to unbound with no error.
    | UnknownFunction of iri: string
    /// A CALL whose function is a built-in IRI. The entry point parses in SPARQL 1.1, which refuses CALL, so the entry point never reaches this. It stays as defence in depth for a caller that parses in the engine's Extended syntax.
    | CallOfBuiltIn
    /// A CALL whose function is chosen at run time, which the check cannot see. Unreachable through the entry point for the same reason.
    | ComputedCall
    /// A SERVICE, which would send the query to a remote endpoint (threat T3).
    | Service
    /// A LOAD, which would fetch a remote document (threat T3).
    | Load
    /// A negated property set in a path, which the engine evaluates wrongly with a constant at either end (the property path spike's D2).
    | PathNegatedSet
    /// The zero-or-one form of a path, which the engine evaluates with the wrong number of rows when its start is bound by an earlier pattern (D5) and wrongly with a value bound by VALUES (D3, D6).
    | PathZeroOrOne
    /// An alternative inside a path, which the engine evaluates with the wrong number of rows when its start is bound by an earlier pattern (D5).
    | PathAlternative

/// A reason and where in the query or update it was found.
type Hit = { Reason: Reason; Path: string }

let describe (hit: Hit) : string =
    let what =
        match hit.Reason with
        | BuiltInKeyword -> "the built-in ENCODE_FOR_URI"
        | BuiltInXPath -> "the built-in XPath encode-for-uri"
        | UnknownFunction iri -> sprintf "the unknown function <%s>" iri
        | CallOfBuiltIn -> "a CALL of a built-in IRI"
        | ComputedCall -> "a CALL whose function is computed"
        | Service -> "a SERVICE"
        | Load -> "a LOAD"
        | PathNegatedSet -> "a negated property set in a path"
        | PathZeroOrOne -> "the zero-or-one form of a path"
        | PathAlternative -> "an alternative in a path"

    sprintf "%s at %s" what hit.Path

/// The terms of a GROUP BY or ORDER BY, each holding the next as its child.
let private chain (first: 'T | null) (child: 'T -> 'T | null) : 'T list =
    List.unfold (fun (current: 'T | null) -> current |> Option.ofObj |> Option.map (fun found -> found, child found)) first

/// The expression of a filter, which is absent where there is no filter.
let private filterExpression (filter: VDS.RDF.Query.Filters.ISparqlFilter | null) : ISparqlExpression | null =
    match filter with
    | null -> null
    | found -> found.Expression

/// The path forms the engine evaluates wrongly, in a path and in every path inside it. Plain properties, an inverse, a sequence, and the zero-or-more and one-or-more forms are allowed.
let rec private pathForms (path: string) (candidate: ISparqlPath | null) : Hit list =
    match candidate with
    | null -> []
    | found ->
        match found with
        | :? NegatedSet -> [ { Reason = PathNegatedSet; Path = path } ]
        | :? ZeroOrOne as zeroOrOne -> { Reason = PathZeroOrOne; Path = path } :: pathForms path zeroOrOne.Path
        | :? AlternativePath as alternative -> { Reason = PathAlternative; Path = path } :: (pathForms path alternative.LhsPath @ pathForms path alternative.RhsPath)
        | :? BaseUnaryPath as unary -> pathForms path unary.Path
        | :? BaseBinaryPath as binary -> pathForms path binary.LhsPath @ pathForms path binary.RhsPath
        | _ -> []

let rec private expression (path: string) (candidate: ISparqlExpression | null) : Hit list =
    match candidate with
    | null -> []
    | found ->
        let here =
            match found with
            | :? SparqlBuiltIn -> [ { Reason = BuiltInKeyword; Path = path } ]
            | :? XPathBuiltIn -> [ { Reason = BuiltInXPath; Path = path } ]
            | :? UnknownFunction as unknown -> [ { Reason = UnknownFunction unknown.Functor; Path = path } ]
            | :? CallFunction as call ->
                // CALL names its function at run time. A constant IRI can be checked and anything else cannot. The entry point parses in SPARQL 1.1, which refuses CALL, so this is unreachable through it and stays as defence in depth.
                match Seq.tryHead call.Arguments with
                | Some(:? ConstantTerm as constant) ->
                    match constant.Node with
                    | :? IUriNode as iri when isBuiltInIri iri.Uri.AbsoluteUri -> [ { Reason = CallOfBuiltIn; Path = path } ]
                    | :? IUriNode -> []
                    | _ -> [ { Reason = ComputedCall; Path = path } ]
                | _ -> [ { Reason = ComputedCall; Path = path } ]
            | _ -> []

        let inside =
            match found with
            | :? GraphPatternTerm as term -> pattern (path + "/graph pattern") term.Pattern
            | :? ExistsFunction as exists -> pattern (path + (if exists.MustExist then "/EXISTS" else "/NOT EXISTS")) exists.Pattern
            | :? AggregateTerm as term -> aggregate (path + "/aggregate") term.Aggregate
            | _ -> found.Arguments |> Seq.toList |> List.collect (expression (path + "/" + found.GetType().Name))

        here @ inside

and private aggregate (path: string) (candidate: ISparqlAggregate | null) : Hit list =
    match candidate with
    | null -> []
    | found ->
        let name = path + "/" + found.GetType().Name
        expression name found.Expression @ (found.Arguments |> Seq.toList |> List.collect (expression name))

and private pattern (path: string) (graphPattern: GraphPattern) : Hit list =
    let service = if graphPattern.IsService then [ { Reason = Service; Path = path } ] else []

    let triples =
        graphPattern.TriplePatterns
        |> Seq.toList
        |> List.collect (fun triplePattern ->
            match triplePattern with
            | :? BindPattern as bind -> expression (path + "/BIND") bind.AssignExpression
            // The entry point parses in SPARQL 1.1, which refuses LET, so this is unreachable through it. It stays as defence in depth for a caller that parses in the engine's Extended syntax.
            | :? LetPattern as assignment -> expression (path + "/LET") assignment.AssignExpression
            | :? PropertyPathPattern as pathPattern -> pathForms (path + "/path") pathPattern.Path
            | :? FilterPattern as filter -> expression (path + "/FILTER") (filterExpression filter.Filter)
            | :? SubQueryPattern as sub -> query (path + "/subquery") sub.SubQuery
            | _ -> [])

    let unplaced = graphPattern.UnplacedAssignments |> Seq.toList |> List.collect (fun assignment -> expression (path + "/BIND (unplaced)") assignment.AssignExpression)
    let filter = expression (path + "/FILTER (pattern level)") (filterExpression graphPattern.Filter)
    let children = graphPattern.ChildGraphPatterns |> Seq.toList |> List.collect (pattern (path + "/{}"))
    service @ triples @ unplaced @ filter @ children

and private query (path: string) (parsed: SparqlQuery) : Hit list =
    let projections =
        parsed.Variables
        |> Seq.toList
        |> List.collect (fun variable ->
            let at = sprintf "%s/projection ?%s" path variable.Name

            if variable.IsAggregate then aggregate at variable.Aggregate
            elif variable.IsProjection then expression at variable.Projection
            else [])

    let where = Option.ofObj parsed.RootGraphPattern |> Option.map (pattern (path + "/WHERE")) |> Option.defaultValue []
    let groups = chain parsed.GroupBy (fun term -> term.Child) |> List.collect (fun term -> expression (path + "/GROUP BY") term.Expression)
    let having = expression (path + "/HAVING") (filterExpression parsed.Having)
    let orders = chain parsed.OrderBy (fun term -> term.Child) |> List.collect (fun term -> expression (path + "/ORDER BY") term.Expression)
    projections @ where @ groups @ having @ orders

/// Every residual hit in a parsed query, in a sub-query, an EXISTS or a nested pattern as well.
let checkQuery (parsed: SparqlQuery) : Hit list = query "query" parsed

/// Every residual hit in a parsed update, and a LOAD.
let checkUpdate (parsed: SparqlUpdateCommandSet) : Hit list =
    parsed.Commands
    |> Seq.toList
    |> List.mapi (fun index command ->
        let path = sprintf "command %d" index

        match command with
        | :? LoadCommand -> [ { Reason = Load; Path = path } ]
        | :? InsertCommand as insert -> pattern path insert.WherePattern
        | :? DeleteCommand as delete -> pattern path delete.WherePattern
        | :? ModifyCommand as modify -> pattern path modify.WherePattern
        | _ -> [])
    |> List.concat
