<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# The publish's check made cheaper: Validation Pack

**Work:** options (a) and (b) of answer 59's check from the [OB-3c6 pack](OB-3c6.md), built ahead of ratification item T7 of [the review of 2026-12-08](../ratification-2026-12-08.md), so a "no" costs a deleted branch.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answer 59, with [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md).
**Run:** 2026-12-08, Linux x64 with 4 cores and 16 GiB of memory, of which about 13,000 MiB was available before each measured run, .NET SDK 10.0.404. Authored by an agent in autonomous mode, so each result below was read in full. Every full-suite run, coverage run and timing run held a lock shared with another agent measuring on the same machine, so none overlapped. `vyvid.toml` is not trusted on this machine, so `vyd here` wrote nothing.

**Invariant.** A publish refuses a staged graph whose count or order-independent digest differs from what its batches recorded (answer 59), and the digest's value and its stored text are what they were, so a staged graph recorded before this change still publishes after it. Neither option splits the check across cores or moves it outside the writer mutex.

## What was built

| Path | Holds |
|---|---|
| `src/Obrys.Store/Imports.fs` | the sum modulo 2^256 in four 64-bit words with carries, read from and written to the same 64 hex digits, in place of a `BigInteger`. `addHashes` sums 32-byte values onto a digest's text, and `addToDigest` adds the SHA-256 of each quad's canonical line through it |
| `src/Obrys.Store/Canonical.fs` | `acceptQuadWith`, the acceptance of a quad through an acceptance of IRIs given, and `OnceAcceptance`, which runs `acceptIri` once for each distinct IRI and gives the accepted IRI again for each later occurrence, keyed on the whole text by ordinal equality, remembering no refusal and at most `onceLimit` (2^20) IRIs |
| `src/Obrys.Store/SparqlEngine.fs` | the publish's check reads the staged graph through `stagedQuadsOf` with an `OnceAcceptance` made for that check and dropped with it. The import seam records how many IRIs the last check remembered |
| `tests/Obrys.Store.Tests/DigestTests.fs` | the `BigInteger` sum kept as the model, and the properties and examples below |
| `tests/Obrys.Store.Tests/ImportTests.fs`, `SurfaceTests.fs` | the store-level test of the table's life, and `stagedQuadsOf` among the members that name a protected type |
| `spikes/log-costs/Program.fs` | the seam built with its new field, so the spike compiles against the store |

**The table's size.** An entry holds a reference to the IRI's text, which the graph being checked already holds, and takes 28 bytes of the dictionary, up to twice that while it grows, so the limit bounds the table at about 60 MiB. A graph reaches the limit only with about 350,000 quads or more, which the store holds in about 800 MiB or more. An IRI beyond the limit is checked at each occurrence, as before. The table is not shared between threads and lives as long as one check.

**A digest's text.** The new sum reads every text the old one read the same, up to 64 hex digits in either case and the empty text as zero, and writes the same 64 lower-case digits. A text over 64 digits is now a `FormatException`, where the old sum reduced it modulo 2^256. The store has only ever written 64 digits, and the control graph is written by entries' patches alone, so only a crafted log holds a longer one. A text that is not hex is a `FormatException` in both.

## Commands and results

From the worktree's root, with the SDK on the path.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | Restored every project, no `NU1xxx` report and no audit finding. |
| `dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet test -c Release --no-build` | Passed. 1,079 tests, 0 failed, 0 skipped. The suite held 1,068 before. `Obrys.Store.Tests` gained 10 in `DigestTests` and 1 in `ImportTests` |
| `dotnet fsi tools/coverage.fsx` | Passed, 1,079 tests. Line coverage 89.9 %, 2,620 of 2,912 lines, gate of 88 % met, on the branch's last commit. Every new line is covered |
| `spikes/log-costs`, `LogCosts publish --size N --batch 15000`, built at `main` and at this branch, alternating, three runs each at each size | each `exit 0`, no `check failed`, figures below |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

The first full run failed one test, `SurfaceTests`' list of members that name a protected type, which did not yet list `stagedQuadsOf`. It was added to the list in the same commit. A first coverage run at the last commit was stopped while it waited for the lock, before it ran, and the run above replaced it.

## Tests

| ID | Given, when, then | Level | Positive or negative |
|---|---|---|---|
| D1 | any start digest and values biased to 0, 1, 2^63 and the largest words, when summed in four words, then the text equals the `BigInteger` sum's | L2 | positive |
| D2 | values that carry out of each word, through every word to the modulus, into a word the carry fills, and a word whose two values make the largest word before a carry in, then each sum is the text written and the model's | L1 | positive |
| D3 | a dataset's quads in both tiers, then the digest equals the model's, in reverse order and in two parts | L2 | positive |
| D4 | starts of every form the old sum read, empty, short, upper case and 64 digits, then the same text as the model. A text that is not hex and one over 64 digits are faults | L1 | negative |
| D5 | IRIs from a pool where refused IRIs share 30 characters with accepted ones, with repeats, at limits 0, 1, 2, 3 and 2^20, then every answer equals `acceptIri`'s in both orders and the table holds the lesser of the limit and the distinct accepted | L2 | both |
| D6 | two acceptances one after the other, then the second starts empty and holds only its own | L2 | negative |
| D7 | the pool gives both verdicts and at least four refused IRIs sharing a long prefix with an accepted one | L1 | guard of D5 |
| D8 | a dataset's quads in both tiers, then `acceptQuadWith` through an acceptance gives `acceptQuad`'s answer for each | L2 | both |
| I1 | two adoptions published in turn on one dataset, then each check remembered exactly its graph's distinct IRIs, its staged name among them, and the law holds after | L4 | negative |

The existing import tests, the model property among them, still hold the publish's refusal of a graph that lost a quad and the law that the dataset equals a replay at every position.

## Seeded faults

Each was applied to the committed source, `Obrys.Store.Tests` built and its import and digest tests run, and the source restored, checked by comparing `git diff` before and after.

| # | Seeded fault | Caught by |
|---|---|---|
| f1 | the carry out of the second word not carried into the third | D1, D2, D3 in both tiers, D4 |
| f2 | a carry out found only where the two words wrap, so a word that the carry in wraps loses it | D1, D2 |
| f3 | the words written lowest first | D1, D2, D3 in both tiers, D4, and four import tests, the model property among them |
| f4 | the text not padded to 64 digits | D1, D2, D3 in both tiers, D4 |
| f5 | the table keyed on the first 30 characters | D5, D6, D8 in both tiers, I1 and five import tests |
| f6 | one table for every acceptance, so it outlives the check | D5, D6, I1 |
| f7 | the table keyed without case | D5 |
| f8 | the limit ignored | D5 |
| f9 | the store keeps one acceptance for every publish | I1 |

## Measurements

The whole publish of an adoption of N new triples in batches of 15,000, as `publishMs` of `LogCosts publish`, which holds the writer mutex for all of it and the write lock for under 2 ms. The store's sources are compiled into the spike, so the `main` build measures the store before and this branch's build after. Before and after alternated, three runs each, in one process each. Medians, with the lowest and highest.

| Triples | Before ms | After ms |
|---|---|---|
| 100,000 | 841 (749 to 842) | 797 (741 to 801) |
| 500,000 | 3,220 (2,896 to 4,466) | 2,607 (2,416 to 4,301) |
| 1,000,000 | 5,529 (5,364 to 7,859) | 3,838 (3,668 to 4,022) |

The write lock was held 0.8 to 1.6 ms in every run, before and after. Readers wait for that, and other writers for the whole publish.

The parts, from the same runs' copy of the check over an equal graph, at a million triples. Each IRI accepted once took 494 ms against 2,700 ms for each occurrence, and the sum in four words 57 ms against 281 ms for the `BigInteger`. Together that is about 2.4 s of the 5.5 s, and the publish fell by about 1.7 s at the median. The rest of the check, writing each line, its SHA-256, enumerating the triples and making them terms, is unchanged.

The spread at 500,000 is wide on both sides, one run in each over 4 s. One of the runs after at that size may have overlapped a build of another branch on this machine, so the figures at 500,000 are the least sure.

## What was not shown

- **Windows and the workflow.** Not run.
- **5 million triples.** Not run, since an adoption that size does not fit the memory free.
- **Parallel and outside the mutex**, options (c) and (e), not built, as the leaning defers them.
- **The full suite at the first commit alone.** The digest's tests and the import tests ran there, 15 tests, all passed, and the full suite ran at the second.
- **A process whose URI parsing settings change during a check.** `acceptIri`'s premise is that it depends on its argument alone. The runtime's URI settings are read once for a process, and the table lives for one check, so this is a premise and not a shown fact.
- **`vyd misses --near`** listed no near answer for this work. The index answered the ask for an order-independent digest of hashes with LATTICE's store findings on `GROUP_CONCAT`, which is a miss that a pattern for an order-independent multiset digest would carry.

## Choices for the maintainer

| Choice | Options |
|---|---|
| the limit of the table, 2^20 IRIs | keep, or no limit, since a graph that reaches it holds about 800 MiB, or a limit derived from the import's memory settings |
| a digest text over 64 digits a fault | keep, or reduce it modulo 2^256 as the old sum did, or refuse it at replay when the control graph is read, so a crafted log is refused at open |
| the seam's `CheckedIris`, a test's view into the check | keep, or a test that measures memory in its place |
| options (c) and (e) | defer, as the leaning says, or brief (e) as a design change of its own |
