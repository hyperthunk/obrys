// SPDX-License-Identifier: MPL-2.0
/// The store's RDF terms, public in a module apart from the engine so a caller can say what a named write changes (OB-KDR-008, answer 42). A term of the engine never leaves the store, and a term here holds no object of it. Eligibility keeps its own term type, and the two meet in one place in `SparqlEngine` (TD-09).
module Obrys.Store.Terms

/// An RDF term. A literal's datatype is absent for a simple literal, an xsd:string literal and a language-tagged one. A blank node is read back from a dataset with no log, and is refused at every door of one with a log (answer 43).
type Term =
    | Iri of string
    | Literal of lexical: string * language: string option * datatype: string option
    | Blank of string

type Triple = { Subject: Term; Predicate: Term; Object: Term }

/// A triple and the graph it is in, which is absent for the default graph. A dataset with a log refuses the default graph (answer 44).
type Quad = { Graph: string option; Triple: Triple }
