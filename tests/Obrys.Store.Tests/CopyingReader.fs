// SPDX-License-Identifier: MPL-2.0
/// The eligibility reader as it stood before TD-05 was closed, kept as the oracle of the reader over the engine's indexes. It copies every quad of the dataset through `quads` into an index of its own, so it is detached and immutable, and costs memory and time in proportion to the whole dataset each time one is made.
module internal Obrys.Store.Tests.CopyingReader

open System.Collections.Generic
open Obrys.Eligibility
open Obrys.Store

type private Copy(facts: Fact list) =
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

/// A reader over a copy of the union of every graph of the dataset as it stands now, with each fact once.
let copy (dataset: SparqlEngine.Dataset) : Result<IGraphReader, string> =
    SparqlEngine.quads dataset
    |> Result.map (fun quads ->
        quads
        |> List.map (fun quad ->
            { Subject = EligibilityReader.toEligibility quad.Triple.Subject
              Property = EligibilityReader.toEligibility quad.Triple.Predicate
              Value = EligibilityReader.toEligibility quad.Triple.Object })
        |> List.distinct
        |> Copy
        :> IGraphReader)
