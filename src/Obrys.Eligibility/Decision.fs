// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Eligibility

open System
open System.Collections.Generic

/// Why a decision is Undetermined, each named as LATTICE's executable diagnostics name it.
type Reason =
    /// The question offers no candidate.
    | MissingCandidate
    /// The question offers more than one candidate, and no reading of several is defined.
    | SeveralCandidates
    /// The candidate is not a member of the scheme the condition's contract resolved to.
    | OutsideScheme
    /// Under hierarchical match, the candidate stands strictly above an excluded concept (L11).
    | AboveExclusion
    /// Under hierarchical match, no member of the resolved scheme has a link of the condition's relation to another member, and the condition does not name the candidate (L14).
    | NoHierarchy
    /// The contract has bindings, none applies at the time and in the scopes given, and no scheme is bound as a fallback (L9, L12).
    | NoApplicableBinding

    /// The IRI of the diagnostic in LATTICE's executable namespace.
    member this.Iri: string =
        Names.executable
        + match this with
          | MissingCandidate -> "MissingCandidate"
          | SeveralCandidates -> "SeveralCandidates"
          | OutsideScheme -> "OutsideScheme"
          | AboveExclusion -> "AboveExclusion"
          | NoHierarchy -> "NoHierarchy"
          | NoApplicableBinding -> "NoApplicableBinding"

/// A decision for one condition and one question, with the facts it read. Undetermined names its reason.
type Decision =
    | Permitted of evidence: Fact list
    | Denied of evidence: Fact list
    | Undetermined of reason: Reason * evidence: Fact list

    /// The facts the decision read.
    member this.Evidence: Fact list =
        match this with
        | Permitted evidence
        | Denied evidence
        | Undetermined(_, evidence) -> evidence

    /// Reads the decision from C#, one function for each case.
    member this.Match<'T>(permitted: Func<IReadOnlyList<Fact>, 'T>, denied: Func<IReadOnlyList<Fact>, 'T>, undetermined: Func<Reason, IReadOnlyList<Fact>, 'T>) : 'T =
        match this with
        | Permitted evidence -> permitted.Invoke(List.toArray evidence)
        | Denied evidence -> denied.Invoke(List.toArray evidence)
        | Undetermined(reason, evidence) -> undetermined.Invoke(reason, List.toArray evidence)

/// Why no plan was built for a condition. A refusal decides no candidate.
type Refusal =
    /// The condition names no match strategy.
    | NoMatchStrategy of condition: Term
    /// The condition's match strategy is not one this plan decides, exact, set or hierarchical.
    | UnsupportedStrategy of condition: Term * strategy: Term
    /// The condition declares a wildcard policy other than NoWildcard.
    | UnsupportedWildcard of condition: Term * policy: Term
    /// The condition names neither a required nor an excluded concept.
    | NoConcepts of condition: Term
    /// A property that takes one value has several on this subject.
    | SeveralValues of subject: Term * property: Term * values: Term list
    /// A value could not be read as the type its property takes, for example a time with no zone.
    | UnreadableValue of fact: Fact
    /// The condition walks a relation that is neither skos:broader nor declared a sub-property of it.
    | UnknownRelation of condition: Term * relation: Term
    /// The condition needs its scheme and names no scheme contract.
    | NoContract of condition: Term
    /// The contract has neither a scheme binding nor a bound scheme.
    | NoScheme of contract: Term
    /// Several bindings of the contract apply and none has scopes that are a strict superset of the others'.
    | ConflictingBindings of contract: Term * bindings: Term list
    /// Under hierarchical match, the scheme's relation holds a cycle through this member, among the members alone (L9). A condition that matches by equality is evaluated on such a scheme, with the warning CycleAmongMembers.
    | Cycle of scheme: Term * relation: Term * through: Term

/// What a plan found in the graph that no decision reads, for the application to show. A warning never changes a decision.
type Warning =
    /// A link of the walked relation with one end a member of the resolved scheme and the other outside its members or not an IRI, which the plan ignored (OB-KDR-007, addendum of 2026-12-06).
    | IgnoredLink of link: Fact
    /// The scheme's relation holds a cycle through this member, among the members alone, under a condition that matches by equality and so never walks it. Under hierarchical match the same cycle is the refusal Cycle (L9).
    | CycleAmongMembers of scheme: Term * relation: Term * through: Term

    /// Reads the warning from C#, one function for each case.
    member this.Match<'T>(ignoredLink: Func<Fact, 'T>, cycleAmongMembers: Func<Term, Term, Term, 'T>) : 'T =
        match this with
        | IgnoredLink link -> ignoredLink.Invoke link
        | CycleAmongMembers(scheme, relation, through) -> cycleAmongMembers.Invoke(scheme, relation, through)
