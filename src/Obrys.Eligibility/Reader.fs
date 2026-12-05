// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Eligibility

open System

/// What the plan reads a graph through. An implementation gives a consistent view, the union of every graph it holds, and gives each term once. It is read while one plan is built and is not expected to change meanwhile.
type IGraphReader =
    /// The values of a property on a subject.
    abstract Objects: subject: Term * property: Term -> Term list
    /// The subjects that hold a value of a property.
    abstract Subjects: property: Term * value: Term -> Term list

/// The time and the binding scopes a condition's scheme contract is resolved for. Both are inputs, and the clock is never read.
type ResolutionContext = { At: DateTimeOffset; Scopes: Set<Term> }
