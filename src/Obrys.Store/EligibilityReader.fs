// SPDX-License-Identifier: MPL-2.0
/// The graph reader eligibility reads through (OB-KDR-007, decisions 2 and 3), implemented over the store's dataset, so no type of the engine reaches `Obrys.Eligibility` (OB-KDR-006, decision 1).
module internal Obrys.Store.EligibilityReader

open Obrys.Eligibility

/// A term of the store as a term of eligibility. The two are kept apart, and this is the one place they meet.
let toEligibility (term: SparqlEngine.Term) : Term =
    match term with
    | SparqlEngine.Iri iri -> Iri iri
    | SparqlEngine.Literal(lexical, language, datatype) -> Literal(lexical, language, datatype)
    | SparqlEngine.Blank id -> Blank id

/// A term of eligibility as a term of the store.
let toStore (term: Term) : SparqlEngine.Term =
    match term with
    | Iri iri -> SparqlEngine.Iri iri
    | Literal(lexical, language, datatype) -> SparqlEngine.Literal(lexical, language, datatype)
    | Blank id -> SparqlEngine.Blank id

/// Each term once, in a stated order, so an answer depends on the graph and never on the order of the engine's sets.
let private settled (terms: SparqlEngine.Term list) : Term list =
    terms |> List.map toEligibility |> List.distinct |> List.sort

/// Gives a reader over the union of every graph of the dataset, the default graph and each named one, to a function, with every write held off until the function returns, and gives what it returns. A lookup asks the engine's own indexes and copies what they hold into our own terms, each term once and sorted, so nothing of the dataset is copied whole. An error says a lookup met a stored node that has no term.
///
/// Build a plan inside the function and return it, since a plan holds values of our own and `decide` reads nothing more. The function must not call the store's other entry points, nor this one, which raise `LockRecursionException` at once on the same dataset, and must not keep the reader, which fails once the function has returned.
let withReader (dataset: SparqlEngine.Dataset) (use': IGraphReader -> 'a) : Result<'a, string> =
    SparqlEngine.reading dataset (fun lookups ->
        use'
            { new IGraphReader with
                member _.Objects(subject, property) = lookups.Objects(toStore subject, toStore property) |> settled
                member _.Subjects(property, value) = lookups.Subjects(toStore property, toStore value) |> settled })
