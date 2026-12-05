<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: the graph API against SPARQL on dotNetRDF, indexes and hierarchy walks

**Run:** 2026-12-05, dotNetRdf.Core 3.5.2 (Leviathan, in memory), .NET SDK 10.0.404, Linux. Written by an agent.
**For:** [OB-KDR-006](../../docs/architecture/decisions/OB-KDR-006-dotnetrdf.md), and the walks over SKOS and RDFS hierarchies that the store will have to make.

## Questions

1. Does the graph API (`IGraph`, `ITripleStore`, `ISparqlDataset`, calls such as `GetTriplesWithSubjectPredicate`) use the same indexes as SPARQL, or does it bypass indexes that SPARQL uses.
2. Why did walking `skos:broader`, `rdfs:subClassOf` and `rdfs:subPropertyOf` hierarchies not work consistently in earlier F# projects, and does a walk of our own over the graph API agree with a hand-written oracle.

## Method

Part A reads the library source. Part B measures. The two are kept apart below, and every line number in Part A is in a clone of the dotNetRDF repository at the tag `v3.5.2`, which `git describe --tags` prints in that clone, so a line number is the released source's. The measurements in Part B ran on the 3.5.2 packages.

Part B compares three answers to each question.

- **Oracle.** Closure tables written by hand in `Oracle.cs`, which check themselves at the start of a run. The assets-under answer is derived from the typing and the oracle's closure.
- **Walk.** Our breadth-first walk with a visited set over the triples the graph API returns, with no reasoner.
- **SPARQL.** `LeviathanQueryProcessor` over an `InMemoryDataset`, in the forms `S+` (`+`), `S/*` (`/` then `*`), `S*`, and `S^` (a rewrite with the inverse path).

The data is the one the [property path spike](../property-paths-skos-hierarchy/README.md) uses, copied unchanged. It has a chain, a tree, a diamond, a cycle, a self-loop, a sub-property of `skos:broader`, a `skos:exactMatch` and a `skos:broadMatch` from a deployed concept to a shipped one, and 50 assets. Each question is asked from 186 start nodes through six views of the same data.

| View | What the walk reads |
|---|---|
| `FLAT/IGraph` | one graph holding everything |
| `SPLIT/TripleStore` | the store methods over a scheme graph, an asset graph and a decoy |
| `SPLIT/GetQuads` | `ITripleStore.GetQuads` over the same store |
| `SPLIT/dataset-union` | an `ISparqlDataset` with the union default graph |
| `SPLIT/dataset-default-only` | the same dataset with only the default graph, which holds the decoy |
| `SPLIT/scheme-graph` | the scheme graph alone |

The other cases cover RDFS classes and properties, how nodes are made and compared, nine reasoner setups, changes between walks, readers on eight threads, and timings on a generated tree. `Calls.cs` wraps the dataset in a counter, so the dataset methods the engine really calls are printed. `dotNetRdf.Inferencing` is a separate package from `dotNetRdf.Core`, so this spike references it and the product need not (OB-KDR-006 decision 3).

| File | Holds |
|---|---|
| `Data.cs`, `Oracle.cs` | the data and the hand oracle, copied from the property path spike |
| `Kit.cs` | the sources the walk reads, the walk itself, SPARQL helpers and the report |
| `Hierarchy.cs` | the six views and the SKOS cases |
| `Rdfs.cs` | classes, instances, sub-properties |
| `Loading.cs` | start nodes by origin, IRI spellings, relative IRIs, blank nodes, literals |
| `Reasoners.cs` | the nine setups, later and stale assertions, order, two child processes |
| `Mutation.cs` | changes between and during walks, threads |
| `Calls.cs` | the dataset calls the engine makes |
| `Repro.cs` | the minimal reproduction of N1 |
| `Timings.cs` | the generated tree and three index variants |
| `Program.cs` | the harness. It writes `results.txt`, which git ignores |

```bash
DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 mise exec dotnet@10.0 -- dotnet run --project spikes/graph-api-versus-sparql -c Release
```

The run takes about 5 minutes, most of it in the timings with no index.

## Part A, what the source says

### Which collection and which indexes

- `Graph` is the default graph class (`Core/Graph.cs:37`). Its lookups hand straight to the triple collection, for example `GetTriplesWithSubjectPredicate` at `Core/Graph.cs:413` and `GetTriplesWithPredicateObject` at `Core/Graph.cs:435`.
- The default collection is `TreeIndexedTripleCollection`. It keeps one index each for subject, predicate and object (`Core/TreeIndexedTripleCollection.cs:45`) and one each for the pairs subject-predicate, subject-object and predicate-object (`:51`). Each is an AVL `MultiDictionary` of `HashSet<Triple>`, built in the constructor (`:110` to `:160`). The constructor with `fullTripleIndexing` false leaves out the three pair indexes (`:71`).
- `WithSubjectPredicate` uses the pair index where it exists and otherwise takes `WithSubject` and filters (`:437` to `:452`). Without the pair indexes the lookup is correct and slower.
- `NonIndexedGraph` builds on a plain `TripleCollection` (`Core/NonIndexedGraph.cs:35` to `:42`), whose lookups are the virtual methods of `Core/BaseTripleCollection.cs` (for example `:231`).
- `TripleStore` calls the same lookup on each graph and joins the results (`Core/TripleStore.cs:122` to `:160`). `ITripleStore.GetQuads` picks the graph method from which of subject, predicate and object are given (`Core/BaseTripleStore.cs:293` to `:328`). It adds no index of its own.

### Which index serves each call

| Call | Index | Evidence in Part B |
|---|---|---|
| subject | subject | the engine calls `WithSubject` |
| predicate | predicate | `WithPredicate` |
| object | object | not called in the queries we ran |
| subject and predicate | pair index, else subject then filter | `WithSubjectPredicate` |
| subject and object | pair index, else subject then filter | not called in the queries we ran |
| predicate and object | pair index, else predicate then filter | `WithPredicateObject` |
| a full triple | the collection's own set | `ContainsTriple` |

### How Leviathan evaluates

- A triple pattern gets an `IndexType` from which of its terms are fixed (`Query/Patterns/TriplePattern.cs:71` to `:88`). `SparqlEvaluationContext` then calls the matching dataset method, for example `GetTriplesWithSubjectPredicate` at `Query/SparqlEvaluationContext.cs:420` and `GetTriplesWithPredicateObject` at `:472`. So a pattern reaches the graph through the dataset methods that the graph API also offers.
- Paths do the same. `GetPathStarts` calls `GetTriplesWithPredicate` (`Query/LeviathanQueryProcessor.cs:1649` to `:1670`) and `EvaluateStep` calls `GetTriplesWithPredicateObject` in reverse and `GetTriplesWithSubjectPredicate` forward (`:1718` to `:1726`). The `+` loop is at `:1516` to `:1525` and the `*` loop at `:2737` to `:2746`.
- Join order is a comparer on patterns with no statistics. Fewer variables go first, patterns that share variables follow each other, and a fixed set of index types is preferred (`Query/Patterns/BaseTriplePattern.cs:100` to `:125`).
- `InMemoryDataset` wraps a store and takes a flag for the union default graph (`Query/Datasets/InMemoryDataset.cs:49` to `:80`). Without the flag a query sees the default graph only. The dataset methods apply the active or default graph and otherwise fan out (`Query/Datasets/BaseDataset.cs:767` to `:811`).

### Node equality and hashing

- A URI node hashes its type and `AbsoluteUri` (`Core/BaseUriNode.cs:55`) and compares through `EqualityHelper.AreUrisEqual` (`:101` to `:114`, `Core/EqualityHelper.cs:58`). So equality is by URI components, and a node made by a parser, by the graph or by our code finds the same triples.
- A literal compares by lexical form in `Strict` mode and by value in `Loose` mode. The mode is one static property of the process (`Core/EqualityHelper.cs:47`, `:157` to `:163`).
- A blank node hashes and compares by `InternalID` alone (`Core/BaseBlankNode.cs:60`, `:79`). Two graphs that both make `_:x` produce equal nodes.

### Inference

- `StaticSkosReasoner.Initialise` keeps one parent per concept. A `skos:broader` or `skos:narrower` triple sets the parent only when none is stored (`dotNetRdf.Inferencing/Query/Inference/SKOSReasoner.cs:116` to `:158`). The first triple read wins.
- `Apply` copies each non-hierarchy triple whose object is a concept up the stored parents with a loop that has no visited set (`:76` to `:110`). Predicates other than `skos:broader` and `skos:narrower` are copied too, so `skos:exactMatch` and `skos:broadMatch` are included. A cycle never ends the loop.
- `SkosReasoner` calls `Initialise` on each `Apply` (`:162` to `:175`). `StaticSkosReasoner` and `StaticRdfsReasoner` need the caller to call it (`:116`, `Query/Inference/RDFSReasoner.cs:155`).
- The RDFS reasoner asserts `rdf:type` and property triples through the stored class and property mappings (`Query/Inference/RDFSReasoner.cs:86` to `:259`).
- `InferencingTripleStore.ApplyInference` runs when a graph is added (`InferencingTripleStore.cs:49` to `:73`, `:126` to `:129`). Nothing runs again when a triple is asserted afterwards.

## Part B, what we measured

### The totals

`results.txt` holds 1353 case lines. 1044 pass for every method and 309 fail for at least one. The table counts cases passed per method, each over the 186 starts or the stated number of items.

| Group | `S/*` | `S+` | Other forms | Walk |
|---|---|---|---|---|
| ancestors by `skos:broader` | 186 of 186 | 171 of 186 | | 186 of 186 |
| descendants by `skos:broader` | 186 of 186 | 76 of 186 | | 186 of 186 |
| ancestors by `skos:narrower` | | 41 of 186 | | 186 of 186 |
| descendants by `skos:narrower` | | 186 of 186 | | 186 of 186 |
| ancestors or descendants over both | 186 of 186 each | 171 of 186 each | | 186 of 186 each |
| assets under a concept | | | `S*` 186, `S^` 186 | 186 of 186 |
| ancestors by `rdfs:subClassOf` | 8 of 8 | 5 of 8 | | 8 of 8 |
| instances of a class, through the closure | | | `S*` 8, `S^` 8 | 8 of 8 |
| instances of a class, one step | | | `S1` 4 of 8 | 4 of 8 |
| sub-property, one step | | | `S1` 1 of 3 | 1 of 3 |
| sub-property, followed | | | expansion 3 of 3 | 3 of 3 |
| SKOS sub-property of broader | | 1 of 1 | `S*` 1, path 2 | 4 of 4 |
| start nodes by origin | | 7 of 7 | | 7 of 7 |
| asserted with the API | | 4 of 4 | | 4 of 4 |
| relative IRIs, blank nodes, literal objects | | pass | | pass |
| IRI spellings | | | API equals SPARQL constant 13 of 13, index equals scan 13 of 13 | walk equals SPARQL 13 of 13 |
| mutation, threads | | 3 of 3, 1 of 1 | | 3 of 3, 1 of 1 |

The walk matches the oracle in every group that asks for a closure. The two rows where it does not, one step on instances and on sub-properties, ask for a closure from a lookup that returns direct triples, and the plain pattern `S1` fails the same cases. The followed variants pass.

### The disagreements

Every disagreement between the graph API, SPARQL and the oracle is one of the rows below.

| Id | Disagreement | Minimal reproduction | Cause |
|---|---|---|---|
| N1 | `+` with a constant end, or the inverse `^p+` with a constant start, returns one row with the variable unbound when nothing matches. `FILTER EXISTS` and `FILTER NOT EXISTS` are then wrong. `COUNT` is right | `ex:a ^skos:broader+ ?o` where nothing is narrower than `ex:a`, and `ASK { FILTER NOT EXISTS { ?o skos:broader+ ex:a } }` | the engine yields a row for the start with no end (output of `Repro.cs`, all four modes) |
| D1 | `+` does not return the start node when a cycle or a self-loop leads back to it | `ex:CycA skos:broader+ ?o` returns `ex:CycB` and misses `ex:CycA` | recorded in the property path spike |
| V1 | the dataset without a union default graph sees only the default graph | `SPLIT/dataset-default-only` finds the decoy and nothing else | the dataset flag, `InMemoryDataset.cs:49` to `:80` |
| V2 | the scheme graph alone, or `IGraph` over the wrong graph, hides the other graphs | `SPLIT/scheme-graph` has no assets | the caller reads one graph |
| I1 | a one-step lookup returns direct triples only | `ex:Asset` has 1 of 5 instances without a reasoner | no entailment without a reasoner or a walk |
| R1 | the SKOS reasoner keeps one parent per concept, so on a diamond the first triple read wins | the asset `ex:a28`, typed `DiaBottom`, gains `ex:type ex:DiaLeft` and not `ex:DiaRight` when the `DiaLeft` triple of `DiaBottom` is asserted first, and the reverse when `DiaRight` is, and gains `DiaLeft` in all 16 fresh processes that load the data | `SKOSReasoner.cs:142` to `:150` |
| R2 | the SKOS reasoner never ends on a cycle | with a 256 MB heap, `OutOfMemoryException` in 2.2 s on the cycle and the self-loop | `SKOSReasoner.cs:86` to `:100` |
| R3 | the SKOS reasoner copies `skos:exactMatch` and `skos:broadMatch` up the hierarchy | `DeployedPostgres exactMatch` gains `Database`, `RelationalDatabase`, `Technology` | `SKOSReasoner.cs:83` |
| R4 | a reasoner added to the store before the data loads infers nothing | 175 to 175 triples | inference runs when a graph is added |
| R5 | the static reasoners infer nothing without `Initialise`, and the static RDFS reasoner after load infers a part only | 175 to 175 for SKOS, 20 to 29 for RDFS | `RDFSReasoner.cs:155` |
| R6 | inference is one-shot | after a later assertion, the graph API and the plain pattern miss the inferred type and the path finds it | no event on assert |
| R7 | inference is never retracted | after the `subClassOf` edge is retracted, `i4` is still a `Device` | the output is asserted into the same graph |
| R8 | inference into a separate graph is invisible to the graph and to a dataset with no union | 0 of 9 correct on the graph and the non-union dataset, 8 of 9 on the store methods and the union dataset | V1 and V2 again |
| R9 | the SKOS reasoner does not infer the closure of `skos:broader` itself | the walk and the path are needed even after `Apply` | it copies other predicates only |
| L1 | a literal that is a concept is not an IRI node | `an IRI-looking literal equals the IRI node: False` | node types differ |
| L2 | under `Loose` literal mode, the index and `Equals` disagree for some values | `"01"^^integer`, `"+1"^^integer`, `"1.00"^^decimal` found by the scan and `FILTER`, not by the index or a SPARQL constant | the hash is lexical, the comparison is by value |

Four detail points.

- N1 is not among the property path spike's D1 to D6. It was not reported there, since that spike's harness cannot tell no row from one row with nothing bound (see its N1 section). Here an unbound row prints as `<unbound>`. It accounts for 110 of the 186 descendant cases and 145 of the 186 `skos:narrower` ancestor cases that fail with `S+`.
- D1 accounts for 15 of the 186 ancestor cases with `S+`, 15 of the union cases, and 3 of the 8 subclass cases.
- R2 ran in a child process with a heap limit and a time limit, so the run itself survives.
- R6 for RDFS reads the same. A type asserted after `Apply` is found by the path and by our walk, and not by the one-step lookup.

### Which method answered correctly in the reasoner matrix

Each setup is listed with the number of items answered like the hand oracle. SKOS has 9 items and RDFS 8. The walk and the path column were 9 of 9 or 8 of 8 in every setup, so they are left out.

| Setup | SKOS one step, graph API | RDFS one step, graph API |
|---|---|---|
| no reasoner | 0 of 9 | 4 of 8 |
| `Auto.Apply(g)` after load | 8 of 9 | 8 of 8 |
| `Static.Apply(g)`, no `Initialise` | 0 of 9 | 4 of 8 |
| `Static.Initialise(g)`, then `Apply(g)` | 8 of 9 | 8 of 8 |
| store with `Auto`, added before load | 0 of 9 | 4 of 8 |
| store with `Auto`, added after load | 8 of 9 | 8 of 8 |
| store with `Static`, added before load | 0 of 9 | 4 of 8 |
| store with `Static`, added after load | 0 of 9 | 4 of 8 |
| graph built, then `store.Add(g)` | 8 of 9 | 8 of 8 |
| `Auto.Apply(g, inferredGraph)`, read through the graph | 0 of 9 | 4 of 8 |
| the same, read through the store methods | 8 of 9 | 8 of 8 |
| the same, dataset with no union | 0 of 9 | 4 of 8 |
| the same, dataset with the union | 8 of 9 | 8 of 8 |

The one SKOS item that stays wrong is `DiaRight`, from R1. The SKOS reasoner also added 73 `ex:type` triples, 3 `skos:exactMatch` and 1 `skos:broadMatch`.

### Loading, node creation and equality

- Nodes made by the parser, by `CreateUriNode` and by `new UriNode` all find the same triples. The 7 start-node cases and the 4 asserted-with cases pass.
- Of 13 IRI spellings, the index, the scan with `Equals`, the SPARQL constant and our walk agree in every one. Host case, scheme case, percent hex case, an encoded unreserved character, an encoded letter, raw non-ASCII against encoded, a default port and dot segments are equal. Path case, fragment case, a trailing slash and an empty fragment are not equal, and every method agrees on that too.
- A relative IRI needs a base. `CreateUriNode` on a graph with a base resolves it. With no base, the graph, the Turtle parser and the SPARQL parser each throw.
- Two blank nodes made with the same label in two graphs are equal. Auto-numbered ones are not. Two Turtle documents loaded into one graph each with `_:a` give two distinct nodes, so does a merge.
- A literal subject is accepted by `Assert`. A literal object where a concept is expected must be filtered with `IsUri` in the walk.
- Literal equality by mode is in the table below. The columns are the index lookup, a scan with `Equals`, `ContainsTriple`, a SPARQL constant, and `FILTER(?o = term)`.

| Stored, lookup | Strict, all but the filter | Strict filter | Loose, index | Loose, scan |
|---|---|---|---|---|
| `"1"^^integer`, the same | yes | yes | yes | yes |
| `"01"^^integer`, `"+1"^^integer` | no | yes | no | yes |
| `"1.0"^^decimal` against integer 1 | no | yes | no | no |
| `"1.00"^^decimal`, stored `"1.0"` | no | yes | no | yes |
| plain `"x"` and `"x"^^xsd:string` | yes | yes | yes | yes |
| `"x"` against `"x"@en` | no | no | no | no |
| `"x"@en` and `"x"@EN` | yes | yes | yes | yes |

### Mutation and threads

- A parsed query and a processor, run before, after adding and after removing an edge, give 6, 7 and 6 rows. Nothing is kept between runs.
- The lookup returns the live `HashSet<Triple>` of the index (`System.Collections.Generic.HashSet<Triple>`). A count taken from it moved from 1 to 2 when a triple was asserted. It is not a snapshot.
- Retracting while enumerating a lookup threw nothing in our run, and so did enumerating `g.Triples` while retracting, which visited 178 of 178 triples. Asserting while enumerating a predicate lookup threw `InvalidOperationException`. We take `.ToList()` before any change, since the cases that did not throw are not a guarantee.
- Asserting while reading a SPARQL result was fine, because the result is materialised first.
- Eight threads reading with our walk made 69,600 walks in 534 ms with 0 differences from the oracle and 0 exceptions. Four threads on one shared dataset, with a new processor per query, made 320 queries in 54 ms and 0 differences. There was no writer.

### Which dataset methods the engine calls

`Calls.cs` counts the calls the engine makes to a wrapper around the dataset, one query each.

| Query | Calls |
|---|---|
| `?a ex:type/skos:broader* ex:Technology` | `WithPredicate` x1, `WithSubjectPredicate` x56 |
| `ex:Postgres skos:broader+ ?o` | `WithSubjectPredicate` x4 |
| `ex:Technology ^skos:broader+ ?o` | `WithPredicate` x1, `WithSubjectPredicate` x98 |
| `?a ex:type ?t . ?t skos:broader ?p` | `WithPredicate` x1, `WithSubjectPredicate` x22 |
| `?s skos:broader ex:Technology` | `WithPredicateObject` x1 |
| `ex:Postgres ?p ?o` | `WithSubject` x1 |
| `?s skos:broader ?o` | `WithPredicate` x1 |
| `?s ?p ?o` | `Triples`, a full scan, x1 |
| `ASK { ex:Postgres skos:broader ex:RelationalDatabase }` | `ContainsTriple` x1 |

These are the methods the graph API offers, and an index serves each one.

### Timings

These are observations on one machine, one run, as the median of 5 runs after one warm-up run (2 runs with no index). They are never a pass condition. The tree has 2,000 concepts to depth 8 and 5,000 assets, seeded with 20261205. Each answer was checked against the count from the generating arrays, and every answer printed was right.

Full indexing, the default. Milliseconds.

| Question | Graph walk | SPARQL | SPARQL, other form |
|---|---|---|---|
| ancestors of every asset's type, 36,334 pairs | 85.2 | 471.7 | |
| concepts under the root | 2.9 | 9.6 | 8.7 |
| assets under the root | 4.1 | 50.3 | 35.3 |
| concepts under the largest child | 2.8 | 6.1 | 6.0 |
| assets under the largest child | 2.1 | 37.3 | 22.3 |
| concepts under the largest at depth 4 | 0.1 | 0.6 | 0.5 |
| assets under the largest at depth 4 | 0.1 | 35.8 | 2.2 |
| concepts under a leaf at depth 8 | 0.0 | 0.1 | 0.1 |
| assets under a leaf at depth 8 | 0.0 | 24.0 | 0.1 |

Subject, predicate and object indexes only, `new TreeIndexedTripleCollection(false)`. Milliseconds.

| Question | Graph walk | SPARQL | SPARQL, other form |
|---|---|---|---|
| ancestors of every asset's type | 39.4 | 379.2 | |
| concepts under the root | 260.3 | 248.3 | 248.7 |
| assets under the root | 1156.9 | 45.3 | 1312.0 |
| concepts under the largest child | 175.4 | 188.3 | 172.7 |
| assets under the largest child | 1024.7 | 37.5 | 1067.0 |
| concepts under the largest at depth 4 | 20.7 | 21.9 | 21.8 |
| assets under the largest at depth 4 | 165.4 | 33.5 | 144.6 |
| concepts under a leaf at depth 8 | 0.1 | 0.2 | 0.3 |
| assets under a leaf at depth 8 | 0.7 | 21.9 | 0.9 |

No index, `NonIndexedGraph`. Milliseconds. The rows for the ancestors of every asset, the assets under the root and the assets under the largest child were not run, since the first two had not finished one run in 8 and 12 minutes in earlier attempts.

| Question | Graph walk | SPARQL | SPARQL, other form |
|---|---|---|---|
| concepts under the root | 4000.3 | 3640.7 | 3940.7 |
| concepts under the largest child | 2689.9 | 3147.3 | 3232.5 |
| concepts under the largest at depth 4 | 387.3 | 361.2 | 348.5 |
| assets under the largest at depth 4 | 847.6 | 25753.7 | 728.2 |
| concepts under a leaf at depth 8 | 2.3 | 2.4 | 2.6 |
| assets under a leaf at depth 8 | 4.7 | 24742.4 | 3.9 |

What the numbers say.

- With the pair indexes removed, the walk and SPARQL slow down together on the concept questions, by about 90 times for the walk and 26 for SPARQL on the root. With no index they are slower again by about 15 times. That is one set of indexes serving both.
- Where one SPARQL form is fast while the walk is slow, the form calls other methods. `?a ex:type/skos:broader* ex:K` calls no `WithPredicateObject` (first row of the calls table), so it does not need the predicate-object pair index. Our walk and the inverse form do call it, and pay for the missing index.
- With full indexing the walk is faster than SPARQL by 3 to over 300 times on these questions, which is the cost of the engine around the same lookups. We did not profile where it goes.
- The assets-under questions for a small subtree, and for the leaf, take 24 to 36 ms in SPARQL even when the answer is empty or tiny. With no index the same questions take 25 seconds. The walk takes under 1 second. We did not find why, and we did not read that path of the engine.

## Findings

1. **Indexes.** The graph API and SPARQL use the same indexes. The source shows the engine calling the dataset methods that mirror the graph methods (`SparqlEvaluationContext.cs:366` to `:477`, `LeviathanQueryProcessor.cs:1670`, `:1726`), the counting wrapper shows which ones a query calls, and removing indexes slows both. We found no bypass in either direction. SPARQL joins have no statistics, so the order of a join is a rule of thumb and the time can differ between forms of one question.
2. **Hierarchies.** Our walk over the asserted triples agrees with the oracle in every closure case, in all six views where the view holds the data. The disagreements are in the table above. To keep the walk right a caller must do the following.
   - read the right graph or view, with the union where the data is split (V1, V2)
   - keep a visited set, since the data may have a cycle or a self-loop
   - take `.ToList()` before changing the graph while walking
   - ignore objects that are not IRI nodes
   - walk from the data and never depend on a reasoner, which gives a one-parent copy on diamonds and an endless loop on cycles
   - treat a literal-equality mode as global to the process and leave it `Strict`
3. **What plausibly explains "reasoning didn't work consistently".** We did not see the earlier projects, so these are hypotheses that each reproduce in the spike.
   - A one-step lookup returns direct triples only (I1), so a subclass or a sub-property is missed unless something else did the closure.
   - Inference is a one-shot copy into the graph that is never retracted and never run again (R4, R6, R7), so what a lookup returns depends on when the reasoner ran.
   - The SKOS reasoner keeps one parent, and the first triple read decides which (R1), so it can differ between loads of the same data in a different order. It infers over match links (R3) and runs out of memory on a cycle (R2).
   - Static reasoners infer nothing until `Initialise` is called (R5).
   - Inference written into a separate graph is visible to some views and not to others (R8, V1).
   - SPARQL `+` returns a row with nothing bound, and a missing start on a cycle (N1, D1), and `FILTER NOT EXISTS` over it is wrong.
4. **Timings** are above.

## Not tested

- Storage other than in memory, the remote and persistent stores, and `dotNetRdf.Data.*`.
- `OwlReasonerWrapper`, `SimpleN3RulesReasoner` and `ReasonerGraph`.
- Formats other than Turtle and TriG, and quoted triples.
- A writer running at the same time as readers. Only readers ran in threads.
- A tree larger than 2,000 concepts, memory use, Debug builds and other operating systems.
- Why SPARQL assets-under questions take 24 to 36 ms for a small answer, and 25 seconds with no index.
- The default-heap behaviour of the SKOS reasoner on a cycle. The cycle ran with a 256 MB limit.
- Other `FILTER EXISTS` forms than those in `Repro.cs`.

## Pass line

The run ends with `DONE` and exit code 0 and is not a verdict by itself. The spike passes when `results.txt` shows these.

- the oracle's self test passes
- the walk column is complete in every closure group of the table above, in all six views
- index equals scan for the 13 IRI spellings
- the timing answers equal the counts from the generating arrays, in all three variants
- the only failing cases are the ones in the disagreement table

Run again from the repository root on 2026-12-05 with those results. The spike is not maintained, and the cases that matter can move to `tests/Obrys.Store.Tests` when the maintainer decides what Obrys does about N1 and D1.
