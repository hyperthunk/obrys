<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Foundations - Status

**Unit ID:** `foundations`
**Status:** building 2026-12-03
**Last updated:** 2026-12-06
**Plan:** [foundations.md](../plans/foundations.md)

## Current position

The repository's first layout is written: the working agreement, the licences, the Вивід binding, two accepted decision records, the registers and the plan. No code exists.

**Next action:** OB-3, once LATTICE has shown its compilers run outside a checkout and a tag is chosen for `lattice.pin`.

## Slices

| Slice | Deliverable | State | Blocked on |
|---|---|---|---|
| OB-1 | the working agreement, licences, Вивід binding, decision records, registers and plan | building 2026-12-03 |  |
| OB-2 | the solution, its projects, the SDK pin, package locks, the web layer and continuous integration | built 2026-12-04 |  |
| OB-2a | the skeleton's tests on Expecto and FsCheck 3, a model-based test of the store, and no null across the language boundary | built 2026-12-04 |  |
| OB-2b | git hooks for the quick checks, installed by one command and in a cloud session | planned |  |
| OB-2c | skills composed by Вивід from the domains and carried from LATTICE, by the maintainer from a runbook | planned |  |
| OB-3 | LATTICE at a pinned release, fetched whole, loaded through its catalog, its compilers installed from the fetch | planned | OB-2, OB-KDR-004 |
| OB-3a | the store on dotNetRDF, with a function of our own in place of one faulty built-in, and a check that refuses what is left | built 2026-12-05 |  |
| OB-3b | whether the in-memory graph is safe with a writer beside readers | built 2026-12-06 | OB-3a |
| OB-3c | the log of changes over the database in a single file, its schema, an append that mirrors LATTICE's patch log, and the in-memory graph rebuilt by replay | building 2026-12-07 | OB-3b, the single-file database's package decided, the schema spike |
| OB-3c2 | the log's interface and its SQLite project, the schema, the settings read back, the race guard, the cursor, the caps before the driver and the native version pin | building 2026-12-07 | |
| OB-3m | a plan built outside the lock, from a copy of the scheme's facts taken under a short read | building 2026-12-07 | |
| OB-3d | a snapshot at an entry of the log, and start-up from it with a replay of the entries after it | planned | OB-3c |
| OB-3e | the files interface over a folder, a file written first and then the entry that names it, and a sweep of orphan files | planned | OB-3c |
| OB-3f | the log over PostgreSQL, in a project of its own | planned | OB-3c, the PostgreSQL package decided |
| OB-3g | the files interface over blob storage, in a project of its own | planned | OB-3e, the blob store's package decided |
| OB-3h | configuration that names where each secret is, with none committed | planned | OB-3c, the key service's package decided |
| OB-3i | the vocabularies we ship copied into the web application's static content at build, and loaded as the first entries of a deployment's log | planned | OB-3c, OB-4b |
| OB-3j | the review of a release's changed vocabulary a deployment already holds, applied as a log entry on a person's word | planned | OB-3i, OB-4b |
| OB-3k | the log over SQL Server, for Azure SQL, in a project of its own | planned | OB-3c, the SQL Server package decided |
| OB-3l | sized generators, shrinkers and a check of their distribution for the store's tests (TD-13) | built 2026-12-06 | OB-3b |
| OB-4a | the plan and the evaluator in `Obrys.Eligibility`, with their model and laws | built 2026-12-05 |  |
| OB-4b | the two modules, the vocabulary, the twenty assets and the oracle | planned | OB-3, OB-4a |
| OB-4c | evidence bindings | planned | OB-4b |
| OB-4d | profiles of several conditions | planned | OB-4c |
| OB-5 | the assets and the standard on pages rendered on the server | planned | OB-4b |

## History

- 2026-12-03: the repository's first layout written at the maintainer's request, with OB-KDR-001 and OB-KDR-002 accepted by the maintainer the same day.
- 2026-12-05: TD-01 and TD-02 closed, recorded in the [hardening Validation Pack](../validation/hardening-2026-12-05.md). The workflow passed on Linux and on Windows at `ed06c2c` with both actions pinned by commit. OB-KDR-006 proposed after a spike of the `ENCODE_FOR_URI` rewrite, a first threat model proposed, and the OB-4 sketch written.
- 2026-12-05: OB-2c planned, with a runbook for the maintainer. An addendum to OB-KDR-001 proposed, on the ontology's licence.
- 2026-12-05: a `spikes/` root accepted by the maintainer as an addendum to OB-KDR-002, and the first spike kept there, the algebra rewrite of `ENCODE_FOR_URI` with its 262 cases.
- 2026-12-05: a third spike, an extension function in place of `ENCODE_FOR_URI`, passed in every position, and OB-KDR-006's decisions 5 and 6 were revised to it, still Proposed. BL-06 raised.
- 2026-12-05: OB-KDR-006 and the addendum to OB-KDR-001 accepted by the maintainer.
- 2026-12-05: OB-3a planned at the maintainer's word and marked building.
- 2026-12-05: OB-3a built. `dotNetRdf.Core` 3.5.2 is in `Obrys.Store` alone with AngleSharp pinned to 1.11.0, and the store holds the function of our own, the replacement, the check and one entry point. The 262 cases of the spike run as tests. The [Validation Pack](../validation/OB-3a.md) has the results and says that the workflow's result on Windows is not yet recorded. TD-03 and TD-04 raised.
- 2026-12-05: OB-KDR-007 accepted. OB-4 is cut into OB-4a to OB-4d around a plan and an evaluator in a project of their own, and OB-3b is planned at the maintainer's word, to test a writer beside readers on the in-memory graph.
- 2026-12-05: OB-4a marked building at the maintainer's word.
- 2026-12-05: OB-4a built. `Obrys.Eligibility` holds the decision, the reader, the plan and the evaluator for concept conditions, with FSharp.Core alone, and `Obrys.Store` implements the reader over a snapshot of its dataset. The evaluator agrees with a model on generated cases, and the laws hold, two of the sketch's in a narrowed form. The [Validation Pack](../validation/OB-4a.md) has the results, LATTICE's disagreements and the questions, and says that the workflow's result on Windows is not yet recorded. TD-05 to TD-08 raised.
- 2026-12-06: the maintainer's five answers on OB-4a applied. The plan ignores a link of the walked relation with an end outside the scheme's members and lists it as a warning, read by `Evaluation.ignoredLinks`, as LATTICE's plan module and reference evaluator do, recorded as an addendum to OB-KDR-007, and the refusal `LinkLeavesScheme` is removed. The OB-4 sketch's table of assets and its laws now say what the evaluator decides, and T5 of the threat model names the evaluator. 832 tests pass, 76 of them in `Obrys.Eligibility.Tests`, recorded in the [Validation Pack](../validation/OB-4a.md). TD-09 and TD-10 raised.
- 2026-12-06: OB-KDR-008 proposed from the storage sketch, whose questions the maintainer answered on 2026-12-05 and 2026-12-06. The log of changes in a relational database is the authority and the in-memory graph is rebuilt from it. Slices OB-3c to OB-3i proposed in the plan and not yet on this board.
- 2026-12-06: OB-3b marked building.
- 2026-12-06: OB-3b built. The engine's in-memory graph and dataset are unsafe with a writer beside readers by every pairing but SPARQL on both sides, and two graph-API writers corrupt the indexes, per the [writer beside readers spike](../../../spikes/writer-beside-readers/README.md). The rule that a write excludes readers is proposed as an addendum to OB-KDR-006 and built as an interim lock in `Dataset`, pending the maintainer's acceptance. 836 tests pass, 4 of them new in `ConcurrencyTests`, recorded in the [Validation Pack](../validation/OB-3b.md). TD-05 updated and TD-11 raised.
- 2026-12-06: OB-4a amended. The plan refuses a cycle among the members only for a hierarchical condition. An exact or set condition is evaluated on a cyclic scheme and carries the cycle as a warning, through `Evaluation.warnings`, which replaces `ignoredLinks` (OB-KDR-007, second addendum).
- 2026-12-06: the maintainer accepts OB-KDR-006's addendum, a write excludes readers, for the time being, and asks for a benchmark of what it costs one node (BL-07). TD-05 is taken up as a short slice, and the eligibility generators are reworked to size their schemes.
- 2026-12-06: the maintainer answered the open questions of OB-KDR-008, recorded in it with the record still Proposed, and OB-3c to OB-3i adjusted in the plan, with OB-3j proposed for the review of a release's changed vocabulary. None is on this board.
- 2026-12-06: TD-05 closed. The store's eligibility reader reads the engine's own indexes under the dataset's read lock through `withReader`, in place of a copy of every quad for each plan. A plan for the fixtures' hierarchical condition costs 0.34 ms and 0.08 MiB at 50,000 and at a million triples, where the copy cost 116 ms and 4.9 s, recorded in the addendum to the [OB-3b Validation Pack](../validation/OB-3b.md). TD-11 updated.
- 2026-12-06: the Eligibility generators grew to a sized domain of up to 1,000 members in two tiers, with a model free of the evaluator, generated preconditions, two new laws, a staged shrinker and a test of the distribution they give. Four further seeded faults were caught and shrunk, one of which the earlier generators let pass. No defect was found in the evaluator. TD-06 measured, TD-12 and TD-13 raised.
- 2026-12-06: the maintainer accepts OB-KDR-008 and confirms OB-3j is wanted. The record's three unresolved points are answered (a restore returns the log and the files to one point or refuses, an entry's profile holds one fixed value until a profile is declared, and the log holds an opaque principal identifier with what ties it to a person held outside it), PDD-02 leaves the register, since its answer, a log of changes in a relational database with the in-memory graph rebuilt from it, is neither of the row's two options, and OB-3c to OB-3j are on this board as planned, none building.
- 2026-12-06: the maintainer answered what OB-KDR-008 left open, recorded there as answers 18 to 26. Three databases are supported, a database in a single file, PostgreSQL and SQL Server, each in a project of its own with its package still to be accepted. The schema waits for the spike `spikes/log-schema/`. Sign-in has a record of its own to come, on generic OpenID Connect. Encryption at rest is the platform's, noted in the threat model. A runbook and a restore command cover backup, the orphan sweep takes the time as an input, a snapshot's digest sits beside its position, and plans are cached above the store. BL-07 now holds the agreed design of the benchmark. OB-3f is PostgreSQL, OB-3k is SQL Server and OB-3l is the store's sized generators (TD-13), all planned and none building.
- 2026-12-06: a weekly workflow, `scheduled-properties.yml`, runs the larger property run of OB-KDR-005 on Linux at a scale the dispatcher may set from 1 to 100, 10 by default, and writes the scale and the test step's duration to the job summary. Authored, not yet run. Locally the Eligibility tests passed at scale 1 in 41 s and at scale 10 in 155 s.
- 2026-12-06: the store's surface is named operations over an opaque `Dataset`, and `eligibilityPlan` is the public way to get a plan. A reflection test holds that no engine object, lock or reader leaves `SparqlEngine`. The cycle check is one linear pass, 12 ms at the scheme that took 2.9 s. The shrinker contracts chains and asks a stable sample of questions, and the contraction is not yet shown to help. The order of refusals is not part of the contract. TD-06 and TD-12 are closed, TD-08 is narrowed to L13, and the OB-3b and OB-4a packs gained addenda.
- 2026-12-06: OB-KDR-008 gained answers 27 to 29. Derived files such as snapshots sit in a location of their own that the backup leaves out, PostgreSQL is built ahead of SQL Server, and the three database packages are tolerable given five safeguards, each still to be accepted on its own.
- 2026-12-06: two spikes ran. `spikes/log-schema` compared the log's patch as one block with a row for each quad on SQLite and PostgreSQL, and the gzip block was 3.6 to 17 times smaller and faster to append, with history by subject the one thing rows do better. The schema is the maintainer's to choose. `spikes/lock-cost` (BL-07) measured the lock rule. Ordinary reads and small writes cost little, a single large write stalls readers for its length, and a long plan build convoys every reader (TD-14, TD-15).
- 2026-12-06: OB-3l built. The store's tests draw datasets of up to 4,000 triples over growing vocabularies in two tiers, run generated sequences of the store's operations against a model of a set of quads, and shrink a failure to a short case, with a test of the distribution reached. Four seeded faults were caught and shrunk to one or two commands over one or two quads, three of which the earlier generators let pass. The model found two defects, pinned and not fixed, the parsers' URI form of an IRI (TD-16) and a DELETE INSERT that deletes from the default graph on dotNetRDF 3.5.2 (TD-17). 906 tests pass, recorded in the [Validation Pack](../validation/OB-3l.md), which says that the workflow's result on Windows is not yet recorded. TD-13 closed.
- 2026-12-06: the chain contraction kept. On a generated failure that rests on a chain of 50 to 2,000 links, seen on the case's own candidate, the shrinker reaches the 42 concepts the fault needs with it and keeps the whole chain without it, and a test pins that. Seen on every question a property asks, both reach 42. The comment on the store reader's `find` says that giving each term once is not tested on its own. TD-18 raised, the large tier's shrink that stops early. Recorded in the [OB-4a Validation Pack](../validation/OB-4a.md).
- 2026-12-06: the maintainer answered what stood before OB-3c, recorded in OB-KDR-008 as answers 30 to 39. The log keeps an entry as one gzip block. A large write is staged then published, with batches in place as the one other unit and no automatic change between them. A plan is built outside the lock. An IRI is held as written, subject to a probe. Writes avoid `DELETE INSERT WHERE`. `Microsoft.Data.Sqlite` and `Npgsql` are accepted. The lock rule stays and is measured again. The chain contraction stays, defect tests keep asserting today's behaviour, and the large tier stays in every run while the suite is under about a minute.
- 2026-12-06: the probe `spikes/iri-as-written` showed dotNetRDF cannot hold an IRI as written, so the store refuses an IRI the engine would rewrite for now, and the log's patch is canonical N-Quads by LATTICE's rules, written by our own serialiser (OB-KDR-008 answers 40 and 41). The weekly `scheduled-properties` workflow ran for the first time, by dispatch, and passed.
- 2026-12-07: the maintainer answered OB-3c's design questions, recorded in OB-KDR-008 as answers 42 to 56, with question 4 on the patch's boundary and digest still open. Answer 48 amends answer 5, so transaction time does not fall as position rises. LATTICE's vectors and RDFC-1.0 were checked and escape different characters, which is reported to LATTICE. The engine keeping a graph object it is given was read in its source and history and is undocumented, and has not changed from 0.5.1 to 3.5.2.
