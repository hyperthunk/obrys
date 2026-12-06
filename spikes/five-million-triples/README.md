<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: dotNetRDF's in-memory graph at one to five million triples

Run on 2026-12-05 with dotNetRdf.Core 3.5.2 (the in-memory `TripleStore` and `Graph`), .NET SDK 10.0.404 and runtime 10.0.15, on Linux. Written by an agent.

For the storage design in [the storage sketch](../../docs/developer/sketches/storage.md), whose section "Raised by those answers" makes a log of changes in a relational database the authority and the in-memory graph a derived thing rebuilt at start, and for [OB-KDR-006](../../docs/architecture/decisions/OB-KDR-006-dotnetrdf.md) and [OB-KDR-007](../../docs/architecture/decisions/OB-KDR-007-eligibility-evaluated-at-run-time.md), whose evaluator reads the graph through its own walks.

## Question

Is the in-memory graph workable at four to five million triples, and does the answer rule out replay without snapshots. We ask four things at 1, 2.5 and 5 million triples.

1. What memory does the graph take, and what does a cheaper collection setting save and cost.
2. How long does a rebuild take from a log of changes, and from a snapshot in each of four forms.
3. What do the reads the evaluator makes cost on the loaded graph.
4. What does a 100-quad write cost beside the data.

## Method

Every datum is invented, domain neutral and under `example.org`. It is a pure function of a seed (20261205) and a target size, so a run can be repeated.

| Part | Content |
|---|---|
| Vocabulary | 3,987 concepts in nine levels (depth 8) with `skos:broader`, `skos:prefLabel` in `@en`, `skos:notation` and `skos:inScheme`. 321 concepts have two parents, so there are diamonds. 20,259 triples in one graph |
| Assets | ten triples each, a type, a `classifiedAs` link to a concept chosen uniformly, a label in `@en`, a serial number, an `xsd:date`, an `xsd:integer`, and IRI links for owner (500 values), site (2,000), status (5) and part of another asset. Spread over six graphs by asset number |
| Sizes | 97,975 assets for 1,000,009 quads, 247,975 for 2,500,009 and 497,975 for 5,000,009. Seven named graphs and no blank nodes |

A run writes five files per size from one pass over the final quads, then loads each in a fresh process.

- **The log.** Entries of `BEGIN n`, lines `+ <s> <p> <o> <g> .` or `- ...`, and `COMMIT n`. Batches run from 1 to about 500 quads, skewed towards small ones. For about 3 percent of the quads the log also adds a draft value in the same entry and retracts it a few entries later, so about 3 percent of the lines are removals. The final state is the generated data. Replay reads the lines, shares one node per distinct term through a dictionary of our own, and calls `Assert` and `Retract` on the graph of each quad.
- **N-Quads**, plain and gzipped, loaded by the library's `NQuadsParser`.
- **A binary snapshot** of our own, a term dictionary (a kind byte and the strings of each distinct term) followed by four varint term numbers per quad. Loading makes one node per dictionary term and asserts a triple per quad. It is also gzipped.

Each load runs in its own process and prints the following.

- **Memory.** Managed heap after two forced full, compacting collections, less the heap before the load, over the final triples. Also the working set after them, and the peak working set of the process.
- **Equality.** A digest of every final quad, as a count and the sum and exclusive-or of 64-bit hashes of each quad's canonical text. It is compared with the digest the generator computed from the data. It covers every quad, so it is a hash comparison and not a sample.
- **Reads** on the loaded store through the `TripleStore` methods (the union view over seven graphs), with the walks of [the graph API spike](../graph-api-versus-sparql/README.md) and its rules. The walk is breadth first over asserted triples with a visited set, one or more steps, ignores objects that are not IRIs, and uses no reasoner. Each call is timed alone with a high resolution clock and fully enumerated, after a warm-up. The ancestor, assets-under and lookup results are also compared with tables the generator keeps without reading the store.
- **A write beside the data**, 50 batches of 100 quads (ten new assets) asserted and then retracted at full size, each by graph. The retraction uses separate node objects with the same values. The digest is taken again afterwards.

The first run of the matrix took 1,913 s, with the extra runs after it for the lookups that need a single-term index and for the GC settings. Timings are observations. A run fails only when quads differ or a self-check fails.

### Self-checks, run before any measurement

| Check | Result |
|---|---|
| the same seed gives the same quads, another seed other quads, the digest ignores order and sees one missing quad | pass |
| the count equals the vocabulary count computed from its structure plus ten per asset, and no quad appears twice | pass |
| the vocabulary reaches depth 8, each parent is one level up, 321 of 3,987 concepts have two parents | pass |
| every term reads back to its own spelling, and no literal holds a quote or a backslash (our log parser relies on it) | pass |
| a hand case over two graphs, a chain, a shortcut, a non-IRI object, a cycle and a self loop, ancestors, descendants and assets under | 12 of 12 pass |
| the log holds removals and batches from 1 to 400 or more quads | pass |
| at 60,009 quads the replayed log, replay without shared nodes, N-Quads, gzip N-Quads, both binary forms and the four other collections each hold exactly the generated quads | pass |
| ancestors of all 3,987 concepts, and assets under every seventh concept and each of the top three levels, equal the generator's tables | pass |

## The machine

| | |
|---|---|
| Cores | 4 |
| Memory | 16,473,424 kB installed (15.7 GiB), of which the runtime reports 10,255 MiB available to it |
| Operating system family | Linux |
| GC | workstation, concurrent, latency mode Interactive, unless a row says server or another setting |
| Free memory before the run | 15.1 GiB |

All 5 million figures below fit. Nothing failed on memory, so we report no failing size. The largest held 5,000,009 triples, in a process whose working set peaked at 8.2 GiB under the default collection and workstation GC.

## Results

Bytes per triple are the live heap after a forced collection over the final triples. A MiB is 1,048,576 bytes.

### 1. Memory, default collection

The default collection of `new Graph()` is the `TreeIndexedTripleCollection` with six indexes (subject, predicate, object and the three pairs), the one the earlier spike read from source.

| Triples | Loaded by | Heap | Bytes per triple | Working set | Peak working set |
|---|---|---|---|---|---|
| 1,000,009 | log replay | 1,258 MiB | 1,319 | 1,618 MiB | 1,653 MiB |
| 1,000,009 | library N-Quads | 1,359 MiB | 1,425 | 1,542 MiB | 1,545 MiB |
| 1,000,009 | binary snapshot | 1,255 MiB | 1,317 | 1,742 MiB | 1,743 MiB |
| 2,500,009 | log replay | 3,055 MiB | 1,282 | 3,555 MiB | 3,788 MiB |
| 2,500,009 | library N-Quads | 3,313 MiB | 1,390 | 3,597 MiB | 3,652 MiB |
| 2,500,009 | binary snapshot | 3,053 MiB | 1,281 | 4,030 MiB | 4,049 MiB |
| 5,000,009 | log replay | 6,098 MiB | 1,279 | 6,996 MiB | 7,467 MiB |
| 5,000,009 | library N-Quads | 6,617 MiB | 1,388 | 7,110 MiB | 7,143 MiB |
| 5,000,009 | binary snapshot | 6,096 MiB | 1,279 | 8,268 MiB | 8,277 MiB |

Memory grows linearly, at about 1.28 KB a triple when each distinct term has one node, and 6.0 GiB of heap at 5 million. The working set after a load from a stream stays above the heap, since the collector keeps memory it freed during the load (the binary load ends 2 GiB above its heap at 5 million).

Nodes shared per term matter. Replaying the 1 million log without the dictionary, so that each triple has its own nodes, left 2,383 MiB of heap (2,499 bytes per triple) and a peak working set of 2,982 MiB, almost twice the shared form. Holding the replay's term dictionary after the load added 53 MiB at 1 million, 125 MiB at 2.5 million and 252 MiB at 5 million. We did not inspect how much the library's N-Quads parser shares. Its total is 8 percent above the shared form.

### 1b. Cheaper collections, loaded from the binary snapshot

Each row holds the same quads, which the digest confirmed.

| Collection | Indexes | Bytes per triple at 1M, 2.5M, 5M | Load at 5M | What a reader loses |
|---|---|---|---|---|
| `indexed`, the default | six, AVL trees | 1,317 / 1,281 / 1,279 | 58.9 s | nothing |
| `scapegoat` | six, scapegoat trees for the pair indexes | 1,392 / 1,355 / 1,352 | 62.1 s | nothing. It is larger and no faster |
| `three`, `TreeIndexedTripleCollection(false)` | subject, predicate, object | 516 / 511 / 509 | 25.9 s | the pair lookups scan one single-term index. Predicate and object over `classifiedAs` took 71 ms at 5 million where the default took 0.014 ms |
| `pairs`, the two pair indexes our reads use | subject-predicate and predicate-object | 770 / 738 / 737 | 34.6 s | a lookup by subject alone or by object alone scans the store, 1.3 s and 2.6 s at 5 million (see 3b) |
| `none`, `NonIndexedGraph` | none | 305 / 294 / 295 | 12.7 s | every lookup scans. 1.1 s for subject and predicate at 5 million and 14.8 s for ancestors of a concept |

The `three` row trades badly. It has about 40 percent of the default's memory and still scans for the pair lookups the walks use. The `pairs` row has 58 percent of the default's memory and serves every read of section 3 from an index, at the same order of magnitude as the default and up to a few times slower in the unwarmed samples of 3b.

### 2. Rebuild

| Triples | From | Time | Final triples per second | GC pause in it | Files |
|---|---|---|---|---|---|
| 1,000,009 | log (8,159 entries, 1,030,203 asserts, 30,194 retracts) | 15.5 s | 64,400 (68,300 lines/s) | 7.8 s | 143.0 MiB |
| 1,000,009 | N-Quads, library parser | 24.8 s | 40,300 | 12.1 s | 132.9 MiB |
| 1,000,009 | gzip N-Quads | 24.4 s | 40,900 | 12.0 s | 7.8 MiB |
| 1,000,009 | binary snapshot | 10.8 s | 92,300 | 4.3 s | 16.7 MiB |
| 1,000,009 | gzip binary snapshot | 10.7 s | 93,800 | 4.4 s | 5.8 MiB |
| 2,500,009 | log (20,589 entries, 2,575,067 asserts, 75,058 retracts) | 40.7 s | 61,500 (65,200 lines/s) | 20.5 s | 359.0 MiB |
| 2,500,009 | N-Quads, library parser | 63.7 s | 39,300 | 31.9 s | 333.6 MiB |
| 2,500,009 | gzip N-Quads | 62.0 s | 40,400 | 30.9 s | 19.7 MiB |
| 2,500,009 | binary snapshot | 27.8 s | 89,900 | 12.6 s | 41.3 MiB |
| 2,500,009 | gzip binary snapshot | 27.1 s | 92,400 | 11.9 s | 14.5 MiB |
| 5,000,009 | log (40,927 entries, 5,150,087 asserts, 150,078 retracts) | 79.8 s | 62,700 (66,500 lines/s) | 39.1 s | 719.2 MiB |
| 5,000,009 | N-Quads, library parser | 128.7 s | 38,900 | 63.6 s | 668.2 MiB |
| 5,000,009 | gzip N-Quads | 127.6 s | 39,200 | 64.6 s | 39.5 MiB |
| 5,000,009 | binary snapshot | 58.9 s | 84,900 | 24.8 s | 82.4 MiB |
| 5,000,009 | gzip binary snapshot | 61.5 s | 81,300 | 25.6 s | 29.0 MiB |

For every row of the matrix the loaded store held exactly the generated quads, by count and digest.

Where the time goes. Reading and decoding the log lines and making the nodes, with no graph, took 2.3 s at 1 million, 4.7 s at 2.5 million and 9.0 s at 5 million, between 457,000 and 590,000 lines a second. Everything else in a replay is `Assert` and `Retract` into six indexes and the collections they cause. The snapshot saves little of that, and between 40 and 50 percent of every indexed load is garbage collection pause.

### 2b. Rebuild under other GC settings, indexed collection

Server GC on four cores cut the pause and the time by more than any other setting of the collector. A 512 MiB gen0 budget helped a little, and turning concurrent collection off made no consistent difference.

| Triples | From | Workstation, concurrent (default) | Server | Workstation, not concurrent | `GCgen0size` of 512 MiB |
|---|---|---|---|---|---|
| 2,500,009 | log | 40.7 s, pause 20.5 s | 24.6 s, pause 6.7 s | 36.8 s, pause 20.5 s | 36.8 s, pause 17.0 s |
| 2,500,009 | binary | 27.8 s, pause 12.6 s | 20.7 s, pause 5.8 s | 29.5 s, pause 16.4 s | 25.6 s, pause 9.7 s |
| 5,000,009 | log | 79.8 s, pause 39.1 s | 50.8 s, pause 13.1 s | not run | not run |
| 5,000,009 | binary | 58.9 s, pause 24.8 s | 40.3 s, pause 9.0 s | not run | not run |

Server GC peaked at a working set of 7,805 MiB for the 5 million replay (7,467 MiB under workstation) and 8,228 MiB for the 5 million binary load (8,277 MiB).

### 3. The evaluator's reads, default collection

Median and 95th percentile of one call, in milliseconds, on the store rebuilt by log replay. 300 concepts for ancestors, 30 concepts at each level for assets under (three passes), and 5,000 assets, 300 owners and 1,000 concepts for the lookups. The store loaded from the snapshot gave the same figures within noise.

| Read (mean rows returned at 1M / 2.5M / 5M) | 1M median, p95 | 2.5M median, p95 | 5M median, p95 |
|---|---|---|---|
| ancestors of a concept (8) | 0.084, 0.152 | 0.085, 0.186 | 0.072, 0.136 |
| assets typed at or beneath a level 2 concept (6,746 / 17,094 / 34,327) | 7.674, 23.641 | 11.524, 29.564 | 17.359, 44.514 |
| the same for a level 4 concept (707 / 1,800 / 3,612) | 0.499, 1.689 | 0.767, 2.518 | 1.225, 4.144 |
| the same for a level 7 concept (60 / 153 / 306) | 0.028, 0.080 | 0.057, 0.154 | 0.078, 0.179 |
| subject and predicate, an asset's owner (1) | 0.006, 0.008 | 0.007, 0.009 | 0.007, 0.008 |
| predicate and object, the assets of an owner (197 / 495 / 996) | 0.014, 0.018 | 0.015, 0.021 | 0.021, 0.026 |
| predicate and object, the assets of a concept (25 / 63 / 125) | 0.012, 0.014 | 0.014, 0.018 | 0.014, 0.017 |
| subject and predicate, a concept's broader (1) | 0.005, 0.007 | 0.005, 0.007 | 0.006, 0.007 |

A lookup stays in microseconds and a walk grows with the size of what it returns and not with the size of the graph. The assets under a top-level concept at 5 million return 34,000 assets in a median of 17 ms.

### 3b. Reads on the cheaper collections

These runs took few samples and no warm-up, so a p95 is the slowest call and includes first-call costs. The level 2 figure is one concept (74,003 assets at 5 million), where the default's figures are over 30 concepts, so compare the order of magnitude only. The `none` runs took three samples and no wide subtree.

At 5 million, medians in milliseconds. The `indexed` column is the store loaded from the snapshot.

| Read | `indexed` | `three` | `pairs` | `none` |
|---|---|---|---|---|
| ancestors of a concept | 0.082 | 0.100 | 0.149 | 14,798 |
| assets under a level 7 concept | 0.115 | 87.9 | 0.104 | 8,724 |
| assets under a level 4 concept | 1.610 | 1,564 | 1.828 | not run |
| assets under a level 2 concept | 22.2 (30 concepts) | 43,132 (one concept) | 64.9 (one concept) | not run |
| subject and predicate | 0.007 | 0.018 | 0.014 | 1,083 |
| predicate and object, owner | 0.019 | 53.8 | 0.076 | 2,148 |
| predicate and object, classifiedAs | 0.014 | 71.4 | 0.026 | 2,082 |
| subject alone, an asset | 0.009 | 0.012 | 1,340 | 1,217 |
| object alone, a concept | 0.017 | 0.020 | 2,636 | 2,360 |

The `pairs` collection answers every read the walks make, and the two single-term lookups are the cost. The `three` collection is the reverse, and serves a walk down a hierarchy slowly (43 s for the top subtree at 5 million). With no index a single lookup at 5 million takes about a second.

The 1 million and 2.5 million runs follow the same pattern, and the run prints them.

### 4. A write beside the data

Assert, then retract, a batch of 100 quads (ten assets, so up to six graphs) at full size, default collection. Median and 95th percentile in milliseconds over 50 batches.

| Triples | Assert | Retract |
|---|---|---|
| 1,000,009 | 0.427, 0.468 | 0.423, 0.451 |
| 2,500,009 | 0.549, 0.606 | 0.773, 0.869 |
| 5,000,009 | 0.543, 0.651 | 0.333, 0.451 |

After the batches the count and the digest were unchanged at every size. On a graph with no index the same batch took 0.067 ms to assert at 5 million, so most of the cost is index upkeep.

## What it means

- **The in-memory graph is workable at 5 million, and what it costs is memory.** The default graph holds 5,000,009 triples in 6.0 GiB of heap, a working set of 6.8 to 8.1 GiB after it and a peak of 7.0 to 8.2 GiB while loading. Reads stay in microseconds, a hierarchy walk returning 34,000 assets takes tens of milliseconds, and a 100-quad write takes about half a millisecond. A host that cannot give a process 9 GiB cannot hold a deployment of this size with the default collection. The `pairs` collection halves the memory, to 3.4 GiB of heap at 5 million, and leaves the walks at the same order of magnitude, up to a few times slower in the samples of 3b, but then a lookup by subject alone or by object alone scans the store. We did not check which reads the store needs beyond those of the evaluator.
- **Replay without snapshots is not ruled out at this size, and it is bounded by the log and not by the state.** The log we replayed holds about as many lines as the final quads, plus 3 percent of removals. Replay ran at 61,000 to 64,000 final triples a second (65,000 to 68,000 log lines), so it took 80 s for 5 million on the default collector and 51 s under server GC. A log that holds the history of edits is longer than its final state, and the replay time rises by 15 s per million lines on the default collector and 10 s per million under server GC. A log ten times longer than the state would take 13 minutes at 5 million on the default collector. That is the case for a snapshot, and we see no other.
- **A snapshot saves the history and not the loading.** Loading the same final state from our binary form took 59 s against 80 s for the replay at 5 million (40 s against 51 s under server GC), so it is about 1.3 times faster for equal state, since both end in the same assertions into the same indexes. The library's N-Quads parser was slower than the other forms, 129 s at 5 million, and gzip changed nothing but the file size. The binary snapshot is 82 MiB against 668 MiB for N-Quads, and 29 MiB gzipped. A snapshot at an entry number plus a replay of the tail after it would bound the start-up by the tail.
- **The start-up costs are mostly the collector and the indexes, so they can be moved.** Between 40 and 50 percent of every indexed load is GC pause. Server GC cut the 5 million replay from 80 s to 51 s and the binary load from 59 s to 40 s. Fewer indexes cut it more, to 35 s for the `pairs` collection and 26 s for `three`, at the costs in section 1b. Load time scales linearly with triples under every setting.
- **The graph API's writes did not slow at size.** Assert and retract of 100 quads stayed near half a millisecond from 1 to 5 million.
- **The evaluator's reads are not the constraint.** They are fast on the default collection and of the same order on `pairs`, so the choice between them is memory against the two single-term lookups.

## Limits of the measurement

- **The data is uniform and invented.** The shapes are ten triples an asset, one chosen concept, unique labels and serials and small pools of owners, sites and statuses. A real store has skew, long literals, blank nodes and several values for a property, any of which move memory and timings. The vocabulary is small (3,987 concepts) beside the assets, as the evaluator's use of it suggests, but a vocabulary of 100,000 concepts was not tried.
- **One machine, 4 cores, one run per cell.** Only the reads repeat in a run. A load figure is a single measurement, and we did not repeat a load to see its spread. The 2.5 million rows sit between the others in every column, which is some evidence that the figures scale.
- **The log is a file.** A real log in a relational database adds the cost of reading rows and decoding values, which we did not measure. Our own line parser (about 500,000 lines a second) is much cheaper than the graph, and a database driver may not be. The log also holds no history beyond the removals described above.
- **Insertion order.** The assets are asserted in ascending number order, as a log of new assets would be. A random order may change the speed of the tree indexes, which we did not try.
- **Node sharing.** The replay and the snapshot share a node per distinct term, and the memory of the first depends on it, as the unshared replay shows. How far the library's parser shares was not inspected.
- **Memory is a live-heap figure after a forced collection.** It leaves out the collector's own overhead, and the working set is read from the process and includes freed memory the collector keeps. The container offered more than 15 GiB and the runtime reports 10 GiB as available, so a real memory limit may behave differently from what we saw. We did not run under a smaller limit.
- **No concurrency.** The earlier spike showed several readers safe with no writer. We did not run a writer beside readers, which the storage sketch lists as untested, and we did not measure two threads loading.
- **Reads are timed in one thread through the union view.** Enumeration of the results is part of each call. The walks allocate and a collection during a call lands in its tail, so a p95 includes some pauses.
- **The cheaper collections were read lightly.** Few samples and no warm-up, which section 3b says, and `none` took only three samples with no wide subtree because one such call at 1 million took over seven minutes.
- **The GC runs.** One run each, on the indexed collection, at 2.5 million and for server GC also at 5 million. The `GCgen0size` setting was 512 MiB and the setting's effect may differ at other sizes.
- **Not measured.** Start-up of the whole application, the cost of keeping the graph and the database equal, the SQL side of the log, and SPARQL against the loaded graph.

## Files

| File | Holds |
|---|---|
| `FiveMillionTriples.csproj` | the project, which pins dotNetRdf.Core 3.5.2 and takes no repository settings |
| `Model.cs` | the data, the digest and the oracle tables |
| `Terms.cs`, `Files.cs` | terms to nodes, the node cache, and the writers of the log and snapshots |
| `Loaders.cs` | the four loaders, the collections, the digest of a store |
| `Reads.cs` | the walks, the timed reads and the write test |
| `SelfCheck.cs` | the checks that run first |
| `Program.cs` | the commands `all`, `selfcheck`, `gen` and `load` |

## Run

```bash
DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 mise exec dotnet@10.0 -- dotnet run --project spikes/five-million-triples -c Release -- all
```

It needs about 3 GB of disk for the generated files under `spikes/five-million-triples/work/` and about 10 GiB of memory, runs for about 32 minutes on four cores, and writes its output also to `spikes/five-million-triples/results.txt`. Git ignores both. It ends with a line `DONE in N s`, and a line `SELF CHECKS FAILED` stops it before any measurement. Each load line `digest ... SAME QUADS` says the loaded quads are the generated ones.

To run one size, `all --sizes 1000000`. To run one load, generate first and then load, as in `gen 5000000` and `load 5000000 bin pairs --reads full`, where the sources are `log`, `logdecode`, `nq`, `nqgz`, `bin` and `bingz`, the collections `indexed`, `scapegoat`, `three`, `pairs` and `none`, and `--reads` takes `full`, `light`, `minimal`, `scans` or `none`. To try a GC setting, set it in the environment of the command, for example `DOTNET_gcServer=1`.
