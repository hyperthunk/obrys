<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# The import estimate: Validation Pack

**Branch:** `leaning/import-estimate`, built ahead of the ratification of 2026-12-08, its T5 and T6.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 31 and 56.
**Run:** 2026-12-08, Linux x64 with 4 cores and 16 GiB of memory, .NET SDK 10.0.404 and runtime 10.0.15. Authored by an agent in autonomous mode, so each result below was read in full.

## What was built

- **The default bytes a quad** is 3,072, up from 1,288. `ImportSettings.Default` gives it, and its comment says where it comes from.
- **The stated count is recorded and enforced.** The first batch of a stage then publish, `stage` or `adopt`, writes the count its request stated into the control graph as `obst:statedCount`, beside `obst:stagedCount`. A first batch longer than the stated count, and a later batch that would take the staged count over it, are refused with the new `ImportRefusal.MoreThanStated(stated, staged)`. Nothing is written and the import stays open with what it staged. The publish removes the stated count with the import's other control quads. `initialise`'s batches count the new quad in their cap.
- **What `available` means is not changed.** No host computes it yet (below), so the options are set out for the maintainer and none is built.

## The default

The figure is what the store holds for an import by stage then publish, measured on `main` by the log-costs spike's `all-sharing` (the `leaning/node-sharing` branch's pack has the method), medians of three runs.

| Shape | Quads | After a replay | An adoption, staged |
|---|---|---|---|
| `shared`, like five-million-triples' | 100,000 | 2,435 | 2,456 |
| `shared` | 1,000,000 | 2,454 | 2,416 |
| `unique`, two new terms a quad | 100,000 | 2,787 | 2,823 |
| `unique` | 1,000,000 | 2,766 | 2,799 |

The highest is 2,823. The default is 3,072, 9 percent over it, rounded to 3 KiB. The margin is for data a little unlike the spikes', and the figure is no bound. A literal holds about two bytes a character, so data with long literals holds more and its deployment sets its own figure. The spread between runs was under 0.1 bytes a quad, so the margin is not for noise.

**If node sharing lands.** With one node for each distinct term the same measurements staged 1,297 to 1,360 bytes a quad on `shared` and 2,616 to 2,650 on `unique`. The default would stay 3,072, since `unique` keeps its terms distinct and the default must hold for it. A deployment whose data is like five-million-triples' could set 1,536, 13 percent over 1,360, and with a table for each batch rather than for the import, `unique` would stage 2,344 to 2,369.

## Refuse, or estimate again

T5's leaning is built. A batch that would take the staged count over the stated count is refused.

- **Refusal (built).** The stated count is what the estimate read, so an import that exceeds it was never estimated. Refusing keeps the estimate's guarantee whatever the caller does, costs one comparison with a count the control graph already holds, and leaves the caller to begin again with a true count. A caller whose count was an honest guess fails late, after its batches were written, and its staged graph waits for a publish that will not come, as any abandoned import does.
- **Estimate again (not built).** At a batch that exceeds the stated count, run the estimate again on the old count and the new staged total, and refuse only if it no longer fits. It lets an honest guess through where memory allows, but a `Next` batch carries no `available`, so the type of `ImportBatch.Next` would change, and the estimate would then guard only the memory reported at the moment of each batch, which an import made of many small excesses passes one at a time.

## What `available` means

`ImportBatch.Begin` takes `available` in bytes, and the estimate compares the old and the new graph together, at the configured bytes a quad, with 60 percent of it. No host computes it. `initialise` passes 0, which an adoption does not read, and only tests pass anything else. So a definition fixed here would bind no caller, and the choice is the maintainer's. If a host passed the memory free now, the old graph would be counted twice, once because it is already outside the free memory and once in the estimate. With the old default of 1,288 the two errors roughly cancelled for a replacement of similar size, and with 3,072 such a replacement would be refused where it fits.

| Option | `available` is | The estimate counts | Cost |
|---|---|---|---|
| A, the limit | the memory the process may use in all, `GCMemoryInfo.TotalAvailableMemoryBytes`, which reports a heap hard limit where one is set and otherwise the machine's memory or a container's limit | every quad the store holds and the new graph, so the old graph once and the rest of the dataset too | needs the store's total count, which it has. The most conservative, and right on a host that runs nothing else |
| B, the headroom | the limit less the heap in use now | the new graph alone, since the old is inside the heap in use | the heap in use moves with garbage not yet collected, so the figure is noisy unless read after a collection, which a host would not force |
| C, as built | whatever the caller passes | the old graph and the new | double counts if the caller passes the memory free, and undercounts the rest of the dataset if it passes the limit |

We would build A, since it counts what the process will hold and reads one stable figure. It refuses more than C does with a limit, since it counts the whole dataset.

## Commands and results

Every command from the repository root. The full-suite runs ran alone on the machine.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | exit 0 |
| `dotnet build -c Release` | 0 warnings, 0 errors |
| `dotnet fsi tools/coverage.fsx` | 1,069 passed, 0 failed, 1,068 before and one new example. Line coverage 89.7 percent against the gate of 88, branch 78.8 percent. `Imports` 84.6, `SparqlEngine` 89.1, `Initialise` 93. Every coverable line this branch adds to the store is covered |

The import model's property now gives each first batch, a stage's or an adoption's, a stated count from 2 under its length to 6 over it, so first batches over their count, later batches that reach it exactly and batches over it are all generated, and the model refuses each as the store should. The new example walks a refusal at the first batch of a stage and of an adoption, a refusal at a later batch, the same after a reopen, a batch that reaches the count exactly, and the publish removing the stated count. The refusals' example now checks the default against a replacement that just fits and one that does not, and that the estimate reads the stated count and not the first batch's length.

## Seeded faults

Each fault was built into the store's source alone, the test lists "Imports" and "Imports against their model" were run, and the source was restored. Each build gave 0 warnings.

| Fault | Caught by |
|---|---|
| e1, a later batch not compared with the stated count | the model's property in both tiers, the stated count's example |
| e2, a first batch not compared with it | the model's property in both tiers, the stated count's example |
| e3, the publish leaves the stated count in the control graph | the stated count's example, "The publish left the stated count in the control graph" |
| e4, a batch that reaches the stated count exactly is refused | the model's property, and four examples whose imports send exactly their stated count |
| e5, the default back to 1,288 | the refusals' example, whose replacement then fits |
| e6, the estimate reads the first batch's length and not the stated count | the refusals' example, "A replacement whose stated count does not fit" |
| e7, the stated count not recorded, as for an import begun before this change | the model's property in both tiers, the stated count's example |

e3, e5 and e6 pass the model, since a stated count left behind changes no answer the model reads, and the model's memory is either plenty or none, so no figure of bytes a quad decides one of its estimates. Each is caught by an example.

## What could not be shown

- **A log written before this change**, with an import staged and open and no stated count, was not replayed. The code reads a missing stated count as none and compares nothing, so such an import continues as before, and seed e7 shows that path runs.
- **The default on other data.** The figures are from two shapes of synthetic data. Long literals hold about two bytes a character more, so a deployment with them sets its own figure.
- **The figure under node sharing** for imports is from the `leaning/node-sharing` branch's measurements, not from this branch.

## Choices for the maintainer

- The default of 3,072 bytes a quad, and its margin.
- Refusal over estimating again, at a batch over the stated count.
- What `available` means, A, B or C above, and whether to build it with the first host that computes it.
- Whether a publish with fewer quads staged than stated is refused. It is not, since an import that sends less than it stated needs less memory than was estimated.
- The new control term `obst:statedCount`, beside the eight of N4.
