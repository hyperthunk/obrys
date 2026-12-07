<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: how long a plan built from a copy holds the lock, and what the copy costs

Run on 2026-12-07 with dotNetRdf.Core 3.5.2, .NET SDK 10.0.404 and runtime 10.0.15, Linux, 4 cores and 16 GiB of memory, of which the runtime reported 10,256 MiB free, workstation GC. Written by an agent.

For OB-3m, OB-KDR-008 answers 32 and 39, and TD-14. The figures are recorded in the [OB-3m Validation Pack](../../docs/developer/validation/OB-3m.md), which also says what they mean for the lock rule.

## Question

How long does `eligibilityPlan` hold the dataset's read lock before and after OB-3m, how long do a writer and a short reader wait behind plans being built, and how much memory does a plan's copy hold, at schemes of 10,000, 100,000 and one million members.

## Method

**The store's own code.** The program compiles the store's sources, `EncodeForUri.fs`, `Replacement.fs`, `Check.fs` and `SparqlEngine.fs`, into itself, so it measures the store and reaches its internal operations with no change to the store. `StoreSource` names the folder they come from, so the same program measures the sources before OB-3m, taken from the commit before the slice with `git show`. `Seam=true` compiles the measurement of the hold and the copy, which reads the plan's test seam that the sources before OB-3m do not have.

**Data.** A scheme of members in a tree six wide under `c/0`, in a named graph, three triples a member (`skos:inScheme`, `skos:prefLabel`, and `skos:broader` to its parent). A hierarchical condition requires `c/0` and so reads the whole scheme. An exact condition requires `c/1` and reads no scheme, the short read. Every IRI is under `example.org`.

**What is measured, for each size in a process of its own.**

- A plan's build alone, timed seven times (three at a million) after two to warm.
- After OB-3m, the hold. A plan is started on its own thread with the seam set to pause it once its copy is taken and the lock released. The hold is the time from the thread's start to the pause, which includes the thread's wake. The memory held at the pause less the memory before, each after a full collection, is the copy, with the plan's own reads on the way. The memory held once the plan is built is the plan.
- Before OB-3m the whole build holds the lock, so the hold is the build.
- Plans built without pause on one thread, beside a writer of one triple into another graph every 1 to 10 ms and a reader of short plans in a closed loop. The writer's time is its wait and its own hold. The reader's time is its wait and its short plan. Each is also given less the collector's pauses during the call (`GC.GetTotalPauseDuration`), since a pause stops every thread whether or not it waits for the lock, and each call over 250 ms by that measure is counted with whether a full collection ran meanwhile.

**Memory and disk.** Before each size the program reads the memory free, the smaller of the runtime's limit and `MemAvailable`, and the disk free, and skips the size where its estimate exceeds a share of the memory, 60 percent by default (`--share`), or the disk holds under 100 MiB. The estimate is 2,600 bytes a triple, the heap measured here after a load, three triples a member, 1,000 bytes a member for the copy and the plan, and 300 MiB. `--avail-mem-mb` states the memory free, to see what another machine would run. Nothing is written to disk.

**Wrong results fail the run, times never do.** Every plan must decide the last member Permitted and a concept outside the scheme `OutsideScheme`, and equal the first plan built. Every short plan must be built. After OB-3m no plan may be rebuilt under the lock, and the lock must not be held at the pause.

## Results

The second run, with the program as committed. A million members needed 8,692 MiB by the estimate, so it ran at `--share 0.9`. The heap after the load was 7,447 MiB. Times are in milliseconds.

| Members | Build alone, before / after, median | Hold, before (the build) / after (the copy), median and max | Copy held | Plan held |
|---|---|---|---|---|
| 10,000 | 150 / 160 | 150 / 1.3, max 2.4 | 0.2 MiB, 16 bytes a member | 1.6 MiB, 168 bytes a member |
| 100,000 | 1,398 / 1,993 | 1,398 / 12.0, max 19.1 | 1.5 MiB, 16 bytes a member | 16.0 MiB, 168 bytes a member |
| 1,000,000 | 21,334 / 20,589 | 21,334 / 128, max 151 | 15.3 MiB, 16 bytes a member | 160.2 MiB, 168 bytes a member |

Beside plans built without pause. Each cell is before / after.

| Members | Writer wait, median | Writer wait, max | Writer max less the collector | Reader max | Reader max less the collector | Calls over 250 ms less the collector |
|---|---|---|---|---|---|---|
| 10,000 | 91.0 / 0.15 | 284 / 101 | 182 / 6.4 | 216 / 131 | 146 / 1.5 | 0 / 0 |
| 100,000 | 0.23 / 0.10 | 1,970 / 127 | 1,418 / 14.5 | 1,970 / 186 | 1,419 / 10.6 | 7 / 0 |
| 1,000,000 | 0.12 / 0.11 | 33,940 / 538 | 16,862 / 378 | 33,940 / 12,314 | 16,857 / 376 | 3 / 1 |

The writers wrote 13, 49 and 178 times before and 156, 1,940 and 9,443 times after, since before they waited behind builds. The collector paused 0.3, 3.8 and 28.1 s of the windows before, and 0.4, 7.8 and 57.9 s after, whose windows were longer.

**A first run**, with the same code and an estimate of 1,300 bytes a triple that let a million run at the default share, gave the same holds within 30 percent (1.6, 11.7 and 176 ms at the median). At a million it gave a reader and a writer one stall of 19.8 s, 10.2 s of it outside the collector's counted pauses, which the second run did not repeat. We do not know its cause. The hypothesis is the collector under memory load, since the heap was near the runtime's limit and the counted pauses miss the time to suspend threads, and the run does not show it.

**Two copies tried before this one**, at 100,000 members in single runs while the slice was built. A copy of each answer the plan would read, converted to our terms under the hold, held the lock 1,342 ms at the median and 375 bytes a member. The engine's triples found by a lookup for each member, kept unconverted, held it 463 ms and 251 bytes a member. One pass of each relation's index held 3 ms for 99,999 links, so the copy as built passes the index.

## Findings

1. **A write no longer waits for a plan's walk.** A writer's median wait behind builds fell from 91 ms to 0.15 ms at 10,000 members, and its worst wait less the collector from 182 ms, 1.4 s and 16.9 s to 6.4, 14.5 and 378 ms.
2. **The hold is the copy, about 0.13 µs a member here, where each member has one link.** It was 1.3, 12.0 and 128 ms at the median, with the plan's reads before it asks for the scheme. It is one pass of the engine's index of the walked relation, so it grows with that relation's links in the whole dataset and not with the scheme, and a dataset with many schemes linked by `skos:broader` holds the lock longer for a small one.
3. **The copy is references.** 16 bytes a member at every size, since it keeps the engine's triples and converts them after the release. The plan it builds holds ten times as much.
4. **The build costs more in all.** The copy is converted and indexed outside the lock, so the build alone took 7 to 43 percent longer at 10,000 and 100,000 members, and the same within the noise of three builds at a million.
5. **The collector gives the worst stalls now.** Less the collector, no read at 10,000 or 100,000 members waited over 15 ms, against 146 ms and 1.4 s before. With the collector, reads still waited 131 ms, 186 ms and 12.3 s, since a pause stops every thread. At a million one read and one write waited 376 ms less the collector with no full collection beside them, which the hold of at most 151 ms does not explain.

## Limits

- One machine, two runs, invented data in one shape, a tree six wide with every link in one graph.
- The hold includes the wake of a thread, a few hundredths of a millisecond.
- A million members ran above the default share, near the runtime's memory limit, so its figures carry the collector's behaviour under load.
- The dataset holds one scheme, so the pass of the relation's index copies the scheme's links alone. A dataset whose other schemes hold many more links was not measured.
- The collector's counted pauses miss the time to suspend threads, so "less the collector" can overstate a wait.

## Files

| File | Content |
|---|---|
| `PlanCopy.fsproj` | the store's sources compiled in, `StoreSource` and `Seam` |
| `Program.fs` | sizing, data, the measurements and the checks |

`bin/` and `obj/` are generated and ignored.

## Run

After OB-3m, from the repository root.

```bash
mise exec -- dotnet run --project spikes/plan-copy -c Release -p:Seam=true -- all --share 0.9
```

Before OB-3m, with the sources of the commit before the slice in a folder of their own outside the repository.

```bash
mkdir -p <folder>
for f in EncodeForUri Replacement Check SparqlEngine; do git show f6ac31d:src/Obrys.Store/$f.fs > <folder>/$f.fs; done
mise exec -- dotnet run --project spikes/plan-copy -c Release -p:StoreSource=<folder> -- all --share 0.9
```

`all` runs each size in a process of its own and ends with `DONE, every check passed`, or names the sizes whose check failed and exits non-zero. `run --size N` runs one size. `--sizes`, `--builds`, `--share` and `--avail-mem-mb` change the run. The second run took 632 s after and 355 s before.
