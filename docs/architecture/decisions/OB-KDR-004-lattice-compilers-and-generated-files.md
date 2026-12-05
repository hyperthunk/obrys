<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-KDR-004: LATTICE's compilers run at design time from the pinned release, and their output is committed

**Status:** Accepted, 2026-12-04
**Date:** 2026-12-04
**Related:** [OB-KDR-002](OB-KDR-002-repository-layout-and-toolchain.md), whose decision 5 this record extends

## Context

LATTICE's layers are configured with profiles, and its compilers turn a project's applied ontology and profiles into SPARQL, SHACL and declarative files that a runtime executes. The compilers are written in Python. Obrys runs on .NET, and its ontology and profiles are its own, so nothing LATTICE publishes holds the compiled files Obrys needs.

## Decision

1. **Obrys runs LATTICE's compilers itself**, at design time, through a mise task, over its own ontology and profiles. No compiler is ported to .NET.
2. **The compilers come from the release `lattice.pin` names.** The fetch of OB-KDR-002's decision 5 is LATTICE's whole tree at that tag, and the compilers are installed from the fetched folder. One pin covers the ontologies and the compilers that read them.
3. **The generated files are committed**, in a folder that holds nothing written by hand. A check regenerates them and fails where a byte differs.
4. **Python is a developer tool, never a runtime dependency.** The .NET build, the tests of the built application and the running application need no Python.

## Consequences

- A change to a generated query is seen in review, and the conformance run on the .NET engine tests the files that ship.
- A developer who changes the ontology or a profile needs Python at the version LATTICE's compilers require. A developer who changes .NET code alone does not.
- Moving the pin can change generated files with no change to Obrys's inputs. The check shows it, and the commit that moves the pin carries the regenerated files.
- Obrys depends on the compilers running outside a LATTICE checkout, which LATTICE has planned to test and has not yet shown.

## Alternatives considered

- **Compilers ported to .NET.** Two implementations to keep in agreement, with no gain at run time.
- **Generating in every build, with nothing committed.** Python in every build, and a changed query is invisible in review.
- **Compilers published as packages.** A second version to keep in step with the ontologies, and release work in LATTICE that the fetch makes unnecessary.

## Addendum, 2026-12-05: narrowed for Eligibility

Accepted by the maintainer, 2026-12-05, with [OB-KDR-007](OB-KDR-007-eligibility-evaluated-at-run-time.md). Eligibility criteria arise while the application runs, so they are evaluated by a plan and an evaluator written in F#. The compilers still run at design time, for fixture profiles, and their committed output is the oracle the evaluator is tested against and not what a deployment runs. Decisions 2 to 4 stand. Decision 1's "no compiler is ported to .NET" stands for the compilers.
