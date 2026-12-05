<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Storage behind the in-memory graph, and a deployment's files: sketch

**Status:** a sketch, 2026-12-05, for the maintainer's review. Nothing here is decided. It becomes a decision record once the questions at its end are answered.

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

## Not in this sketch

Sign-in and authorisation, encryption at rest, backup schedules and retention. Each joins the threat model when its decision is made.
