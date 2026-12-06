<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Storage behind the in-memory graph, and a deployment's files: sketch

**Status:** a sketch, 2026-12-05, whose questions the maintainer answered on 2026-12-05 and 2026-12-06. Carried into [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), accepted 2026-12-06. Its content stays here until the maintainer decides it can go.

## What is wanted

The maintainer asks for two stores a deployment can choose behind, each with a form that needs no cloud account, so that Obrys runs on a laptop or on premise as it runs on Azure.

- **Files** that belong to a deployment, in a known folder locally and in Azure Blob Storage in the cloud.
- **The data behind the in-memory graph**, in a local database through ADO.NET, in Azure SQL, or in a document database.

## What LATTICE says, read on 2026-12-05

Obrys is a deployment of LATTICE, so its rules are read first. Most of what follows is on LATTICE's branch for store work and not yet on its `main`, and several of the records are Proposed.

- **One declared authority for each kind of durable state**, with anything else that persists it marked as derived and able to be rebuilt (PRI-52). LATTICE's record behind it says a relational realisation is legitimate and that nothing requires an RDF store to exist, and that a deployment which chooses an authority LATTICE does not build owes the mapping itself.
- **Every write carries its commit metadata**: cause, principal, pack digest, profile, transaction time and provenance scope (PRI-54).
- **Time is an input**, never taken inside a guard, an ordering key or an identity (PRI-56). **Determinism that is claimed is tested** by permutation and repeat (PRI-58). **Isolation is verified** on the actual store and its configuration (PRI-59).
- **A write path governed by a persistence profile is generated** by LATTICE's persistence compiler (PRI-60). The compiler's only built target is SPARQL. Each operation carries a logical contract meant for a relational realisation, and none exists.
- **History.** LATTICE's Persistence layer offers a patch log, in which each write records the triples added and removed, with a version row, a receipt and a position of epoch and sequence. Its Configuration Studio uses exactly that, with one writer for each workspace.
- **An in-memory graph.** LATTICE's sketch for its store work describes a shell that holds state in memory as "the serialised-writer row with a log as the record", and builds none.
- **Files.** LATTICE has no abstraction for object storage. Its record names an artifact realm for opaque bytes and says a filesystem store suffices on one node. It digests RDF by SHA-256 over RDFC-1.0.
- **.NET.** LATTICE's plan for .NET services, proposed and with its questions open, expects a store over a SPARQL endpoint, which is Fuseki. It uses dotNetRDF in memory as a conformance engine alone. Its caller library for generated persistence operations exists in Python and Java, and the .NET one is planned.

## The data behind the graph: options

| | Option | For | Against |
|---|---|---|---|
| A | **A log of changes in a relational database, the graph in memory rebuilt from it.** Each write appends the quads added and removed with its commit metadata and position. The graph is derived, rebuilt at start by replay, with a snapshot to shorten the replay | One schema of a few tables through ADO.NET serves a local file database and Azure SQL alike. History and attribution fall out of the record. It matches LATTICE's patch log and its "log as the record" row. No server process on a laptop | The write path is written by hand, since LATTICE generates none for SQL, so it must mirror the generated contract and say so. Replay must be shown deterministic. One writer at a time. The graph must fit in memory |
| B | **The same log in a document database** | Suits a deployment that already runs one | LATTICE has examined none. An atomic append with a guard on the sequence, and an ordered read, must each be shown for the product chosen. A second realisation to keep in agreement with A |
| C | **Named graphs as files**, TriG in a folder or a container | The simplest to look at | No atomic write across graphs, no guard and no receipt unless a log is added beside it, at which point it is A with a worse record. Fits as an export or a backup |
| D | **A triple store behind LATTICE's store interface**, with the in-memory graph a cache or dropped | The one path LATTICE builds and tests, with generated write paths | A server process, and a Java run time for Fuseki, on every laptop. LATTICE's store interface is Proposed and its .NET caller library is planned. LATTICE's generated guards fail open on dotNetRDF's own engine today |

Leaning A, with the store stated as an interface so that D can take its place when LATTICE's .NET components exist, and C offered as export and backup alone. B waits for a deployment that asks for it.

What A must show, as tests: replay gives the same graph for any order of independent entries and on repetition. Every entry carries the commit metadata. A write that loses a race on the sequence is refused and changes nothing. Isolation holds on each database we claim. A restore bumps the epoch.

## A deployment's files: options

A small interface of our own, put, get, list and delete by a key, with a file's content digest recorded in the graph. A folder locally and Azure Blob Storage in the cloud. What goes there is opaque bytes: an uploaded source document, an import as it arrived, an export, a snapshot. Nothing in the file store is authoritative for the graph, by PRI-52, and anything derived can be made again.

## Questions for the maintainer

1. **Is the log the authority, and the graph derived?** Leaning yes, option A. It is the choice everything else follows from.
2. **Which local database?** A file database needs a package, which is a decision. SQLite through `Microsoft.Data.Sqlite` is the common choice. LocalDB is Windows alone.
3. **One writer?** A log with a sequence guard allows several application instances to write safely, each refusing on a lost race, but each holds its own graph in memory and must learn of the others' writes. Leaning one writer for now, stated as a limit, with readers that follow the log later.
4. **How large is a graph expected to grow?** An in-memory graph bounds a deployment by memory. The spikes measured 2,000 concepts and 5,000 assets comfortably and nothing larger.
5. **Does a vocabulary edit go through the same log?** Leaning yes, since an edit changes decisions and must carry its principal and cause, which is also what "in force" and the history of who changed what are asked of.
6. **Where do the vocabularies we ship live?** Leaning as Turtle in the repository, loaded into a deployment's log as its first entries, so a shipped vocabulary and a deployment's own are the same kind of thing afterwards.
7. **Azure packages.** `Azure.Storage.Blobs` and a SQL client are each a dependency and a decision record's line. Leaning each in a project of its own, so that a deployment with no cloud references none.
8. **Does this wait for LATTICE?** LATTICE's store interface, its relational realisation and its .NET caller library are all ahead of what is built. Leaning that Obrys builds A behind its own interface now and records in LATTICE what it learned, as it does for the evaluator.

## Answered by the maintainer, 2026-12-05

1. **The log is the authority and the graph is derived.** Option A.
2. **The database is chosen by whoever deploys**, with its access configured and never committed: credentials or certificate locations from Azure's key service in the cloud, and from a local scheme for tests and local use. A local form runs on Windows as on Linux, and the workflow shows it on Windows while no Windows machine is to hand.
3. **One writer to the in-memory graph at a time.** The library is not built for concurrent writing. How concurrent writes are handled is decided later.
4. **Assume four to five million triples.** The architecture may change as that becomes clearer. For now it needs to work.
5. **A vocabulary edit goes through the same log.**
6. **The vocabularies we ship are served by the web application as static content**, copied from the generated Turtle at build, and loaded from that known place.
7. **Azure packages sit in projects of their own.**
8. **Obrys does not wait for LATTICE.** It builds behind its own interface and records in LATTICE what it learns.

## Raised by those answers

- **A file database needs no installation.** SQLite runs inside the process from its package, on Windows and Linux alike, so the mise task the maintainer suggests would create or reset a local database file and install nothing. A server database on a laptop is a heavier thing, and the lightest of those that matches Azure SQL's dialect runs on Windows alone or in a container.
- **Two dialects.** A local file database and Azure SQL differ in types, in how a sequence is guarded and in isolation. The schema stays to a few tables and plain statements, and the same store tests run against each database we claim. The hosted workflow can run a SQL Server container on Linux and not on Windows, so what is shown on Windows is the file database.
- **Memory and start-up at five million triples are not measured.** The spikes went to a few tens of thousands. A spike loads five million triples into the engine's graph, with its six indexes, and reports memory, the time to rebuild from a log and from a snapshot, and the time of the walks the evaluator makes. It runs before the store is designed in detail, since its answer may rule out replay without snapshots, or the in-memory graph itself.
- **Writers and readers.** The graph API spike showed several readers safe with no writer, and did not test a writer beside them. A write therefore excludes readers, or readers hold a snapshot, until that is tested.
- **Static content is public to whoever can reach the application.** That suits the vocabularies we ship, which are public in this repository. A deployment's own vocabularies and edits are in the log and are never written to the static folder.
- **Secrets.** Configuration names where a secret is, never the secret. The local scheme is the framework's user secrets or the environment, outside the checkout.

## Measured at five million triples, 2026-12-05

[The spike](../../../spikes/five-million-triples/README.md) loaded 1, 2.5 and 5 million invented triples into the engine's in-memory store on a machine of 4 cores and 16 GB. Each load was run once, on uniform data, with the log read from a file and no database.

- **The in-memory graph is workable at five million triples and costs memory.** The default collection with six indexes takes about 1.28 KB a triple, 6.1 GiB of heap at five million with a peak working set near 8.2 GiB. A host must give the process about 9 GiB.
- **A collection with two indexes halves that.** One that keeps subject with predicate and predicate with object takes 737 bytes a triple, 3.4 GiB at five million, and every read the evaluator makes is still served by an index, at the same order of magnitude and up to a few times slower in the spike's unwarmed samples. A lookup by subject alone or object alone then scans, at 1.3 and 2.6 seconds. Whether Obrys needs those lookups is a question for the store's design.
- **Replay without a snapshot is not ruled out.** Five million triples from a log of 5.3 million lines rebuild in 80 seconds, and in 51 under the server garbage collector. The time grows with the lines of the log and not with the final state, at about 15 seconds a million lines.
- **A snapshot saves history and not loading.** The same state from a compact binary snapshot takes 59 seconds, 40 under the server collector, since nearly all the time is spent building indexes. A snapshot at an entry of the log with a replay of what follows bounds start-up as the log grows.
- **Reads and writes do not grow with the graph.** Ancestors of a concept take under 0.1 ms at every size, a lookup under 0.03 ms, and a walk costs by what it returns, 17 ms for 34,000 assets. Asserting or retracting 100 quads takes under 1 ms.
- **Start-up of about a minute** means a deployment at this size restarts slowly, which bears on how it is updated and on whether a second instance stands ready.

Answered by the maintainer, 2026-12-06.

- **The default collection with six indexes is kept for now**, and the choice is stated in the store's interface so that a deployment short of memory can take the collection with two.
- **A restart of about a minute at this size is recorded as a known limit** and is not designed for yet.
- The maintainer expects a deployment of millions of triples to move to a full RDF database, which option D allows for. The figures say where the in-memory graph's limits are.

## Not in this sketch

Sign-in and authorisation, encryption at rest, backup schedules and retention. Each joins the threat model when its decision is made.

The open questions were answered on 2026-12-06 and are recorded in [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md).
