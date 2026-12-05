// SPDX-License-Identifier: MPL-2.0
/// The graph reader eligibility reads through (OB-KDR-007, decisions 2 and 3), implemented over the store's dataset, so no type of the engine reaches `Obrys.Eligibility` (OB-KDR-006, decision 1).
module internal Obrys.Store.EligibilityReader

open System.Collections.Generic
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

/// An index of facts, held whole, so what it answers does not change after it is made.
type private Snapshot(facts: Fact list) =
    let index (key: Fact -> Term * Term) (value: Fact -> Term) : IReadOnlyDictionary<Term * Term, Term list> =
        facts
        |> List.groupBy key
        |> List.map (fun (found, group) -> found, group |> List.map value |> List.distinct |> List.sort)
        |> readOnlyDict

    let bySubject = index (fun fact -> fact.Subject, fact.Property) (fun fact -> fact.Value)
    let byValue = index (fun fact -> fact.Property, fact.Value) (fun fact -> fact.Subject)

    let find (lookup: IReadOnlyDictionary<Term * Term, Term list>) (key: Term * Term) : Term list =
        match lookup.TryGetValue key with
        | true, found -> found
        | _ -> []

    interface IGraphReader with
        member _.Objects(subject, property) = find bySubject (subject, property)
        member _.Subjects(property, value) = find byValue (property, value)

/// A reader over the union of every graph of the dataset as it stands now, the default graph and each named one, with each fact once. A change made to the dataset afterwards is not seen, so a plan reads one consistent view.
let snapshot (dataset: SparqlEngine.Dataset) : Result<IGraphReader, string> =
    SparqlEngine.quads dataset
    |> Result.map (fun quads ->
        quads
        |> List.map (fun quad ->
            { Subject = toEligibility quad.Triple.Subject
              Property = toEligibility quad.Triple.Predicate
              Value = toEligibility quad.Triple.Object })
        |> List.distinct
        |> Snapshot
        :> IGraphReader)
