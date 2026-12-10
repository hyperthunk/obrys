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

A term is written as, for example, `https://www.nebularis.org/governance#Standard`. This addendum left the function of OB-KDR-006 at its IRI, and the addendum below moves it.

## Addendum, 2026-12-05: the function's IRI, and one statement of the base

Accepted by the maintainer, 2026-12-05. Obrys is an application and not part of LATTICE's `neuro-semantic` namespace, so the function of OB-KDR-006 moves from `https://www.nebularis.org/neuro-semantic/obrys/fn#encode-for-uri` to `https://www.nebularis.org/obrys/fn#encode-for-uri`. This replaces the form of the first namespace addendum above, in which every IRI sat under `neuro-semantic/obrys/`.

No IRI of ours is written in code. The base, `https://www.nebularis.org/`, is stated once, as the MSBuild property `ObrysBaseIri` in `Directory.Build.props`. It is build-time configuration, since an IRI is a name fixed for a release and data written under one base must not be read under another by changing a run-time setting. `Obrys.Domain` writes the module `Obrys.Domain.Namespaces` into its intermediate output folder at build, with the base, the function's namespace and IRI, and the namespaces and prefixes of the two modules above. The file is never committed, and every project that needs one of our IRIs reads it there. `Obrys.Domain` is the lowest project that `Obrys.Store` and `Obrys.Application` may reference. `Obrys.Eligibility` names only LATTICE's terms and needs none of it. A test in `tests/Obrys.Store.Tests` fails on a file under `src/` that writes the host outside LATTICE's namespaces, and another pins the function's IRI, so a change of base is seen as a decision.

## Addendum, 2026-12-07: a project for the log's interface and one for each database

Asked for by the maintainer, 2026-12-07, and decided as answer 42 of OB-KDR-008. Two projects join `src/`, with a test project for each under `tests/`.

- **`Obrys.Store.Log`** holds the log's interface, its row and position types, its caps and its refusals. It references no project and no package beyond the language's core library.
- **`Obrys.Store.Sqlite`** implements the interface over SQLite. It references `Obrys.Store.Log` and the database's driver, and nothing else of ours.

`Obrys.Store` references `Obrys.Store.Log`. `Obrys.Application` will reference each database project and choose one by configuration, from OB-3c3. A database project never references `Obrys.Store` or the engine, even transitively, and a layer test in `tests/Obrys.Store.Tests` holds that. Each further database, PostgreSQL in OB-3f and SQL Server in OB-3k, adds one project of the same shape and no addendum of its own.


## Addendum, 2026-12-10: the SDK is pinned exactly

Accepted by the maintainer, 2026-12-10. `global.json` names one SDK version and sets `rollForward` to `disable`, so a build uses that SDK or stops. Until now it allowed the latest patch. An SDK brings versions of packages a web project references implicitly, and the lock files record them, so a new patch of the SDK made a locked restore fail on a commit that changed nothing. That happened on 2026-12-10, when SDK 10.0.405 asked for `Microsoft.AspNetCore.App.Internal.Assets` 10.0.16 against a lock file holding 10.0.15.

An SDK patch now arrives in one commit that moves `global.json` and `mise.toml` together and regenerates the lock files with `dotnet restore --force-evaluate`. The cost is that a security patch of the SDK waits for that commit, so we move the pin when a patch is released. The pin moved to 10.0.405 with this addendum.

## Addendum, 2026-12-10: which framework versions Obrys supports

Accepted by the maintainer, 2026-12-10. Three versions are told apart. The SDK builds Obrys and is ours alone, pinned exactly (the addendum above). The target framework is what the code compiles against. The runtime patch is what a deployment runs.

1. **Obrys supports what CI builds and tests, and nothing else.** A version no job runs is not supported, whatever might work.
2. **Obrys targets one long-term support release of .NET at a time**, today `net10.0`. It moves to the next long-term support release when that arrives, with a short period in which CI tests both, and does not target the releases between. The lower bound is therefore the long-term support release we target while its vendor supports it, and the upper bound is the same release until the next is tested.
3. **Obrys is framework-dependent, and a deployment supplies the runtime.** We do not ship the runtime, in a container or self-contained. Whoever ships a runtime answers for its supply chain to those who run it, and that is an assurance we cannot give.
4. **The lowest runtime patch supported is the one the lock files hold**, 10.0.16 on the day of this addendum. A deployment may run any later patch of the same major version, which the runtime's default roll forward takes, and should, since patches carry security fixes. The deployment documentation states the floor when it is written.

A second target beside the first doubles each build and each lock file, and gives a deployer of an application nothing. This is reopened if a project of Obrys is published as a package others compile against, for that project alone.
