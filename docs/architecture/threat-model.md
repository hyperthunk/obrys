<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Threat model

**Status:** a first proposal, 2026-12-05, for the maintainer's review. Revised 2026-12-06, T5 for the evaluator of OB-4a. Revised 2026-12-07, the log's database file and T15 for OB-3c2. It describes the application the foundations plan builds, up to OB-5, and names what later slices are expected to add.

`AGENTS.md` asks for one document, revised when a slice adds a way in, a store or a kind of principal. A slice that adds one says so in its Validation Pack and changes this document in the same commit.

## What is protected

| Asset | Why it matters |
|---|---|
| the decisions Obrys reports, Permitted, Denied or Undetermined, and the evidence each read | a wrong or forged decision is acted on. Integrity matters more than secrecy here |
| the standards, policies and profiles | a changed standard changes every decision made under it |
| the asset graph | an inventory of an organisation's applications and technologies, with their weaknesses, is a map for an attacker |
| the history of who changed what | without it a decision cannot be defended |
| the build and its inputs | a compromised package, compiler or workflow ships to every adopter |

## Principals

| Principal | Today | Expected |
|---|---|---|
| an anonymous reader | every request, since OB-5's pages are read only and unauthenticated | none, once sign-in exists |
| a signed-in reader, an author of standards, an administrator | none | each added by the slice that adds sign-in, with this table revised |
| a developer and continuous integration | write the repository and the generated files | the same |
| a system that sends asset data | none | each import is a way in |

## Ways in and trust boundaries

| Boundary | Crosses it | Today |
|---|---|---|
| browser to web layer | HTTP requests | read-only pages rendered on the server, no forms, no sign-in |
| web layer to `Obrys.Application` | typed calls | in process. The application layer validates what it receives |
| application to store | queries and updates | in process, an in-memory dataset |
| design time to repository | LATTICE's compilers, their output committed | a regeneration check compares the committed files |
| the package source and the action host to the build | packages, actions, the SDK | lock files, locked restore, the audit, actions pinned by commit |
| the log's library to its database file | the log's rows, read back at open and on every read | a SQLite file held exclusively by one process. The library refuses a file that is not the log, a schema at another version and a setting that reads back otherwise, and checks each row's sizes before it reads its bytes. Nothing in the application writes the log yet, which arrives with OB-3c3 |
| LATTICE's release to the build | ontologies and compilers at a tag | the tag in `lattice.pin`. A tag can be moved, so the commit is recorded beside it |

## Threats and what answers each

| # | Threat | Answer today | Gap |
|---|---|---|---|
| T1 | **Injection into SPARQL.** A value from a request becomes part of a query | generated queries with typed parameters, no concatenation | no test yet states it for the store. Due with the first query that takes a value |
| T2 | **Injection into a page.** Stored text is rendered as markup | Razor encodes by default, and OB-2's page tests show it | a test for each new kind of field. No content security policy yet |
| T3 | **A hostile RDF or SPARQL document.** A parser is driven to exhaust memory or time, or to fetch a remote resource | Obrys parses only its own committed files. The store's one entry point refuses a `SERVICE` and a `LOAD`, each shown by a test | due before the first import. Limits on size and time, and no remote fetch by a parser, which a `FROM` or `USING` of a remote IRI has not been shown not to attempt |
| T4 | **A costly query.** A request causes an evaluation that holds the process | no request chooses a query | a time and result bound on every evaluation, due with OB-5 |
| T5 | **A wrong decision**, from an engine defect or from the evaluator | LATTICE's conformance cases, and for `ENCODE_FOR_URI` the function of our own, the replacement and the check of OB-KDR-006, which the 262 cases of the spike test, and the check's refusal of the path forms the property path spike showed wrong. Since OB-4a the evaluator in `Obrys.Eligibility` makes every decision (OB-KDR-007), so it is a source of this threat. Its defence today is a model written independently of it, the laws as properties, and the seeded faults that the [OB-4a Validation Pack](../developer/validation/OB-4a.md) records | OB-Q4, the engine's other departures. The model and the evaluator were written from one reading of LATTICE's decision table and could share a misreading, so agreement with LATTICE's compiled query and its conformance cases arrives with OB-4b |
| T6 | **A forged or altered standard** | git history and review | no authorisation in the application. Due with the first write path |
| T7 | **A compromised dependency** | a decision record for each package, lock files, the audit failing the restore, Dependabot updates | Dependabot alerts are off in the repository's settings. A component list for each release, BL-05 |
| T8 | **A compromised workflow** | least permission, actions pinned by commit, no secret in the workflow | none known |
| T9 | **A moved LATTICE tag or a tampered fetch** | the pin | the commit recorded and checked at fetch, due in OB-3 |
| T10 | **Disclosure of the asset graph** | invented assets only | sign-in and authorisation before any real data is held. Stated as a release condition |
| T11 | **Disclosure through errors and logs** | none | error pages that show no detail, and logs that hold no asset data beyond identifiers. Due with OB-5 |
| T12 | **Repudiation.** A change cannot be attributed | none in the application | every write carries its principal, cause and time, by the platform rule LATTICE states. Due with the first write path |
| T13 | **Cross-site request forgery and session theft** | no state-changing request, no session | due with sign-in |
| T14 | **Generated files that differ from their source** | the regeneration check of OB-KDR-004 | the check does not exist until OB-3 and OB-4 |
| T15 | **A tampered or hostile log file.** The database file is replaced or edited so a read exhausts memory, decompresses a bomb, or holds rows the store did not write | the open refuses a file whose application identifier, application name or schema version is not the log's, and every setting is read back. A row over a cap is refused before its bytes are read, compressed bytes over their cap are never decompressed, decompression stops one byte past the text's cap, epochs and sequences are checked in order, and the schema is STRICT with `trusted_schema` off, each shown by a test. A second process is refused the file | the log is not tamper-evident. Anyone who can write the file can write a whole row with a matching digest, metadata included. A chain of digests across entries is not designed. The file's permissions are the deployment's, which is not yet modelled |

## Release conditions this model sets

1. No real asset data is held before sign-in, authorisation and T10 to T13 have answers that were tested.
2. No import is accepted before T3 has limits that were tested.
3. A penetration test by a person precedes the first release that holds real data (BL-03).

## Not yet modelled

Deployment, since none is decided: the host, transport security, secrets, backup and the store's persistence. Each enters when its decision is made.

Encryption at rest is the platform's, the cloud database's and blob storage's own. A database in a local file is plain on disk unless the disk is encrypted, so a deployment that holds real data does not use one without it ([OB-KDR-008](decisions/OB-KDR-008-storage-log-of-changes.md), answer 21).

Personal data stays out of the graph until erasure is designed, since a log of changes keeps every removed quad ([OB-KDR-008](decisions/OB-KDR-008-storage-log-of-changes.md)).
