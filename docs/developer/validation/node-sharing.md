<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Node sharing: Validation Pack

**Branch:** `leaning/node-sharing`, built ahead of the ratification of 2026-12-08, on TD-20.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 59 and 60, with [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md) and [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md).
**Run:** 2026-12-08, Linux x64 with 4 cores and 16 GiB of memory, of which the runtime reported 10,256 MiB free and no container limit was seen, .NET SDK 10.0.404 and runtime 10.0.15. Authored by an agent in autonomous mode, so each result below was read in full.

## Figures for decisions

Medians of three runs, each in a process of its own, from `spikes/log-costs` with `all-sharing`, on `main` before and on this branch after. The import adopts the shape's triples into a graph of their own in batches of 15,000 over a dataset of 10,000 quads. Staged is the heap the import added once its batches are applied and before its publish, published is after it.

| Measure | Shape | Quads | Before | After |
|---|---|---|---|---|
| replay, bytes a quad | `shared` | 100,000 | 2,435 | 1,301 |
| replay, bytes a quad | `shared` | 1,000,000 | 2,454 | 1,297 |
| replay, bytes a quad | `unique` | 100,000 | 2,787 | 2,331 |
| replay, bytes a quad | `unique` | 1,000,000 | 2,766 | 2,310 |
| replay, seconds | `shared` | 1,000,000 | 31.5 (30.9 to 33.2) | 24.9 (23.1 to 27.2) |
| replay, seconds | `unique` | 1,000,000 | 28.9 (27.5 to 30.5) | 30.2 (29.9 to 30.3) |
| replay, peak working set MiB | `shared` | 1,000,000 | 2,999 | 1,940 |
| replay, peak working set MiB | `unique` | 1,000,000 | 3,446 | 3,180 |
| import, staged bytes a quad | `shared` | 100,000 | 2,456 | 1,360 |
| import, staged bytes a quad | `shared` | 1,000,000 | 2,416 | 1,297 |
| import, staged bytes a quad | `unique` | 100,000 | 2,823 | 2,650 |
| import, staged bytes a quad | `unique` | 1,000,000 | 2,799 | 2,616 |
| import, published bytes a quad | `shared` | 1,000,000 | 2,416 | 1,261 |
| import, published bytes a quad | `unique` | 1,000,000 | 2,799 | 2,343 |
| import, seconds | `shared` | 1,000,000 | 35.4 (35.2 to 41.1) | 32.3 (32.1 to 34.3) |
| import, seconds | `unique` | 1,000,000 | 35.9 (32.5 to 35.9) | 35.7 (33.3 to 37.2) |
| import, peak working set MiB | `shared` | 1,000,000 | 3,264 | 2,058 |
| import, peak working set MiB | `unique` | 1,000,000 | 3,709 | 3,541 |

On data like five-million-triples', `shared`, sharing halves the heap of a replay and of an import, and cuts the peak working set by a third. On `unique`, `log-change`'s data of two new terms a quad, it saves 16 percent after a replay and 6 percent while an import is open, since each quad's new terms are shared by no other. Between an import's last batch and its publish its table holds a key and a node for each distinct term, 273 bytes a quad on `unique` at a million, which the publish frees. Replay on `unique` was 1.3 s slower, within the runs' spread before.

### The alternative measured, a table for each batch of an import

Seed f6, an import's table made afresh for each batch and dropped after it, measured the same way. Replay is unchanged by it, and its figures matched the branch's within the runs' spread.

| Measure | Shape | Quads | A table for the import (built) | A table for each batch |
|---|---|---|---|---|
| import, staged bytes a quad | `shared` | 1,000,000 | 1,297 | 1,336 |
| import, published bytes a quad | `shared` | 1,000,000 | 1,261 | 1,336 |
| import, peak working set MiB | `shared` | 1,000,000 | 2,058 | 2,111 |
| import, staged bytes a quad | `unique` | 1,000,000 | 2,616 | 2,344 |
| import, published bytes a quad | `unique` | 1,000,000 | 2,343 | 2,344 |
| import, peak working set MiB | `unique` | 1,000,000 | 3,541 | 3,369 |
| import, seconds | `shared` | 1,000,000 | 32.3 (32.1 to 34.3) | 31.2 (29.3 to 31.5) |
| import, seconds | `unique` | 1,000,000 | 35.7 (33.3 to 37.2) | 34.5 (31.5 to 34.5) |

Neither is better on both shapes. A table for the import makes a term repeated across batches one node for the graph's life, 6 percent less held after the publish on `shared`. A table for each batch holds no table between batches, 10 percent less while an import is open on `unique`, whose terms repeat across batches rarely. The built option was chosen for what stays held after the publish, which a dataset carries for as long as the graph lives, over what is held while an import is open. It is the maintainer's choice, and the change between them is a few lines.


## What was built

- **One node for each distinct term, in three scopes.** A `NodeTable` maps each term, as the log writes it, to one engine node, and each graph name to one node. Replay uses one table for the whole replay. An import by stage then publish uses one table for all its batches, kept by the dataset under the staged graph's name and dropped at the publish. Every other entry, `change`, a batch in place and a roll back, uses a table for that entry alone. A removal looks a node up and never adds one.
- **The key** is the term as the log writes it, so a literal's lexical form, datatype and language tag are all in it, and an IRI is compared as its text. The log accepts an IRI only where its absolute form equals its text (`Canonical.acceptIri`) and writes tags in lower case, and it holds no blank nodes, so equal keys are exactly the terms the engine finds equal.
- **No lock of its own.** Every table is used only under the writer mutex, by the one write that owns it, and a reader sees nodes only through the engine's graphs, which the read lock guards as before.
- **Engine probes** in `SparqlEngine` for the tests, `engineSharesNodes`, `nodeCounts`, `nodesInCommon` and `importTables`. The store's surface is unchanged.
- **The spike** gains `import` and `all-sharing`.

## What the engine's source says

Read from dotNetRDF's tag v3.5.2, as data, with nothing run from it.

- A node holds no reference to a graph or a triple. `BaseNode` holds only its node type, `BaseUriNode` its `Uri` and a hash, `BaseLiteralNode` its value, language and datatype, each set only in its constructor. A `Triple` holds its three nodes, and its graph field is commented out.
- Equality is by value. URIs compare with `EqualityHelper.AreUrisEqual`, the scheme and host without case and the rest ordinal. Literals compare value, datatype and the language tag in lower case.
- `Graph.Assert` and `Retract` store and remove triples by equality and copy no node, so a node shared between two graphs stays one object.

The test `ENGINE ASSUMPTION (TD-20)` pins each of these on the engine as built, with eight checks, including that a node's fields are only its type, a URI, strings, integers and booleans, read by reflection.

## Alternatives

| Option | Built | Why not chosen |
|---|---|---|
| a table for the dataset's life | no | grows with every term ever written, keeps removed terms alive, and needs weak references or counts to shrink, which cost a handle a term or new state to keep right |
| a table for each batch of an import | measured, above | shares within a batch only, so a term in every batch is made once a batch. Less held while an import is open on `unique`, more after the publish on `shared` |
| look up each term in the engine's own graph indexes instead of a table | no | a lookup through the engine for each term, untested and unmeasured, and it would tie the store to how the engine indexes |

## Commands and results

Every command from the repository root unless it says otherwise. Each full-suite run and each measurement ran alone on the machine.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | exit 0 |
| `dotnet build -c Release` | 0 warnings, 0 errors |
| `dotnet test -c Release --no-build` | 1,074 passed, 0 failed, 1,068 before and six new |
| `dotnet fsi tools/coverage.fsx` | 1,074 passed, line coverage 89.9 percent against the gate of 88, branch 78.5 percent. `Obrys.Store` 88.8, `SparqlEngine` 89.8. Of the 138 coverable lines this branch adds to `SparqlEngine.fs`, six are not covered, four the failure arms of the engine probes, one a property getter, and the removal from a graph built apart, which no entry reaches, as on `main` |
| `dotnet build -c Release` in `spikes/log-costs` | 0 warnings, 0 errors |
| `bin/Release/net10.0/LogCosts all-sharing --sizes 100000,1000000 --shapes shared,unique --runs 3` in `spikes/log-costs`, on `main`, on this branch and on this branch with seed f6 | each exit 0 in 620 to 710 s, every check passed, figures above |

The new test list is "The engine sharing nodes", "Sharing nodes changes nothing but memory" and "One node for each distinct term" in `tests/Obrys.Store.Tests/SharingTests.fs`. The property runs each generated sequence of the import model's commands, edits, stages, adoptions, publishes, retires, imports in place, roll backs, plans and reopens, on a dataset that shares and one that does not, and compares after every command what each command gave, every quad readers see, every quad held, the head, the open imports, five queries' rows and the rows of the two logs, so their bytes and digests too. It runs in both tiers.

## Seeded faults

Each fault was built into `SparqlEngine.fs` alone, the store's test lists named were run, and the file was restored.

| Fault | Caught by |
|---|---|
| f1, the key drops a literal's language tag | the replay's identity test, the adoption's identity test (its publish refused by answer 59's check), the equivalence property in both tiers, the import model's property and its examples |
| f2, the key drops a literal's datatype | the replay's identity test, the equivalence property in both tiers, the import model's property, two import examples |
| f3, one table shared by every dataset | "two datasets over equal logs hold no node in common". Answers stay the same, which is why only identity catches it |
| f4, an import's table kept after its publish | "The adopt's table was kept after its publish" |
| f5, replay shares nothing | "The replay made more than one node for a term" |
| f6, a table for each batch of an import, the alternative | "An open adopt holds other than one table". Answers stay the same |

## A persistent map behind the node table

Run on 2026-12-09 in [map-candidates](../../../spikes/map-candidates/README.md), against FSharp.HashCollections at `cab2fc3`, compiled unchanged behind a module of ours. Its source is not kept in the repository.

- **In isolation, at a million keys,** the node table's `Dictionary` built at 230 ns a key and hit at 715 ns on `shared`. The library built at 3,031 ns, allocating 2,769 bytes a key, paused the collector 1.6 s, and hit at 906 ns. At 5 million keys on `unique` its build paused the collector 13 s.
- **End to end,** with the library behind the node table, replay of a million `unique` quads took 49.7 s (48.5 to 50.7) against 33.3 and 34.8 s for two runs as built, and peaked 300 to 450 MiB higher. The held bytes a quad were unchanged. Every property and identity test of sharing passed with it. The store's surface test failed, since the library's public types joined the store's assembly.
- **An ordinal comparer for the term**, the framework's winner in isolation, gained nothing beyond the drift of up to 4 s between runs of the code as built.
- So we lean to keeping the table a `Dictionary` with the default comparer. The library wins only in the plan, where the spike sets out the options for the maintainer.
- **Decision, 2026-12-09.** The maintainer decided on no dependency and no copied source. We build a small plan collection of our own, option (d) of the spike, and any idea taken from the library is rebuilt as our own code.

## What could not be shown

- **5 million quads.** The spike's estimate of what a run needs, 4,000 bytes a quad and 600 MiB, is over the 60 percent of free memory it allows, so neither shape was run.
- **More than 4 cores, other machines and Windows.**
- **A long-lived dataset** of many entries over days, where per-entry tables leave terms shared only within an entry, so a term written by many `change` entries is one node in each.
- **A dataset-life table** was not built or measured.

## Choices for the maintainer

- Tables per replay, per import and per entry, against a table for the dataset's life.
- A table for each import, built, or for each batch, measured above.
- Whether an abandoned import's table, kept until the dataset is disposed, needs a bound. It holds one entry for each distinct term of its staged graph, 273 bytes a quad on `unique` above.
- The import estimate's default under sharing, which the import-estimate branch takes up.
