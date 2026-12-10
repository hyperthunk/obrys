<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Review: the choices OB-3m and OB-3c1 to OB-3c6 left open, 2026-12-08

**Slices:** OB-3m and OB-3c1 to OB-3c6, each with its Validation Pack in [validation](validation/).
**Decisions:** [OB-KDR-008](../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 1 to 61, with [OB-KDR-006](../architecture/decisions/OB-KDR-006-dotnetrdf.md) and [OB-KDR-007](../architecture/decisions/OB-KDR-007-eligibility-evaluated-at-run-time.md).
**Date:** 2026-12-08
**Status:** a review request for the maintainer. Nothing in it is decided, and no decision record, status record or register was edited by it. Each item has a leaning, the fact the leaning rests on as checked for this review, what changes if the answer differs, and a mark for how likely the maintainer is to disagree.
**What was read.** Obrys at commit `72c802c` on the branch `ratification`, the seven packs, OB-KDR-008, the [OB-3c sketch](sketches/ob-3c-log-of-changes.md), the [debt register](technical-debt.md), the [runbook](backup-and-restore.md) and the code under `src/`. LATTICE on its branch `origin/eligibility/conformance-corpus` at `a7864aae`, cited below as "LATTICE" with a path and a line. Nothing was built or run, so every fact here is from reading, and a fact that needed a run says "not checked". A line number is of the file at the commit named.

## Summary

| Mark | Items |
|---|---|
| `expect agreement` | 60 |
| `uncertain` | 16 |
| `expect a different answer` | 1 |
| total | 77 |

The 77 items cover the 77 choices the packs list, answer 58 presented as open, and two choices this review found, T4 and T18. Three of OB-3c4's choices, on what the estimate counts, on its default and on the publish's check, are answered with OB-3c6's in T6 and T7, so they are not counted twice.

**How to answer.** By id, for example "T5 as leaned, T6 the reviewer's leaning", and by group. Group N (names LATTICE leaves open), group A (already answered by answers 52, 57 and 61) and group R (routine) are each written so that "accept all of group R" is a whole answer.

**The items that most deserve attention.**

1. **T1, answer 58.** Whether a write is refused when the host's clock has gone back. LATTICE says both "monotonic, never backdated" and "audit only, never an order key".
2. **T4, found here.** Replay refuses any pack digest or profile but the value in force today, so the first pinned release would make every existing log unreadable.
3. **T2, a provenance field.** PRI-54 lists provenance scope and the metadata has none. What it should hold is the open question.
4. **T3, the time in UTC.** Answer 58 says the time is stored as the host supplied it, and the code drops the offset.
5. **T5 and T6, the import estimate.** The stated count is never compared with what is staged, the default counts about half of what a quad costs, and the estimate counts the old graph against memory that may already exclude it. Two of the three errors cancel for a replacement of similar size, and fixing one alone makes the estimate worse.
6. **T8, the collector.** The web host already runs the server collector by the Web SDK's default, while every measurement of the current default ran the workstation collector.
7. **T10, seams in shipped code.** Three tables of test seams, two of which inject faults and one of which reads a stopwatch the OB-3c4 pack says was removed.
8. **T11, how the plan's copy is found.** It works by raising exceptions through the evaluator, which `AGENTS.md` forbids as control flow.
9. **T9, sharing nodes.** A table dropped after each import batch shares nothing across batches, so it may not fix the import estimate it is meant to fix.
10. **T7, answer 59's check.** Two of five options now, the rest deferred, and the maintainer has asked twice whether a deferred risk should be a slice.

## 1. Items that need thought

### T1. Answer 58, whether a clock gone back is refused (closed 2026-12-08)

**Answered.** No refusal. Answer 58 stands, recorded as answer 62 of OB-KDR-008.

**Choice.** An entry holds the time the host gave and a hybrid logical clock stamp that always rises. Nothing is refused when the host's time is earlier than the head's. The alternative is answer 48's refusal, which answer 58 replaced.

**Leaning, as recorded.** No refusal, as answer 58 says. The reviewer notes the maintainer may prefer a refusal, so it is presented as open.

**Facts checked.** In Obrys `nextStamp` takes the head's stamp and raises its counter when the time is not later, and never refuses for time (`src/Obrys.Store/Commit.fs:73-81`). In LATTICE both readings have support. For no refusal, `pat:recordedAt` is "Transaction time. Audit only, never an order key" (`ontology/persistence/README.md:3434`), the patterns guide's S7 says an HLC "survives NTP step-backs, unlike raw timestamps" (`docs/architecture/rdf-sparql-patterns-guide.md:1321`), PRI-56 allows an audit-only `recordedAt`, and the generated writes take `recordedAt` from the store's `NOW()` with no guard on it (`tools/persistence/src/persistence/builders.py:185` and `:278`). For a refusal, the Persistence README's diagram of the three clocks labels transaction time "monotonic, never backdated" (`ontology/persistence/README.md:1462`), and ADR-A67, still Proposed, calls it "monotone per dataset" (`docs/architecture/decisions/ADR-A67-bi-temporal-model.md:17`). Answer 58 read ADR-A67 and not the README's diagram.

**Otherwise.** A refusal is a comparison in `commit` before the stamp, a new refusal value and its test, about half a day. It puts a guard on time, which PRI-56 avoids, and a host whose clock steps back cannot write until the clock passes the head's time. A third option is to ask LATTICE which of its two statements holds, and to keep answer 58 meanwhile.

**Mark.** `uncertain`. LATTICE's own text supports both, and the reviewer expects the maintainer may prefer a refusal.

### T2. OB-3c3, a provenance field in the commit metadata (closed 2026-12-08)

**Answered.** Add the field, with a required `authority` and an optional `source` digest, recorded as answer 63 of OB-KDR-008. Not yet built.

**Choice.** The metadata holds cause, principal, profile, pack digest, the time and the stamp, and no provenance scope (OB-3c3's "no provenance field in the metadata", kept for that slice).

**Leaning, the reviewer's.** Add a provenance field, since LATTICE requires every write to carry cause, principal, profile, transaction time and provenance.

**Facts checked.** PRI-54 reads "Make every write carry CommitMetadata with cause, principal, pack digest, profile, transaction time and provenance scope" (LATTICE `docs/developer/principles.md:64`), so the fact under the leaning holds. The record has no such field (`src/Obrys.Store/Commit.fs:131-138`). LATTICE's shape for a provenance scope is ADR-A65's record, still Proposed (`docs/architecture/decisions/ADR-A65-provenance-model.md:5` and `:33-45`), and it repeats fields the metadata already holds (cause, principal, pack digest, profile, times). What it adds is the authority (authoritative or derived), the source artefact's digest and what the content was derived from. The sketch proposed the authority and, from OB-3e, a file's key and digest (sketch, section 2, the provenance row). OB-3c5 could not record the static file's digest for `initialise` because no field exists (OB-3c5 pack, "What could not be shown").

**Leaning, this review's.** Agree, with the field holding only what is not already elsewhere, `provenance` with `authority` and an optional `source` digest, under `format` 2. Ask LATTICE to fix the serialisation, since ADR-A65 is Proposed and LATTICE has no code for `CommitMetadata`.

**Otherwise.** Leaving it out keeps the format at 1 until OB-3e. Adding it later changes every entry's canonical text, so the log written before needs a reader for both formats (answer 56 makes a migration that rewrites entries an operator's command that bumps the epoch). Cheap now, about half a day with tests, since no deployment holds a log.

**Mark.** `uncertain`. The maintainer will likely agree to the field and may want a different content for it.

### T3. OB-3c3, the time written in UTC, so the offset the host gave is lost (closed 2026-12-08)

**Answered.** Keep the offset, recorded as answer 64 of OB-KDR-008. Not yet built.

**Choice.** The time is written in UTC to the tick, and the offset the host supplied is not kept.

**Leaning, the reviewer's.** Flagged as a loss.

**Facts checked.** `timeText` writes `time.UtcDateTime` with a `Z` (`src/Obrys.Store/Commit.fs:126-128`), so the offset is dropped. Answer 58 says "The time is stored as the host supplied it", which the code does not do, so the flag holds and answer 58's wording and the code disagree (section 3). LATTICE's `pat:recordedAt` has range `xsd:dateTime` (`ontology/persistence/README.md:3432-3434`), which admits an offset. The restore command writes its own copy of the same function (`src/Obrys.Store.Sqlite/Restore.fs:126-127`).

**Leaning, this review's.** Keep the offset as given, written as an `xsd:dateTime` with its offset, so the code meets answer 58's text and an auditor can see the host's local time. The stamp still uses the instant, so ordering is unchanged.

**Otherwise.** Keep UTC and amend answer 58 to say the instant is stored in UTC. Either way a small change, and cheaper before any log exists.

**Mark.** `uncertain`. It turns on whether the host's offset is information the maintainer wants kept.

### T4. Found here, replay refuses any pack digest or profile but the one in force (closed 2026-12-08)

**Answered.** As leaned, recorded as answer 65 of OB-KDR-008. Not yet built.

**Choice.** Not listed by a pack. The metadata's check, which replay runs on every entry, refuses a profile other than `obst:noProfileDeclared` and a pack digest other than `obst:noPackPinned`.

**Leaning, this review's.** Before OB-3 pins a release, change the check so replay accepts every pack digest and profile in its form, or every value this build knows, and the door alone writes the value in force. Record it as debt now with OB-3 as its condition.

**Facts checked.** `check` compares each with the constant (`src/Obrys.Store/Commit.fs:214-215`), `read` calls `check` (`:263`), and replay calls `read` on every row (`src/Obrys.Store/SparqlEngine.fs:947`). So when a release is pinned and the value in force changes, every entry written before fails replay and the log does not open. Today it is latent, since outside development a log is refused while no release is pinned (`src/Obrys.Store/SparqlEngine.fs:984-987`).

**Otherwise.** Leaving it means the first pin is also a migration of every development log. The fix is a few lines and a test.

**Mark.** `expect agreement`. Correctness of replay across releases, at small cost.

### T5. OB-3c4, the stated count is required and never compared with what is staged (closed 2026-12-08)

**Answered.** As leaned, answer 66 of OB-KDR-008. Built on `leaning/import-estimate` and merged.

**Choice.** An import by stage then publish must state its quad count, which feeds the memory estimate, and nothing compares it with the quads staged or published.

**Leaning, this review's.** Refuse a batch that takes the staged count over the stated count, so the estimate cannot be passed by a low count and then exceeded.

**Facts checked.** The stated count is read only at the first batch (`src/Obrys.Store/SparqlEngine.fs:1226-1231`) and passed to the estimate (`:1243`). The publish compares the count its batches recorded with the graph (answer 59), not with the request.

**Otherwise.** As built, the estimate guards only an honest caller. The check is a comparison with a count already kept in the control graph, under a day with its test and a model command.

**Mark.** `expect agreement`. Robustness of the one guard against running out of memory.

### T6. OB-3c6 and OB-3c4, the import estimate's default and what it counts (closed 2026-12-08)

**Answered.** Raise it now, answer 67 of OB-KDR-008, with BL-08 for a persistent store. Built on `leaning/import-estimate` and merged. What `available` means stays open, with the options in that branch's pack.

**Choice.** `ImportSettings.Default` counts 1,288 bytes a quad against 60 percent of the memory available, and counts the old and the new graph together.

**Leaning, the reviewer's.** Raise the default after node sharing lands, to the re-measured figure rounded up.

**Leaning, this review's.** Raise it now to 2,500, the OB-3c6 figure rounded up, and fix what `available` means in the same change. Lower it when a sharing option is built and measured for imports.

**Facts checked.** The default is 1,288 (`src/Obrys.Store/Imports.fs:34-35`), and the store holds 2,454 bytes a quad on data like five-million-triples' and 2,766 on `log-change`'s after the datatype fix (OB-3c6 pack, "The estimate's error"), so the default counts about half. The estimate adds the old and the new graph (`src/Obrys.Store/Imports.fs:269-273`). If the host passes the memory free, the old graph is already outside it and is counted twice. For a replacement of similar size the two errors cancel, which is why fixing only the bytes a quad would refuse replacements that fit. No code yet produces `available`. `initialise` passes 0, which an adoption does not read (`src/Obrys.Store/Initialise.fs:117`, `src/Obrys.Store/SparqlEngine.fs:1242`).

**Otherwise.** The reviewer's leaning keeps an estimate that lets through a new graph needing about twice what it counted until sharing lands, and sharing through a table dropped after each batch may not change an import's figure (T9). Ours is two constants and a definition, and may refuse imports the old estimate allowed.

**Mark.** `expect a different answer` to the reviewer's leaning. With correctness and robustness first, we expect the maintainer to raise the default now.

### T7. OB-3c6 and OB-3c4, answer 59's check at the publish (closed 2026-12-08)

**Answered.** The reviewer's leaning, answer 68 of OB-KDR-008. Built on `leaning/publish-check` and merged. The deferrals are debt row TD-26.

**Choice.** The check, a count and an order-independent digest of every quad of the graph about to go live, is made with the writer mutex held and took 5.6 s at a million quads. OB-3c6 offers (a) the sum in four 64-bit words, (b) each distinct IRI accepted once, (c) the check across cores, (d) a and b, (e) the check before the mutex.

**Leaning, the reviewer's.** (b) and (a) now, defer (c), design (e) later.

**Facts checked.** The sum is a `BigInteger` modulo 2^256 (`src/Obrys.Store/Imports.fs:252-263`), so (a) is a local change whose equality with the old sum a property can show. `acceptIri` reads no state and depends on its argument alone (`src/Obrys.Store/Canonical.fs:75-90`), so (b)'s premise holds within one process. Readers wait about a millisecond and other writers wait for the whole check (OB-3c6 pack, the publish tables). The facts under the leaning hold.

**Otherwise.** (c) takes every core while readers run, and (e) moves the check out of the writers' wait at the cost of a race to reason about. Each deferral leaves writers waiting about 3.4 s at a million quads by the parts, an estimate and not a measurement.

**Mark.** `uncertain`. The maintainer has asked twice whether a deferred risk should be its own slice, and (e) is a design change.

### T8. OB-3c6, the collector's default (answer 38) (closed 2026-12-08)

**Answered.** As leaned, answer 69 of OB-KDR-008. Built on `leaning/collector` and merged.

**Choice.** The figures favour the server collector, concurrent, with dynamic adaptation. The default is not set.

**Leaning, the reviewer's.** Server, concurrent, dynamic adaptation, with an override documented.

**Facts checked.** OB-3c6's claim holds against its table. The server collector with adaptation gave the lowest worst read in three of four cells and the second lowest in the fourth (OB-3c6 pack, the collector table). One fact under the framing does not hold. `Obrys.Web` uses `Microsoft.NET.Sdk.Web` (`src/Obrys.Web/Obrys.Web.csproj:2`), and that SDK sets `ServerGarbageCollection` to true where a project leaves it unset (.NET SDK 10.0.404, `Sdks/Microsoft.NET.Sdk.Web.ProjectSystem/targets/Microsoft.NET.Sdk.Web.ProjectSystem.props:20`). So the web host already runs the server collector, and the pack's "the current default (workstation concurrent)" describes the spikes and tests, which set it off. Whether dynamic adaptation is on by default for this runtime is not checked here, since it needs a run.

**Leaning, this review's.** Agree, and state all three settings explicitly in `Obrys.Web`'s project, so an SDK change cannot move them and the tests can assert them, with the override in the operator's documentation.

**Otherwise.** Leaving it to the SDK gives the same mode today with nothing pinning it.

**Mark.** `expect agreement`.

### T9. OB-3c6, sharing nodes (TD-20)

**Choice.** One node a term is not made. OB-3c6 offers four options, from a table during replay alone to a table for the dataset's life.

**Leaning, the reviewer's.** A table held during a replay or an import batch and then dropped, with a test that pins the engine's behaviour first.

**Facts checked.** The figures under it hold. A copy of replay sharing nodes held 1,297 bytes a quad against 2,561, replayed in 24.5 s against 34.9 s and peaked at 1,937 MiB against 3,033 MiB (OB-3c6 pack, figures table). What is not measured is the import half. A table dropped after each batch shares nothing across batches or with the live graph, so the predicates and classes every batch repeats are still made anew, and nodes from `change` are made anew as now. So the leaning fixes start-up and may leave the import estimate of T6 near today's figure.

**Leaning, this review's.** Agree for replay. For imports, measure a table held across the batches of one import, dropped at its publish, before choosing, since that is what T6's estimate needs.

**Otherwise.** A table for the dataset's life (option 2) shares every write's nodes and never shrinks unless entries are dropped with their last triple, which is new state the store keeps.

**Mark.** `uncertain`. The import half is a measurement still owed.

### T10. OB-3m, the seam in shipped code, and the others like it (closed 2026-12-09)

**Answered.** The fault injectors leave the Release build and the observing seams stay, recorded as answer 70 of OB-KDR-008. The build is in progress on a branch and is not yet merged.

**Choice.** `PlanSeam` is internal, a weak table by dataset that only tests write, and every plan pays one lookup of it. The other answer is a test-only build.

**Leaning, the reviewer's.** Uncertain.

**Facts checked.** The table and its lookup are as the pack says (`src/Obrys.Store/SparqlEngine.fs:512` and `:547-550`). It is not alone. `applySeams` makes a committed entry's apply fail on request (`:831`, `:1047-1048`, `:1154-1159`) and `importSeams` drops a quad from a batch on request and reads a stopwatch inside the write lock (`:1027`, `:1066-1071`, `:1079`, `:1102`). Neither is listed among its slice's choices. The OB-3c4 pack says its stopwatch seam was "removed after" (OB-3c4 pack, Measurements), and the stopwatch is in the committed code, added in commit `2bfd29f`. `openShared` and `openExpecting` (`src/Obrys.Store.Sqlite/SqliteLog.fs:379`, `:397`) and two `InternalsVisibleTo` (`src/Obrys.Store.Sqlite/Obrys.Store.Sqlite.fsproj:13`, `:15`) are the same kind of choice. No standard or decision record says how a seam may be written, and the index found none.

**Leaning, this review's.** Keep seams in the shipped code, since a test-only build would make the tests run a binary that is not the one released, against `AGENTS.md`'s rule that what we publish is traceable. Write one standard for seams (internal, a weak table by dataset, registered only by tests, listed in the pack that adds it), and say in OB-3c4's pack that the stopwatch stayed.

**Otherwise.** A test-only build is a build property and a second configuration in the workflow, about a day, and its tests no longer test the release.

**Mark.** `uncertain`. Fault injectors in the shipped binary are a fair reason to refuse.

### T11. OB-3m, how the store finds what to copy (decision 2) (closed 2026-12-09)

**Answered.** Option (a) as built, with no debt recorded and two corrections to this review, recorded as answer 71 of OB-KDR-008.

**Choice.** The store runs the plan under the read lock until the plan asks for a scheme's members, and names three IRIs of the plan's reads.

**Leaning, the reviewer's.** Keep the coupling to the plan's reading order for now, with the split of `Obrys.Eligibility` into reads and a build recorded as debt.

**Facts checked.** The three IRIs are in the store (`src/Obrys.Store/SparqlEngine.fs:515-519`) and the plan's public surface is one entry by OB-KDR-007 decision 4 (`docs/architecture/decisions/OB-KDR-007-eligibility-evaluated-at-run-time.md:30`), so the leaning's facts hold. One more fact bears on it. The copy is found by raising `SchemeReached` through `Evaluation.plan` and its absence by raising `NotCopied` (`src/Obrys.Store/SparqlEngine.fs:491-494`, `:598`, `:706`, `:725`). `AGENTS.md` says "A refusal is a value, never an exception used for control" (`AGENTS.md:93`). The reader interface returns plain lists (`src/Obrys.Eligibility/Reader.fs:9` and `:11`), so a reader cannot stop the plan any other way.

**Leaning, this review's.** Agree, and name the exceptions in the same debt row, so keeping the coupling is a recorded exception to the rule and not a silent one. Since OB-KDR-007 decision 4 expects a LATTICE component to replace `Obrys.Eligibility`, ask LATTICE whether its plan can state the reads it needs before it walks, which would end the coupling and the exceptions together.

**Corrected 2026-12-09.** Two points above do not hold. The rule at `AGENTS.md:93` governs how code reports an error, and `SchemeReached` and `NotCopied` report none. They end a walk early through a reader whose methods return plain lists, so the rule does not apply and the exceptions need no debt row. LATTICE has no plan built against a live store. Its `ConceptPlan` and the like are a compiler's intermediate form, compiled from a whole graph in memory, so there is nothing to ask whether a plan can state its reads before it walks.

**Otherwise.** Option (b) changes `Obrys.Eligibility`'s surface, about two days. Option (c) adds a write counter `SurfaceTests` pins.

**Mark.** `uncertain`. The rule on exceptions may make the maintainer prefer (b) now.

### T12. OB-3m, what the copy holds of the relation (decision 1) (closed 2026-12-09)

**Answered.** Option (a) as built, with TD-14 saying the case of a small scheme in a dataset of many large hierarchies is to be measured before a second path is built, recorded as answer 72 of OB-KDR-008.

**Choice.** Every link of the walked relation in the whole dataset, by one pass of the engine's index, rather than a lookup for each member or both by size.

**Leaning, this review's.** Keep (a), with TD-14's existing row as the record of a dataset of many hierarchies.

**Facts checked.** The pass is over every graph (`src/Obrys.Store/SparqlEngine.fs:624-628`). The pack's decision 1a gives "about 0.13 µs a link", while its own figure, 3 ms for 99,999 links, and the code's comment (`:618`) give about 30 ns a link. The 0.13 µs is the whole hold divided by members at a million (128 ms). The choice is unaffected, but the figure in decision 1a is not the cost of a link.

**Otherwise.** (c) bounds the hold for a small scheme in a large dataset, with two paths to test, about a day.

**Mark.** `uncertain`. It defers a risk no one has measured (many hierarchies).

### T13. OB-3c5, the record of each epoch has no principal and is not written canonically (closed 2026-12-09)

**Answered.** The record is written with the RFC 8785 writer and names the operator's principal, recorded as answer 73 of OB-KDR-008. To be built, not yet built.

**Choice.** `log_epoch` holds a JSON record of each restore and of the create, with the time the host supplied.

**Leaning, this review's.** Write it with the RFC 8785 writer the metadata uses, and add the operator's principal, so a restore is attributed as a write is.

**Facts checked.** Both records are written by `sprintf` (`src/Obrys.Store.Sqlite/Restore.fs:143` and `:309-314`) and hold no principal. A restore is an operator's act (answer 9), and PRI-54's attribution covers writes, which the log's database holds.

**Otherwise.** As built, who restored a log is known only from outside it. The change is a parameter on two commands and a test.

**Mark.** `uncertain`. The maintainer may hold that a restore is not a write.

### T14. OB-3c5, the commands as functions, and a backup a running host cannot reach (closed 2026-12-09)

**Answered.** The commands stay functions and the dataset gains a backup operation, recorded as answer 74 of OB-KDR-008. To be built, not yet built.

**Choice.** The operator's commands are functions in `Obrys.Application.Operations`, with no command-line project, and a backup of a running deployment takes the `ILog` the host opened.

**Leaning, this review's.** Keep functions, and add a backup operation on the dataset, so a host that opened through `Storage.openDataset` can back up.

**Facts checked.** `Operations.backup` takes an `ILog` (`src/Obrys.Application/Operations.fs:29-31`). `Storage.openDataset` hands the log to the dataset, which owns it and exposes no member that gives it back (`src/Obrys.Application/Storage.fs:36-38`, `src/Obrys.Store/SparqlEngine.fs:984-1001`). So today a host that opens the usual way cannot back up while running, which is the runbook's one way to back up a running deployment.

**Otherwise.** A host keeps the `ILog` it opened and calls `SparqlEngine.openDataset` itself, which bypasses `Storage`. The operation is about half a day.

**Mark.** `uncertain`. It adds public surface.

### T15. OB-3c4, `openImports` and `rollBackInPlace` public with no caller

**Choice.** Both are public beyond what the brief named, for an operator's command that does not exist.

**Leaning, this review's.** Add the operator's two commands to `Obrys.Application.Operations` now, so the surface has its caller. Without a roll back, an import in place left open by a restart refuses every plan (answer 52) until the code changes.

**Facts checked.** Both are public (`src/Obrys.Store/SparqlEngine.fs:1449`, `:1483`), pinned in `SurfaceTests`, and nothing under `src/Obrys.Application/` calls them.

**Otherwise.** Make both internal until the command exists, which leaves an operator no way out after a restart.

**Mark.** `uncertain`. The maintainer may refuse public surface kept ahead of its caller.

### T16. OB-3c2, `BeginEpoch` minimal, and public on the log's interface

**Choice.** `BeginEpoch` records a new epoch with no truncation, kept for OB-3c5 to extend.

**Leaning, this review's.** Keep it, and move it to an interface of its own that only the restore command receives, since a server database implements it too.

**Facts checked.** It is a member of `ILog` (`src/Obrys.Store.Log/Log.fs:226-227`), so any holder of the log can begin an epoch, and "used only by that command" is a comment. A direct call fails safe, since the epoch record is then behind and the next restore refuses (`src/Obrys.Store.Sqlite/Restore.fs:225-226`).

**Otherwise.** As built, one interface. The split is small now and larger once OB-3f implements it.

**Mark.** `uncertain`. The maintainer may accept one interface while it fails safe.

### T17. OB-3c4, the staged digest is not LATTICE's digest of content

**Choice.** The order-independent digest is the sum modulo 2^256 of the SHA-256 of each canonical line, kept in the control graph.

**Leaning, this review's.** Keep it, and ask LATTICE whether a check of this kind falls under ADR-A143's one rule or outside it.

**Facts checked.** The sum is as stated (`src/Obrys.Store/Imports.fs:260-263`). ADR-A143, Accepted, says "A digest of RDF content anywhere in the substrate is computed over the RDFC-1.0 canonical N-Quads of the content, with SHA-256" (LATTICE `docs/architecture/decisions/ADR-A143-one-canonicalisation.md:18`), and LATTICE has no order-independent digest. A sum is fit to catch a lost or doubled quad and gives no protection against a forger, which the log does not claim either (T15 of the threat model).

**Otherwise.** A digest by ADR-A143 needs the whole graph sorted at the publish, which loses the running digest answer 59 asks for.

**Mark.** `uncertain`. Alignment with LATTICE is critical and LATTICE is silent on this case.

### T18. Found here, configuration does not reach the caps or the wait

**Choice.** Not listed by a pack. The application opens every log with `Caps.Default` and a wait of 5 s, and no setting changes them.

**Leaning, this review's.** Add optional settings for the two caps and the wait to `StorageSettings`, with today's values as defaults, so answer 56's "with a ceiling configuration cannot raise" has a configuration to hold.

**Facts checked.** `Storage.openLog` and `Operations` build the options from constants (`src/Obrys.Application/Storage.fs:24-30`, `src/Obrys.Application/Operations.fs:20`). The caps' documentation says "A configuration names the cap" (`src/Obrys.Store.Log/Log.fs:93`).

**Otherwise.** Amend answer 56 to say the caps are constants until a deployment needs another value.

**Mark.** `uncertain`. Either way is cheap, and it is a question of wording or code.

### T19. OB-3c5, a hand-written record as the way back from a lost record

**Choice.** A lost or refused epoch record is written by hand from `SELECT max(epoch) FROM log_epoch` over the log and every backup.

**Leaning, this review's.** Keep for now, and record a command that writes the record from the log and a list of backups as a follow-up, since a wrong hand-written record is what can hand out an epoch twice.

**Facts checked.** The runbook's procedure is as stated (`docs/developer/backup-and-restore.md:62-70`). LATTICE rates a restore-controlled epoch "as strong as the runbook" (LATTICE `ontology/persistence/README.md:1853`).

**Otherwise.** The command now is about a day.

**Mark.** `uncertain`. A deferral of a correctness risk.

### T20. OB-3c1, the spike compiles the store's source files

**Choice.** `spikes/patch-codec` compiles the store's files into itself rather than reading internals through a friend assembly.

**Leaning, this review's.** Accept the method for a spike, and say in its README that it builds at commit `830608d` only.

**Facts checked.** Its project lists seven of the store's files (`spikes/patch-codec/PatchCodec.fsproj:11-19`) and not `Terms.fs`, `Commit.fs` or `Imports.fs`, which `SparqlEngine.fs` now opens (`src/Obrys.Store/SparqlEngine.fs:16-19`). By reading, the spike no longer builds on this commit. Not checked by a build.

**Otherwise.** A friend assembly keeps the spike building as the store changes, at the cost of an `InternalsVisibleTo` to a spike.

**Mark.** `uncertain`. The maintainer may want every spike to rebuild.

### T21. Added after the threat model's revision, a restore overwrites the log before the backup is replayed (TD-21 to TD-25)

- **Choice.** The restore checks the staged copy by SQLite's page check and the log's identity, then replaces the log. It does not replay the copy first, so a backup damaged inside an entry or with a gap in its sequence replaces a good log and fails at the next open. The same revision found four lesser gaps, which are no identity binding a backup, a log and a record to one deployment (TD-22), incomplete path checks (TD-23), no permission model for the files (TD-24) and no digest of the first entries' content (TD-25).
- **Leaning (the reviewer's).** Replay the staged copy with every check before it replaces the log, as a slice before any deployment restores. TD-22 by an identity written at `create`. TD-23 fixed with it. TD-24 decided with deployment. TD-25 follows T2.
- **Fact.** Read by the threat model's reviser at `src/Obrys.Store.Sqlite/Restore.fs:262-266` and `:319`, and at `src/Obrys.Store/SparqlEngine.fs:943` and `:952` for the failure at open. Not run, so no test shows the loss.
- **If otherwise.** The runbook must tell an operator to copy the log before every restore, and a restore stays able to destroy the log it replaces.
- **Mark.** `expect agreement`, since it is a correctness gap.

## 2. Earlier answers a pack found wrong or incomplete, with proposed wording

Each is proposed as a dated addendum under the answer, written by the maintainer. None was written by this review.

| Answer | What was found | Proposed wording |
|---|---|---|
| 53 | A copy of the file is safe only after a clean stop. After a crash the last commits may be in the write-ahead file beside the log, which a copy of the log alone lacks (runbook, `docs/developer/backup-and-restore.md:13`, OB-3c5) | "A copy of the file is safe only while the deployment is stopped and only after a clean stop. After a crash the log is opened and closed once, or the backup command's copy is taken, before a copy is relied on, and the restore refuses a backup with a write-ahead file beside it." |
| 54 | It does not say the epoch record must never be restored from a backup, which LATTICE's restore-controlled epoch needs, since its safety is "as strong as the runbook" (LATTICE `ontology/persistence/README.md:1853`). The record also may return to its older value after a power failure, since the folder is not flushed (`src/Obrys.Store.Sqlite/EpochFile.fs:12`) | "The epoch record is never restored from a backup or an older copy, and is kept apart from the log and from every backup. A record behind the log or the backup is refused, and the operator writes one by the runbook." |
| 32 | The copy cannot be bounded to the scheme before the walk, since the plan names its scheme only after resolving its contract, and it reads the condition after the scheme. Its memory is 16 bytes a member, and it is the hold that grows, with the walked relation's links in the whole dataset (OB-3m pack, "Found in the sketch") | "The facts a plan reads are copied under one hold, found by running the plan until it asks for its scheme. The copy keeps the scheme's membership, every link of the walked relation in the dataset and every fact of the condition. Its memory is in proportion to the scheme and its hold to the relation's links in the dataset (TD-14)." |
| 56 | The caps are said to be configured with a ceiling configuration cannot raise, and no configuration reaches them (T18) | the wording of T18's answer |
| 58 | It says the time "is stored as the host supplied it". The code stores the instant in UTC and drops the offset (T3) | if T3 keeps UTC, "The time is stored as the instant the host supplied, in UTC to the tick, and is never compared." |

The threat model's revision for the epoch record and for a backup taken as input, which OB-3c5 left to the maintainer, is being drafted beside this review and is not repeated here.

## 3. Where a fact under a leaning did not hold

- **Answer 58 and the code.** Answer 58 says the time is stored as supplied, and `src/Obrys.Store/Commit.fs:126-128` stores it in UTC (T3).
- **Answer 58 and LATTICE.** It cites ADR-A67 for monotone transaction time. The Persistence README also says "monotonic, never backdated" (LATTICE `ontology/persistence/README.md:1462`), which the answer did not weigh (T1).
- **OB-3c6, the current default.** "The current default (workstation concurrent)" holds for the spikes and tests and not for the web host, which runs the server collector by the Web SDK's default (T8).
- **OB-3c4, the stopwatch seam.** Said to be removed, it is in the committed code (T10).
- **OB-3m, decision 1a.** The cost per link is about 30 ns, not 0.13 µs (T12).
- **OB-3m, the reviewer's leaning.** Its facts hold, and the exceptions it relies on are against `AGENTS.md:93` (T11). Corrected 2026-12-09, the rule governs how code reports an error and these exceptions report none, so it does not apply (T11).
- **OB-3c5, the sketch's principal for `initialise`.** The sketch has the principal "the application's own" (sketch, section 5), and the code takes the caller's (N6).
- **Answer 56, the configured caps.** No configuration reaches them (T18).
- **The patterns guide on `pat:hlc`.** It says the borrow keeps "pat:hlc's sh:pattern" (LATTICE `docs/architecture/rdf-sparql-patterns-guide.md:1296`), and no shape on the branch read declares a pattern for `pat:hlc`. So the node's rule Obrys coined (N2) has nothing in LATTICE to agree with.

## 4. Group N, names and forms LATTICE leaves open

Accept each as built now, and ask LATTICE to specify it, so Obrys can rename to LATTICE's term when one exists. Every item is `expect agreement`.

| Id | Choice | Leaning | Fact checked | Otherwise | Mark |
|---|---|---|---|---|---|
| N1 | OB-3c1, a quad's line is LATTICE's triple line with `<g>` before the full stop | keep, ask LATTICE for a patch-log line over named graphs | LATTICE fixes triple lines alone, `<s> <p> o .` (LATTICE `contracts/persistence/README.md:16`), and N-Quads puts the graph there (`src/Obrys.Store/Canonical.fs:4`) | another place for the graph, which every stored digest would change, cheap before a deployment | `expect agreement`, it is the N-Quads form |
| N2 | OB-3c3, the namespace `obrys/store#`, prefix `obst`, `obst:noProfileDeclared`, `obst:noPackPinned`, `obst:change` and the node `obst-single` | keep, ask LATTICE for terms meaning "no profile declared" and "no pack pinned", and for the rule of an HLC node | answer 56 places the namespace and leaves the names to the maintainer. The node's rule is 1 to 64 of `a-z0-9-` (`src/Obrys.Store/Commit.fs:45-47`). LATTICE gives the stamp's form and no node rule (`ontology/persistence/README.md:3428-3430`) | other names, a rename of constants while no log exists | `expect agreement`, answer 56 already chose the namespace |
| N3 | OB-3c3, the metadata's keys `cause`, `format`, `hlc`, `packDigest`, `principal`, `profile`, `recordedAt`, with `format` 1 | keep, ask LATTICE for a serialisation of `CommitMetadata` | keys at `src/Obrys.Store/Commit.fs:173-196`. `hlc` and `recordedAt` are LATTICE's `pat:` names (`ontology/persistence/README.md:3428-3434`) | LATTICE's names when it has them, under a new format | `expect agreement` |
| N4 | OB-3c4, the control terms `obst:control`, `obst:staged/`, `obst:stagedFor`, `obst:stagedCount`, `obst:stagedDigest`, `obst:liveAs`, `obst:retiredFrom`, `obst:inPlaceSince` and eight cause kinds | keep, offer staging and publish to LATTICE as a pattern | coined in `src/Obrys.Domain/Obrys.Domain.fsproj:65-115`. LATTICE's Persistence README names no staging or publish of a graph (searched on the branch) | other names | `expect agreement` |
| N5 | OB-3c4, a staged graph named by the prefix, the first batch's sequence, a hyphen and 16 hex digits of the logical name's SHA-256 | keep | `src/Obrys.Store/Imports.fs:245-247`. The sequence makes it unique, and the digits only help a reader | the whole digest or none | `expect agreement` |
| N6 | OB-3c5, the cause kind `obst:initialise` with the release as its identifier and the principal from the caller | keep until sign-in's record (answer 20) coins the application's principal | `src/Obrys.Store/Initialise.fs:69-77`. The sketch had the application's own principal (sketch, section 5) | coin the application's principal now | `expect agreement`, sign-in is not designed |

## 5. Group A, already answered

Each was answered after its pack listed it. Accepting the group confirms nothing more is needed. Every item is `expect agreement`.

| Id | Choice | Answered by | Fact checked | Mark |
|---|---|---|---|---|
| A1 | OB-3c1, the stored text frames the two parts alone | answer 57 | `src/Obrys.Store/Patch.fs:4` | `expect agreement` |
| A2 | OB-3c2, gzip as an internal module of `Obrys.Store` | answer 61 | `src/Obrys.Store/LogCompression.fs` | `expect agreement` |
| A3 | OB-3c2, caps of 4 MiB and 16 KiB, ceilings 16 MiB and 64 KiB | answer 61, with T18 on configuration | `src/Obrys.Store.Log/Log.fs:106-122` | `expect agreement` |
| A4 | OB-3c2, `busy_timeout` 1,000 ms and the configured wait as the command timeout | answer 61 | `src/Obrys.Store.Sqlite/Settings.fs:15-22`, `src/Obrys.Store.Sqlite/SqliteLog.fs:70` | `expect agreement` |
| A5 | OB-3c2, log text refuses NUL | answer 61 | `src/Obrys.Store.Log/Log.fs:143-144` | `expect agreement` |
| A6 | OB-3c2, `log_entry.epoch` references `log_epoch`, and create records epoch 1 | answer 61 | `src/Obrys.Store.Sqlite/Schema.fs:19-21` | `expect agreement` |
| A7 | OB-3c2, application identifier `OBLG` and name `obrys-log` | answer 61 | `src/Obrys.Store.Sqlite/Schema.fs:11-24` | `expect agreement` |
| A8 | OB-3c4, every plan refused while any import in place is open | answer 52 | `src/Obrys.Store/SparqlEngine.fs:521-523` | `expect agreement` |

## 6. Group R, routine

Each leaning is the smallest reading that holds, and each fact was checked. Accepting the group accepts every leaning in it. Every item is `expect agreement`, and R10 and R33 follow T10's answer.

| Id | Choice | Leaning | Fact checked | Otherwise, and cost | Mark |
|---|---|---|---|---|---|
| R1 | OB-3m, a lookup outside the copy is built again under the lock, not a `StoreFault` | keep | `src/Obrys.Store/SparqlEngine.fs:740-742`. The generated property asserts no plan was rebuilt (OB-3m pack, Tests) | a fault in use for a drift the tests already report, small | `expect agreement`, the result is always right |
| R2 | OB-3m, the renamed concurrency test | keep | its old name stated the rule the slice changed (OB-3m pack) | the old name | `expect agreement` |
| R3 | OB-3c1, a length with a leading zero refused | keep | `src/Obrys.Store/Patch.fs:209-219`. LATTICE's `enc` never writes one (LATTICE `contracts/persistence/verify-vectors.py:95-100`) | accept any digits, so two texts read as one patch | `expect agreement` |
| R4 | OB-3c1, delete (U+007F) forbidden in an IRI | keep, and report the verifier's gap to LATTICE | `src/Obrys.Store/Canonical.fs:64-66`. LATTICE's text forbids "a control character" (`contracts/persistence/README.md:20`) and its verifier only U+0000 to U+0020 (`verify-vectors.py:37`). The engine refuses it either way | follow the verifier | `expect agreement` |
| R5 | OB-3c1, a language tag checked against `LANGTAG` and made lower case on acceptance | keep | `src/Obrys.Store/Canonical.fs:96-113`. LATTICE lowers the tag (`verify-vectors.py:65`, `contracts/persistence/README.md:19`) | refuse a capital at the door | `expect agreement` |
| R6 | OB-3c1, a tag with a datatype other than `rdf:langString` refused, where LATTICE's verifier keeps the datatype and drops the tag | keep, and report it to LATTICE | `src/Obrys.Store/Canonical.fs:114-115`, LATTICE `verify-vectors.py:62-65`. RDF 1.1 gives a literal a tag only with `rdf:langString` | follow the verifier | `expect agreement` |
| R7 | OB-3c1, a duplicate in a caller's part refused, where LATTICE drops it | keep | `src/Obrys.Store/Patch.fs:91-96`, LATTICE `verify-vectors.py:76`. The stored text is the same either way | drop it | `expect agreement` |
| R8 | OB-3c1, a NUL in a literal written as itself | keep | the patch is stored as gzip bytes, and LATTICE escapes four characters alone (`contracts/persistence/README.md:18`) | refuse it as log text does | `expect agreement` |
| R9 | OB-3c1, `seal` and `unseal` in `Patch` | keep | `src/Obrys.Store/Patch.fs:293-300` | move them | `expect agreement` |
| R10 | OB-3c2, internal `openShared` and `openExpecting` for the tests | as T10 | `src/Obrys.Store.Sqlite/SqliteLog.fs:379`, `:397` | a test-only build | `expect agreement` |
| R11 | OB-3c2, the compressed cap derived, text + text/8 + 1 KiB | keep | `src/Obrys.Store.Log/Log.fs:104`. It is above what gzip adds to stored blocks | a cap of its own | `expect agreement` |
| R12 | OB-3c2, `Obrys.Application.Tests` references `Obrys.Store.Sqlite` | keep | `tests/Obrys.Application.Tests/Obrys.Application.Tests.fsproj:29` | a test project of its own | `expect agreement` |
| R13 | OB-3c2, no addendum to OB-KDR-002 for the two projects | write the addendum, as OB-KDR-008 says the projects are accepted | OB-KDR-008's consequences list new projects "for the maintainer to accept as an addendum to OB-KDR-002" (`docs/architecture/decisions/OB-KDR-008-storage-log-of-changes.md:66`) | rest on answer 42 | `expect agreement` |
| R14 | OB-3c3, an opaque value of 1 to 256 printable ASCII characters | keep until sign-in's record. The pack omits that a space is refused too | `src/Obrys.Store/Commit.fs:23-30` | sign-in's rule when known | `expect agreement` |
| R15 | OB-3c3, a query's IRIs and a plan's condition checked only on a dataset with a log | keep | `src/Obrys.Store/SparqlEngine.fs:536-539`. A dataset with no log is for tests and the oracle (answer 56) | check every dataset | `expect agreement` |
| R16 | OB-3c3, `StoreRefused` both for a disposed dataset and a refused condition | two cases, so a refusal says which | `src/Obrys.Store/SparqlEngine.fs:538` and `:645` | keep one, a few lines either way | `expect agreement` |
| R17 | OB-3c3, disposal waits for an operation already running | keep | `src/Obrys.Store/SparqlEngine.fs:150-170` | refuse it | `expect agreement` |
| R18 | OB-3c3, `openDataset` owns the log and disposes it on a refusal | keep | `src/Obrys.Store/SparqlEngine.fs:1000-1001` | the caller keeps it, see T14 | `expect agreement` |
| R19 | OB-3c3, replay checks that stamps rise, not that each equals the clock's | keep, since recomputing ties every old entry to today's clock function | `src/Obrys.Store/SparqlEngine.fs:948-949` | recompute each | `expect agreement` |
| R20 | OB-3c3, no create command in `Obrys.Application`, web layer not wired | overtaken in part, since OB-3c5 added `createLog`. Wiring waits for its slice | `src/Obrys.Application/Operations.fs:24-27` | wire it now | `expect agreement` |
| R21 | OB-3c3, `Obrys.Store.Tests` has an entry point of its own for the second process | keep | `tests/Obrys.Store.Tests/Program.fs:22` | a helper project | `expect agreement` |
| R22 | OB-3c4, the count and digest kept as control triples | keep, they survive a reopen and replay needs no rule | `src/Obrys.Store/Imports.fs:151-153` | recompute at open | `expect agreement` |
| R23 | OB-3c4, settings with each import's first batch, memory as a value the caller gives | keep, an input as time is | `src/Obrys.Store/Imports.fs:90-91` | settings at open, memory read from the host | `expect agreement` |
| R24 | OB-3c4, one import open on a graph at a time | keep | `src/Obrys.Store/Imports.fs:230`, `src/Obrys.Store/SparqlEngine.fs:1235` | several staged imports | `expect agreement` |
| R25 | OB-3c4, an adoption refused where readers see quads of its graph | keep | `src/Obrys.Store/SparqlEngine.fs:1242` | adopt over and retire | `expect agreement` |
| R26 | OB-3c4, a further batch accepted by `stage` or `adopt`, its place fixed by its graph | refuse the other operation, so an operation's name says what it does | the pack's own description, the result is right either way | keep, nothing to do | `expect agreement` |
| R27 | OB-3c4, after a reopen an adoption continues in the store | keep, replay puts its graph there | the pack's reopen example | rebuild graphs apart at open | `expect agreement` |
| R28 | OB-3c4, retire removes up to a limit in the engine's order | keep, the entry records the quads it removed, so replay is deterministic | `src/Obrys.Store/SparqlEngine.fs:1338-1375` | an order of our own | `expect agreement` |
| R29 | OB-3c4, readers skip every graph of the store's namespace | keep | `src/Obrys.Store/SparqlEngine.fs:202`. Fault f8 showed the retired marker is a second guard | only graphs the control graph names | `expect agreement` |
| R30 | OB-3c4, `ImportBatch` a union of `Begin` and `Next` | keep | `src/Obrys.Store/Imports.fs:90-91` | two operations a unit | `expect agreement` |
| R31 | OB-3c5, the epoch record a three-line file renamed into place | keep | `src/Obrys.Store.Sqlite/EpochFile.fs:1-20`, `:100-114`. It is LATTICE's restore-controlled epoch (LATTICE `ontology/persistence/README.md:1853`) | a record of every epoch, or a database of its own | `expect agreement` |
| R32 | OB-3c5, a record allocated and ahead accepted, its epoch reported skipped | keep | `src/Obrys.Store.Sqlite/Restore.fs:222-238` | refuse, so an operator looks after every stopped restore | `expect agreement` |
| R33 | OB-3c5, `InternalsVisibleTo` from `Obrys.Store.Sqlite` to `Obrys.Store.Tests` | as T10 | `src/Obrys.Store.Sqlite/Obrys.Store.Sqlite.fsproj:15` | another kind of seam | `expect agreement` |
| R34 | OB-3c5, a missing log made by the restore from the backup | keep, it is the recovery when the log is lost | `src/Obrys.Store.Sqlite/Restore.fs:210-218` | require `createLog` first | `expect agreement` |
| R35 | OB-3c5, a staging copy beside the log, two copies' disk | keep, the log holds what it held or the backup in its new epoch | `src/Obrys.Store.Sqlite/Restore.fs:274`, `:318-319` | one copy and a window in the old epoch | `expect agreement` |
| R36 | OB-3c5, a backup from a stopped file copy accepted unless a write-ahead file is beside it, checked by `quick_check` | keep, with answer 53's correction (section 2) | runbook, `docs/developer/backup-and-restore.md:13` | the backup command's copies alone | `expect agreement` |
| R37 | OB-3c5, a backup in rollback journal mode, a new destination only, under the log's lock | keep | `src/Obrys.Store.Sqlite/Restore.fs:61`, `:176-178` | write-ahead mode beside a write-ahead file | `expect agreement` |
| R38 | OB-3c5, `OperatorSettings` apart from `StorageSettings` | keep | `src/Obrys.Application/Operations.fs:11-15` | one record | `expect agreement` |
| R39 | OB-3c5, the runbook in `docs/developer/` | keep, since `AGENTS.md` gives no place for an operator's guide and a new kind of folder needs a decision (`AGENTS.md:37`) | `AGENTS.md:34` | a decision for one | `expect agreement` |
| R40 | OB-3c5, `initialise` with the writer mutex held through the internal `holdingWriter` | keep, now on adoption since OB-3c6 | `src/Obrys.Store/Initialise.fs:94`, `src/Obrys.Store/SparqlEngine.fs:1538` | the loop inside `SparqlEngine` | `expect agreement` |
| R41 | OB-3c6, one URI for each of 39 XML Schema datatypes from a fixed table | keep, the reviewer's leaning | `src/Obrys.Store/SparqlEngine.fs:395-410`, 39 names, a URI compares by value | `rdf:langString` too, or T9 in its place | `expect agreement` |
| R42 | OB-3c6, content in the store's namespace refused up front as `InputRefused` | keep, the reviewer's leaning | `src/Obrys.Store/Initialise.fs:81-82` | the old `WriteFailed` | `expect agreement` |
| R43 | OB-3c6, `initialise`'s batches reserve room for the longest control quads | keep, since the batches are cut before the writer mutex is taken, when the sequence that names the staged graph is not known | `src/Obrys.Store/Initialise.fs:31-36` and `:84-94`. The bound uses the largest sequence and count, a few hundred bytes a batch against a 4 MiB cap | measure each batch exactly, which moves the cut under the mutex | `expect agreement` |

## 7. What was not checked, and the index

- **Anything that needs a run.** No build, test or spike was run, since nothing heavy was to run beside another session's measurements. Whether dynamic adaptation is on by default (T8), whether `spikes/patch-codec` builds (T20), and every figure quoted from a pack are as the packs report them.
- **The pack's measurements.** Taken as reported. Where a pack's figures disagree with each other or with the code, it is said (T12).
- **LATTICE beyond the files named.** On the branch read, ADR-A131 and ADR-A68 were not read, since no item turned on the ledger or on erasure.
- **The index.** `vyd find` answered weakly for a provenance field on each entry, for refusing a write whose time is behind the head, for an order-independent digest and for test seams. OB-KDR-008's answers 42 to 61 are indexed under one claim, so no answer was found by its own rule. A standard for seams (T10) and a store finding for SQLite would carry the last two.

## 8. Built ahead of ratification, on branches not merged

Each branch is pushed and stands apart from `main`, so a refusal costs a deleted branch. Each holds a Validation Pack under `docs/developer/validation/` with its commands, results, seeded faults and its own choices. None was run on Windows.

| Branch | Items it answers | What it does | Choices it adds |
|---|---|---|---|
| `leaning/publish-check` | T7 | the publish's check sums in four 64-bit words and accepts each distinct IRI once, with the same digest. A publish of a million triples takes 3.8 s against 5.5 s | the cache's limit of 2^20 IRIs, and a digest text over 64 digits raising where it was reduced |
| `leaning/restore-replay-first` | T21, TD-21, TD-23 | a restore replays the staged backup with every check opening applies before the record is read or the log touched, and the path checks are completed | the check passed as a function or the restore in two public halves, a replay in memory or a lighter one, and a backup cut at an entry boundary, which cannot be detected from the file |
| `leaning/node-sharing` | T9, TD-20 | one engine node for each distinct term, in a table held for a replay, an import or an entry, with the engine's behaviour pinned by tests. Replay holds 1,297 bytes a quad against 2,454 on shared data, and 2,310 against 2,766 where every quad brings new terms | the table held for an import or for a batch, which measured better on one shape of data each |
| `leaning/import-estimate` | T5, T6 | the default raised to 3,072 bytes a quad, and an import refused when what is staged passes its stated count | the margin, refusal or a new estimate, a new control term `obst:statedCount`, and what "available" means, which nothing computes today |
| `leaning/collector` | T8 | the web host states server, concurrent and dynamic adaptation, logs the mode at start-up, and has an operator page. Worst read 28.8 ms against 157 ms at a million quads on four cores | the page's place, and whether the host refuses to start in another mode |

Merging more than one needs care. `leaning/node-sharing` and `leaning/collector` both edit the `log-costs` spike, and `leaning/node-sharing` and `leaning/import-estimate` meet in one test's call.
