<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Foundations: plan

**Unit ID:** `foundations`
**Status:** proposed 2026-12-03, for the maintainer's review.
**Status record:** [foundations.md](../status/foundations.md)
**Decisions:** [OB-KDR-001](../../architecture/decisions/OB-KDR-001-licences.md), [OB-KDR-002](../../architecture/decisions/OB-KDR-002-repository-layout-and-toolchain.md)

## Goal

A repository in which work can be planned, built and checked, and one standard evaluated against a handful of assets from end to end, so that the model's fit is shown before the application grows around it.

## Slices

| Slice | Delivers | Validation | Depends on |
|---|---|---|---|
| OB-1 | the working agreement, the licences, the Вивід binding with LATTICE read at a pinned commit, the two decision records, the registers and this plan | `vyd config` reads the binding with no problem, and `vyd board` lists this unit and its slices | |
| OB-2 | the solution and its projects with their test projects, the SDK pin, central package versions with lock files, the web layer chosen by a decision record, and build and test in continuous integration | `dotnet build` and `dotnet test` pass on a clean checkout, on Linux and on Windows | OB-KDR-003 |
| OB-2a | the skeleton brought to OB-KDR-005 and to OB-KDR-003's addendum: the F# test projects on Expecto and FsCheck 3 with shared generators, a model-based test of the store, the option extensions and the result type in `Obrys.Application`, no null in a public F# signature, and the two checks those records name | `dotnet test` passes on Linux and on Windows, the null check fails on a seeded nullable parameter, and the package check fails on a seeded test package in a source project | OB-2, OB-KDR-005 |
| OB-2b | git hooks that run the quick checks at a commit: the board and the identifiers through `vyd`, the writing rules a tool can check, and the terms that must not be published. One command installs them, and `tools/cloud-setup.sh` installs them in a cloud session, where each new session has a fresh checkout | a commit with a seeded fault of each kind is refused, on a developer's machine and in a cloud session, and a commit in a fresh session's checkout runs the hooks with no step by hand | OB-2 |
| OB-2c | skills composed by Вивід from the domains and carried from LATTICE through the read, committed under `.claude/skills/`. Carried out by the maintainer from the [runbook](ob-2c-skills-runbook.md), since its steps grant trust | `vyd check skills` passes and the generated skills are committed | OB-1 |
| OB-3 | LATTICE at a pinned release: the tag in `lattice.pin`, a fetch of LATTICE's whole tree at that tag into a folder git ignores, the ontologies loaded through the catalog with no network fetch, and a mise task that installs the compilers from the fetched folder (OB-KDR-004) | a test loads the substrate's ontologies from the fetched folder with the network refused, and the persistence compiler's command runs from the install | OB-2 |
| OB-3a | the store on dotNetRDF, by OB-KDR-006: `dotNetRdf.Core` in `Obrys.Store` alone with the central pin of AngleSharp, a function of our own registered in place of `ENCODE_FOR_URI`, the replacement of the built-in where the engine's tokeniser finds it, the check that refuses a query still holding the built-in or an unknown function, and one function that is the only caller of the engine | the cases of the two spikes run as tests in `tests/Obrys.Store.Tests` and pass, a test fails if any other project names a type of the engine, and the workflow passes on Linux and on Windows | OB-2a, OB-KDR-006 |
| OB-4 | the first vertical slice: an applied ontology for an application, a technology and their classifications, one library clause of a standard, one Eligibility profile with an evidence binding, and the three decision values over twenty invented assets | a test evaluates the profile and finds the expected Permitted, Denied and Undetermined subjects, with the evidence each decision read | OB-3, OB-3a |
| OB-5 | the assets and the standard of OB-4 shown on pages rendered on the server, read only | a test requests each page and finds each asset's decision on it | OB-4, OB-2 |

## Order

OB-1 first, then OB-2 and OB-3, which OB-4 needs. OB-5 follows OB-4. OB-4 is the slice that tests the claim Obrys rests on, so nothing beyond OB-5 is planned until it has been built.

## Questions

**OB-Q1. Which engine evaluates a profile in OB-4?** Answered by [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md), Accepted 2026-12-05, as option (a). (a) LATTICE's compiled SPARQL, run on an in-memory engine. (b) An evaluator written in F# against LATTICE's conformance cases. Leaning (a) first, since it needs nothing new and LATTICE's conformance runs say how the engine reads the compiled queries, with (b) considered once (a) has been measured.

**OB-Q2. What does continuous integration run on?** Leaning the hosted runners of the repository's host, on Linux and Windows.

**OB-Q3. How does Obrys get a correct `ENCODE_FOR_URI` from dotNetRDF?** Answered by OB-KDR-006, Accepted 2026-12-05: a function of our own registered with the engine, the built-in replaced where the engine's tokeniser finds it, a check that refuses what is left, and a correction offered to dotNetRDF. dotNetRDF 3.5.2 returns a literal with no text for it, and its source still does at commit `2dba3ad` of 2026-11-15, where `ProcessEncodeForUriFunction` in `BaseExpressionProcessor.cs` passes the encoded text as the language tag and encodes with a method that leaves `/` and `:` alone. LATTICE's generated SPARQL calls the function to name a graph from a root and to mint an IRI from a value, so a query that uses it writes to the wrong graph or mints the wrong IRI on this engine. The engine's expression processor is internal and cannot be replaced. (a) A function of our own, registered with the engine under an IRI, and every query passed through one place in `Obrys.Store` that replaces the call before it runs, on the parsed expression and never on the text. (b) A correction offered to dotNetRDF, and the version pinned once it is released. (c) For a write whose root is a parameter, the store computes the graph's IRI and passes it in, which does nothing for a value read from data. Leaning (a) now with a test taken from LATTICE's probe, and (b) beside it, with (a) removed when a release carries the correction. OB-4 waits on this where its queries use the function.

**OB-Q5. Which load driver?** One written in F# on the framework's HTTP client keeps the dependency rule. A third-party driver gives more for a decision record's cost. To be answered when the harness is planned, after OB-5.

**OB-Q7. Which skills of its own does Obrys need?** It takes Вивід's domains for the general ones.

**OB-Q4. Which of dotNetRDF's other departures from SPARQL 1.1 can reach Obrys?** LATTICE records them in its store findings, among them a guard that passes when it should not. Before OB-4 runs a compiled write on this engine, each finding is read against the queries OB-4 runs, and a query that meets one is either not run on this engine or run in a form LATTICE has shown all its engines agree on.

**OB-Q8. Is the applied ontology a literate specification, built by LATTICE's extractor?** Raised by the maintainer 2026-12-05. The [OB-4 sketch](../sketches/ob-4-first-vertical-slice.md), question 1, holds the options and what the extractor needs first.
