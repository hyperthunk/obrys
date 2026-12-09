<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: a persistent hash map against the framework's collections on the store's and the plan's hot paths

Run on 2026-12-09 with FSharp.HashCollections (<https://github.com/fsprojects/fsharp-hashcollections>) at commit `cab2fc3`, dotNetRdf.Core 3.5.2, .NET SDK 10.0.404 and runtime 10.0.15, on Linux with 4 cores and 16 GiB of memory, of which the runtime reported 10,256 MiB free. Written by an agent.

For the node sharing of TD-20 and its [Validation Pack](../../docs/developer/validation/node-sharing.md). A dependency is a decision, so this spike measures and the maintainer decides.

## Question

Would FSharp.HashCollections, a persistent hash map and set for F#, serve Obrys better than what each hot path holds now, F#'s `Map` and `Set` or the framework's `Dictionary`, and better than the framework's `HashSet` and frozen collections? What is the library, what state is it in, what part of it would Obrys need, and how should it be taken on if at all?

## Method

**The library.** Cloned into a scratch folder and read, never run from there. Its five source files were compiled here unchanged, in the library's own order, from `vendor/fsharp-hashcollections`, so what was measured is the source as published. That source is not kept in this repository, as the maintainer decided that no third-party library source enters it.

**Our module in front of it.** `FastMap.fs` is the one module that names the library. `FastMap` and `FastSet` are struct records with a private field, so a caller never sees the library's types, and a lookup gives a value option, so a hit allocates nothing. `hashmap-raw` calls the library directly, to show what the module costs.

**The sites.** Each map, set and dictionary on a path that runs once a quad, once a term, once a member or once a decision was found by reading `src/`. Six are measured, each with the keys it holds, made from the store's own types and its own acceptance code, which the program compiles in as `log-costs` does.

| Site | Where | Held now | Keys | Life |
|---|---|---|---|---|
| `node-shared`, `node-unique` | `NodeTable` in `SparqlEngine` | `Dictionary<Term, INode>` | a store `Term`, from `log-costs`' `shared` and `unique` shapes | one replay, one import or one entry, under the writer mutex, mutated in place |
| `plan-members` | `SchemeRead.Members` in `Plan` | `Set<Term>` | an eligibility `Term`, members of a scheme | built once a plan, read by every decision, compared by value |
| `plan-links` | `SchemeRead.Links` in `Plan` | `Map<Term, Term list>` | as above, each with its parent in a tree six wide | as above |
| `publish-iris` | `Canonical.OnceAcceptance`, in a publish's check | `Dictionary<string, LogIri>`, ordinal | IRIs the log accepts | one check, mutated in place |
| `datatypes` | `sharedDatatypes` in `SparqlEngine` | `Map<string, Uri>`, 39 entries | the XML Schema datatype IRIs | built once, read once a distinct literal term |
| `rollback-quads` | `rollBackInPlace` in `SparqlEngine` | `Set<LogQuad>` | the log's quads | one roll back, an accumulator |

The rest were read and left out, being small or cold. `Backing.Tables`, `Backing.Apart` and `LiveView`'s entries hold one entry a graph, `Imports.ControlState` one an import, the prefixes of `Replacement` and the settings of the SQLite log a handful. `Walk.reach` and `firstOnCycle` use a `Dictionary` local to one call, and `toRow` builds one `Map` a result row, as a public type. dotNetRDF's own indexes are outside our control.

**Measures in isolation.** Each figure comes from a process of its own, three runs at each size, given as the median with the lowest and highest. A build adds the keys one at a time where the site grows one at a time, as `NodeTable.Node` does with a lookup and then an add, and from the whole sequence where the site is built at once. Then every key is looked up in a shuffled order from a copy of it, so the lookup compares two strings and not two references, and as many absent keys. Held bytes are the live heap after full collections with the collection held, less with it let go. Allocation is `GC.GetAllocatedBytesForCurrentThread`, and the collector's pauses `GC.GetTotalPauseDuration`. The node and publish sites also run `mix`, a lookup then an add where it misses, once for each occurrence of a term over a stream of quads in the order a replay meets them, up to a million quads. `keycost` times the hash and the equality alone, each against a key in a cold line of memory, with the framework's default comparer, F#'s structural comparer and `TermComparer`, our ordinal comparer for the store's `Term`. Sizes are 10,000, 100,000 and a million, and 5 million for the node table on `unique` and for the publish's IRIs, the two sites that reach that size in a dataset of 5 million quads.

**End to end.** `log-costs` measures replay and an import of several batches through `all-sharing`, and a publish's check through `all-publish`, as in OB-3c6 and the node sharing. `plan` here builds the plan of a hierarchical condition over a scheme of 10,000, 100,000 and a million members, as `plan-copy` does, seven times, or three at a million, after two to warm, then decides 100,000 members chosen at random, checking each answer. Each is run on the branch as built, then with the candidate that won in isolation swapped into `src/` in a marked commit that is reverted after. A candidate in the plan runs the whole suite as well.

A run fails on a wrong result, never on time.

## Found

Medians of three runs, with the lowest and highest in brackets. A hit or a miss is one lookup.

### The library

- **What it is.** A hash array mapped trie, 32 ways a level through arrays compressed by a bitmap, with lists for full collisions below the seventh level. `HashMap` and `HashSet` are persistent, so an add or a remove copies the path to the root and leaves the old map whole, and immutable, so any number of threads may read one. A struct holds the root and an equality comparer given as a type, F#'s structural equality by default. `tryFind` gives a value option and allocates nothing. Map and set equality is structural, by content, and neither supports comparison.
- **State.** The last change to the library's code was on 2023-02-13 and the last to its benchmarks on 2023-10-12. The commit read, `cab2fc3` of 2024-04-08, changes the README only. The package on NuGet is 0.3.4 of 2023-02-13, built for .NET Core 3.1, .NET 5 and .NET 6, all out of support, with FSharp.Core 6.0.7 or later. One author wrote nearly every commit. The repository's tests are Expecto and FsCheck model tests against `Map` and `Set`, about 500 lines, but its workflow only packs and never runs them. Its README's benchmarks use integer keys and compare it with immutable collections only.
- **What Obrys would take.** 808 lines in five files, 686 without the set. Built here for .NET 10 it gives four nullness warnings, `FS3261`, under `Nullable` as the solution sets it, and none with it off. It has no unsafe code. Its internal array operations are unchecked by design, and several arms raise "should never occur".
- **Defects seen in reading.** `HashSet.filter` and `HashSet.map` make the result with the default comparer and not the set's own, and `HashMap.ofSeq` and `HashSet.ofSeq` take structural equality always. Neither matters for a key compared by structural equality, which every key here is.
- **MorkSharp's use of it**, read at `59254e3`. Its `FastMap` is a type abbreviation for `HashMap`, so the library's type reaches every caller, and `Graph.fs` calls `HashMap` directly. Most of its uses keep a mutable variable reassigned with each add by one owner, where a `Dictionary` serves. So it shows a module in front of the library, but not one that insulates the callers.

### The node table, `node-shared`, a million keys

| Candidate | build ns a key | build bytes allocated a key | bytes held a key | build pauses ms | hit ns | miss ns | `mix` ns an occurrence | `mix` bytes allocated an occurrence | `mix` pauses ms |
|---|---|---|---|---|---|---|---|---|---|
| `dictionary`, as built | 230 (197 to 278) | 75 | 39 | 0 | 715 (690 to 747) | 288 (248 to 294) | 191 (156 to 269) | 12 | 0 |
| `dictionary-termcomparer` | 281 (262 to 300) | 75 | 39 | 0 | 612 (540 to 625) | 244 (224 to 251) | 187 (184 to 193) | 12 | 0 |
| `hashmap` | 3,031 (2,956 to 3,109) | 2,769 | 47 | 1,569 (1,533 to 1,650) | 906 (847 to 1,181) | 469 (398 to 582) | 507 (489 to 554) | 351 | 449 (425 to 455) |
| `hashmap-raw` | 3,185 (3,169 to 3,509) | 2,769 | 47 | 1,693 (1,613 to 1,797) | 1,044 (895 to 1,061) | 489 (370 to 522) | 607 (562 to 619) | 351 | 494 (473 to 496) |
| `fsmap` | 4,585 (4,452 to 4,634) | 1,384 | 48 | 822 (815 to 828) | 3,614 (3,592 to 4,044) | 1,937 (1,695 to 2,624) | 1,308 (1,138 to 1,368) | 175 | 238 (228 to 253) |

### The node table, `node-unique`

| Candidate | Keys | build ns a key | build bytes allocated a key | bytes held a key | build pauses ms | hit ns | miss ns | `mix` ns an occurrence | `mix` pauses ms |
|---|---|---|---|---|---|---|---|---|---|
| `dictionary` | 1,000,000 | 284 (268 to 294) | 75 | 39 | 0 | 806 (720 to 807) | 298 (277 to 324) | 292 (282 to 295) | 0 |
| `dictionary-termcomparer` | 1,000,000 | 326 (316 to 354) | 75 | 39 | 0 | 827 (755 to 845) | 299 (284 to 313) | 269 (249 to 276) | 0 |
| `hashmap` | 1,000,000 | 2,816 (2,755 to 2,880) | 2,769 | 47 | 1,463 (1,415 to 1,465) | 958 (877 to 995) | 487 (438 to 503) | 2,492 (2,326 to 2,513) | 3,923 (3,682 to 3,929) |
| `fsmap` | 1,000,000 | 3,792 (3,782 to 3,835) | 1,416 | 49 | 702 (699 to 711) | 2,914 (2,745 to 2,936) | 1,761 (1,704 to 2,131) | 2,805 (2,786 to 2,876) | 1,412 (1,386 to 1,425) |
| `dictionary` | 5,000,000 | 411 (407 to 463) | 65 | 34 | 0 | 941 (899 to 1,019) | 344 (335 to 406) | not run | |
| `dictionary-termcomparer` | 5,000,000 | 417 (413 to 423) | 65 | 34 | 0 | 920 (880 to 995) | 338 (317 to 378) | not run | |
| `hashmap` | 5,000,000 | 4,627 (4,404 to 4,850) | 3,190 | 44 | 13,102 (12,425 to 13,884) | 1,295 (1,264 to 1,316) | 682 (626 to 736) | not run | |
| `hashmap-raw` | 5,000,000 | 4,531 (4,279 to 4,870) | 3,190 | 44 | 12,786 (12,097 to 13,581) | 1,285 (1,279 to 1,389) | 676 (668 to 677) | not run | |
| `fsmap` | 5,000,000 | 4,092 (3,949 to 4,380) | 1,586 | 49 | 4,019 (3,866 to 4,125) | 4,689 (4,352 to 4,701) | 3,133 (3,106 to 3,652) | not run | |

At 10,000 and 100,000 keys the library's hit is level with the dictionary's or better, 182 ns against 210 at 10,000 on `shared`, since its tree is shallow and in cache. Its build is 2 to 7 times slower at every size, since each add copies a path and allocates 1.7 to 3.2 KB, and at 5 million keys the collector paused 13 s during the build. A persistent map's one advantage, an old version kept whole, is never used by a table with one owner that is dropped after its work.

### The plan's members and links, a million members

| Site | Candidate | build ns a key | build bytes allocated a key | bytes held a key | build pauses ms | hit ns | miss ns | hit bytes allocated |
|---|---|---|---|---|---|---|---|---|
| members | `fsset`, as built | 2,519 (2,317 to 2,596) | 1,189 | 41 | 629 (598 to 637) | 3,226 (3,090 to 3,429) | 1,854 (1,801 to 1,964) | 0 |
| members | `fastset` | 946 (939 to 1,178) | 236 | 39 | 136 (129 to 161) | 1,045 (940 to 1,069) | 541 (496 to 649) | 0 |
| members | `hashset` | 243 (241 to 302) | 23 | 23 | 0 | 778 (720 to 793) | 315 (297 to 349) | 0 |
| members | `frozenset` | 475 (434 to 510) | 106 | 56 | 0 | 673 (656 to 770) | 226 (205 to 238) | 0 |
| links | `fsmap`, as built | 3,481 (3,450 to 3,510) | 1,632 | 217 | 1,254 (1,224 to 1,274) | 3,179 (3,017 to 3,605) | 1,797 (1,530 to 1,995) | 24 |
| links | `fastmap` | 2,004 (1,927 to 2,183) | 548 | 215 | 750 (739 to 871) | 1,040 (994 to 1,088) | 522 (484 to 567) | 0 |
| links | `dictionary` | 610 (564 to 613) | 276 | 201 | 114 (108 to 124) | 790 (745 to 823) | 317 (309 to 318) | 0 |
| links | `frozendict` | 1,013 (928 to 1,044) | 374 | 232 | 186 (135 to 265) | 721 (672 to 728) | 218 (216 to 228) | 0 |

At 100,000 members a hit costs 1,439 ns in `Set`, 631 in the library's set, 402 in `HashSet` and 471 in `FrozenSet`. At 10,000 the three hashed ones are level, 193 to 215 ns, against 701 for `Set`. The library is 2 to 3 times faster than `Set` and `Map` at every size and keeps their equality by content. The framework's collections are faster again, but compare by reference, so a plan that held one would no longer equal a plan built the same way.

### The publish's IRIs, the datatypes and the roll back

| Site | Keys | Candidate | build ns a key | build pauses ms | hit ns | miss ns | `mix` ns an occurrence |
|---|---|---|---|---|---|---|---|
| publish | 1,000,000 | `dictionary-ordinal`, as built | 207 (158 to 224) | 0 | 374 (362 to 476) | 174 (141 to 186) | 54 (49 to 70) |
| publish | 1,000,000 | `dictionary-default` | 153 (150 to 202) | 0 | 405 (368 to 557) | 181 (168 to 203) | 68 (52 to 81) |
| publish | 1,000,000 | `hashmap` | 3,359 (3,257 to 3,534) | 1,767 (1,722 to 1,828) | 1,082 (1,023 to 1,158) | 484 (457 to 500) | 175 (170 to 200) |
| publish | 1,000,000 | `fsmap` | 2,347 (2,245 to 2,632) | 810 (790 to 811) | 1,870 (1,858 to 1,943) | 807 (731 to 902) | 212 (185 to 275) |
| publish | 5,000,000 | `dictionary-ordinal`, as built | 231 (220 to 239) | 0 | 512 (505 to 594) | 177 (172 to 209) | not run |
| publish | 5,000,000 | `dictionary-default` | 212 (195 to 216) | 0 | 471 (431 to 505) | 185 (182 to 189) | not run |
| publish | 5,000,000 | `hashmap` | 4,673 (4,583 to 4,832) | 13,441 (13,299 to 14,056) | 1,404 (1,251 to 1,500) | 674 (647 to 766) | not run |
| publish | 5,000,000 | `fsmap` | 2,242 (2,041 to 2,384) | 4,317 (3,849 to 4,319) | 2,719 (2,612 to 2,894) | 1,567 (1,404 to 1,640) | not run |
| datatypes | 39 | `fsmap`, as built | | | 118 (113 to 118) | 38 (38 to 53) | |
| datatypes | 39 | `frozendict` | | | 107 (36 to 115) | 13 (8 to 13) | |
| datatypes | 39 | `dictionary`, ordinal | | | 38 (38 to 49) | 17 (16 to 18) | |
| datatypes | 39 | `hashmap` | | | 111 (107 to 113) | 52 (46 to 62) | |
| roll back | 1,000,000 | `fsset`, as built | 2,002 (1,891 to 2,300) | 656 (636 to 703) | 3,974 (3,609 to 4,338) | 1,876 (1,845 to 2,152) | |
| roll back | 1,000,000 | `fastset` | 1,234 (1,230 to 1,311) | 112 (110 to 128) | 1,427 (1,372 to 1,522) | 744 (740 to 849) | |
| roll back | 1,000,000 | `hashset` | 502 (487 to 522) | 0 | 1,193 (1,163 to 1,460) | 533 (477 to 571) | |

`Map.tryFind` allocates 24 bytes a hit for its option, at the datatypes and in the plan's step, and `Set.Contains` over the log's quads does as well.

### The key's share of a lookup, a million keys

The hash and one equality of a key against a key in a cold line of memory, in ns. Each is timed apart, so each pays its own miss of the cache where a lookup shares one, and the sum overstates the key's share.

| Keys | Comparer | hash | equality |
|---|---|---|---|
| node, `shared` | default | 51 (47 to 60) | 217 (191 to 299) |
| node, `shared` | `TermComparer` | 48 (39 to 50) | 105 (103 to 125) |
| node, `unique` | default | 84 (80 to 86) | 222 (208 to 246) |
| node, `unique` | `TermComparer` | 71 (70 to 73) | 174 (165 to 203) |
| plan member | default | 54 (45 to 58) | 159 (129 to 159) |
| publish IRI | ordinal | 57 (51 to 59) | 63 (61 to 66) |
| log quad | default | 255 (255 to 257) | 320 (302 to 361) |

So the key costs about a quarter to a half of a hit, and the rest is the table's own reads of memory. The ordinal comparer halves the equality of the store's term against F#'s generated one, worth 100 ns a hit on `shared` at a million keys and nothing measurable on `unique`. A cheaper comparer moves a hit as much as a change of collection does at the node table.

### End to end, replay and an import

`log-costs`' `all-sharing`, seconds with the peak working set in MiB. As built was run twice at a million quads, before the swaps and after the first was reverted, to show how far the machine drifted between runs of the same code. B is the ordinal comparer in the node table with a `Dictionary` for the datatypes, the framework's winners in isolation. H is the library behind the node table through our module.

| Measure | Shape | Quads | As built | As built, again | B | H |
|---|---|---|---|---|---|---|
| replay s | `shared` | 100,000 | 4.6 (4.0 to 4.7) | | 3.7 (3.5 to 3.8) | 4.9 (4.5 to 5.0) |
| replay s | `shared` | 1,000,000 | 27.0 (26.6 to 27.1) | 29.4 (28.6 to 29.6) | 28.3 (27.6 to 29.2) | 32.1 (31.2 to 32.4) |
| replay s | `unique` | 100,000 | 4.4 (4.2 to 4.4) | | 4.6 (4.6 to 4.6) | 5.2 (5.2 to 5.7) |
| replay s | `unique` | 1,000,000 | 33.3 (31.9 to 34.0) | 34.8 (33.3 to 35.4) | 40.4 (38.2 to 40.7) | 49.7 (48.5 to 50.7) |
| import s | `shared` | 1,000,000 | 35.1 (34.8 to 37.9) | 38.9 (37.3 to 39.9) | 35.5 (35.2 to 35.8) | 38.2 (37.4 to 42.5) |
| import s | `unique` | 1,000,000 | 40.3 (37.4 to 41.0) | 44.5 (44.3 to 45.1) | 43.0 (41.6 to 44.6) | 55.2 (53.1 to 58.1) |
| replay peak MiB | `unique` | 1,000,000 | 3,094 | | 3,117 | 3,412 |
| import peak MiB | `unique` | 1,000,000 | 3,323 | | 3,301 | 3,771 |

The bytes a quad held after a replay or an import were the same in every variant, 1,297 on `shared` and 2,310 on `unique` at a million, since every variant shares the same nodes. The collector paused for 10 to 18 s of each run at a million, about 40 percent.

- **B gains nothing that shows.** Its figures sit within the drift between two runs of the code as built, up to 4 s at a million, but for `unique` replay at a million, 5.6 s slower than the slower run as built, which a cheaper comparer does not explain and these runs cannot settle. The node table's lookups are a small part of a replay, whose time goes to applying quads, reading the patch and checking its rules (`log-costs`).
- **H is slower everywhere**, by 15 s or 45 percent on `unique` replay at a million and 300 to 450 MiB of peak, as its allocation in isolation predicted. Every test passed with it but the store's surface test, since the library's public types became part of the store's assembly.

### End to end, a plan

`plan`, the build in ms, a decision in µs, and the plan's own heap. L is the library in the plan's members and links through our module. F is the framework's `FrozenSet` and `FrozenDictionary`, which won hits in isolation.

| Members | Measure | As built | L | F |
|---|---|---|---|---|
| 10,000 | build ms | 140 (140 to 154) | 135 (117 to 151) | 126 (118 to 154) |
| 10,000 | decision µs | 13.7 (12.9 to 15.3) | 9.0 (8.5 to 10.0) | 10.8 (9.2 to 11.1) |
| 100,000 | build ms | 2,157 (2,053 to 2,242) | 1,760 (1,754 to 1,898) | 1,734 (1,611 to 1,765) |
| 100,000 | decision µs | 24.1 (22.1 to 28.0) | 11.9 (11.8 to 13.8) | 12.5 (10.4 to 12.6) |
| 1,000,000 | build ms | 21,963 (21,928 to 24,684) | 20,964 (20,651 to 21,102) | 20,755 (18,515 to 21,116) |
| 1,000,000 | build pauses ms | 4,562 (4,549 to 5,005) | 3,695 (3,632 to 3,792) | 3,091 (2,936 to 3,134) |
| 1,000,000 | decision µs | 39.5 (37.0 to 41.2) | 19.2 (18.4 to 21.0) | 35.4 (34.2 to 36.1) |
| 1,000,000 | plan bytes a member | 392 | 389 | 382 |
| 1,000,000 | peak MiB | 10,218 | 10,006 | 9,909 |

The code as built was run again after the swaps were reverted. At 100,000 members it built in 1,866 ms (1,799 to 2,012) and decided in 21.6 µs (20.4 to 29.6), and once at a million in 23,432 ms and 51.5 µs. So a decision at a million drifted by about 30 percent across the session, and L and F were run between the two runs of the code as built.

- **L halves a decision** at 100,000 members and more, and cuts a build by 5 to 18 percent against the first run of the code as built, less than the drift against the second, since `Set.ofList` and `Map.ofList` are a small share of it. The plan holds the same memory. Every test passed with it but the eligibility surface test, for the same reason as H, and the tests that compare a plan with the plan over a copy passed, since its collections compare by content.
- **F builds as fast as L and decides about as fast.** At a million it decided at 35.4 µs against L's 19.2, which isolation does not predict and the drift above leaves unsettled, so these runs do not order L and F at that size. Two of the store's properties fail with it, those that compare the plan the store builds with the plan over a copy, since a frozen collection compares by reference. To keep it, `SchemeRead` would need an equality of its own.
- **A decision is already tens of µs** as built, and a plan's build at a million is 22 s whichever collection holds the scheme. Most of a build is the copy and reading the scheme, which no candidate here touches.

### End to end, a publish's check

With `all-publish` at 100,000 quads, as built, the publish took 682 ms (648 to 761) and held the write lock 2.4 ms (1.7 to 3.5). In the check timed in parts, accepting each quad again took 311 ms (272 to 343), and 55 ms (49 to 72) through a cache of accepted IRIs such as `OnceAcceptance` keeps. `OnceAcceptance` already holds the winner in isolation, a `Dictionary` with the ordinal comparer, so no swap was run. At a million the orchestrator's guard skipped the run, and `log-costs` gives 5 to 9 s.

### Recommendation

The library wins only at the plan, where it halves a decision that already takes tens of µs. Everywhere a table has one owner and is dropped after its work, the framework's `Dictionary` or `HashSet` is faster to build, holds less and stops the collector less, and the library made replay 45 percent slower behind the node table. So we lean to (a), with (e) at the roll back if its speed ever matters, and to no dependency for now. The choice is the maintainer's.

| Option | What it is | Consequences |
|---|---|---|
| (a) keep what is built | `Dictionary` at the node table and the publish, `Map` and `Set` in the plan, `Set` in the roll back | No dependency and no change. A decision stays at 14 to 40 µs and a plan's build pays `Set.ofList` and `Map.ofList`, at most 18 percent of it |
| (b) take the package | FSharp.HashCollections 0.3.4 from NuGet, behind our module, in the plan only | Halves a decision. A package last released in 2023-02, built for frameworks out of support, whose tests its workflow never runs, from one author, to audit and pin. Its types stay in its own assembly, so our surface tests see only our module |
| (c) copy its source | 808 lines, or 686 without the set, MIT with attribution, and ruled out by the maintainer's decision below | The same gain, no package, and source we read. We own the code, its port to nullness, its two defects and its tests, about 500 lines to bring over. To keep its public types off our assembly's surface we edit its declarations to internal, a fork from its first day |
| (d) write our own | the plan's members and links in a type of our own with an equality by content, over a frozen collection or a sorted array | A few dozen lines, no dependency, and the plan keeps its equality. F decided as fast as L up to 100,000 members and did not settle the order at a million. A trie of our own costs as much as (c) and is not needed by any site here |
| (e) the framework's collections where they won | `HashSet` for the roll back, a `Dictionary` for the datatypes, the ordinal comparer at the node table | No dependency. The roll back's lookups are 3 times faster in isolation, its end to end unmeasured, and `Patch.apply` takes a `Set` today, so the change reaches the patch module. The datatypes and the comparer showed nothing end to end |

### Our module's surface, if a library is taken

`FastMap.fs` is the shape we would keep, in the one project that needs it, the eligibility plan.

- `FastMap<'K, 'V>` and `FastSet<'T>`, struct records whose one field is private, so no caller names the library's type and the implementation can change behind them.
- `FastMap.empty`, `add`, `remove`, `tryFind`, giving a value option, `containsKey`, `count`, `ofSeq` and `toSeq`, and `FastSet.empty`, `add`, `remove`, `contains`, `count` and `ofSeq`. Nothing else, and no comparer parameter, since every key Obrys holds compares by structural equality.
- Equality by content, which the plan needs, and no comparison. A record that holds one loses comparison, which `SchemeRead` does not use.
- With the library copied in, its declarations made internal, or the library in an assembly of its own, so the eligibility surface test lists our module alone.

## Not measured

- **More than 4 cores, other machines and Windows**, and the server collector, which the web host sets and which may treat the library's allocation differently.
- **`mix` at 5 million**, since its stream of occurrences did not fit beside the table, and the node table on `shared` at 5 million, whose distinct terms number 0.41 a quad and so stay under 2.1 million.
- **Concurrent readers of a plan.** The plan is read by many threads at once whatever it holds, and no candidate here takes a lock to read, so none was expected to differ.
- **A transient builder**, an add that mutates a map no one else holds yet, which other persistent maps offer to close the gap with a dictionary in a build. The library has none beyond `ofSeq`.
- **The library's own tests**, which were read and not run, since nothing is run from the clone.

## Files

- `vendor/fsharp-hashcollections/`, not in the repository and ignored by git. To build the spike, clone <https://github.com/fsprojects/fsharp-hashcollections> and check out `cab2fc3fc8fb7d84c7ec5fa1a10c403d8fc982de` into this folder, so the five files `CompressedArray.fs`, `InternalTypes.fs`, `HamtImpl.fs`, `HashMap.fs` and `HashSet.fs` sit directly under it.
- `FastMap.fs`, our module in front of it.
- `Program.fs`, the measures, run with `cell`, `keycost` and `plan` in a process each, and the orchestrators `all`, `all-keycost` and `all-plan`.
- `MapCandidates.fsproj`, which compiles the library from the folder above, our module and the store's sources, with `Nullable` off for the library's warnings.

## Decision

The maintainer decided on 2026-12-09 that we take no dependency and copy no source. We build a small plan collection of our own, option (d), and any idea taken from the library is rebuilt as our own code. The figures above stay as the evidence.

## Run

The spike builds only after the library is cloned at `cab2fc3` into `vendor/fsharp-hashcollections`, as under Files. Without it the build fails on the missing files, and the spike is outside the solution, so nothing else is affected.

```bash
cd spikes/map-candidates
mise exec -- dotnet build -c Release
# the apphost needs DOTNET_ROOT set to the SDK mise installed
bin/Release/net10.0/MapCandidates all --sizes 10000,100000,1000000
bin/Release/net10.0/MapCandidates all --sites node-unique,publish-iris --sizes 5000000 --share 1.1
bin/Release/net10.0/MapCandidates all-keycost --sizes 100000,1000000
bin/Release/net10.0/MapCandidates all-plan --sizes 10000,100000
bin/Release/net10.0/MapCandidates all-plan --sizes 1000000 --share 0.95
cd ../log-costs
bin/Release/net10.0/LogCosts all-sharing --sizes 100000,1000000 --shapes shared,unique
bin/Release/net10.0/LogCosts all-publish --sizes 100000,1000000
```

Each orchestrator checks the memory free before each step and prints `SKIP` for one that does not fit the share of it named, 60 percent unless `--share` says otherwise. A share over 1 trusts the estimate less than the run, as at 5 million, where the estimate is three times the bytes a key and the peak seen was nearer 1.1 times.
