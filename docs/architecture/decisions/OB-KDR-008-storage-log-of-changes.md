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

1. **The log of changes is the authority, and the in-memory graph is derived from it and rebuilt from it** (the sketch's option A). Each entry holds the quads it added and removed, its commit metadata and its position. The commit metadata is the cause, the principal, the profile, the transaction time, passed in as an input, and the provenance.
2. **The log is kept in a relational database that whoever deploys chooses**, through one small schema of a few tables and plain statements. For local use and tests it is a file database that runs inside the process, needs no installation and runs on Windows and on Linux. In the cloud it is a server database. A value reaches a statement as a parameter, since `AGENTS.md` holds every input hostile and never joins an IRI from a request into a query. **Which packages is not decided here.** The sketch names SQLite through `Microsoft.Data.Sqlite` as the file database and Azure SQL as the server database, through a SQL client it does not name, and notes that LocalDB runs on Windows alone. Each package enters by a later line of this record or an addendum that names its publisher, its maintainers, its transitive packages and its advisory history, since a dependency is a decision.
3. **Access is configured and never committed.** Configuration names where a secret is and never holds the secret. In the cloud the secret is in the cloud's key service. Locally it is in the framework's user secrets or the environment, outside the checkout.
4. **One writer to the in-memory graph at a time.** The library is not built for concurrent writing. How a writer and readers of the graph coexist is decided after OB-3b has tested it, in an addendum to this record.
5. **The graph is sized for four to five million triples.** The spike measured the limits below, on uniform invented data on one machine, with each load run once.
   - About 1.28 KB a triple with the default collection, 6.0 GiB of heap at five million and a peak working set near 8.2 GiB, so a host gives the process about 9 GiB.
   - Start-up of about a minute at five million. A replay of the log took 80 seconds, and 51 under the server collector. A snapshot of the same state took 59 seconds, and 40 under the server collector.
   - Reads and writes that do not grow with the graph. Ancestors of a concept under 0.1 ms, a lookup under 0.03 ms, a walk costing by what it returns, and 100 quads asserted or retracted in under 1 ms.

   The default collection with six indexes is kept. The store's interface states which collection the graph uses, so that a deployment short of memory can take the collection of the two pair indexes, at about 737 bytes a triple, where a lookup by subject alone or object alone scans. The slow restart is a known limit and is not designed for yet. We expect a deployment of millions of triples to move to a full RDF database, and the store's interface allows one to take the in-memory graph's place (the sketch's option D).
6. **A snapshot at an entry of the log, with a replay of the entries after it, bounds start-up as the log grows.** A snapshot is derived, never the authority, and can be made again from the log.
7. **A vocabulary edit goes through the same log.** The vocabularies we ship are served by the web application as static content, copied from the generated Turtle at build, and loaded from that place. A deployment's own vocabularies and its edits are in the log and are never written to the static folder.
8. **A deployment's files sit behind a small interface of our own**, put, get, list and delete by a key, over a folder locally and blob storage in the cloud. What goes there is opaque bytes, such as an uploaded source document, an import as it arrived, an export or a snapshot. A file's content digest is recorded in the graph, and nothing in the file store is authoritative for the graph.
9. **Cloud packages sit in projects of their own**, so that a deployment with no cloud references none.
10. **Obrys does not wait for LATTICE.** It builds behind its own interface, mirrors LATTICE's patch log and commit metadata where it can, and offers LATTICE what it learns, as it does for the evaluator. **The write path of the log is written by hand, and this departs from PRI-60 as LATTICE states it.** LATTICE's persistence compiler has no relational target, so nothing can be generated for it. What brings Obrys back in line is a relational target in LATTICE's persistence compiler with a .NET caller library, from which the log's write path is generated and the hand-written one removed, or a move to a full RDF database behind LATTICE's store interface (option D), whose write paths LATTICE already generates.

## What the store must show, as tests

Each is written by OB-KDR-005, a law as a property and the store against a model.

- **Replay is deterministic.** The same graph results for any order of independent entries and on repetition, by PRI-58.
- **Every entry carries its commit metadata**, and an entry without it is refused.
- **A write that loses a race on the sequence is refused and changes nothing**, in the log or in the graph.
- **Isolation is verified on each database we claim**, against its actual configuration, and run again when either changes, by PRI-59.
- **A restore bumps the epoch.**

## Consequences

- History and attribution come from the record itself. Who changed what, and why, is read from the log.
- Two dialects are kept in agreement by one schema of a few tables and the same store tests run against each database we claim. The hosted workflow can run a SQL Server container on Linux and not on Windows, so what is shown on Windows is the file database.
- A deployment at five million triples needs a host that gives the process about 9 GiB and restarts in about a minute, which bears on how it is updated and on whether a second instance stands ready.
- A write path written by hand must be kept in step with LATTICE's patch log by reading, until decision 10's route back exists. A difference found is reported to LATTICE as well as fixed here.
- The store's reader for eligibility copies every quad of the dataset into a snapshot each time one is made (TD-05). At five million triples each copy is of the order of the graph's own memory, so TD-05 becomes a limit on the size this record sets.
- A triple removed from the graph stays in the log. LATTICE's Persistence layer records that a patch log keeps a copy a graph change does not reach, so erasure needs a decision of its own.
- New projects and packages follow, each a decision. They are listed under Open for the maintainer to accept as an addendum to OB-KDR-002 and as lines of this record.
- PDD-02 leaves the pending design decisions when this record is accepted.

## Alternatives considered

- **B, the same log in a document database.** It suits a deployment that already runs one. LATTICE has examined none, an atomic append with a guard on the sequence and an ordered read must each be shown for the product chosen, and it is a second realisation to keep in agreement with A. It waits for a deployment that asks for it.
- **C, named graphs as files**, TriG in a folder or a container. The simplest to look at, with no atomic write across graphs, no guard and no receipt unless a log is added beside it, which makes it A with a worse record. It fits as an export or a backup.
- **D, a triple store behind LATTICE's store interface**, with the in-memory graph a cache or dropped. The one path LATTICE builds and tests, with generated write paths. Today it puts a server process, and for Fuseki a Java run time, on every laptop, LATTICE's store interface is Proposed and its .NET caller library is planned, and LATTICE's generated guards fail open on dotNetRDF's own engine. Decision 5 keeps it as where a large deployment is expected to go.

## Open

Each of these is unanswered, and none is resolved by this record.

- **The packages.** The file database's, the server database's, the blob store's and the key service's, each named with its publisher, maintainers, transitive packages and advisory history.
- **The projects this record implies**, for the maintainer to accept as an addendum to OB-KDR-002, each with its test project. OB-KDR-006 keeps the engine's types in `Obrys.Store`, so a database project would hold rows and no node of the engine. Candidates, not decided:
  - the log's schema and its statements over the framework's own data interfaces, in `Obrys.Store` or a project of its own
  - a project for the file database and its package
  - a project for the server database and its package
  - the files interface and its folder implementation, in `Obrys.Store` or a project of its own
  - a project for blob storage and its package
  - a project that reads configuration from the cloud's key service
- **The schema itself**, its tables, how a term is written in a row, how a position and its guard are realised in each dialect, and whether an entry is checked against LATTICE's patch rules, that the removed quads were in the old state and the added ones were not.
- **Writer beside readers**, after OB-3b. OB-3b found the engine's in-memory graph and dataset unsafe with a writer beside readers, and the rule that a write excludes every reader and every other write is proposed, with its options and their cost, in [OB-KDR-006's addendum of 2026-12-06](OB-KDR-006-dotnetrdf.md#addendum-2026-12-06-a-write-excludes-readers-proposed).
- **Which lookups the store needs beyond the evaluator's.** It decides whether the collection of two pair indexes is enough for a deployment that takes it.
- **Sign-in**, which supplies the principal of every entry. Until it exists no entry has a real principal.
- **Encryption at rest**, of the database, the files and the snapshots.
- **Backup and retention**, and with them what a restore is, who bumps the epoch, and how erasure meets a log that keeps every removed quad.
- **What "transaction time as an input" means here.** With one writer, the time could be passed in by the caller or read from the host's clock at the edge, and a database can stamp a row with its own clock. PRI-56 allows an audit-only recorded time and forbids a clock in an ordering key or a guard, so the position orders entries. Whether a database's own stamp is kept as a recorded time, and whether transaction time must rise with the position, are not answered.
- **The commit metadata against PRI-54.** PRI-54 also names a pack digest and states provenance as provenance scope. Whether an entry carries a pack digest, and what a pack is in Obrys, are not answered. ADR-A65, ADR-A66 and ADR-A75, which define the metadata, are Proposed in LATTICE and can still change.
- **Whether the shipped vocabularies are in the log.** The sketch leaned towards loading them into a deployment's log as its first entries. The answer of 2026-12-05 has them served as static content and loaded from that place. If they are not in the log, the graph is the static vocabularies plus a replay of the log, and PRI-52 asks for an authority declared for each, the release for the shipped vocabularies and the log for the rest. An edit of a shipped vocabulary then removes, in the log, a quad the log never added.
- **A release that ships a changed vocabulary to a deployment whose log already edits the old one.** A removal in the log of a quad the new release no longer holds, or an addition it now holds itself, may replay to a graph neither version intended, and no rule says which wins.
- **Whether the static content and the graph can disagree.** A deployment that edits a shipped vocabulary serves the release's Turtle unchanged at the static place while its graph holds the edit, so a reader of the static content and a decision made from the graph can see two vocabularies under one IRI.
- **How a deployment that moves to a full RDF database carries its log's history.** If entries mirror LATTICE's patch log, the history can be replayed into that store's patch log with each entry's position and metadata. Otherwise the history stays in the relational database, beside an authority that has moved, and PRI-52 asks which one is declared. The evaluator's walks make many lookups, which over a store reached by the network would each cost a hop, so whether the reader of OB-KDR-007 can stay as it is over option D is not shown.
- **Whether PRI-60 applies as written.** It governs a write path governed by a `dal:` profile. If Obrys declares a persistence profile for its log, decision 10's departure holds as stated. If it declares none, the rule does not apply in its own terms, and Obrys has no generated contract to mirror. Which of the two Obrys does is not answered.
- **The file store and PRI-52.** An uploaded source document and an import as it arrived cannot be made again from the graph, which holds only their digests, so the file store is the one authority for their bytes. Decision 8 says nothing there is authoritative for the graph, which stays true, and PRI-52 asks that the authority for those bytes be declared. A write to the files and an entry in the log are not atomic, so the order between them, and what happens to a file no entry names or an entry whose file is missing, are not answered.
- **Where a snapshot's digest is recorded.** A snapshot is a file and decision 8 records a file's digest in the graph, which a snapshot of that graph cannot hold of itself.
- **Which databases we claim.** The database is chosen by whoever deploys, and isolation is verified on each one we claim. Whether a deployment may choose one we have not claimed is not answered.
- **"One writer" across instances.** A second instance that stands ready, which decision 5's slow restart suggests, holds its own graph and must follow the log. Whether it may write, and how it learns of the other's writes, is the question the sketch's third answer defers.
- **A log read from a database.** The spike replayed a file. Reading and decoding rows through a driver was not measured, nor was start-up of the whole application, a real store's skew and long literals, or a vocabulary of 100,000 concepts.
