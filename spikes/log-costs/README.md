<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: what replay, start-up, the collector and a publish cost on the store as built

Run on 2026-12-07 with dotNetRdf.Core 3.5.2, Microsoft.Data.Sqlite as the store pins it, .NET SDK 10.0.404 and runtime 10.0.15, on Linux with 4 cores and 16 GiB of memory, of which the runtime reported 10,256 MiB free. Written by an agent.

For OB-3c6, OB-KDR-008 answers 38, 39 and 59, and TD-14. The figures and what they mean for decisions are in the [OB-3c6 Validation Pack](../../docs/developer/validation/OB-3c6.md).

## Question

Why does replay hold about 3 KiB a quad where five-million-triples held 1.28 KiB a triple, what does start-up cost at 100,000 and 1,000,000 quads and where does the time go, which collector mode stalls readers least during a write load and a plan build and at what memory, and what does an adoption's publish cost, its check in parts and the ways to cut it.

## Method

**The store's own code.** The program compiles the store's sources into itself, as `plan-copy` does, so it measures the store as built and reaches its internal operations with no change to the store. A log is filled by appending sealed entries of 500 quads directly, each with its canonical text, gzip, digest and stamp, so the fill is quick and the replay is the store's own `openDataset`.

**Data, every IRI under `example.org`.**

- `unique` is `log-change`'s data, an IRI subject new for each quad, one of 40 predicates and a typed integer literal new for each quad, in 16 graphs. Two distinct terms a quad.
- `shared` is an asset of ten triples, five IRIs from small pools, two plain literals, an integer, a date and a tagged literal, in six graphs. 0.41 distinct terms a quad, close to five-million-triples' data.
- The collector's work adds to `shared` the seven condition quads of `plan-copy` and a scheme of members in a tree six wide, three triples a member.

**Memory.** Each load runs in a process of its own. The heap is the live heap after a forced full collection, after the load less before it. `units` measures single objects the same way, over 100,000 copies. `memory` loads the same quads through the graph API four ways, one thing varied at a time, one node for each distinct term, a new node, URI and string for each term of each quad as the store makes them, new nodes over one URI for each distinct IRI, and new nodes and URIs over one string for each distinct text. `census` counts the distinct node, URI and string objects the graphs hold, by reference. `live` fills a dataset by `change` and measures it in the same process.

**Start-up.** `startup` is `openDataset` timed, with the allocated bytes, the collector's pauses and full collections during it, and the peak working set. `breakdown` runs a copy of the replay loop with each part timed apart, the cursor, the metadata checks, gzip, the digest, the patch reader and within it the IRI acceptance and the second writing of each line, the patch rules and the apply. It makes its nodes as the store did before OB-3c6, so its memory is that of the store before the fix and its times are the parts' shares. With `--sharing yes` it shares one node for each distinct term through a dictionary held during replay alone.

**The collector.** `work` replays a log, then for ten seconds runs readers of a short plan on every core but one, a writer of one quad by `change` every 1 to 10 ms from a seeded generator, and a builder of a plan over the whole scheme without pause. It checks that the collector is in the mode named and that every write was applied. A read's time is given whole and less the collector's pauses during it (`GC.GetTotalPauseDuration`). Modes are set by `DOTNET_gcServer`, `DOTNET_gcConcurrent` and `DOTNET_GCDynamicAdaptationMode`, and cores by `taskset`. The mode `server concurrent adaptation` states all three as the web host's project does, and `--modes` names the modes to run, separated by semicolons. Each run opens a fresh copy of the filled log.

**Publish.** `publish` adopts `count` new triples into a graph of their own in batches of 15,000, then publishes it. Until T10 of the review of 2026-12-08 it also read the publish's hold of the write lock through a stopwatch in the store's test seam. That stopwatch was removed (STD-1), so the column of the hold below was measured with the store's sources as they were before T10, for example at commit `5cef8d0`, and a run of this program no longer gives it. It then builds an equal graph apart and times the publish's check in parts, enumerating the triples, converting them to terms, accepting them as the log's quads, writing each line, SHA-256 of each line and the sum modulo 2^256, and three faster ways to the same digest, each compared with the digest the batches recorded.

**Node sharing (TD-20).** `import` fills a dataset of 10,000 `shared` quads, then adopts `count` triples of the shape named into a graph of their own in batches of 15,000, or stages them with `--unit stage`, and publishes it. It gives the heap the import added once its batches are applied and before its publish, and after its publish, each less the heap before it. `all-sharing` runs `startup` and `import` at each shape and size.

**Every orchestrator** (`all-memory`, `all-startup`, `all-gc`, `all-publish`, `all-sharing`) checks the memory and the disk free before each step, prints `SKIP` for a step that does not fit 60 percent of the memory free, runs each step three times in processes of its own and prints the median with the lowest and highest. A run fails on a wrong result, never on time.

```bash
cd spikes/log-costs
mise exec -- dotnet build -c Release
# the apphost needs DOTNET_ROOT set to the SDK mise installed
bin/Release/net10.0/LogCosts all-memory --size 1000000
bin/Release/net10.0/LogCosts all-startup
bin/Release/net10.0/LogCosts all-gc
bin/Release/net10.0/LogCosts all-publish
bin/Release/net10.0/LogCosts all-sharing
```

## Found

Medians of three runs, with the lowest and highest where they differ. A MiB is 1,048,576 bytes.

### Replay's memory, at 1,000,000 quads

| Load | `unique` B/quad | `shared` B/quad |
|---|---|---|
| graph API, one node for each distinct term | 2,758 | 1,294 |
| graph API, new nodes over one URI for each distinct IRI | 2,342 | 1,387 |
| graph API, new nodes and URIs over one string for each distinct text | 3,006 | 2,261 |
| graph API, a new node, URI and string for each term of each quad | 3,214 | 2,557 |
| the store's replay before OB-3c6 | 3,214 | 2,561 |
| the store's `change`, before OB-3c6 | 3,214 | 2,557 |
| replay sharing one node for each distinct term | 2,758 | 1,297 |
| the store's replay after OB-3c6, one URI for each XML Schema datatype | 2,766 | 2,454 |
| the store's `change` after OB-3c6 | 2,766 | 2,449 |

The census of the store's replay before the fix counted 3 nodes, 3 URIs and 4 strings a quad on both shapes, against 2.0 distinct terms a quad for `unique` and 0.41 for `shared`. After the fix it counts 2.0 and 2.5 URIs a quad. A URI over its own string holds 376 bytes once its absolute form is read and 176 before. A typed literal over its own datatype URI holds 536 bytes against 88 over a shared one.

So replay holds no more than the graph API holds for nodes made the same way, and what replay holds is set by how its nodes are made and by the data. Nodes made anew for each term of each quad cost 2.0 times the shared form on `shared`, which is what five-million-triples found (2,499 against 1,282). On `unique`, `log-change`'s data, the shared form itself costs 2,758 bytes, since every quad brings two new terms, and the store's way added 17 percent. The 3 KiB of OB-3c3 is the two together.

Sharing nodes during replay alone, through a dictionary dropped afterwards, cut the time as well, 24.5 s (23.5 to 26.7) against the store's 34.9 s on `shared`, with a peak working set of 1,937 MiB against 3,033 MiB.

### Start-up, the store as built after OB-3c6, `shared`

| Quads | Open s | µs a quad | Heap MiB | B/quad | Allocated MiB | Collector paused s | Full collections | Peak working set MiB |
|---|---|---|---|---|---|---|---|---|
| 100,000 | 4.3 (3.9 to 4.3) | 42.8 | 232 | 2,435 | 993 | 1.16 | 9 | 463 |
| 1,000,000 | 29.8 (29.0 to 31.5) | 29.8 | 2,340 | 2,454 | 9,991 | 12.7 | 13 | 2,981 |
| 5,000,000 | not run | | | | | | | |

5,000,000 quads would hold about 11.4 GiB of heap at 2,454 bytes a quad, more than 60 percent of the 10 GiB the runtime reported free, so it was skipped. Linear in quads, as five-million-triples found, it would open in about 150 s.

Where the time goes, from `breakdown`'s copy of the loop at 1,000,000 quads, whose parts sum to 31.0 s (29.2 to 33.2).

| Part | ms | Share |
|---|---|---|
| cursor, reading the rows | 321 | 1.0 % |
| metadata, sequence, epoch and stamp | 80 | 0.3 % |
| gzip | 469 | 1.5 % |
| digest | 647 | 2.1 % |
| patch reader, the canonical reader | 9,749 | 31.4 % |
| of which the IRI acceptance | 4,834 | 15.6 % |
| of which writing each line again | 2,545 | 8.2 % |
| patch rules against the dataset | 6,014 | 19.4 % |
| apply | 13,438 | 43.3 % |

At 100,000 quads the same parts are 58, 22, 73, 66, 1,051 (583 and 467), 505 and 1,447 ms of 3.2 s. The collector's pauses are 43 percent of the open at a million.

### The collector, 10 s of readers, a writer and a plan builder after a replay

Readers on every core but one, a write every 1 to 10 ms, plans over the whole scheme built without pause. Server concurrent is the runtime's default for the server collector, with dynamic adaptation (DATAS) on.

| Mode | Cores | Quads, scheme | Replay s | Peak MiB | Worst read ms | Less collector ms | Reads over 100 ms | Write p50 ms | Build p50 ms | Collector in window s |
|---|---|---|---|---|---|---|---|---|---|---|
| workstation concurrent | 4 | 100k, 10k | 3.7 | 707 | 150 | 11.8 | 72 | 37.3 | 338 | 5.4 |
| workstation concurrent | 2 | 100k, 10k | 4.0 | 691 | 169 | 9.2 | 27 | 24.8 | 286 | 3.8 |
| workstation non-concurrent | 4 | 100k, 10k | 4.1 | 707 | 172 | 12.1 | 102 | 36.2 | 359 | 5.2 |
| workstation non-concurrent | 2 | 100k, 10k | 4.1 | 690 | 172 | 8.7 | 27 | 16.3 | 283 | 3.9 |
| server concurrent | 4 | 100k, 10k | 2.8 | 619 | 26 | 16.3 | 0 | 11.3 | 201 | 1.9 |
| server concurrent | 2 | 100k, 10k | 3.5 | 545 | 43 | 12.1 | 0 | 18.3 | 170 | 1.3 |
| server concurrent, no adaptation | 4 | 100k, 10k | 3.1 | 1,805 | 170 | 37.4 | 6 | 36.1 | 164 | 0.9 |
| server concurrent, no adaptation | 2 | 100k, 10k | 3.6 | 1,108 | 197 | 50.4 | 1 | 31.1 | 154 | 0.8 |
| server non-concurrent | 4 | 100k, 10k | 2.8 | 608 | 115 | 13.4 | 6 | 10.2 | 178 | 2.2 |
| server non-concurrent | 2 | 100k, 10k | 3.0 | 539 | 200 | 10.3 | 1 | 18.3 | 157 | 1.4 |
| workstation concurrent | 4 | 1M, 100k | 30.6 | 3,307 | 168 | 15.4 | 99 | 36.2 | 3,434 | 5.6 |
| workstation concurrent | 2 | 1M, 100k | 33.7 | 3,307 | 213 | 10.0 | 30 | 21.1 | 2,696 | 4.4 |
| workstation non-concurrent | 4 | 1M, 100k | 29.1 | 3,176 | 198 | 12.3 | 107 | 36.9 | 3,550 | 5.7 |
| workstation non-concurrent | 2 | 1M, 100k | 26.9 | 3,181 | 215 | 8.8 | 30 | 17.4 | 2,768 | 4.7 |
| server concurrent | 4 | 1M, 100k | 18.3 | 3,326 | 28.5 | 13.8 | 0 | 8.8 | 2,045 | 2.1 |
| server concurrent | 2 | 1M, 100k | 21.2 | 3,307 | 67.6 | 16.2 | 0 | 26.4 | 1,866 | 1.7 |
| server concurrent, no adaptation | 4 | 1M, 100k | 19.1 | 4,376 | 112 | 8.5 | 3 | 36.2 | 1,819 | 1.1 |
| server concurrent, no adaptation | 2 | 1M, 100k | 21.3 | 3,665 | 201 | 8.5 | 2 | 27.7 | 1,893 | 1.5 |
| server non-concurrent | 4 | 1M, 100k | 19.2 | 3,430 | 65.8 | 19.5 | 0 | 8.3 | 1,837 | 2.2 |
| server non-concurrent | 2 | 1M, 100k | 23.5 | 3,178 | 49.9 | 12.1 | 0 | 23.7 | 1,978 | 1.8 |

The heap after replay was 242 MiB and 2,363 MiB in every mode. Less the collector's pauses, the worst read was 8 to 50 ms in every mode, so what a reader waits for beyond a few tens of milliseconds is the collector and not the lock. The server collector with dynamic adaptation, the runtime's default for it, gave the lowest worst read at every size and core count but one, no read over 100 ms, replay 35 to 40 percent faster at a million, and a peak working set within 1 percent of the workstation collector's at a million and 12 to 21 percent under it at 100,000. With adaptation off the server collector's peak rose by up to 2.9 times at 100,000 and its worst read was no better than the workstation's.

### Adoption and publish, `shared` triples into a graph of their own, batches of 15,000

| Quads | Adopt s | Batch median ms | Publish ms | Write lock held ms |
|---|---|---|---|---|
| 100,000 | 4.5 (4.5 to 5.2) | 725 | 934 (858 to 949) | 1.6 (1.4 to 2.2) |
| 500,000 | 19.0 (18.2 to 20.1) | 535 | 2,884 (2,660 to 3,779) | 1.2 (1.0 to 1.6) |
| 1,000,000 | 36.2 (34.8 to 37.7) | 527 | 7,387 (5,189 to 9,116) | 0.9 (0.8 to 1.2) |

The orchestrator's estimate for a million, 6,322 MiB, was over 60 percent of the memory free, so the three runs at a million were run as `publish --size 1000000` directly, with 15 GiB available and nothing else running.

The publish's check, answer 59, in parts over an equal graph built apart, ms.

| Part | 100,000 | 500,000 | 1,000,000 |
|---|---|---|---|
| enumerate the triples | 46 | 367 | 347 |
| convert each to terms | 740 | 326 | 464 |
| accept each as the log's quad | 138 | 1,296 | 2,493 |
| write each line | 359 | 646 | 1,429 |
| SHA-256 of each line | 74 | 343 | 583 |
| sum modulo 2^256 with `BigInteger` | 37 | 235 | 300 |
| the parts together | 1,391 | 3,262 | 5,620 (5,414 to 6,287) |
| the store's `addToDigest` over the accepted quads | 308 | 713 | 1,471 |
| the sum as four 64-bit words with carries, in place of `BigInteger` | 14 | 31 | 54 |
| acceptance with each distinct IRI accepted once | 121 | 288 | 507 |
| the whole check split across the 4 cores | 178 | 576 | 1,104 |

Each faster way gave the digest the batches recorded, in every run. The conversion at 100,000 is the first in its process and includes the runtime's compilation of the code.

So a publish holds readers off for about a millisecond at every size, and holds other writers off for the length of its check, 5 to 9 s at a million, of which accepting each quad again is the largest part.

### Node sharing, replay and an import of several batches, before and after

`all-sharing` on `main` before and on the branch that shares one node for each distinct term after, three runs each. Bytes a quad, with replay's and the import's peak working set in MiB.

| Shape | Quads | Replay before | Replay after | Import staged before | Import staged after | Import published after | Peak before | Peak after |
|---|---|---|---|---|---|---|---|---|
| `shared` | 100,000 | 2,435 | 1,301 | 2,456 | 1,360 | 1,319 | 606 | 510 |
| `shared` | 1,000,000 | 2,454 | 1,297 | 2,416 | 1,297 | 1,261 | 3,264 | 2,058 |
| `unique` | 100,000 | 2,787 | 2,331 | 2,823 | 2,650 | 2,368 | 658 | 629 |
| `unique` | 1,000,000 | 2,766 | 2,310 | 2,799 | 2,616 | 2,343 | 3,709 | 3,541 |

The peaks are the import's. Replay at a million took 31.5 s before and 24.9 s after on `shared`, and 28.9 s and 30.2 s on `unique`. The import at a million took 35.4 s and 32.3 s on `shared`, 35.9 s and 35.7 s on `unique`. Before the publish an import's table holds a key and a node for each distinct term, 273 bytes a quad on `unique` at a million, which the publish frees. With a table for each batch instead, an import at a million staged and published 1,336 bytes a quad on `shared` and staged 2,344 on `unique`, with peaks of 2,111 and 3,369 MiB.
