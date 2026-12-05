<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-KDR-002: Repository layout and toolchain

**Status:** Accepted, 2026-12-03
**Date:** 2026-12-03
**Related:** [OB-KDR-001](OB-KDR-001-licences.md)

## Decision

1. **The roots.** `ontology/` holds the applied ontology. `src/` holds the application's projects and `tests/` one test project for each. `docs/architecture/decisions/` holds decision records and `docs/developer/` the plans, sketches, status records, Validation Packs and registers. `LICENSES/` holds licence texts. A new root, or a new kind of directory, needs an accepted record.
2. **The projects.** `Obrys.Domain` holds the model and the checks and depends on no web or storage library. `Obrys.Store` holds aggregates over a graph held in memory and a system of record. `Obrys.Publication` writes documents for a word processor. `Obrys.Web` is the host and serves pages rendered on the server.
3. **Languages.** F# for the domain, the store and the web host. C# where a library is easier to use from it, which is expected of `Obrys.Publication`. The boundary between the two is a project boundary.
4. **The runtime is .NET 10**, pinned in `global.json`. Package versions are stated centrally and restored from lock files. The `dotnet` command is the entry point for build and test, and nothing else needs installing to build.
5. **LATTICE is used at a pinned release.** `lattice.pin` names the tag. Its ontologies are fetched at that tag into a folder git ignores and resolved through its catalog with no network fetch at run time. No LATTICE file is copied into this repository. The fetch is LATTICE's whole tree at the tag, added at the maintainer's decision on 2026-12-04, so that its compilers can be installed from it (OB-KDR-004).
6. **Вивід holds the knowledge index and the work board**, bound by `vyvid.toml`, which also pins the commit of LATTICE whose registers and terms answer here.
7. **The web host is ASP.NET Core.** The F# layer on it is not chosen by this record.
8. **Decision records are `OB-KDR-nnn`**, and the first unit of work is `foundations`, with slices `OB-n`.

## Consequences

- The domain can later be compiled for another host, such as a browser, since it depends on no web or storage library.
- A developer needs only the .NET SDK to build. Вивід is needed for the index and the board, and not to build or test.
- A second language in one solution asks a contributor to read both, which the project boundary keeps contained.

## Addendum, 2026-12-04: a `tools/` root

Accepted by the maintainer, 2026-12-04. `tools/` holds the scripts a developer or a session runs to set up and check a checkout, such as `tools/cloud-setup.sh`. Nothing under it ships, and nothing under `src/` depends on it.

## Addendum, 2026-12-05: a `spikes/` root

Accepted by the maintainer, 2026-12-05. `spikes/` holds experiments that answer a question before a decision is made, each in a folder with a README that says the question, what was found and when. No spike is in the solution, nothing under `src/` or `tests/` depends on one, and a spike takes none of the repository's build settings or central package versions, so it may use a package no decision record covers. The maintainer decides whether a spike stays once its cases have moved into a test project.

## Addendum, 2026-12-05: Obrys's namespace

Accepted by the maintainer, 2026-12-05. Every IRI Obrys coins is under `https://www.nebularis.org/neuro-semantic/obrys/`, in the form LATTICE's layers use, so a module's terms are at `https://www.nebularis.org/neuro-semantic/obrys/<module>#`. The function of OB-KDR-006 is `https://www.nebularis.org/neuro-semantic/obrys/fn#encode-for-uri`. An IRI is a name and need not resolve. Examples and fixtures use `example.org`.

## Addendum, 2026-12-05: mise as an optional way to get the SDK

Accepted by the maintainer, 2026-12-05. A `mise.toml` at the root names the .NET SDK that `global.json` pins, under `[tools]` and nothing else, so that a developer who uses mise gets that SDK in a shell where mise is active. mise stays optional. Decision 4 holds, `global.json` remains the pin the build obeys, and every command is still a plain `dotnet` command, never a `mise run` task. The file holds no environment, no tasks and no virtual environment, since Obrys has no Python and Вивід is installed outside the checkout.

The version is written twice, in `global.json` and in `mise.toml`, because mise's dotnet backend does not read `global.json`. They are moved together. A mismatch is not silent, since `dotnet` then finds no compatible SDK and stops, so no check compares them. A check is added if the two are found to drift in practice. `tools/cloud-setup.sh` installs the SDK from `global.json` as before and does not use mise.

## Addendum, 2026-12-05: a project for eligibility

Accepted by the maintainer, 2026-12-05. `src/Obrys.Eligibility` holds the decision type, the plan, the evaluator and the reader through which they read a graph, by OB-KDR-007. It references no package and no other project. `Obrys.Store` implements its reader and `Obrys.Application` calls it, so no type of the engine reaches it, and a component LATTICE generates can replace it whole. Its tests are in `tests/Obrys.Eligibility.Tests`.

## Addendum, 2026-12-05: the modules' namespaces

Accepted by the maintainer, 2026-12-05. It narrows the namespace addendum above for the ontology's modules. LATTICE is a neuro-semantic framework and Obrys is an application built on it, so a module of Obrys sits directly under the host and not under `neuro-semantic/`. The scheme and the character that ends a namespace follow LATTICE, which uses `https` and `#`.

| Module | Holds | Namespace | Prefix |
|---|---|---|---|
| `governance` | governing instruments and their clauses | `https://www.nebularis.org/governance#` | `govn` |
| `estate` | an enterprise's data as it bears on architecture | `https://www.nebularis.org/it-asset-management#` | `itam` |

A term is written as, for example, `https://www.nebularis.org/governance#Standard`. The function of OB-KDR-006 keeps its IRI until the maintainer says whether it moves as well.
