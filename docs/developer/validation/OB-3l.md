<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3l: Validation Pack

**Slice:** OB-3l, in the [foundations plan](../plans/foundations.md), closing TD-13.
**Decisions:** [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md), with [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md) for the store under test.
**Run:** 2026-12-06, Linux x64, 4 cores, .NET SDK 10.0.404 on runtime 10.0.15. Authored by an agent in autonomous mode, so each result below was read in full. The code is at commit `4c27ccf`. This checkout's `vyvid.toml` is not trusted on this machine, so `vyd` wrote nothing and the records were edited by hand.

## What was built

All of it is in `tests/Obrys.Store.Tests`. No source file, package or lock file changed, and the store's public surface is as it was (`SurfaceTests` passes).

- **`Generators.fs`** reads `OBRYS_PROPERTY_SCALE` as Eligibility's tests do and multiplies every property's case count by it. It adds two tiers for datasets, an ordinary tier of 100 cases with the size growing from 1 to 40, and a large tier of 4 cases at size 100, and `testTiers`, which runs a property in both.
- **`Datasets.fs`** generates a dataset from FsCheck's size. Below size 100 it has up to ten times the size in triples, log-uniform, with a few empty ones. At size 100 it has 1,000 to 4,000. Its vocabulary grows with it. IRIs come in sixteen spellings (a path in capitals, a trailing slash, characters outside ASCII, encoded reserved characters, a query, a fragment, an empty fragment, a host in capitals, a port, `http`, a long path and others). Literals are simple, `xsd:string`, language-tagged with tags in either case, and typed with six datatypes, and two in five of them take one of 29 awkward lexical forms (empty, spaces at the edges, line and tab characters, quotes, a backslash, an escape written as text, a composed and a decomposed accent, astral characters, a control character, a 1,000-character string, and numbers and booleans in canonical and other forms). Blank nodes are named apart for each write. Quads sit in the default graph and up to twelve named graphs, and a share of triples is stated again in another graph or written twice. `Classes` labels a dataset from its quads alone.
- **The dataset shrinker** drops everything, then a half, a quarter, an eighth and a sixteenth of the quads, then each named graph, then each named graph moved into the default graph, then single quads, and then puts a plain literal for each other one, an IRI for each blank node and a plain name for each graph and IRI.
- **`QuadModel.fs`** is the model, a set of canonical quads written from RDF 1.1 and SPARQL 1.1 Update, sharing no code with the store. A sequence is a dataset and up to 40 commands, each one call of an operation the store has.

| Command | Operation | What it holds |
|---|---|---|
| `AddTriples`, `LoadTurtle` | `addTriples`, `loadTurtle` | triples into the default graph or a named one, new or held |
| `RefusedTurtle` | `loadTurtle` | valid triples then text the parser refuses, which adds nothing and is `ParseFailed` |
| `InsertData`, `DeleteData` | `runUpdate` | quads in several graphs. A deletion names quads held, quads whose triple is held only in another graph, and quads held nowhere |
| `DeleteWhere` | `runUpdate` | a pattern from a held quad or the vocabulary, in the default graph, one named graph or `GRAPH ?g` |
| `CopyInto`, `MoveInto` | `runUpdate` | INSERT WHERE, and DELETE INSERT WHERE, from a scope into the default graph or a named one |
| `Clear` | `runUpdate` | `CLEAR SILENT GRAPH`, `DEFAULT`, `NAMED` and `ALL` |
| `Select`, `Ask`, `Join`, `CountByGraph`, `Construct` | `runQuery` | queries built from the dataset's own terms, answered by the model from its set |
| `Plan` | `eligibilityPlan` | a scheme, a tree of `skos:broader` links with now and then a link back, a contract and a condition of each strategy over the dataset's IRIs, placed in several graphs, compared with the plan eligibility builds over a reader of the model |

After the load and after each command the store's `quads` are compared with the model up to the names of blank nodes, by every quad with each blank node written alike and, for each blank node, the quads that name it.

- **The sequence shrinker** drops a half, a quarter, an eighth and a sixteenth of the commands, then single commands from the last, then whatever the dataset shrinker drops from the dataset, and last the triples or quads of each write.
- **`DatasetModelTests.fs`** runs the model in both tiers, a law that a dataset loaded with its quads in another order and on a repeat holds the same quads and gives the same answers, and five examples on the engine's equality of terms, two of which pin the defects below.
- **`DatasetGeneratorTests.fs`** holds the distribution, the tiers' bounds, a repeat of a seeded sample, and the shrinkers on large cases.
- **`ConcurrencyTests.fs`.** The property that a later write leaves a given result unchanged draws from the sized datasets in both tiers, in place of three IRIs and two graphs.

The asset store's state machine of two commands, `ModelTests`, is unchanged, since `InMemoryAssetStore` has two operations. The eligibility reader's property in `EligibilityReaderTests` keeps its small vocabulary, which is built to collide spellings, and the `Plan` command now checks the reader on sized datasets.

## Commands and results

| Command | Result |
|---|---|
| baseline, before any change, `mise exec -- dotnet build -c Release` then `mise exec -- dotnet test --no-build -c Release` | Build succeeded, 0 warnings, 0 errors. 889 tests passed, 0 failed, 0 skipped, in 26.9 s |
| `mise exec -- dotnet build -c Release` | Build succeeded, 0 warnings, 0 errors |
| `mise exec -- dotnet test --no-build -c Release` | Passed. 906 tests, 0 failed, 0 skipped, in 30.5 s |
| `mise exec -- dotnet restore --locked-mode` | All projects are up-to-date for restore |
| the Store tests alone, five times, `mise exec -- dotnet tests/Obrys.Store.Tests/bin/Release/net10.0/Obrys.Store.Tests.dll` | 5 of 5 runs passed 756 of 756, in 18.9 to 22.0 s |
| `ConcurrencyTests` five times, the same with `--filter "Entry points called together"` | 5 of 5 runs passed 6 of 6, in 8.1 to 12.2 s. On `main` the 5 tests took 7.3 s in one run |
| the model's tests once at scale 10, `OBRYS_PROPERTY_SCALE=10` with `--filter "The store against a model of a set of quads"` | 9 of 9 passed in 44.5 s, so 1,000 ordinary and 40 large sequences agreed with the model |
| the contract's `git grep` for terms that must not be published | printed nothing |

| Test project | Tests | Passed | Before | Time in the solution's run, before and after |
|---|---|---|---|---|
| Obrys.Domain.Tests | 6 | 6 | 6 | 1.1 s, 0.9 s |
| Obrys.Store.Tests | 756 | 756 | 739 | 11.6 s, 24.2 s |
| Obrys.Eligibility.Tests | 120 | 120 | 120 | 26.5 s, 29.3 s |
| Obrys.Application.Tests | 14 | 14 | 14 | 1.4 s, 1.0 s |
| Obrys.Publication.Tests | 3 | 3 | 3 | 1.0 s, 0.9 s |
| Obrys.Web.Tests | 7 | 7 | 7 | 2.4 s, 0.6 s |

Alone, the Store tests took 10.6 s before. The projects run side by side, so the whole run is bound by Eligibility's and grew by about 4 s. The slowest Store tests are the existing tests of plans beside writers, 8 to 12 s, and the two samples of the distribution, about 6 s each.

## The distribution the generators reach

Each sample has a seed of its own, so these figures repeat.

| 1,030 datasets, 25 at each size from 1 to 40 and 30 at size 100 | Datasets |
|---|---|
| no quad, 1 to 9, 10 to 99, 100 to 999, 1,000 or more | 31, 347, 361, 261, 30 |
| the default graph alone, one named graph, 2 to 4, 5 or more | 379, 290, 291, 70 |
| holding an IRI, a blank node, a language-tagged, an `xsd:string`, a typed and a simple literal | 999, 489, 718, 528, 719, 732 |
| quads in the default graph | 945 |
| a triple in several graphs | 447 |
| a quad written twice | 571 |
| an awkward IRI, an awkward lexical form, a language tag in capitals | 896, 781, 613 |

Of the 164,537 objects of the sample, 34% are IRIs, 8% blank nodes, 17% language-tagged, 17% simple, 17% typed and 5% `xsd:string` literals. Ten datasets of the large tier wrote 1,146 to 3,850 quads, and 200 at size 40 at most 568.

| 1,573 commands in 248 sequences, 6 at each size from 1 to 40 and 8 at size 100 | Commands |
|---|---|
| `addTriples`, `loadTurtle`, `loadTurtle` refused | 156, 105, 45 |
| INSERT DATA, DELETE DATA, DELETE WHERE | 160, 146, 159 |
| INSERT WHERE into a graph, DELETE INSERT WHERE into a graph, CLEAR | 52, 53, 50 |
| SELECT, ASK, a join, COUNT GROUP BY, CONSTRUCT | 203, 114, 101, 57, 50 |
| `eligibilityPlan`, of which a plan built and a plan refused | 122, 78, 44 |
| DELETE DATA naming a triple held only in another graph | 69 |
| a DELETE WHERE that deletes, one that matches nothing, a SELECT that matches nothing | 125, 34, 48 |
| a move out of named graphs, a copy out of every named graph, a write into a new graph | 19, 16, 81 |

The test claims a floor for each row, about half of what is reached, and fails with the whole table when one is not met.

## Seeded faults

Each fault was applied to `src/Obrys.Store/SparqlEngine.fs` alone, the Store tests were run, and the file was restored from a saved copy. The same fault was applied to a detached worktree of `main` at `d9266d6` to see what the earlier tests catch. FsCheck draws a new seed each run, so the shrunk cases are those of one run.

| # | Seeded fault | Earlier tests | Now | Shrunk to, ordinary and large tier |
|---|---|---|---|---|
| 1 | `addTriples` writes into the default graph whatever graph it is given | 739 of 739 passed | both tiers of the model, and the example on blank nodes across graphs | one quad in a named graph and no command, in 6 and 16 steps, the large case from 1,000 quads or more |
| 2 | DELETE DATA removes its triples from every graph | 739 of 739 passed | both tiers of the model | one quad and one DELETE DATA of that triple in another graph, in 7 and 23 steps |
| 3 | `addTriples` drops a literal's language tag | 739 of 739 passed | both tiers of the model, and the example on language tags | one quad with a language-tagged literal and no command, in 7 and 14 steps |
| 4 | `eligibilityPlan` reads only the first graph | 16 tests failed, the reader's property, the fixtures' examples and two concurrency tests | the same 16, both tiers of the model, and the reader's property | one `eligibilityPlan` whose only triple is the condition's strategy in a named graph, in 6 and 11 steps, the store refusing `NoMatchStrategy` where the model gives `NoConcepts` |

The shrinkers were also shown on large cases with no store, in `DatasetGeneratorTests`. A dataset of 4,832 quads with a language-tagged literal in a named graph that also holds a blank node shrinks to those 2 quads in 17 steps. A sequence of 21 commands over a dataset of 1,000 or more quads, on which a model with fault 2 parts from the model, shrinks to 1 command over 1 quad in 24 steps.

## Defects the model found

Neither is fixed. Each is pinned by an example that passes while the defect stands and fails on the day it is corrected, as `UpstreamTests` does for `ENCODE_FOR_URI`, and each is recorded as technical debt. The generators keep away from each defect's trigger, and the pack says where below.

- **TD-16, an IRI in another spelling.** The engine's Turtle and SPARQL parsers hold an IRI in its URI form, so `<https://example.org/é>` written through `loadTurtle`, `INSERT DATA` or a CONSTRUCT template is held and given back as `<https://example.org/%C3%A9>`, and a host in capitals in lower case, where `addTriples` keeps both as written. A probe outside the repository found the same for a default port and dot segments, and found every one of 15 awkward lexical forms kept as written by every path. The model found it at its first run, shrunk to one `loadTurtle` of one triple. The test `STORE DEFECT: an IRI written through loadTurtle, an update or a CONSTRUCT template is held in its URI form, where addTriples holds it as written` pins it.
- **TD-17, a deletion from the default graph.** On dotNetRDF 3.5.2, `DELETE { GRAPH <g1> { ?s ?p ?o } } INSERT { GRAPH <g2> { ?s ?p ?o } } WHERE { GRAPH <g1> { ?s ?p ?o } }` over a default graph holding T and a graph g1 holding T and U leaves the default graph empty. The model found it shrunk to three quads and one move. The test `UPSTREAM DEFECT: a DELETE INSERT WHERE that deletes a triple from a named graph deletes it from the default graph too` pins it. The triple-stores findings hold no record of it.

The engine's equality of IRIs by their parsed components and its sharing of a blank node named in two writes into two graphs are known from the [graph-api-versus-sparql spike](../../../spikes/graph-api-versus-sparql/README.md). What they do to the store, that a quad whose IRI differs from a held one only in the host's case or an encoded unreserved character is dropped, is now pinned by two examples marked `ENGINE EQUALITY`.

## What is not covered

- **Windows, and the workflow.** They run after the push.
- **The defects' triggers.** A write that parses its text never carries an IRI the parsers rewrite, and the vocabulary holds one IRI for each node of the engine, so the store is not asked to hold two spellings of one node. A move out of a named graph is generated only where the default graph holds none of the triples moved. A sequence the shrinker reduces may still reach a trigger, and its report would then show the defect in place of the fault first found.
- **The blank-node comparison.** Two sets of quads that agree on every quad with blank nodes written alike, and on the quads around each blank node, can still differ in how their blank nodes join, so a fault that only swaps which blank node a quad names could pass.
- **What is not generated.** Graph names outside ASCII, a literal as a subject, `DROP`, `ADD`, `MOVE` and `COPY` as update forms, `OPTIONAL`, `FILTER`, paths and aggregates other than `COUNT`, and a blank node as a constant of a query.
- **Commands beside each other.** The model runs commands one at a time. `ConcurrencyTests` holds the store under threads with its own hand-written writers.
- **Bindings in the generated plans.** The `Plan` command's conditions have no binding and no time, which the eligibility reader's property and the fixtures cover.
- **The model's shrinker for a command that reads.** It shrinks the triples a write carries and leaves a query as it is.

## Records changed

- `docs/developer/technical-debt.md` closes TD-13 at its foot and raises TD-16 and TD-17.
- `docs/developer/status/foundations.md` has the OB-3l row at `built 2026-12-06` and a history line.
