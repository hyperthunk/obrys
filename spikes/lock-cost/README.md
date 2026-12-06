<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: what "a write excludes readers" costs a deployment of one node

Run on 2026-12-06 with dotNetRdf.Core 3.5.2 (the in-memory `Graph`, `TripleStore` and `InMemoryDataset`, Leviathan), `Obrys.Eligibility` at the commit this spike was added on, .NET SDK 10.0.404 and runtime 10.0.15, Linux, 4 cores and 16 GiB of memory, workstation GC unless a row says otherwise. Written by an agent.

For BL-07 in the [backlog](../../docs/developer/backlog.md), [OB-KDR-006](../../docs/architecture/decisions/OB-KDR-006-dotnetrdf.md)'s addendum of 2026-12-06, which accepts the rule for the time being with its cost unmeasured, and TD-11. The choice between the lock, a snapshot swapped at commit and a full RDF database stays with the maintainer, and so does the unit of a write.

## Question

What does the rule "a write excludes every reader and every other write, and readers run together" cost readers and writers on one node, for an interactive load, an import and an authoring edit, at 50,000, 1 million and 5 million triples on 2 and 4 cores. Which unit of a write, one entry, batches or stage then publish, costs readers least. How long does a plan's build hold writers off as a scheme grows.

## Method

**The lock is a copy of the rule, not the store's code.** The store's writes are internal to `Obrys.Store` until a later slice, so the spike drives dotNetRDF directly under a lock of the same kind and policy as `Dataset` in `src/Obrys.Store/SparqlEngine.fs`, one `ReaderWriterLockSlim` that refuses recursion, over a `TripleStore` wrapped by an `InMemoryDataset` with no union default graph. A read is a SPARQL query through `LeviathanQueryProcessor` or a lookup of the graph indexes, under the read lock. A write is a SPARQL update through `LeviathanUpdateProcessor` with the flush, or a merge through `TripleStore.Add(graph, true)` with the flush, under the write lock. A plan is built by `Obrys.Eligibility`'s public `Evaluation.plan` through a copy of the store's index reader, under the read lock for the whole build, as `eligibilityPlan` does, and decided by `Evaluation.decide` outside it. `Gate.cs` and `World.cs` hold the copy.

**Readers see only the graphs a control graph lists as live.** That is what lets one small write publish a staged import. The store's own readers read the union of every graph, so the listing is part of the copy and not of the store, and is read under the same hold as the read it scopes.

**Data.** Every datum is invented, domain neutral, under `example.org`, and a pure function of the seed 20261206 and a target size. The model is copied from [five-million-triples](../five-million-triples/README.md), not referenced, a SKOS-like scheme of 3,987 concepts in nine levels and assets of ten triples each in six graphs. The condition is a hierarchical match with one required concept, constrained by a contract whose bound scheme is the model's scheme, so its plan reads 3,987 members at every size.

**Workloads.** Readers are matched to the cores, one reader a core, beside one writer thread, each reader in a closed loop with no pause, so the figures are for a saturated node. Every workload warms up for one second first.

| Workload | Readers do | The writer does |
|---|---|---|
| interactive | 55 percent lookups of an asset's status and class by the graph API, 25 percent evaluations (the asset's candidate read under the lock, then decided from a plan built once), 15 percent a SPARQL query for one asset's triples, 5 percent a SPARQL count of the assets at a site | one status change by SPARQL `DELETE`/`INSERT` every 50 ms, for 10 s |
| interactive-spare-core | the same with one reader fewer than the cores | the same |
| import | 40 percent lookups, 20 percent evaluations, 20 percent a count of the imported triples a reader sees, 10 and 10 percent the two SPARQL queries | one import of new assets, the larger of 20 percent of the size and 100,000 triples, by one of the four write units below |
| authoring | 70 percent evaluations, half of them of the assets whose decision the edit changes, and 30 percent lookups. An evaluation that finds the plan cleared rebuilds it under the read lock, once for all readers | a vocabulary edit every 250 ms for 10 s, by SPARQL update, that moves one concept between a parent under the required concept and one outside it, sets a version in the same update, and clears the plan |

The write unit of an import, measured four ways.

| Unit | What the write does | What a reader may see |
|---|---|---|
| one-entry | builds the import graph outside the lock, then merges it into an existing empty graph and lists it, in one write | nothing, then all |
| adopt | the same, into a name the store does not hold, so dotNetRDF keeps the built graph object and copies nothing (found by the self check, not asked for) | nothing, then all |
| batches | 5,000 triples a write, the lock released between, the graph listed with the first batch | each batch as it lands |
| stage | the same batches into a graph nothing lists, then one write of one triple that lists it | nothing, then all |

**What is reported.** Read latency runs from the call to its answer, the lock's wait included, as median, p95, p99 and maximum. A read is counted where it starts inside the measured window, or starts before it and ends inside or after it, so no read the writer held up is left out. The longest stall is the longest wait to enter the read lock. Writer wait is the time to enter the write lock, and hold the time inside it. The collector's pause inside the window, from `GC.GetTotalPauseDuration`, is reported beside each, since it stops every thread whether or not it holds the lock. Durations go into histograms exact to 1/64 of a value, with the maximum kept exactly.

**The plan step.** Schemes of 1,000 to 1,000,000 members, a tree six wide with three triples a member, each in a process of its own. It times builds alone, then one thread building plans without pause, a writer of one triple arriving every 1 to 10 ms, and one reader of lookups behind them. We measure the whole build under the read lock, of which the cycle check (linear since TD-06 closed) is one part, and `profile` splits the build into the reader's lookups and the plan's own work.

**Memory and disk.** Before each size, each import and each scheme, the run reads the memory free (the smaller of the runtime's remaining limit and `MemAvailable`) and the cores, estimates the step's need at 1,300 bytes a triple with a 15 percent margin and 300 MiB for the process, twice the import where one entry holds the built graph beside the dataset's copy, and skips the step, or halves an import until it fits, where the need exceeds a share of what is free, 60 percent by default (`--share`). It prints each skip and why. `--allow` reports and runs anyway, and is off by default. `--avail-mem-mb` states the memory free, to see what another machine would run. Each size and each core count runs in a process of its own, with fewer cores by `taskset`. Nothing is written to disk but the results file.

**Wrong results fail the run, times never do.** A lookup must find exactly one status and the class the model gives, SPARQL exactly ten triples for an asset and the model's count for a site, an evaluation the oracle's decision for the vocabulary's version read in the same hold as the plan, and an import count only what its unit allows, never falling. After each workload the final statuses, the import's count, the dataset's size and the vocabulary's version are checked.

## Self checks and seeded faults

`selfcheck` passed 37 of 37 before any measurement. Among them, the plan decides each of the 3,987 concepts as the oracle does at both versions, and the plan of version 0 checked against version 1's oracle is caught (12 concepts differ).

`fault` runs four workloads with a fault seeded, and each run's check failed, 4 of 4.

| Seeded fault | Caught by |
|---|---|
| batches checked against the promise of one entry | 16,260 reads saw part of the import |
| one entry with readers that take no lock | 14,574 partial counts, first "203 of 200000" |
| batches with readers that take no lock | partial counts between batches and an `InvalidOperationException` from a set changed under enumeration |
| interactive with each status change split into a delete and an insert, two writes | 17 lookups found no status |

## Results

Read latency and writer figures are in milliseconds, as median / p95 / p99 / maximum unless stated. 5 million ran only on 4 cores, in a separate run with `--share 0.8`, since its base needs 7.3 GiB and 60 percent of the 10.0 GiB the runtime reported free allows 6.0 GiB. Its peak working set was 9.9 GiB with 15 GiB free, so nothing paged.

### Interactive

| Size | Cores | Readers | Reads/s | Read latency | Longest stall | Writer wait median / p95 / max | Writer hold median / max | Collector paused in 10 s |
|---|---|---|---|---|---|---|---|---|
| 50,000 | 4 | 4 | 71,007 | 0.014 / 0.227 / 0.500 / 120 | 5.85 | 4.06 / 14.42 / 33.46 | 0.229 / 2.51 | 252 |
| 50,000 | 4 | 3 | 78,111 | 0.012 / 0.150 / 0.236 / 12.68 | 3.21 | 0.197 / 7.14 / 15.99 | 0.164 / 1.99 | 83 |
| 1,000,000 | 4 | 4 | 40,175 | 0.017 / 0.303 / 0.664 / 602 | 4.51 | 5.83 / 30.15 / 244 | 0.262 / 4.45 | 2,827 |
| 1,000,000 | 4 | 3 | 55,792 | 0.015 / 0.225 / 0.340 / 22.56 | 1.46 | 0.231 / 6.62 / 12.17 | 0.174 / 2.44 | 468 |
| 5,000,000 | 4 | 4 | 21,527 | 0.019 / 0.680 / 1.26 / 852 | 218 | 8.78 / 36.70 / 107 | 0.315 / 2.85 | 4,069 |
| 5,000,000 | 4 | 3 | 27,674 | 0.017 / 0.549 / 0.819 / 202 | 2.75 | 0.565 / 5.83 / 9.71 | 0.170 / 1.12 | 2,420 |
| 50,000 | 2 | 2 | 38,466 | 0.014 / 0.180 / 0.410 / 137 | 5.87 | 3.96 / 39.85 / 138 | 0.199 / 2.16 | 220 |
| 50,000 | 2 | 1 | 26,608 | 0.012 / 0.141 / 0.211 / 2.82 | 0.565 | 0.054 / 1.87 / 7.07 | 0.164 / 0.587 | 25 |
| 1,000,000 | 2 | 2 | 26,928 | 0.015 / 0.233 / 0.438 / 491 | 5.46 | 4.85 / 38.80 / 149 | 0.207 / 31.21 | 2,217 |
| 1,000,000 | 2 | 1 | 22,262 | 0.014 / 0.186 / 0.254 / 116 | 0.300 | 0.062 / 0.852 / 10.35 | 0.168 / 0.295 | 411 |

The medians by kind of read at 1 million on 4 cores were 0.013 ms for a lookup, 0.027 for an evaluation, 0.172 for the SPARQL query of one asset and 0.291 for the SPARQL count of a site.

### Import

The import was 100,000 triples at 50,000, 200,000 at 1 million and 1,000,000 at 5 million. Elapsed runs from the first write's request to the last write's end. Stall is the longest wait to enter the read lock.

| Size | Cores | Unit | Elapsed | Lock held in all | Writes | Hold median / max | Longest stall | Read p99 / max | Collector paused |
|---|---|---|---|---|---|---|---|---|---|
| 50,000 | 4 | one-entry | 537 | 537 | 1 | 537 | 538 | 539 / 539 | 1 |
| 50,000 | 4 | adopt | 9 | 0.053 | 1 | 0.053 | 0.106 | 0.803 / 474 | 0 |
| 50,000 | 4 | batches | 2,628 | 514 | 20 | 23.86 / 49.21 | 50.76 | 0.811 / 656 | 1,738 |
| 50,000 | 4 | stage | 2,799 | 1,227 | 21 | 24.12 / 759 | 760 | 0.786 / 760 | 1,973 |
| 1,000,000 | 4 | one-entry | 893 | 892 | 1 | 892 | 892 | 892 / 892 | 245 |
| 1,000,000 | 4 | adopt | 7 | 0.095 | 1 | 0.095 | 2.32 | 2.39 / 1,170 | 0 |
| 1,000,000 | 4 | batches | 5,234 | 1,750 | 40 | 25.95 / 771 | 771 | 1.57 / 845 | 3,619 |
| 1,000,000 | 4 | stage | 5,383 | 2,196 | 41 | 23.59 / 586 | 587 | 1.74 / 1,110 | 3,834 |
| 5,000,000 | 4 | one-entry | 7,796 | 7,789 | 1 | 7,789 | 7,789 | 7,790 / 7,790 | 3,171 |
| 5,000,000 | 4 | adopt | 13 | 1.17 | 1 | 1.17 | 1.20 | 2.65 / 1,227 | 0 |
| 5,000,000 | 4 | batches | 32,377 | 9,075 | 200 | 28.57 / 880 | 929 | 28.84 / 931 | 23,083 |
| 5,000,000 | 4 | stage | 41,185 | 8,477 | 201 | 27.53 / 820 | 824 | 27.26 / 12,276 | 32,338 |
| 50,000 | 2 | one-entry | 419 | 415 | 1 | 415 | 416 | 419 / 834 | 0 |
| 50,000 | 2 | adopt | 7 | 0.034 | 1 | 0.034 | 0.087 | 1.06 / 914 | 0 |
| 50,000 | 2 | batches | 1,183 | 479 | 20 | 22.81 / 31.45 | 31.79 | 0.754 / 264 | 425 |
| 50,000 | 2 | stage | 1,528 | 458 | 21 | 23.33 / 32.05 | 32.89 | 1.23 / 666 | 820 |
| 1,000,000 | 2 | one-entry | 954 | 950 | 1 | 950 | 951 | 956 / 1,524 | 307 |
| 1,000,000 | 2 | adopt | 5 | 0.046 | 1 | 0.046 | 0.344 | 964 / 964 | 0 |
| 1,000,000 | 2 | batches | 4,613 | 1,167 | 40 | 29.10 / 52.33 | 53.94 | 9.18 / 1,333 | 2,761 |
| 1,000,000 | 2 | stage | 4,537 | 1,978 | 41 | 28.05 / 510 | 511 | 9.44 / 1,474 | 2,779 |

One run at 1 million on 4 cores under server GC (`DOTNET_gcServer=1`) gave one entry a stall of 1,108 ms, adopt 0.391 ms, batches a hold median of 30.93 and maximum of 46.73 ms with a longest stall of 47.50 ms (collector 995 ms), and stage 35.13 and 256 ms with a stall of 256 ms (collector 1,327 ms).

A read's maximum latency can exceed every write's hold. The collector's pauses go on after a large write ends and stretch reads that hold the lock then, and the "collector paused" column counts only to the window's end.

### Authoring

| Size | Cores | Plan builds | Build hold median / p95 / max | Writer wait median / p95 / max | Longest stall | Reads/s |
|---|---|---|---|---|---|---|
| 50,000 | 4 | 40 | 46.14 / 57.67 / 135 | 5.37 / 36.18 / 37.24 | 3.98 | 264,299 |
| 1,000,000 | 4 | 39 | 62.39 / 87.03 / 175 | 13.37 / 36.70 / 37.05 | 4.10 | 166,969 |
| 5,000,000 | 4 | 34 | 66.06 / 77.59 / 80.35 | 23.86 / 33.55 / 36.81 | 5.70 | 105,061 |
| 50,000 | 2 | 40 | 50.33 / 164 / 166 | 0.0096 / 25.43 / 33.37 | 94.88 | 105,433 |
| 1,000,000 | 2 | 39 | 63.96 / 193 / 213 | 0.0046 / 21.50 / 25.05 | 2.65 | 73,278 |

Each edit's own hold was 0.25 to 0.33 ms at the median. Every evaluation matched the oracle for the version its plan was built at, including 11 to 500 assets whose decision each edit changes.

### The plan as a scheme grows

On 4 cores, one builder, a writer arriving every 1 to 10 ms and one reader of lookups.

| Members | Build alone median / p95 / max | ms a thousand members | Writer wait median / p95 / max | Writes | Reader's longest stall | Collector paused |
|---|---|---|---|---|---|---|
| 1,000 | 5.44 / 27.79 / 133 | 5.44 | 3.80 / 7.01 / 109 | 544 | 109 | 140 |
| 10,000 | 98.57 / 329 / 329 | 9.86 | 88.08 / 218 / 251 | 43 | 251 | 1,120 |
| 100,000 | 1,627 / 3,664 / 3,664 | 16.27 | 1,560 / 1,603 / 1,603 | 5 | 1,603 | 1,979 |
| 1,000,000 | 19,596 / 23,360 / 23,360 | 19.60 | 16,106 / 20,499 / 20,499 | 5 | 20,500 | 19,678 |

`profile` splits single builds, three at each size in one process. The reader made two lookups a member plus ten at every size, and took 53 to 62 percent of the third build. Less the collector's pauses, the third build cost 15.9 ms at 1,000 members, 109 ms at 10,000, 1,370 ms at 100,000 and 12,818 ms at a million, 11 to 16 µs a member. The rise per member in the table above is the collector's. The table's 5.44 ms at 1,000 is the median of 186 warm builds, and the profile's third build is not yet warm.

## Findings

1. **A short read costs little under the rule.** At every size the median wait to enter the read lock was under a microsecond, and a lookup's median latency 9 to 14 µs. Most of a read's cost is the read.
2. **A writer's wait grows when readers take every core.** With readers on every core the writer's median wait was 4 to 9 ms and its p95 14 to 40 ms, against holds of 0.2 to 0.3 ms. With one core left over it fell to 0.05 to 0.6 ms, and the readers' throughput rose at 4 cores. Our hypothesis is that a writer that has signalled its wait must be scheduled again when the last reader leaves, and with every core busy that takes milliseconds, which `ReaderWriterLockSlim`'s spinning may add to. The spike did not separate the two.
3. **One entry stalls every reader for the whole import**, at 4 to 8 µs a triple. 892 ms for 200,000 triples at a million, 7.8 s for a million triples at 5 million.
4. **Batches and stage bound the stall to one batch's hold** in the median, 23 to 29 ms for 5,000 triples, but the collector's pauses inside a hold stretched the worst stall to 510 to 930 ms in five of the six runs at a million and 5 million under workstation GC (the sixth 54 ms), and to 47 and 256 ms under server GC in one run. They take 3 to 6 times the elapsed time of one entry and hold the lock about as long in all or longer. Stage costs the same as batches plus one write of one triple, and no reader saw part of an import.
5. **Adopting a graph built outside the lock costs readers nothing measurable.** `TripleStore.Add(graph, true)` under a name the store does not hold keeps the caller's object, so a write of a whole new named graph held the lock 0.03 to 1.2 ms for 100,000 to a million triples, with every reader seeing nothing and then all of it. It fits only an import into a new named graph.
6. **A long read stalls every reader once a writer arrives.** The lock is writer-preferring, so a reader that comes after a waiting writer waits for the long read and then the write. Behind a plan's build the lookup reader's longest stall equalled the writer's wait, 109 ms at 1,000 members, 1.6 s at 100,000 and 20.5 s at a million, for lookups that take 1 to 3 µs.
7. **A plan of 3,987 members holds the read lock 46 to 66 ms** at the median, so an authoring edit waits up to about one build, 25 to 37 ms at most here. The build is linear in the members less the collector, 11 to 16 µs a member, and the collector's pauses grow with the heap and make it 20 µs a member at a million.
8. **The collector gave the largest pauses.** It paused 23 to 32 s of the 32 to 41 s of a batched import at 5 million, and 2.8 s of 10 s of interactive load at a million, stopping readers and writer alike, and readers holding the lock through a pause hold writers off for it. Server GC halved or better the worst stalls of batches and stage at a million in one run.
9. **No wrong result in any run.** Every check passed, with the lock, at every size and core count.

## The write unit, a leaning for the maintainer

Stage then publish, with the stage built outside the lock wherever the import is a new named graph. The measured case is that one entry stalls every reader for the whole import (about 1 s per 200,000 triples), batches let readers see part of an import, and stage gives the one-entry promise at the reader cost of batches, one batch's hold at a time. Where the import fills a graph of its own, building it outside the lock and adopting it under its name makes the publish the whole write, 1.2 ms for a million triples. Either way needs what the store does not have yet, readers that skip a graph not yet live, since its readers read the union of every graph, and a log entry for the publish that names what it makes live (OB-KDR-008). The collector's pauses inside a batch's hold were the larger cost and are outside the rule, so the batch size and the GC mode are worth deciding with the unit.

## Defects found

- **None in dotNetRDF.** The adoption in finding 5 is documented behaviour of `GraphCollection.Add` rather than a defect, but it means a caller of `TripleStore.Add` under a new name keeps a live reference to a graph inside the store. The store's `loadTurtle` and `addTriples` build their graph themselves and drop it, so no caller holds one today, and a later write path that adopts must keep it so.
- **In our rule, a convoy.** A read held for long, a plan's build being the one the store has, stalls every other reader as soon as one writer waits (finding 6). As a hypothesis, at a scheme of 100,000 members or more this is the binding limit of the rule on one node, more than the writes themselves.
- **In our rule, no way to stage.** The store's readers read the union of every graph, so stage then publish cannot be built on the rule as it stands without a listing of live graphs, or a graph name readers skip.

## Limits

- One machine, one run of each case, invented data and a warm cache. Medians repeat closely between core counts, maxima do not.
- A copy of the lock rule driving dotNetRDF directly, not the store's code, with readers scoped by a listing the store does not have.
- Readers in a closed loop with no pause saturate the node, which is a worst case for writers and not a measured request rate.
- The plan step's scheme is a regular tree, and a scheme with more links per member, or a wider one, would cost more a member.
- 5 million ran on 4 cores only, and above the default share of memory.
- Server GC was measured once, at 1 million on 4 cores.
- The core counts of 2 are the first two cores of the same machine by `taskset`, so memory bandwidth and caches are those of 4.

## What another machine would run

`plan` prints what the memory check allows without loading anything. With 2 GiB free (`plan --avail-mem-mb 2048`) it runs 50,000 with every workload and import, skips 1 million (1.7 GiB needed, 1.2 GiB allowed) and 5 million (7.3 GiB needed), and runs the plan step to 100,000 members, skipping a million (5.0 GiB needed). Here, with 10.0 GiB reported free, the default share ran 50,000 and 1 million and every scheme, and skipped 5 million.

## Files

| File | Content |
|---|---|
| `Program.cs` | commands, options, a process for each size and core count |
| `Gate.cs`, `World.cs` | the copy of the lock rule, the dataset, its reads and writes, and the copy of the store's index reader |
| `Eligible.cs` | the condition, the authoring edit and the oracle |
| `Workloads.cs` | the three workloads, the four write units and the plan step |
| `Histogram.cs`, `Sizing.cs` | the latency buckets and the memory check |
| `SelfCheck.cs`, `Profile.cs` | the self checks, the seeded faults and the split of a plan's build |
| `Model.cs`, `Terms.cs` | the data, copied from five-million-triples and log-schema |

`results*.txt`, `bin/` and `obj/` are generated and ignored.

## Run

```bash
mise exec -- dotnet run --project spikes/lock-cost -c Release -- selfcheck
mise exec -- dotnet run --project spikes/lock-cost -c Release -- fault
mise exec -- dotnet run --project spikes/lock-cost -c Release -- plan
mise exec -- dotnet run --project spikes/lock-cost -c Release -- all
```

`all` took 516 s here. It writes `results.txt` beside this file and ends with `DONE in N s, every check passed`, or names a failed check and exits non-zero. `--cores 4,2`, `--sizes`, `--scheme-sizes`, `--share`, `--avail-mem-mb`, `--allow`, `--seconds`, `--batch`, `--import-min`, `--gc server` and `--out` change the run. One size alone is `run --size N`, the plan step alone `plans`, and the split of a build `profile`. The 5 million figures above came from `run --size 5000000 --share 0.8` and the server GC row from `run --size 1000000` with `DOTNET_gcServer=1` set.

The pass line is that every self check passes, every seeded fault is caught and every workload reports `check: pass`. Times never fail the run.
