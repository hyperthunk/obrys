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

**What the pin was checked against, 2026-12-05.** The shipped assembly refers to one member of AngleSharp, `AngleSharp.Text.CharExtensions.IsDigit(char)`, called from one line of the Turtle helper. Its source is the same in 1.4.0 and 1.11.0, and it resolves with the same signature in both. With the 1.11.0 assembly put in place of 1.4.0 under an assembly compiled against 1.4.0, 135 of dotNetRDF's own parser and writer tests gave the same totals as on 1.4.0, 134 passed and 1 skipped for needing a remote fetch. Its separate RDFa suite was not run, since it fetches its manifest from a host we could not reach.

AngleSharp's changelog gives the advisory as a fault in parsing `annotation-xml` elements, fixed in 1.5.0. dotNetRDF never asks AngleSharp to parse, so the fault is not reachable through it on either version. The pin stands because the audit fails the restore whether or not the fault can be reached.

Parsing Turtle or TriG in their current syntaxes and running queries and updates does not load AngleSharp. Writing Turtle, TriG or Notation 3 does. RDFa and HTML go through HtmlAgilityPack, which Obrys does not call.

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

### Every position, spiked 2026-12-05

A second spike ran 262 cases, 228 queries and 34 updates, each with no rewrite and with a rewrite extended until it reached every position it could. With the rewrite, 261 gave the expected value or a refusal. The one that did not holds no call to the function and fails on the engine alone, by a defect LATTICE's store findings already record.

| Position | Reached |
|---|---|
| projection, `BIND`, `FILTER`, in `OPTIONAL`, `UNION`, `GRAPH`, `MINUS`, a nested group, beside a property path | yes |
| `EXISTS` and `NOT EXISTS` | yes, only by changing the parsed pattern in place, since the engine builds its algebra at run time with no optimiser |
| a sub-query's projection, `BIND` and `FILTER`, in a query and in an update | yes. In an update it needs the rewrite on the processor's options as well as on the command set |
| an aggregate's argument | yes, each aggregate class rebuilt by hand |
| the XPath form of the function | yes, by a second class |
| `ASK`, `CONSTRUCT`, `DESCRIBE`, with `LIMIT`, `OFFSET`, `DISTINCT` | yes, by rebuilding two further pattern classes |
| a `GROUP BY` expression, `HAVING`, `ORDER BY`, of a query or a sub-query | **no**. The engine evaluates these from the query object, whose fields are not settable, and never from the algebra a rewrite is given. 18 cases are refused |

An argument that is not a string literal is an error in both forms, as the specification has it, and the result is a simple literal.

**The rewrite runs only where the caller wires it.** Each of these was run and gave the engine's wrong answer in silence.

- a query processor made with default options, with algebra optimisation off, or with a null optimiser list
- `IGraph.ExecuteQuery`, `InMemoryManager.Query` and the explaining processor, which make their own processor
- an update with the rewrite on one of its two lists and not the other
- an update's commands processed one at a time, and `TripleStore.ExecuteUpdate`, which does that

A check made before a query is handed over, which builds the algebra as the engine will and lists any call left unrewritten, saw each of these when given the same wiring.

**What this means for decisions 5 and 6.** The rewrite can be made consistent only under three conditions, each a test: one function in `Obrys.Store` is the only caller of the engine, it runs the check before every query and update and refuses on any call left, and no query Obrys runs uses the function in `GROUP BY`, `HAVING` or `ORDER BY`. The rewrite is about four hundred lines that follow the engine's internal classes, so an engine update can break it, and the check is what would say so.

**An alternative the spike raises, not yet tried.** A function of our own under an IRI, registered with the engine as an extension function, is evaluated by the engine's ordinary path in every position, the three above included, with no walk of the algebra. The call would be replaced where LATTICE's compiled files are generated or loaded, and the check would refuse any query that still names the built-in. Whether that replacement can be made on the parsed query and not on its text is the open point.

## Consequences

- One third-party package enters a source project, with eleven transitive packages, of which five are third-party.
- The store carries a rewrite that a later dotNetRDF release makes unnecessary, and a test that says when.
- The spike met engine defects that have nothing to do with this function, among them a `BIND` that does not see a `VALUES` block before it, which LATTICE's findings record. OB-Q4 is therefore a condition of OB-4 and not a formality.
- A defect in the engine is a defect in a decision Obrys reports. LATTICE's conformance cases are the measure, run on this engine before OB-4 relies on it.
- The graph is in memory. Persistence, and with it concurrency and isolation, is a later decision.

## Alternatives considered

- **An evaluator written in F#** against LATTICE's conformance cases. No dependency, and a second implementation of semantics LATTICE already compiles. Kept as OB-Q1's option b.
- **A store reached over HTTP**, such as Jena Fuseki or Oxigraph's server. A conformant engine, a second process to deploy and secure, and a network hop in every evaluation.
- **Oxigraph through a native binding.** Not investigated beyond noting that native code would enter the build on two systems.
- **Waiting for a corrected dotNetRDF release.** OB-4 would wait on a date nobody here sets.
