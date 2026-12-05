// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Eligibility

/// An RDF term, in this project's own types, so that nothing here names a type of an RDF library (OB-KDR-002, addendum of 2026-12-05). A literal's datatype is absent for a simple literal, an xsd:string literal and a language-tagged one.
type Term =
    | Iri of string
    | Literal of lexical: string * language: string option * datatype: string option
    | Blank of string

/// A fact read from a graph, as subject, property and value. A decision carries the facts it read as its evidence.
type Fact = { Subject: Term; Property: Term; Value: Term }

/// The IRIs the plan and the evaluator read, each taken from LATTICE's Eligibility, Vocabulary and Foundation layers and its executable diagnostics, or from SKOS, RDFS and XSD. Nothing here is coined by Obrys.
module internal Names =

    let private elg = "https://www.nebularis.org/neuro-semantic/lattice/eligibility#"
    let private voc = "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#"
    let private fnd = "https://www.nebularis.org/neuro-semantic/lattice/foundation#"
    let private skos = "http://www.w3.org/2004/02/skos/core#"
    let private rdfs = "http://www.w3.org/2000/01/rdf-schema#"
    let private xsd = "http://www.w3.org/2001/XMLSchema#"

    /// The namespace of LATTICE's executable diagnostics, which name the reasons for Undetermined.
    let executable = "https://www.nebularis.org/neuro-semantic/lattice/executable#"

    let matchStrategy = Iri(elg + "matchStrategy")
    let exactMatch = Iri(elg + "ExactMatch")
    let setMembership = Iri(elg + "SetMembership")
    let hierarchicalMatch = Iri(elg + "HierarchicalMatch")
    let wildcardSemantics = Iri(elg + "wildcardSemantics")
    let noWildcard = Iri(elg + "NoWildcard")
    let requiredConcept = Iri(elg + "requiredConcept")
    let excludedConcept = Iri(elg + "excludedConcept")
    let hierarchyRelation = Iri(elg + "hierarchyRelation")
    let constrainedByContract = Iri(elg + "constrainedByContract")
    let negated = Iri(elg + "negated")

    let boundScheme = Iri(voc + "boundScheme")
    let forContract = Iri(voc + "forContract")
    let bindsScheme = Iri(voc + "bindsScheme")
    let bindingScope = Iri(voc + "bindingScope")
    let closesBinding = Iri(voc + "closesBinding")
    let closedAt = Iri(voc + "closedAt")

    let hasTemporalScope = Iri(fnd + "hasTemporalScope")
    let validFrom = Iri(fnd + "validFrom")
    let validTo = Iri(fnd + "validTo")

    let inScheme = Iri(skos + "inScheme")
    let broader = Iri(skos + "broader")
    let subPropertyOf = Iri(rdfs + "subPropertyOf")

    let xsdBoolean = xsd + "boolean"
    let xsdDateTime = xsd + "dateTime"
