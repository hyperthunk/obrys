<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-KDR-008: A log of changes in a relational database is the authority, and the in-memory graph is rebuilt from it

**Status:** Proposed, 2026-12-06
**Date:** 2026-12-06
**Related:** [OB-KDR-002](OB-KDR-002-repository-layout-and-toolchain.md), whose layout this record would extend by an addendum. [OB-KDR-005](OB-KDR-005-testing.md), by which its tests are written. [OB-KDR-006](OB-KDR-006-dotnetrdf.md), by which only `Obrys.Store` names the engine. [OB-KDR-007](OB-KDR-007-eligibility-evaluated-at-run-time.md), whose evaluator reads the graph through the store
**Answers:** the questions of the [storage sketch](../../developer/sketches/storage.md), answered by the maintainer on 2026-12-05 and 2026-12-06, and PDD-02 of the [pending design decisions](../../developer/pending-design-decisions.md) once accepted

## Context

The graph is held in memory by dotNetRDF (OB-KDR-006), and nothing persists it. The maintainer asks for two stores a deployment can choose behind, each with a form that needs no cloud account, so that Obrys runs on a laptop or on premise as it runs on Azure. One holds a deployment's files and the other the data behind the graph. The [storage sketch](../../developer/sketches/storage.md) holds the options, the maintainer's answers and what they raised.

LATTICE's principles bear on it. Each is quoted from LATTICE's principle register at the commit `vyvid.toml` pins, read on 2026-12-06.

| Principle | As LATTICE states it | Decided by, and its status in LATTICE |
|---|---|---|
| PRI-52 | "Give every kind of durable state exactly one declared authority, and annotate and make reconstructible anything else that persists it." | ADR-A74, Proposed. It adds that a relational realisation is legitimate, and that a deployment which declares a non-default authority owes the mapping from the ontology to it |
| PRI-54 | "Make every write carry CommitMetadata with cause, principal, pack digest, profile, transaction time and provenance scope." | ADR-A65, ADR-A66 and ADR-A75, each Proposed |
| PRI-56 | "Never take now() in a guard, an effect, an ordering key, canonicalisation or identity derivation, and pass in as an input any time these depend on. Audit-only recordedAt may, with a warning." | no record named |
| PRI-58 | "Test any function that claims determinism with a permutation and repeat test." | no record named |
| PRI-59 | "Verify store isolation empirically with the conformance suite against the actual target store and configuration, and rerun it when either changes." | no record named |
| PRI-60 | "Generate every write path governed by a dal: profile from tools/persistence's instantiate output, and never construct one by hand." | ADR-A79 and ADR-A132, Accepted |

LATTICE's Persistence layer offers a patch log, in which a write records the triples it added and removed, with a receipt and a position of epoch and sequence, and a delta obeys patch rules. Its persistence compiler's only built target is SPARQL, and its caller library for .NET is planned.

The [five million triples spike](../../../spikes/five-million-triples/README.md) measured the in-memory graph at one, two and a half and five million invented triples, with the log read from a file and no database. The [graph API spike](../../../spikes/graph-api-versus-sparql/README.md) showed several readers safe with no writer, and did not test a writer beside them.

## Decision

1. **The log of changes is the authority, and the in-memory graph is derived from it and rebuilt from it** (the sketch's option A). Each entry holds the quads it added and removed, its commit metadata and its position. Its commit metadata is PRI-54's own list, cause, principal, pack digest, profile, transaction time and provenance scope. The pack digest is the digest of the pinned LATTICE release together with the version of Obrys's own ontology, so an entry says which meaning it was written under. The transaction time is supplied by the application's host as an input when it calls the store, and the log stores it. Position alone orders entries, so the time need not rise with position, and it is used in no guard, ordering key or identity (PRI-56). The database's own timestamp is not kept. *Amended by the answers of 2026-12-06, 5 and 6.*
2. **The log is kept in a relational database, one of the two we claim**, through one small schema of a few tables and plain statements. For local use and tests it is a file database that runs inside the process, needs no installation and runs on Windows and on Linux. In the cloud it is a server database. A deployment uses one of the two, each with isolation verified on it and verified again when it or its configuration changes (PRI-59). The store's tests are written so that they can later serve as a conformance suite for another database, which is not offered now. *Amended by the answer of 2026-12-06, 4.* A value reaches a statement as a parameter, since `AGENTS.md` holds every input hostile and never joins an IRI from a request into a query. **Which packages is not decided here.** The sketch names SQLite through `Microsoft.Data.Sqlite` as the file database and Azure SQL as the server database, through a SQL client it does not name, and notes that LocalDB runs on Windows alone. Each package enters by a later line of this record or an addendum that names its publisher, its maintainers, its transitive packages and its advisory history, since a dependency is a decision.
3. **Access is configured and never committed.** Configuration names where a secret is and never holds the secret. In the cloud the secret is in the cloud's key service. Locally it is in the framework's user secrets or the environment, outside the checkout.
4. **One writer to the in-memory graph at a time, and a write excludes readers.** The library is not built for concurrent writing. The rule is stated in [OB-KDR-006's addendum of 2026-12-06](OB-KDR-006-dotnetrdf.md#addendum-2026-12-06-a-write-excludes-readers), which the maintainer accepted for the time being, and BL-07 asks for the benchmark of what it costs one node. It stays in that record, since it follows from what the engine does in memory and would go with the engine.
5. **The graph is sized for four to five million triples.** The spike measured the limits below, on uniform invented data on one machine, with each load run once.
   - About 1.28 KB a triple with the default collection, 6.0 GiB of heap at five million and a peak working set near 8.2 GiB, so a host gives the process about 9 GiB.
   - Start-up of about a minute at five million. A replay of the log took 80 seconds, and 51 under the server collector. A snapshot of the same state took 59 seconds, and 40 under the server collector.
   - Reads and writes that do not grow with the graph. Ancestors of a concept under 0.1 ms, a lookup under 0.03 ms, a walk costing by what it returns, and 100 quads asserted or retracted in under 1 ms.

   The default collection with six indexes is kept. The store's interface states which collection the graph uses, so that a deployment short of memory can take the collection of the two pair indexes, at about 737 bytes a triple, where a lookup by subject alone or object alone scans. The slow restart is a known limit and is not designed for yet. A standby instance is not designed now and is recorded as a known limit with it, since it conflicts with one writer. We expect a deployment of millions of triples to move to a full RDF database, and the store's interface allows one to take the in-memory graph's place (the sketch's option D). A remote store would turn each of the evaluator's lookups into a network call. That is a known limit, to be met by a reader that reads a vocabulary in one query, a change contained in the reader since the plan reads a scheme once. Entries mirror LATTICE's patch log exactly from OB-3c, so that history can be carried to that store.
6. **A snapshot at an entry of the log, with a replay of the entries after it, bounds start-up as the log grows.** A snapshot is derived, never the authority, and can be made again from the log.
7. **A vocabulary edit goes through the same log, and so does the loading of the vocabularies we ship.** The web application serves them as static content, copied from the generated Turtle at build. The first entries of a deployment's log are those vocabularies, read from the static files. The log is the one authority (PRI-52), an edit to a shipped concept replays, and the history shows what shipped. The static files are where a new deployment's first entries are read from, and are not read again as a source of truth. A deployment's own vocabularies and its edits are in the log and are never written to the static folder. Where a new release changes a shipped vocabulary a deployment already holds, the deployment's log wins. The release's version arrives as a proposed change that a person reviews, shown as a difference together with each decision it would move, and it applies as a log entry. Nothing in a release changes a deployment's decisions without that step, which relies on the evaluator being asked before and after, as OB-4a's interface is shaped for. *Amended by the answers of 2026-12-06, 1 and 2.*
8. **A deployment's files sit behind a small interface of our own**, put, get, list and delete by a key, over a folder locally and blob storage in the cloud. What goes there is opaque bytes, such as an uploaded source document, an import as it arrived, an export or a snapshot. A file's content digest is recorded in the graph by the entry that names it. The file store is authoritative for the bytes of what was uploaded, and the graph for everything said about them. A file is written first, and then the log entry that names its key and digest, so a failure between the two leaves an orphan file and never an entry that names a missing file. Orphans are swept. The file store is backed up as the log is. Derived files, such as an export or a snapshot, remain derived. *Amended by the answer of 2026-12-06, 3.*
9. **Cloud packages sit in projects of their own**, so that a deployment with no cloud references none.
10. **Obrys does not wait for LATTICE.** It builds behind its own interface, mirrors LATTICE's patch log and commit metadata exactly, and offers LATTICE what it learns, as it does for the evaluator. **Obrys declares no persistence profile yet, and says so.** The log's write path is written by hand, and it is outside what PRI-60 governs as LATTICE states it, a write path governed by a `dal:` profile. LATTICE's persistence compiler has no relational target, so nothing could be generated for it. A profile is declared when that compiler has a relational target with a .NET caller library, and the write path is then generated and the hand-written one removed. A move to a full RDF database behind LATTICE's store interface (option D) has its write paths generated by LATTICE already. *Amended by the answer of 2026-12-06, 11.*

## What the store must show, as tests

Each is written by OB-KDR-005, a law as a property and the store against a model.

- **Replay is deterministic.** The same graph results for any order of independent entries and on repetition, by PRI-58.
- **Every entry carries its commit metadata**, and an entry without it is refused.
- **A write that loses a race on the sequence is refused and changes nothing**, in the log or in the graph.
- **Isolation is verified on each database we claim**, against its actual configuration, and run again when either changes, by PRI-59.
- **A restore bumps the epoch.** A restore is a command, never an edit to the database.

## Consequences

- History and attribution come from the record itself. Who changed what, and why, is read from the log.
- Two dialects are kept in agreement by one schema of a few tables and the same store tests run against each database we claim. The hosted workflow can run a SQL Server container on Linux and not on Windows, so what is shown on Windows is the file database.
- A deployment at five million triples needs a host that gives the process about 9 GiB and restarts in about a minute, which bears on how it is updated. A standby instance is not designed now.
- A write path written by hand must be kept in step with LATTICE's patch log by reading, until a profile is declared and the path generated. A difference found is reported to LATTICE as well as fixed here.
- The store's reader for eligibility read a copy of every quad when this record was written (TD-05). Since 2026-12-06 it reads the engine's own indexes under the dataset's read lock, and a plan costs about a third of a millisecond at a million triples, so that limit is gone. The lock is held while a plan is built, which bears on writers where a scheme is large (TD-06, BL-07).
- A triple removed from the graph stays in the log. LATTICE's Persistence layer records that a patch log keeps a copy a graph change does not reach, so erasure needs a decision of its own, and personal data stays out of the graph until it is designed.
- `Dataset` becomes disposable in OB-3c, when it gains a database connection that must be closed.
- New projects and packages follow, each a decision. They are listed under Open for the maintainer to accept as an addendum to OB-KDR-002 and as lines of this record.
- PDD-02 leaves the pending design decisions when this record is accepted.

## Alternatives considered

- **B, the same log in a document database.** It suits a deployment that already runs one. LATTICE has examined none, an atomic append with a guard on the sequence and an ordered read must each be shown for the product chosen, and it is a second realisation to keep in agreement with A. It waits for a deployment that asks for it.
- **C, named graphs as files**, TriG in a folder or a container. The simplest to look at, with no atomic write across graphs, no guard and no receipt unless a log is added beside it, which makes it A with a worse record. It fits as an export or a backup.
- **D, a triple store behind LATTICE's store interface**, with the in-memory graph a cache or dropped. The one path LATTICE builds and tests, with generated write paths. Today it puts a server process, and for Fuseki a Java run time, on every laptop, LATTICE's store interface is Proposed and its .NET caller library is planned, and LATTICE's generated guards fail open on dotNetRDF's own engine. Decision 5 keeps it as where a large deployment is expected to go.

## Open

Each of these is unanswered, and none is resolved by this record.

- **The packages.** The file database's, the server database's (which server database is not named), the blob store's and the key service's, each named with its publisher, maintainers, transitive packages and advisory history.
- **The projects this record implies**, for the maintainer to accept as an addendum to OB-KDR-002, each with its test project. OB-KDR-006 keeps the engine's types in `Obrys.Store`, so a database project would hold rows and no node of the engine. Candidates, not decided:
  - the log's schema and its statements over the framework's own data interfaces, in `Obrys.Store` or a project of its own
  - a project for the file database and its package
  - a project for the server database and its package
  - the files interface and its folder implementation, in `Obrys.Store` or a project of its own
  - a project for blob storage and its package
  - a project that reads configuration from the cloud's key service
- **The schema itself**, its tables, how a term is written in a row, how a position and its guard are realised in each dialect, and whether an entry is checked against LATTICE's patch rules, that the removed quads were in the old state and the added ones were not. The entries mirror LATTICE's patch log exactly (answer 7), which says what an entry holds and not how a row holds it.
- **Which lookups the store needs beyond the evaluator's.** It decides whether the collection of two pair indexes is enough for a deployment that takes it.
- **Sign-in**, which supplies the principal of every entry. Until it exists no entry has a real principal.
- **Encryption at rest**, of the database, the files and the snapshots.
- **Backup schedule and retention.** What a restore is and who bumps the epoch are answered (answer 9), and the file store is backed up as the log is (answer 3).
- **Where a snapshot's digest is recorded.** A snapshot is a file and decision 8 records a file's digest in the graph by the entry that names it, which a snapshot of that graph cannot hold of itself. Answer 3 leaves a snapshot a derived file and does not say where its digest is kept.
- **What a reader of the static files sees after an edit.** Answer 1 reads the static files only for a new deployment's first entries. A deployment that edits a shipped vocabulary still serves the release's Turtle unchanged while its graph holds the edit, so a reader of the static content and a decision made from the graph can see two vocabularies under one IRI. Whether the web application keeps serving them, and whether it says so, is not answered.
- **How an orphan file is told from a file whose entry is yet to be written.** Answer 3 has orphans swept, and a sweep that runs between a file's write and its entry's append would remove a file the entry is about to name.
- **A log read from a database.** The spike replayed a file. Reading and decoding rows through a driver was not measured, nor was start-up of the whole application, a real store's skew and long literals, or a vocabulary of 100,000 concepts.

### Where the answers meet, not resolved

- **A restore and the file store.** Answer 3 says an entry never names a missing file, and answers 3 and 9 have the log and the files backed up and a restore a command. A restore of the log to a position earlier than the files' backup leaves orphans, which the sweep removes. A restore of the files to a time earlier than the log's leaves entries that name files that are gone. Which of the two a restore command guarantees, and whether it restores both together, is not stated.
- **The profile of PRI-54 and no profile.** Answer 6 has the commit metadata carry PRI-54's own list, which names a profile, and answer 11 has Obrys declare no persistence profile yet. What an entry's profile holds until one is declared is not stated.
- **The principal and personal data.** Answer 10 keeps personal data out of the graph, and every entry carries its principal (answer 6 and decision 1), which the log keeps for good. Whether a principal's identifier is personal data, and so whether the log holds it, is not stated.

## Answered by the maintainer, 2026-12-06

Each answer says which decision it amends. The record stays Proposed.

1. **The shipped vocabularies are in the log.** Loading them is itself a log entry. The first entries of a deployment's log are the vocabularies we ship, read from the static files the web application serves. So the log is the one authority (PRI-52), an edit to a shipped concept replays, and the history shows what shipped. The static files are where a new deployment's first entries are read from, and are not read again as a source of truth. Amends decision 7.
2. **When a new release changes a shipped vocabulary a deployment already holds, the deployment's log wins.** The release's version arrives as a proposed change that a person reviews, shown as a difference together with each decision it would move, and applies as a log entry. Nothing in a release changes a deployment's decisions without that step. It relies on the evaluator being asked before and after, which OB-4a's interface is shaped for. Amends decision 7.
3. **The file store is authoritative for the bytes of what was uploaded**, and the graph for everything said about them. A file is written first, and then the log entry that names its key and digest, so a failure between the two leaves an orphan file and never an entry that names a missing file. Orphans are swept. The file store is backed up as the log is. Derived files, such as an export or a snapshot, remain derived. Amends decision 8.
4. **A deployment uses a database we claim**, the file database or one server database, each with isolation verified on it and verified again when it or its configuration changes (PRI-59). The store's tests are written so that they can later serve as a conformance suite for another database, which is not offered now. Amends decision 2.
5. **Transaction time is supplied by the application's host as an input** when it calls the store, and the log stores it. Position alone orders entries, so the time need not rise with position, and it is used in no guard, ordering key or identity (PRI-56). The database's own timestamp is not kept. Amends decision 1.
6. **The commit metadata includes the pack digest** PRI-54 lists, as the digest of the pinned LATTICE release together with the version of Obrys's own ontology, so an entry says which meaning it was written under. Decision 1's list is corrected to PRI-54's own, cause, principal, pack digest, profile, transaction time and provenance scope. Amends decision 1.
7. **A later move to a full RDF database.** Entries mirror LATTICE's patch log exactly, from OB-3c, so that history can be carried. A remote store would turn each of the evaluator's lookups into a network call, recorded as a known limit, to be met by a reader that reads a vocabulary in one query, a change contained in the reader since the plan reads a scheme once. Amends decisions 5 and 10.
8. **A standby instance is not designed now.** It is recorded with the slow restart as a known limit, since it conflicts with one writer. Amends decision 5.
9. **A restore is an operator's act through a command that bumps the epoch**, never an edit to the database. Sharpens the test of the epoch.
10. **Erasure.** A patch log keeps everything. Recorded as a limit, personal data stays out of the graph until erasure is designed. Sharpens the consequence on a removed triple.
11. **PRI-60.** Obrys declares no persistence profile yet and says so, so the hand-written write path is outside what PRI-60 governs as LATTICE states it. A profile is declared when LATTICE's persistence compiler has a relational target. Amends decision 10.
12. **`Dataset` becomes disposable in OB-3c**, when it gains a database connection that must be closed, and not as a change of its own.
13. **The rule that a write excludes readers stays in OB-KDR-006**, since it follows from what the engine does in memory and would go with the engine. Decision 4 cites that addendum, which the maintainer accepted for the time being on 2026-12-06, with BL-07 asking for the benchmark of what it costs one node. Amends decision 4.
14. **The defect where a processor that fails to enter the dataset's lock releases the caller's hold** (the writer beside readers spike, probe P1) is reported to the engine's maintainers with the other findings, as one set, when the maintainer chooses to send it (BL-06).
