<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spikes

An experiment that answers a question before a decision is made, kept so its evidence can be run again. Each has a folder and a README that says the question, what was found and when.

- Nothing under `src/` or `tests/` depends on a spike, and no spike is in the solution, so the build and the workflow do not see it.
- A spike takes none of the repository's build settings or central package versions. It may use a package no decision record covers, since nothing here ships. The audit still applies when it is restored.
- The 262 cases of the extension function spike now run as tests in `tests/Obrys.Store.Tests`, through the store's one entry point, so that spike's `Cases.cs` is kept as the record of where they came from.
- A spike is not maintained. When its question is answered and its cases have moved into a test project, the maintainer decides whether it stays.

| Spike | Question | Found |
|---|---|---|
| [encode-for-uri-algebra-rewrite](encode-for-uri-algebra-rewrite/README.md) | can a rewrite of the parsed algebra give a correct `ENCODE_FOR_URI` on dotNetRDF in every position | every position but `GROUP BY`, `HAVING` and `ORDER BY`, and only where the caller wires it |
| [encode-for-uri-extension-function](encode-for-uri-extension-function/README.md) | does a function of our own, registered with the engine, give a correct `ENCODE_FOR_URI` in every position, and how is the built-in replaced | every position, 261 of 262 cases, with the built-in replaced at the spans the engine's tokeniser reports and a check that refuses what is left |
| [property-paths-skos-hierarchy](property-paths-skos-hierarchy/README.md) | does the engine evaluate the SPARQL 1.1 property paths that walk a SKOS hierarchy as the specification says, in every position | 149 of 886 cases fail in the default mode once a result of no row is told from one row with nothing bound, all from seven defects. `+` on a cycle, `+` with a constant end giving one unbound row, a negated set with a constant, `?` and `\|` in a join, three steps ending in `?` or `*` with a bound end, a `VALUES` term outside the graph and `COUNT(*)` with no variable. Each has a rewrite that avoids it. `EXISTS` over a variable one solution leaves unbound is also wrong for that solution, which a `BOUND` guard avoids |
| [graph-api-versus-sparql](graph-api-versus-sparql/README.md) | does the graph API use the same indexes as SPARQL, and does a walk of our own over SKOS and RDFS hierarchies match a hand oracle | the same indexes, with no bypass. Our walk matches the oracle in every closure case. SPARQL `+` returns an unbound row where nothing matches, and the reasoners keep one parent, loop on cycles and run once, which plausibly explains the earlier inconsistency |
| [five-million-triples](five-million-triples/README.md) | is the in-memory graph workable at one to five million triples, and does the answer rule out replay without snapshots | workable at 5 million at 1.28 KB a triple, 6.0 GiB of heap and a peak working set near 8 GiB. Reads take microseconds to tens of milliseconds and a 100-quad write about half a millisecond. Replay of a log took 80 s at 5 million (51 s under server GC) and our binary snapshot 59 s, so replay is not ruled out and grows with the log. Two indexes of six halve the memory and keep every read the walks make |
