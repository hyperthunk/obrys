<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-KDR-006: dotNetRDF holds the graph in memory and runs LATTICE's compiled SPARQL

**Status:** Accepted, 2026-12-05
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
5. **A function of our own, under an IRI, stands in for `ENCODE_FOR_URI`.** It is registered with the engine once, at start-up and before any parse, as an extension function. One function in `Obrys.Store` is the only caller of the engine. Before it parses a query or an update it replaces each call of the built-in, in any of its spellings, with a call of ours, at the spans the engine's own tokeniser reports and nowhere else. A correction is offered to dotNetRDF, and the replacement is removed when a release carries it.
6. **A parsed query or update that still holds the built-in, an unknown function, or a `CALL` whose function is computed is refused** before it runs. The check walks the parsed object and depends on no option of the engine. It is not optional: an extension function that is not registered evaluates to unbound with no error, and so does a replacement that was forgotten. *Since the [addendum of 2026-12-05](#addendum-2026-12-05-what-the-engine-is-for) the entry point parses SPARQL 1.1, so a `CALL` is a parse failure before the check sees it.*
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

**What the algebra rewrite would have needed.** Three conditions, each a test: one caller of the engine, the check before every query and update, and no query using the function in `GROUP BY`, `HAVING` or `ORDER BY`. It is about four hundred lines that follow the engine's internal classes. Decisions 5 and 6 first proposed it, and the third spike replaced it.

### An extension function, spiked 2026-12-05

A third spike ran the same 262 cases with our own function registered and the built-in replaced. It is kept at `spikes/encode-for-uri-extension-function/` and was run again from there with the same totals.

| | Algebra rewrite | Extension function |
|---|---|---|
| cases giving the expected value | 243, and 18 refused | 261 |
| `GROUP BY`, `HAVING`, `ORDER BY` | refused | pass |
| depends on how the caller sets the engine's options | yes, with several silent ways round | no. One registration covers every processor and every parser the engine builds |
| changes the parsed query in place | yes, for `EXISTS` | no |
| what it uses of the engine | optimiser lists, algebra and aggregate classes, option plumbing | the expression interface, the factory interface, the tokeniser, all public |
| size | about 320 lines | about 190 |

The one case of 262 that fails holds no call to the function and fails on the engine alone.

**How the built-in is replaced.** Five ways were tried from the cases' original text.

| Way | Result |
|---|---|
| a factory of ours claiming the built-in's IRI | no. The engine's own factories are asked first, and the keyword form asks no factory |
| a walk of the parsed query through its public members | 129 of 262. Projections, `GROUP BY`, `HAVING` and `ORDER BY` cannot be set |
| a changed token stream handed to the parser | not possible. The parser takes text alone |
| print the parsed query with our function and parse again | 221 of 228 queries, and no updates. The printer loses a separator and a line break in a literal, and the parser refuses a bracketed `EXISTS` nested in another |
| the engine's tokeniser finds each call's span, and the text is cut there alone | 261 of 262, every update, and the check finds nothing left |

The last is what decision 5 takes. It is a change to the text, made only where the tokeniser says a call token is, so the same word in a string or a comment is left alone, and each span is compared with what was expected before it is cut. It misses one spelling, a relative IRI resolved against a `BASE`, and the check refuses that query.

**Registration is global and lasts for the process.** A factory given to one parser is not passed to an update's parser or to an `EXISTS` parsed inside an expression, so 41 cases fail that way and the check refuses each. The global list has no lock and no removal, so it is written once before any parse. 5,760 runs on eight threads, each with its own store, agreed with the serial result.

**What the function must get right.** The engine reads the function's variables to place filters and binds. With an empty list 158 of 262 pass. Its arguments, its transform and its parallel flag changed no result.

**What stays a risk.** The engine's option to reject unknown functions reaches only part of a query, and misses an update's `WHERE`, a sub-query and an `EXISTS` inside an expression, so the check is the only guard. A query sent to a remote endpoint by `SERVICE` would carry our IRI, which the endpoint does not know, and Obrys refuses `SERVICE` in any case.


## Consequences

- One third-party package enters a source project, with eleven transitive packages, of which five are third-party.
- The store carries a function, a replacement and a check that a later dotNetRDF release makes unnecessary, and a test that says when: the built-in, run on the engine, giving the right value.
- LATTICE's compiled files are committed exactly as its compilers write them. The replacement is made when a file is loaded, never in the committed text.
- The spike met engine defects that have nothing to do with this function, among them a `BIND` that does not see a `VALUES` block before it, which LATTICE's findings record. OB-Q4 is therefore a condition of OB-4 and not a formality.
- What the three spikes found about the engine is recorded in the `triple-stores` domain as TSD-94 to TSD-103, with TSD-82 extended.
- A defect in the engine is a defect in a decision Obrys reports. LATTICE's conformance cases are the measure, run on this engine before OB-4 relies on it.
- The graph is in memory. Persistence, and with it concurrency and isolation, is a later decision.

## Alternatives considered

- **An evaluator written in F#** against LATTICE's conformance cases. No dependency, and a second implementation of semantics LATTICE already compiles. Kept as OB-Q1's option b.
- **A store reached over HTTP**, such as Jena Fuseki or Oxigraph's server. A conformant engine, a second process to deploy and secure, and a network hop in every evaluation.
- **Oxigraph through a native binding.** Not investigated beyond noting that native code would enter the build on two systems.
- **Waiting for a corrected dotNetRDF release.** OB-4 would wait on a date nobody here sets.

## Addendum, 2026-12-05: what the engine is for

Accepted by the maintainer, 2026-12-05, with [OB-KDR-007](OB-KDR-007-eligibility-evaluated-at-run-time.md), which replaces decision 2. The engine holds the graph, answers the store's own reads and runs LATTICE's compiled SPARQL as the oracle in tests. It does not decide eligibility in a deployment. The entry point parses SPARQL 1.1 and not the engine's extended syntax, so `CALL` and `LET` are parse failures, and the function's IRI is the one OB-KDR-002's addendum states.

## Addendum, 2026-12-06: a write excludes readers

Accepted by the maintainer, 2026-12-06, as a constraint for the time being, from OB-3b and the [writer beside readers spike](../../../spikes/writer-beside-readers/README.md). What it costs a deployment on one node is not measured, and BL-07 asks for that benchmark before the rule is treated as settled. It narrows the last consequence above for the graph in memory, and leaves persistence to [OB-KDR-008](OB-KDR-008-storage-log-of-changes.md).

**The rule.** On one dataset, a write excludes every reader and every other write, and readers run together. A write is an update through `runUpdate` with its flush, or a merge through `addTriples` or `loadTurtle`. A read is `runQuery`, `quads`, or `eligibilityPlan`, which holds the read lock while it builds a plan, by the addendum below. A result already given is a value of our own types and is not changed by a later write.

**Why.** The engine's own lock covers its query and update processors and nothing else. A merge, a flush and a read of the graphs take no lock. Its graph-API reads return the live sets of its indexes. Beside a write, the spike's readers raised `InvalidOperationException` and `NullReferenceException`, and saw part of a write, in 20 of 20 runs of every pairing except a SPARQL reader beside a SPARQL writer. Two graph-API writers left the indexes disagreeing with the triples. The library's thread-safe types stopped the exceptions and none of the rest. A lock of our own around every read and write held in every run.

**What is built, as an interim guard pending the maintainer's acceptance.** `Dataset` in `Obrys.Store` holds a `ReaderWriterLockSlim` of its own, which refuses recursion. `runQuery` and `quads` take it to read, and `runUpdate` and the merge take it to write, with the update's flush inside. No package was added and no public signature changed. `ConcurrencyTests` in `tests/Obrys.Store.Tests` holds the rule through the entry points, and its test of two writers beside four readers failed in 5 of 5 runs without the guard.

**The options and their cost**, measured at about 50,000 triples on 4 cores in one run each, so the figures are indications and not limits.

| Option | Safe in the spike | Cost |
|---|---|---|
| a. Nothing. A caller keeps a dataset to one thread | no, as soon as two threads call | none until the web layer calls the store from two requests at once, which it will |
| b. A write excludes readers, a lock of our own in `Dataset` (built, interim) | yes, 20 of 20 in every case | a lock per call, not separated from noise in single-thread medians (a lookup 0.003 ms against 0.008, a walk 1.707 against 1.701). Writes are serial, which OB-KDR-008's decision 4 asks for anyway. Readers wait while a write runs (a batch that removes 150 triples and adds 150 took 0.57 ms by the graph API and 2.1 ms by SPARQL), and a write waits for every reader in progress, for example a copy of every triple (23 ms) or a load at start |
| c. Readers on an immutable snapshot, swapped at each commit | yes, 20 of 20 | reads take no lock and ran at three times the lookups and twelve to thirteen times the walks of the dataset at 50,000 triples, and less at a million. Each commit copies the whole graph, 384 ms and 55 MiB at 50,000 triples and 10.5 s and 1,044 MiB at a million, so a commit per write does not scale without a structure that shares what did not change |
| d. The library's thread-safe types | no. Exceptions gone, torn reads in 20 of 20, lost read-modify-write in 20 of 20, races between a merge and an update in 10 of 20 | slower walks (2.867 ms against 1.707), and a change of every type the store builds |
| e. Borrow the engine's lock for the paths it does not cover | yes for every pairing in principle, not run | no second lock. The engine's lock refuses recursion, and a processor that fails to enter it releases the caller's hold, so a later change that runs a processor inside a held lock fails at run time and leaves the lock in a wrong state |

**Consequences.**

- A long read holds every writer off, and a writer holds new readers off, since the lock blocks new readers while a writer waits. How long either waits was not measured.
- The eligibility reader reads the engine's own indexes and holds the read lock for the whole of a plan's build, since a lookup returns a live set. It copies only what each lookup finds, and no longer the whole dataset (TD-05, closed 2026-12-06).
- Option c stays open for a later slice, once the store knows its read and write rates, and with it a structure that copies only what changed.

## Addendum, 2026-12-06: the store's surface is named operations

Accepted by the maintainer, 2026-12-06. The store offers named operations, each taking the opaque `Dataset` and taking its lock inside, so no caller can reach the dataset without the lock. No operation runs a function a caller gives it under the lock, and none returns a reader, a graph, a store, the lock or any other object with a callable API on the graph. Nodes and values of our own types may leave. The engine's objects and the lock are held in `SparqlEngine` alone, whose `Dataset` has a representation private to that module. `eligibilityPlan` takes the dataset, a resolution context and a condition, and gives the plan, eligibility's refusal, or the store's fault, with the reader made, used and dropped inside it. Named writes, one for each kind of change with one entry in the log each, arrive with OB-3c, and until then `runUpdate`, `addTriples` and `loadTurtle` stay internal to the store and its tests. `SurfaceTests` in `tests/Obrys.Store.Tests` holds the rule by reflection over the compiled assembly. F# compiles a private member to an internal one, so the test pins the owner's private members by name and fails on any other member, outside the owner, that names an object of the engine, the lock or a reader.
