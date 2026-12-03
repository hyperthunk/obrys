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
| OB-2 | the solution and its four projects with their test projects, the SDK pin, central package versions with lock files, the web layer chosen by a decision record, and build and test in continuous integration | `dotnet build` and `dotnet test` pass on a clean checkout, on Linux and on Windows | PDD-01 answered |
| OB-3 | LATTICE at a pinned release: the tag in `lattice.pin`, a fetch into a folder git ignores, and the ontologies loaded through the catalog with no network fetch | a test loads the substrate's ontologies from the fetched folder with the network refused | OB-2 |
| OB-4 | the first vertical slice: an applied ontology for an application, a technology and their classifications, one library clause of a standard, one Eligibility profile with an evidence binding, and the three decision values over twenty invented assets | a test evaluates the profile and finds the expected Permitted, Denied and Undetermined subjects, with the evidence each decision read | OB-3 |
| OB-5 | the assets and the standard of OB-4 shown on pages rendered on the server, read only | a test requests each page and finds each asset's decision on it | OB-4, OB-2 |

## Order

OB-1 first, then OB-2 and OB-3, which OB-4 needs. OB-5 follows OB-4. OB-4 is the slice that tests the claim Obrys rests on, so nothing beyond OB-5 is planned until it has been built.

## Questions

**OB-Q1. Which engine evaluates a profile in OB-4?** (a) LATTICE's compiled SPARQL, run on an in-memory engine. (b) An evaluator written in F# against LATTICE's conformance cases. Leaning (a) first, since it needs nothing new and LATTICE's conformance runs say how the engine reads the compiled queries, with (b) considered once (a) has been measured.

**OB-Q2. What does continuous integration run on?** Leaning the hosted runners of the repository's host, on Linux and Windows.
