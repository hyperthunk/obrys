<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# The plan's own collections: Validation Pack

**Work:** option (d) of the [map-candidates spike](../../../spikes/map-candidates/README.md), a small collection of our own for the eligibility plan's members and links, which the maintainer chose on 2026-12-09 over a dependency or copied source. It is not a slice of the board, as the node-sharing and publish-check branches were not.
**Decisions:** [OB-KDR-007](../../architecture/decisions/OB-KDR-007-eligibility-evaluated-at-run-time.md), whose plan this changes inside, with [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md) for the tests and OB-KDR-002's addendum of 2026-12-05, which keeps `Obrys.Eligibility` on FSharp.Core alone.
**Run:** 2026-12-09, Linux x64 with 4 cores and 16 GiB of memory, of which 15,370 MiB was free by `free` and 10,256 MiB by the runtime's limit before the measured runs, .NET SDK 10.0.404. Authored by an agent in autonomous mode, so each result below was read in full. Every full-suite run, coverage run and timing run held a lock shared with other agents on the same machine, so none overlapped another agent's. `vyvid.toml` is not trusted on this machine, so `vyd here` wrote nothing.

**Invariant.** A plan equals a plan built from the same facts, in any order and with any repeats, and has the same hash, as before. No decision changes. The public surface of `Obrys.Eligibility` is unchanged, `Plan` keeps its equality and its comparison, and the project still references FSharp.Core alone.

## Design

`src/Obrys.Eligibility/TermCollections.fs` holds two internal types and their modules, and `SchemeRead` holds a `TermSet` for `Members` and a `TermMap<Term list>` for `Links` in place of `Set<Term>` and `Map<Term, Term list>`.

- **What the plan needs.** Reading `Plan.fs` and `Evaluator.fs`, a scheme's members and links are built once in `readScheme` and then only read, by `Contains` on a candidate or an excluded concept and by a lookup of a member's links at each step of a walk. The build's sorted order of members comes from the reader's list, sorted before the set is made, and no decision enumerates either. So no persistent update is needed, and a structure built once and frozen serves.
- **`TermSet` and `TermMap`.** Each is a sealed class whose constructor is private, over the framework's `FrozenSet<Term>` or `FrozenDictionary<Term, 'V>` from `System.Collections.Frozen`, which is in the base library. Each is made from a sequence by `ofSeq`, and offers `contains` or `tryFind`, giving a value option so a hit allocates nothing, and `count`. A map built from pairs with a key repeated keeps the last value, as `Map.ofSeq` does.
- **Equality and hash by content.** The hash is computed once in the constructor, as a sum of each term's hash spread by a fixed multiply and shift, so it does not depend on order, combined with the count. Equality checks the count, then the hash, then every entry of one in the other, with values compared by `Unchecked.equals` as `Map` compares them.
- **Comparison as before.** Each implements `IComparable` by sorting its entries with `compare` and comparing them in order as `Set` and `Map` do, so `SchemeRead` and the public `Plan` keep their comparison and the order of two plans is the order it was. This sorts on each call and is never on a hot path. Dropping it would remove `IComparable` from `Plan`, a change of the public surface (see the choices).
- **Key equality.** Keys are compared by `EqualityComparer<Term>.Default`, which for an F# union is the equality the compiler generates, the case and then each string by ordinal equality. `Set<Term>` and `Map<Term, _>` decided membership by `compare` giving zero, whose strings compare by ordinal order. The two agree, since ordinal order gives zero exactly for ordinally equal strings. A property shows it over terms whose strings differ only in case, normalisation, a null character or a lone surrogate.
- **Many readers at once.** Every field is written by the constructor and never after, nothing is computed lazily and cached, and the framework documents a frozen collection as safe for any number of concurrent readers. So any number of threads may read one plan at once with no lock. A property runs eight readers at once against the model.
- **Mutation.** The build fills a `Dictionary` in place before it is frozen, and sums the hash in a local mutable, each with a one-line comment, in functions whose signatures are pure.

A `HashSet` and a `Dictionary` behind the same wrapper would also serve, holding less memory (23 against 56 bytes a member for the set in the spike's isolation figures) and hitting about 15 percent slower there. We took the frozen collections, which the brief named as the simple candidate and which decided about as fast as the library in the spike up to 100,000 members, and the other is a choice below.

## Commands and results

From the worktree's root, with the SDK on the path.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | Restored every project, no `NU1xxx` report and no audit finding. No lock file changed |
| `dotnet build -c Release` | Build succeeded, 0 warnings, 0 errors |
| `dotnet test -c Release --no-build` | Passed. 1,116 tests, 0 failed, 0 skipped. `Obrys.Eligibility.Tests` gained the 10 below, and no other test changed |
| `dotnet fsi tools/coverage.fsx` | Passed, 1,116 tests. Line coverage 90.2 %, 2,919 of 3,234 lines, gate of 88 % met, at the branch's first commit, whose code the second does not change. Branch coverage 79.3 % |
| `spikes/plan-collection`, `all-plan` with `before` built at `main` and `after` at this branch, alternating, five runs each at each size | each `exit 0`, no `check failed`, figures below |
| the seeded faults below, each applied to `TermCollections.fs`, the eligibility tests built and run, and the file restored | each caught, as below |

In `TermCollections.fs` the report marks 13 lines uncovered, merged over every test project. Nine are the one-line members `Contains`, `Count`, `Items`, `Hash` and `Entries` and the two lines of `TermKey.spread`, which the tests run, since C2 and C5 read every answer through them. The hypothesis is that F#'s optimiser inlines them in Release, so their own lines never run. The other four are run by no test, `TermSet.Equals` with a value of another type, each type's `CompareTo` with one, which raises, and `TermMap.ToString`.

The first full run waited for the shared lock behind an MSBuild node another agent's build had left running, which held the lock's file open after that build ended. It was stopped before it ran, and the run above replaced it with build servers off (`MSBUILDDISABLENODEREUSE=1`, `DOTNET_CLI_USE_MSBUILD_SERVER=0`, `UseSharedCompilation=false`), so no process of ours outlives its command.

## Tests

In `tests/Obrys.Eligibility.Tests/TermCollectionTests.fs`, in the suite's FsCheck style, at `propertyConfig`, 200 cases each, and the last in both tiers. Terms are drawn from pools of strings chosen to be equal or nearly equal, so a pair of equal terms is common, and every term an input repeats is made anew so no equality rests on a shared instance. Each pair of lists shrinks by one item of either.

| ID | Given, when, then | Level | Positive or negative |
|---|---|---|---|
| C1 | two terms, unrelated or one a copy of the other, then `compare` giving zero, F#'s `=` and the key's equality agree, and equal terms have equal hashes | L2 | both |
| C2 | a list of terms and probes, its own terms made anew among them, then `contains` and `count` agree with `Set` | L2 | both |
| C3 | two lists, independent, reordered with repeats, one fewer, one more or one changed, then equality, the sign of the order and order zero agree with their `Set`s, and equal sets have equal hashes | L2 | both |
| C4 | a list and the same terms reversed and repeated, each made anew, and a second build of the list, then each is equal with the same hash | L2 | positive |
| C5 | as C2 for a map with `tryFind`, a key repeated with another value keeping the last | L2 | both |
| C6 | as C3 for maps, with a changed entry that keeps its key and draws its value again | L2 | both |
| C7 | entries with distinct keys and the same entries reordered with whole repeats, each made anew, and a second build, then each is equal with the same hash | L2 | positive |
| C8 | a set and a map of up to 400 entries read by eight threads started together, 20 times each, then every answer is the model's | L2 | positive |
| C9 | a case's facts in another order with some repeated, both tiers, then the plan equals the plan from the case, with the same hash and an order of zero | L2 | positive |

The existing properties pass unchanged, among them "the plan the store builds is the plan over a copy of every quad", the two the spike saw fail under frozen collections compared by reference, the laws against the model, and the oracle and corpus examples.

## Seeded faults

| # | Seeded fault | Caught by |
|---|---|---|
| f1 | a set's hash by the order of its terms, `sum * 31 + h` | C3, C4 |
| f2 | equality by reference alone | C3, C4, C9 in both tiers, and the store's "the plan the store builds is the plan over a copy of every quad" |
| f3 | a key equality that ignores the case of an IRI | C1, C2, C3, C5, C6, C7, C8 |
| f4 | the first value winning for a repeated key | C5, C6, C8 |
| f5 | sets ordered by their count | C3 |
| f6 | a map's equality and hash by its keys alone | C6 |

Two earlier seeds found nothing, and what they taught is in the tests. A map's hash by its keys alone breaks no law, since equal maps still hash equal, so it is not a fault and was dropped. A map's equality ignoring values, with the hash as built, passed every test, since two maps that differ in a value differ in hash and the hash is compared first, so that fault cannot change an answer until two hashes collide. It was seeded with the hash by keys as f6. Before that seed, C3 and C6 gained the changed item, so that a pair of maps with the same keys and one value different is generated often.

## Measurements

`spikes/plan-collection`, map-candidates' `plan` measure in a spike of its own, since map-candidates builds only with the library cloned beside it. A scheme of members in a tree six wide, a hierarchical condition that walks from a member to the root, the plan built by the store's `eligibilityPlan` from a copy. Seven builds a run, three at a million, then 100,000 decisions from one plan. `before` and `after` alternated, the order reversed each run, five runs each, each in its own process. Medians with the lowest and highest.

| Members | Measure | Before | After |
|---|---|---|---|
| 10,000 | decision µs | 13.2 (12.3 to 15.5) | 10.1 (9.0 to 12.6) |
| 10,000 | build ms | 154 (134 to 171) | 139 (117 to 157) |
| 10,000 | plan bytes a member | 386 | 371 |
| 100,000 | decision µs | 25.4 (20.7 to 27.6) | 14.8 (11.8 to 16.1) |
| 100,000 | build ms | 2,269 (2,187 to 2,394) | 2,070 (1,913 to 2,153) |
| 100,000 | build pauses ms | 441 (421 to 453) | 381 (366 to 431) |
| 100,000 | plan bytes a member | 391 | 379 |
| 100,000 | peak MiB | 1,179 (1,130 to 1,193) | 1,245 (1,185 to 1,248) |
| 1,000,000 | decision µs | 40.5 (35.6 to 42.8) | 34.3 (31.3 to 35.9) |
| 1,000,000 | collector's pauses in 100,000 decisions, ms | 66 (61 to 82) | 347 (309 to 379) |
| 1,000,000 | build ms | 23,503 (22,313 to 24,740) | 21,618 (18,920 to 23,404) |
| 1,000,000 | build pauses ms | 4,926 (4,586 to 5,131) | 3,218 (2,919 to 3,330) |
| 1,000,000 | plan bytes a member | 392 | 382 |
| 1,000,000 | peak MiB | 10,196 (10,023 to 10,235) | 10,227 (10,014 to 10,234) |

At a million the orchestrator's estimate, 8,692 MiB, was over 75 percent of the runtime's 10,256 MiB, so the size was skipped at that share and run alone at `--share 0.95`, as map-candidates ran it, with the peak working set within 30 MiB of the runtime's limit in both variants.

A decision allocated the same before and after, 5.0 KB at 10,000 members, 5.9 KB at 100,000 and 6.8 KB at a million, so the collections are a small part of what a decision allocates.

- **The gain in a decision is outside the noise at 100,000.** Every run after was faster than every run before, 16.1 µs at the slowest against 20.7 at the fastest, and the median fell by 42 percent. At 10,000 the ranges overlap, but in each of the five pairs run side by side the run after was faster, by 0.5 to 6.1 µs.
- **The build is faster by 7 to 10 percent at the median** at 10,000 and 100,000 members, and faster in each of the ten pairs, with overlapping ranges, so we read it as a small gain and not a settled one. The members are now sorted as a list before the set is made, in place of `Set.ofList`.
- **The plan holds 2 to 4 percent less.** The peak working set at 100,000 was 66 MiB higher after, and level at a million, which these runs do not explain. The plan itself is smaller, so the hypothesis is the frozen collections' larger arrays while they are built.
- **At a million the gain is smaller and its ranges touch.** The median fell by 15 percent, 34.3 µs against 40.5, and the slowest run after, 35.9, sits just above the fastest before, 35.6. In each of the five pairs the run after was faster, by 3.6 to 8.5 µs. Earlier runs at this size drifted about 30 percent across a session, and alternating the variants puts any drift on both, so we read this gain as likely real and modest. The collector paused five times as long during the decisions after, 3.5 µs a decision against 0.7, with the same allocation, which these runs do not explain. Less those pauses, a decision took about 31 µs after against 40 before.
- **The build's collector pauses fell by a third at a million**, 3.2 s against 4.9 s with no overlap, and the build by 8 percent at the median, faster in four of five pairs.

So the gain is real at 100,000 members, consistent at 10,000 and a million though smaller there, and we recommend merging.

## What was not shown

- **Windows and the workflow.** Not run.
- **More than 4 cores, other machines and the server collector.**
- **Readers of one plan under load in the application.** C8 shows answers stay right with eight readers at once, and no timing of concurrent decisions was taken.
- **`HashSet` and `Dictionary` behind the wrapper.** Not built or measured end to end, only in the spike's isolation figures.
- **`vyd misses --near`.** Two asks of this work missed: "plan collection equality by content frozen set map", which a register entry for the plan's collections would carry, and "mutation on a hot path local to a pure function", which `AGENTS.md` states under Code and no register entry carries.

## Choices for the maintainer

| Choice | Options |
|---|---|
| the backing of `TermSet` and `TermMap` | frozen collections, as built, or a `HashSet` and a `Dictionary` behind the same wrapper, which hold less and hit somewhat slower in isolation, unmeasured end to end |
| comparison of the two types | keep it, so `Plan` keeps `IComparable` and its order, or drop it and mark `SchemeRead` without comparison, which removes `IComparable` from the public `Plan`, a change of the surface no test lists |
| where the types live | inside `Obrys.Eligibility`, internal, as built, or a project of their own if another project ever needs them |
| the spike | keep `spikes/plan-collection` as the record of these figures, or fold its program into map-candidates once that spike is retired |

## Found in passing

- **A decision allocates about 5 to 6 KB**, with or without this change. `Walk.reach` turns its visited dictionary into a `Map` on every call, and the evidence is built by appending lists. Neither was measured on its own.
- **A plan's hash was computed over every member at each call** under `Set` and `Map`, which do not cache theirs. It is now computed once a build.
- **`GENAI_CONTRIBUTION.md` names `minimal`, `partial` and `substantial`** for `AI-Content`, and this branch's commits carry "the whole change", as the brief asked. The maintainer may want one or the other.
- **The map-candidates spike does not build** without the library cloned beside it, as its README says, so its `plan` measure was carried into `spikes/plan-collection`.
