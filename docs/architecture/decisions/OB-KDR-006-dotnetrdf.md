<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-KDR-006: dotNetRDF holds the graph in memory and runs LATTICE's compiled SPARQL

**Status:** Proposed, 2026-12-05
**Date:** 2026-12-05
**Related:** [OB-KDR-002](OB-KDR-002-repository-layout-and-toolchain.md), [OB-KDR-004](OB-KDR-004-lattice-compilers-and-generated-files.md), [OB-KDR-005](OB-KDR-005-testing.md)
**Answers:** OB-Q1 and OB-Q3 of the [foundations plan](../../developer/plans/foundations.md)

## Context

OB-KDR-004 has Obrys run LATTICE's compilers at design time and commit the SPARQL and SHACL they write. Something on .NET must then parse RDF, hold a dataset and evaluate SPARQL 1.1 queries and updates. `AGENTS.md` makes a package in a source project a decision that names its publisher, its maintainers, its transitive packages and its advisory history.

## Decision

1. **`dotNetRdf.Core` is the RDF library and the SPARQL engine**, referenced by `Obrys.Store` alone. No other project names a type of it, so the engine can be replaced behind the store.
2. **A profile is evaluated by LATTICE's compiled SPARQL on this engine** (OB-Q1, option a). An evaluator of our own is considered only after this has been measured.
3. **`dotNetRdf.Core` alone, never the `dotNetRdf` package**, which adds the clients for remote stores, the SHACL engine and more transitive packages. Each further dotNetRDF package is a decision of its own.
4. **A transitive package with an advisory is pinned centrally to a release that clears it.** `CentralPackageTransitivePinningEnabled` is set, and `AngleSharp` is pinned to 1.11.0 (see the advisory history below).
5. **Every query and update passes through one place in `Obrys.Store` that rewrites `ENCODE_FOR_URI`** on the parsed algebra, never on the text, to a correct implementation (OB-Q3, option a). A correction is offered to dotNetRDF, and the rewrite is removed when a release carries it.
6. **A query that still holds the engine's own `ENCODE_FOR_URI` after the rewrite is refused**, and a test holds each place the function can appear. The engine swallows an error thrown by a rewrite and runs the unchanged query, so the rewrite cannot be trusted to have run.
7. **The engine's other departures from SPARQL 1.1 are read from LATTICE's store findings before a compiled query runs on it** (OB-Q4, which stays open).

## The package, as read on 2026-12-05

| | |
|---|---|
| Package | `dotNetRdf.Core` 3.5.2, published 2026-06-27, MIT, targets .NET Standard 2.0 |
| Publisher | the dotNetRDF project. The registry lists the authors RobVesse, tpluscode, kal_ahmed, ronmichael and dotnetrdf |
| Releases | 3.0.0 in 2023-03, 3.4.1 in 2025-10, 3.5.1 in 2026-02, 3.5.2 in 2026-06 |
| Source | read at commit `2dba3ad` of 2026-11-15 |

Transitive packages resolved on .NET 10: AngleSharp 1.4.0, HtmlAgilityPack 1.12.4, Newtonsoft.Json 13.0.4, VDS.Common 3.0.1, System.Reflection.TypeExtensions 4.7.0, and from the platform's publisher Microsoft.Extensions.Configuration with its Abstractions and Primitives, System.Configuration.ConfigurationManager, System.Diagnostics.EventLog and System.Security.Cryptography.ProtectedData, each 10.0.8.

**Advisory history.** The registry records no advisory against `dotNetRdf.Core` 3.5.2. The audit reports one transitive advisory, moderate, GHSA-pgww-w46g-26qg against AngleSharp 1.4.0, which the package asks for as a minimum. With AngleSharp 1.11.0 referenced the audit reports nothing, and the spike below still ran. Under `Directory.Build.props` as it stands, a restore with `dotNetRdf.Core` and no pin fails. We have not read the advisory's text, so whether Obrys would reach the fault is not known, and the pin does not depend on it.

AngleSharp and HtmlAgilityPack parse HTML, for RDFa and for HTML responses. Obrys parses Turtle, TriG and SPARQL. Both stay on the disk and in the audit without being called.

## The rewrite, as spiked on 2026-12-05

On 3.5.2 `ENCODE_FOR_URI` returns a literal with no text, with the partly encoded text as its language tag. An algebra optimiser that is also an expression transformer replaced each `EncodeForUriFunction` with a subclass that evaluates its argument and returns `Uri.EscapeDataString` of it as a simple literal.

| Case | Without the rewrite | With it |
|---|---|---|
| `BIND(ENCODE_FOR_URI("a b/c:d") AS ?e)` | no text | `a%20b%2Fc%3Ad` |
| the function nested in `IRI(CONCAT(...))` | the prefix alone | the whole IRI |
| the function in a `FILTER`, on a language-tagged literal | the row is lost | the row is kept |
| an update that names a graph from a root, two roots | one graph, `urn:g:orders/`, holding both | two graphs, one for each root |

Two things the spike showed that the build must respect.

- **The query path and the update path hand over different algebra.** A query's `BIND` arrives as an `Extend`. An update's `WHERE` arrives as a basic graph pattern that holds the `BIND` and `FILTER` as patterns, and a rewrite that walks operators alone leaves it untouched with no error.
- **The update processor catches any exception from an optimiser and continues.** Decision 6 follows from this.

Not spiked: the function in `ORDER BY`, `HAVING`, a projection, a sub-query, `EXISTS`, a `DELETE` or `INSERT` template, and a property path's filter. Each needs a test before a compiled query that uses it runs.

## Consequences

- One third-party package enters a source project, with eleven transitive packages, of which five are third-party.
- The store carries a rewrite that a later dotNetRDF release makes unnecessary, and a test that says when.
- A defect in the engine is a defect in a decision Obrys reports. LATTICE's conformance cases are the measure, run on this engine before OB-4 relies on it.
- The graph is in memory. Persistence, and with it concurrency and isolation, is a later decision.

## Alternatives considered

- **An evaluator written in F#** against LATTICE's conformance cases. No dependency, and a second implementation of semantics LATTICE already compiles. Kept as OB-Q1's option b.
- **A store reached over HTTP**, such as Jena Fuseki or Oxigraph's server. A conformant engine, a second process to deploy and secure, and a network hop in every evaluation.
- **Oxigraph through a native binding.** Not investigated beyond noting that native code would enter the build on two systems.
- **Waiting for a corrected dotNetRDF release.** OB-4 would wait on a date nobody here sets.
