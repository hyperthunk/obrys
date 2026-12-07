<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3c6: Validation Pack

**Slice:** OB-3c6, the closing slice of OB-3c, in the [sketch of OB-3c](../sketches/ob-3c-log-of-changes.md).
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 29, 31, 38, 39 and 59, with [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md) and [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md).
**Run:** 2026-12-07, Linux x64 with 4 cores and 16 GiB of memory, of which the runtime reported 10,256 MiB free and no container limit was seen, 13 GiB of disk free, .NET SDK 10.0.404 and runtime 10.0.15, on a tree with every `bin` and `obj` under `src/` and `tests/` deleted. Authored by an agent in autonomous mode, so each result below was read in full. `vyvid.toml` is not trusted on this machine.

## Figures for decisions

Medians of three runs, with the spread in the [spike's README](../../../spikes/log-costs/README.md). Every figure is from `spikes/log-costs` on the store as built after this slice unless the row says otherwise.

| Question | Figure |
|---|---|
| why replay held about 3 KiB a quad | the store makes a new node, URI and string for each term of each quad. On data like five-million-triples' that doubles the heap, 2,561 bytes a quad against 1,294 for shared nodes. `log-change`'s data has two new terms a quad and holds 2,758 even shared |
| the fix made, one URI for each XML Schema datatype | 3,214 to 2,766 bytes a quad on `log-change`'s data, 2,561 to 2,454 on five-million-triples'-like data |
| sharing every node during replay, not made | 1,297 bytes a quad, replay 24.5 s against 34.9 s, peak working set 1,937 MiB against 3,033 MiB |
| start-up at a million quads | 29.8 s, 2,340 MiB of heap, peak working set 2,981 MiB, 12.7 s of it collector pauses |
| start-up at 5 million | not run, it needs about 11.4 GiB of heap. About 150 s by linear extrapolation |
| where start-up's time goes at a million | apply 43 %, patch reader 31 % (IRI acceptance 16 %, lines written again 8 %), patch rules 19 %, digest 2 %, gzip 1.5 %, cursor 1 % |
| worst reader stall, a million quads, scheme of 100,000, 4 cores | workstation concurrent 168 ms, server concurrent 28.5 ms, 8.5 to 19.5 ms less the collector in every mode |
| worst reader stall, same, 2 cores | workstation concurrent 213 ms, server concurrent 67.6 ms, server non-concurrent 49.9 ms |
| peak working set, a million quads, 4 cores | workstation concurrent 3,307 MiB, server concurrent 3,326 MiB, server with adaptation off 4,376 MiB |
| publish at a million quads | 7.4 s holding other writers, 0.9 ms holding readers. The check's parts 5.6 s, of which accepting each quad again 2.5 s |
| answer 59's check with each IRI accepted once, or across 4 cores | 2.5 s to 0.5 s for the acceptance, or 5.6 s to 1.1 s for the whole check |
| the import estimate's 1,288 bytes a quad | about half of what the store holds, 1.9 times under on five-million-triples'-like data and 2.1 times on `log-change`'s, after the fix |
| the build audit | refuses a restore of AngleSharp 1.4.0, direct or brought in by dotNetRdf.Core 3.5.2, with `NU1902` as an error |

## Commands and results

| Command | Result |
|---|---|
| `mise exec -- dotnet restore --locked-mode` | Restored all sixteen projects, no `NU1xxx` report and no audit finding. |
| `mise exec -- dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors, 20.8 s. |
| `mise exec -- dotnet test -c Release --no-build` | Passed. 1,068 tests, 0 failed, 0 skipped, 39.6 s. |
| `mise exec -- dotnet build spikes/log-costs -c Release` | Build succeeded, 0 warnings, 0 errors. |
| `LogCosts all-memory --size 1000000` | `DONE in 1783 s`, figures below, run before the datatype fix |
| `LogCosts startup`, `census` and `live` at a million, both shapes, three runs each | after the datatype fix, figures below |
| `LogCosts all-startup` | `DONE`, 100,000 and a million. `SKIP startup 5000000: needs more than the share allows` |
| `LogCosts all-gc` | `exit 0`, 20 summaries of 3 runs. A first attempt stopped at its second run with `check failed: the head is the last entry`, since each run wrote to the one log. Each run now opens a fresh copy |
| `LogCosts all-publish` | 100,000 and 500,000. `SKIP publish 1000000`, an estimate of 6,322 MiB against 6,153 allowed |
| `LogCosts publish --size 1000000 --batch 15000`, three times | each `exit 0` |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

`LogCosts` is `spikes/log-costs/bin/Release/net10.0/LogCosts`, run with `DOTNET_ROOT` set to the SDK mise installed. The suite held 1,066 tests before the slice. `Obrys.Store.Tests` gained the two tests of the shared datatypes, and every other project is unchanged.

## What was built

| Path | Holds |
|---|---|
| `src/Obrys.Store/Initialise.fs` | `initialise` on adoption, each graph's batches through `adopt` then its `publish` |
| `src/Obrys.Store/SparqlEngine.fs` | internal `adoptOfKind` and `publishOfKind`, which `adopt`, `publish` and `initialise` share, and `datatypeUri` over a fixed table of the XML Schema datatypes |
| `tests/Obrys.Store.Tests/RestoreDatasetTests.fs`, `tests/Obrys.Application.Tests/OperationsTests.fs` | the tests of `initialise`, with the positions one publish later and a cap that holds the control quads |
| `tests/Obrys.Store.Tests/LogDatasetTests.fs` | the tests of the shared datatypes |
| `docs/developer/backup-and-restore.md` | the initialise row of the runbook |
| `spikes/log-costs` | the measurements |

**`initialise`** writes each graph of the content, in the order of their IRIs, as one adoption, its batches then its publish, so readers see each graph whole at its publish. Every entry keeps the cause kind `obst:initialise`, with the release as its identifier. Batches are cut per graph with room for the control quads an adoption's batch carries at their longest, the staged name from the largest sequence and the largest count. The public surface, `InitialiseFailure` and `initialise`, is unchanged. Content in the store's own namespace is now refused before anything is written, as `InputRefused`, where before it was refused at the first batch as `WriteFailed`. The tests keep their meaning with a cap of 2 KiB in place of 1 KiB, since the control quads alone take about 1.3 KiB.

**The shared datatypes.** `toNode` makes a literal's datatype URI through `datatypeUri`, which gives one URI made once for each of 39 XML Schema datatypes and a URI of its own for any other, so the table never grows with what a caller writes. A URI is immutable and compares by value, so a literal over the shared one is held, found and removed as before.

## The done condition

| Brief | Shown by |
|---|---|
| replay's memory explained with evidence, one thing varied at a time | `all-memory`, below |
| start-up at 100,000, a million and 5 million, with the share of each check | `all-startup` and `breakdown`, 5 million skipped for memory |
| the collector's modes, sizes and core counts, worst stall and memory | `all-gc` |
| publish at 100,000, 500,000 and a million, pieces timed apart, options for answer 59 | `all-publish` and the direct runs at a million |
| answer 39 measured again at a scheme of 100,000 | `all-gc` at a million quads |
| `initialise` on `adopt`, public surface and tests' meaning kept | `RestoreDatasetTests`, `OperationsTests`, `SurfaceTests` unchanged |
| the audit refusing | below |
| the estimate's error | below |

## Seeded faults

Each was applied to the committed source, the named suite built and run, and the source restored.

| # | Seeded fault | Caught by |
|---|---|---|
| f01 | `initialise` cuts batches with no room for the control quads | the batch property, `LogRefused(TooLarge(PatchText, 2163, 2048))` |
| f02 | `initialise` skips each publish | 2 Store tests and 1 Application test |
| f03 | `initialise` writes under the adopt kind | the batch property |
| f04 | `datatypeUri` shares nothing | the first datatype test, "An XML Schema datatype was not shared." |
| f05 | the table gives `xsd:integer` the URI of `xsd:decimal` | both datatype tests |

The first form of the second datatype test named the RDF library, which `LayerTests` keeps inside the store, and the full suite failed on it. It was rewritten through `change` and a reopen in a commit of its own.

## Measurements

### Replay's memory

At a million quads, each load in a process of its own, heap after a forced full collection. `unique` is `log-change`'s data, two distinct terms a quad. `shared` is close to five-million-triples' data, 0.41 distinct terms a quad. "Before" is the store before the datatype fix.

| Load | `unique` B/quad | `shared` B/quad |
|---|---|---|
| graph API, one node for each distinct term | 2,758 | 1,294 |
| graph API, new nodes over one URI for each distinct IRI | 2,342 | 1,387 |
| graph API, new nodes and URIs over one string for each distinct text | 3,006 | 2,261 |
| graph API, a new node, URI and string for each term of each quad | 3,214 | 2,557 |
| the store's replay, before | 3,214 | 2,561 |
| the store's `change`, before | 3,214 | 2,557 |
| a copy of replay sharing one node for each distinct term | 2,758 | 1,297 |
| the store's replay, after | 2,766 | 2,454 |
| the store's `change`, after | 2,766 | 2,449 |

The census of the store's replay before the fix counted 3 node, 3 URI and 4 string objects a quad on both shapes, and after it 2.0 and 2.5 URIs a quad. A URI over its own string holds 376 bytes once its absolute form is read. A typed literal over its own datatype URI holds 536 bytes against 88 over a shared one.

**The cause.** Replay holds what the graph API holds for nodes made the same way, to the byte, so replay itself keeps nothing extra, and the dataset after a dispose holds 0.3 to 1.1 MiB. What it holds is set by the nodes the store makes and by the data. The store's `toNode` makes a new `UriNode` with its own `Uri` and string for every IRI of every quad, and a new datatype `Uri` for every typed literal, so no two quads share a node. On data like five-million-triples' that costs 2.0 times the shared form, which is what that spike found for a replay without its dictionary (2,499 against 1,282). On `log-change`'s data the shared form itself holds 2,758 bytes a quad, since each quad brings a new subject and a new literal, and the store's way added 17 percent. OB-3c3's 3 KiB is the two together. Ruled out: a leak in replay (it equals the graph API), the log's reader keeping text (the heap is the same after `change` with no replay), and strings alone (sharing strings saves 6 to 12 percent, sharing URIs 27 to 46 percent).

**What was fixed.** Sharing the datatype URIs from a fixed table is small and holds by value equality, so it was made. Sharing every node is not made, since where the table lives, for how long, and whether `change` uses it are design choices. The options are below.

### Start-up

`shared` data, the store after the fix.

| Quads | Open s | µs a quad | Heap MiB | B/quad | Allocated MiB | Collector paused s | Full collections | Peak working set MiB |
|---|---|---|---|---|---|---|---|---|
| 100,000 | 4.3 (3.9 to 4.3) | 42.8 | 232 | 2,435 | 993 | 1.16 | 9 | 463 |
| 1,000,000 | 29.8 (29.0 to 31.5) | 29.8 | 2,340 | 2,454 | 9,991 | 12.7 | 13 | 2,981 |

| Part, from a copy of the loop | 100,000 ms | 1,000,000 ms | Share at a million |
|---|---|---|---|
| cursor | 58 | 321 | 1.0 % |
| metadata, sequence, epoch and stamp | 22 | 80 | 0.3 % |
| gzip | 73 | 469 | 1.5 % |
| digest | 66 | 647 | 2.1 % |
| canonical reader | 1,051 | 9,749 | 31.4 % |
| of which the IRI check | 583 | 4,834 | 15.6 % |
| of which each line written again | 467 | 2,545 | 8.2 % |
| patch rules | 505 | 6,014 | 19.4 % |
| apply | 1,447 | 13,438 | 43.3 % |
| total | 3,200 | 31,000 | |

5 million quads were not run. At 2,454 bytes a quad they need about 11.4 GiB of heap and more at the peak, over the share of the 10 GiB free that the spike allows itself. Start-up has been linear in quads in this spike and in five-million-triples, so about 150 s is expected, an extrapolation and not a measurement.

### The collector

Ten seconds after a replay, readers of a short plan on every core but one, a write every 1 to 10 ms and plans over the whole scheme built without pause. Server concurrent is the runtime's default for the server collector, with dynamic adaptation (DATAS) on.

| Mode | Cores | Quads, scheme | Replay s | Peak MiB | Worst read ms | Less collector ms | Reads over 100 ms | Write p50 ms | Build p50 ms |
|---|---|---|---|---|---|---|---|---|---|
| workstation concurrent | 4 | 100k, 10k | 3.7 | 707 | 150 | 11.8 | 72 | 37.3 | 338 |
| workstation concurrent | 2 | 100k, 10k | 4.0 | 691 | 169 | 9.2 | 27 | 24.8 | 286 |
| workstation non-concurrent | 4 | 100k, 10k | 4.1 | 707 | 172 | 12.1 | 102 | 36.2 | 359 |
| workstation non-concurrent | 2 | 100k, 10k | 4.1 | 690 | 172 | 8.7 | 27 | 16.3 | 283 |
| server concurrent | 4 | 100k, 10k | 2.8 | 619 | 26 | 16.3 | 0 | 11.3 | 201 |
| server concurrent | 2 | 100k, 10k | 3.5 | 545 | 43 | 12.1 | 0 | 18.3 | 170 |
| server concurrent, no adaptation | 4 | 100k, 10k | 3.1 | 1,805 | 170 | 37.4 | 6 | 36.1 | 164 |
| server concurrent, no adaptation | 2 | 100k, 10k | 3.6 | 1,108 | 197 | 50.4 | 1 | 31.1 | 154 |
| server non-concurrent | 4 | 100k, 10k | 2.8 | 608 | 115 | 13.4 | 6 | 10.2 | 178 |
| server non-concurrent | 2 | 100k, 10k | 3.0 | 539 | 200 | 10.3 | 1 | 18.3 | 157 |
| workstation concurrent | 4 | 1M, 100k | 30.6 | 3,307 | 168 | 15.4 | 99 | 36.2 | 3,434 |
| workstation concurrent | 2 | 1M, 100k | 33.7 | 3,307 | 213 | 10.0 | 30 | 21.1 | 2,696 |
| workstation non-concurrent | 4 | 1M, 100k | 29.1 | 3,176 | 198 | 12.3 | 107 | 36.9 | 3,550 |
| workstation non-concurrent | 2 | 1M, 100k | 26.9 | 3,181 | 215 | 8.8 | 30 | 17.4 | 2,768 |
| server concurrent | 4 | 1M, 100k | 18.3 | 3,326 | 28.5 | 13.8 | 0 | 8.8 | 2,045 |
| server concurrent | 2 | 1M, 100k | 21.2 | 3,307 | 67.6 | 16.2 | 0 | 26.4 | 1,866 |
| server concurrent, no adaptation | 4 | 1M, 100k | 19.1 | 4,376 | 112 | 8.5 | 3 | 36.2 | 1,819 |
| server concurrent, no adaptation | 2 | 1M, 100k | 21.3 | 3,665 | 201 | 8.5 | 2 | 27.7 | 1,893 |
| server non-concurrent | 4 | 1M, 100k | 19.2 | 3,430 | 65.8 | 19.5 | 0 | 8.3 | 1,837 |
| server non-concurrent | 2 | 1M, 100k | 23.5 | 3,178 | 49.9 | 12.1 | 0 | 23.7 | 1,978 |

What the figures suggest, for the maintainer's choice of a default under answer 38. Less the collector's pauses the worst read is 8 to 50 ms in every mode, so the stalls beyond that are the collector's. The server collector with adaptation on gave the lowest worst read in three of the four size and core cells, and the second lowest in the fourth, no read over 100 ms in any, replay 35 to 40 percent faster at a million, and a peak working set within 1 percent of the workstation collector's at a million and 12 to 21 percent under it at 100,000. Adaptation off raised the peak up to 2.9 times and gave no better reads. Only 2 and 4 cores were measured, on one machine, so how adaptation behaves on many cores is not shown.

**Answer 39.** At a million quads and a scheme of 100,000 members, readers' worst stall behind a write, beside plans built without pause, was 168 ms under the current default (workstation concurrent) and 213 ms on 2 cores, and 28.5 ms and 67.6 ms under the server collector. Less the collector's pauses it was 8.5 to 19.5 ms in every mode. None is more than a few hundred milliseconds, so this measure does not reopen the rule. TD-14's other long reads are unmeasured still.

### Adoption and publish

| Quads | Adopt s | Batch median ms | Publish ms | Write lock held ms |
|---|---|---|---|---|
| 100,000 | 4.5 (4.5 to 5.2) | 725 | 934 (858 to 949) | 1.6 (1.4 to 2.2) |
| 500,000 | 19.0 (18.2 to 20.1) | 535 | 2,884 (2,660 to 3,779) | 1.2 (1.0 to 1.6) |
| 1,000,000 | 36.2 (34.8 to 37.7) | 527 | 7,387 (5,189 to 9,116) | 0.9 (0.8 to 1.2) |

| Part of the check, ms | 100,000 | 500,000 | 1,000,000 |
|---|---|---|---|
| enumerate | 46 | 367 | 347 |
| convert to terms | 740 | 326 | 464 |
| accept as the log's quads | 138 | 1,296 | 2,493 |
| write each line | 359 | 646 | 1,429 |
| SHA-256 of each line | 74 | 343 | 583 |
| sum with `BigInteger` | 37 | 235 | 300 |
| together | 1,391 | 3,262 | 5,620 |

The conversion at 100,000 is the first in its process and includes the runtime's compilation of the code. The runs at a million were run directly, since the orchestrator's estimate was over its share.

**Cutting answer 59's cost without weakening it.** Each gives the same digest over the same quads, checked against the digest the batches recorded in every run. None was made.

| Option | At a million | Cost |
|---|---|---|
| a. the sum as four 64-bit words with carries | 300 to 54 ms | about 30 lines, a second implementation of the sum whose equality with the first needs a property test |
| b. each distinct IRI accepted once during the check, through a dictionary held for its length | acceptance 2,493 to 507 ms | memory for the distinct IRIs while the check runs, and the acceptance's purity becomes a premise the check relies on |
| c. the check split across the cores | 5,620 to 1,104 ms on 4 cores | takes every core while readers run, and the order-independent sum is already what makes it correct |
| d. a and b together | not measured together. About 3.4 s by the parts | as a and b |
| e. the check run before the writer mutex is taken, and the count and the import's last sequence compared under it | moves the check out of the time other writers wait | a design change to when the publish's check holds, and a race to reason about |

Readers wait about a millisecond for a publish at every size. Other writers wait for the whole publish, its check most of it.

## The audit refusing, answer 29 safeguard 2

A throwaway project in a new temporary folder outside the repository, with a `Directory.Build.props` holding the repository's audit settings (`TreatWarningsAsErrors`, `NuGetAudit` true, `NuGetAuditMode` all, `NuGetAuditLevel` low) and one package reference. The folder was deleted afterwards. Nothing was added to the repository.

```console
$ dotnet restore            # PackageReference AngleSharp 1.4.0
  Determining projects to restore...
<temp>/Probe.csproj : error NU1902: Warning As Error: Package 'AngleSharp' 1.4.0 has a known moderate severity vulnerability, https://github.com/advisories/GHSA-pgww-w46g-26qg
  Failed to restore <temp>/Probe.csproj (in 186 ms).
exit 1
$ dotnet restore            # PackageReference AngleSharp 1.11.0
  Determining projects to restore...
  Restored <temp>/Probe.csproj (in 227 ms).
exit 0
$ dotnet restore            # PackageReference dotNetRdf.Core 3.5.2 alone
  Determining projects to restore...
<temp>/Probe.csproj : error NU1902: Warning As Error: Package 'AngleSharp' 1.4.0 has a known moderate severity vulnerability, https://github.com/advisories/GHSA-pgww-w46g-26qg
  Failed to restore <temp>/Probe.csproj (in 308 ms).
exit 1
```

So the audit refuses a direct and a transitive package with an advisory, and the pin of TD-03 is what lets the repository restore.

## The estimate's error

`ImportSettings.Default` counts 1,288 bytes a quad, five-million-triples' figure for shared nodes. The store does not share nodes, so the figure is wrong by the factor of item 1. After the fix the store holds 2,454 bytes a quad on data like five-million-triples', 1.9 times the default, and 2,766 on `log-change`'s, 2.1 times. Before the fix it was 2.0 and 2.5 times. The peak working set at start-up is a further 27 percent over the heap at a million. An estimate at the default lets through a replacement that needs about twice the memory it counted. The default is unchanged. If every node were shared the default would be about right for data like five-million-triples' and still 2.1 times under for data with two new terms a quad.

## Records changed

- `docs/developer/technical-debt.md`, TD-14 records answer 39's measurement and keeps the design decision for other long reads as its condition. TD-20 is new, the nodes made for each term of each quad, with the estimate's error.
- `spikes/README.md` has the row for `log-costs`.
- The status board, OB-KDR-008 and the threat model are unchanged.

## What could not be shown

- **5 million quads**, for start-up and the collector. The machine has 10 GiB free to the process.
- **More than 4 cores.** The collector's figures are for 2 and 4 cores on one machine.
- **Other long reads**, `quads` and a SPARQL query over much of the graph, behind which TD-14 says readers convoy, were not measured.
- **The breakdown's memory.** `breakdown` copies the replay loop and makes its nodes as the store did before the fix, so its memory figure is the store's before, and its times are shares of a copy, not of the store's own loop.
- **`vyd misses --near`** lists "replay memory bytes per quad estimate" near at 0.73, an answer an entry for the store's node making would carry, which TD-20 now holds, and "share one node or URI object per distinct term" as a miss, which a store finding or a pattern for sharing terms in an in-memory graph would carry.

## Decisions to ratify

| Choice | Options |
|---|---|
| one URI for each of 39 XML Schema datatypes from a fixed table, made in this slice | keep, or the table also for `rdf:langString` and other vocabularies, or option 1 below in its place |
| sharing nodes, not made | 1. a dictionary of terms to nodes held during replay alone, half the memory on data like five-million-triples' and a faster start-up, with nodes from `change` still made anew. 2. a dictionary held for the dataset's life and used by `change` too, the same saving for every write, which never shrinks unless entries are dropped when their last triple goes. 3. look up an existing node through the graph's indexes before making one, no new structure, a lookup on every term written. 4. leave it and set the estimate's default from the figures above |
| the collector's default (answer 38) | the figures suggest the server collector with dynamic adaptation on. The default is not set |
| answer 59's check | options a to e above |
| the import estimate's default, 1,288 bytes a quad | keep, or 2,500 from these figures, or the figure of whichever sharing option is built |
| `initialise` refuses content in the store's own namespace up front as `InputRefused`, where it was `WriteFailed` at the first batch | keep, or keep the old kind |
| `initialise`'s batches reserve room for the longest control quads an adoption carries | keep, or measure the control quads of each batch exactly |
