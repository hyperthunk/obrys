<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Threat model

**Status:** a first proposal, 2026-12-05, for the maintainer's review. Revised 2026-12-06, T5 for the evaluator of OB-4a. Revised 2026-12-07, the log's database file and T15 for OB-3c2. Revised 2026-12-08, backup, restore, the epoch record and the first entries, with T16 to T19, for OB-3c5. Revised 2026-12-08, T16, for a restore that replays the backup before it replaces the log (TD-21). It describes the application the foundations plan builds, up to OB-5, and names what later slices are expected to add.

`AGENTS.md` asks for one document, revised when a slice adds a way in, a store or a kind of principal. A slice that adds one says so in its Validation Pack and changes this document in the same commit.

## What is protected

| Asset | Why it matters |
|---|---|
| the decisions Obrys reports, Permitted, Denied or Undetermined, and the evidence each read | a wrong or forged decision is acted on. Integrity matters more than secrecy here |
| the standards, policies and profiles | a changed standard changes every decision made under it |
| the asset graph | an inventory of an organisation's applications and technologies, with their weaknesses, is a map for an attacker |
| the history of who changed what | without it a decision cannot be defended |
| the build and its inputs | a compromised package, compiler or workflow ships to every adopter |
| a backup of the log | it is the way back from loss, and it holds every quad the log holds, removed ones included, so it is as sensitive as the log and plain on disk unless the disk is encrypted |
| the epoch record | a small file kept outside the database a restore overwrites. It is what keeps a second restore of one backup from allocating an epoch twice, so a changed one weakens the log's order across a restore |

## Principals

| Principal | Today | Expected |
|---|---|---|
| an anonymous reader | every request, since OB-5's pages are read only and unauthenticated | none, once sign-in exists |
| a signed-in reader, an author of standards, an administrator | none | each added by the slice that adds sign-in, with this table revised |
| a developer and continuous integration | write the repository and the generated files | the same |
| a system that sends asset data | none | each import is a way in |
| an operator | whoever can run the host's code, since no tool, page or request calls `create`, `backup`, `restore` or `initialise`. They supply a backup's path, a destination and the time | a command-line tool or a host command, which revises this table |
| anyone who can write the folder of the log, the epoch record or a backup | decided by the file system's permissions, which are not modelled. The commands set none, so each file takes the process's defaults | a deployment's permissions, decided with deployment |

## Ways in and trust boundaries

| Boundary | Crosses it | Today |
|---|---|---|
| browser to web layer | HTTP requests | read-only pages rendered on the server, no forms, no sign-in |
| web layer to `Obrys.Application` | typed calls | in process. The application layer validates what it receives |
| application to store | queries and updates | in process, an in-memory dataset |
| design time to repository | LATTICE's compilers, their output committed | a regeneration check compares the committed files |
| the package source and the action host to the build | packages, actions, the SDK | lock files, locked restore, the audit, actions pinned by commit |
| the log's library to its database file | the log's rows, read back at open and on every read | a SQLite file held exclusively by one process. The library refuses a file that is not the log, a schema at another version and a setting that reads back otherwise, and checks each row's sizes before it reads its bytes. The store writes the log since OB-3c3 |
| an operator to the commands | a path for the log, the epoch record, a backup or its destination, and a time | functions of `Obrys.Application.Operations` that no web code calls. A path must be fully qualified, hold no NUL and is never joined with another value (`src/Obrys.Store.Sqlite/Restore.fs:73-75`). A path that is one of the log's own files is refused, in part (T18) |
| a backup file to the restore | a SQLite database that an operator names | copied to a staging file and checked there, so what is checked is what is used, and the restore refuses it unless it passes SQLite's page check, is Obrys's log at this schema version and replays with every check opening a dataset applies, all before the epoch record is read or the log touched (`Restore.stage`, `SparqlEngine.checkReplay`) (T16) |
| the epoch record to the restore | three lines of ASCII | read at a restore alone and never at start-up. Refused over 128 bytes, with a byte over 127 or not in its form (`src/Obrys.Store.Sqlite/EpochFile.fs:85-92`) |
| the first entries to `initialise` | a list of quads from the caller | refused by the doors of `change`, for a graph the store owns and for a batch over the cap, and written only to a log with no entry (T19) |
| LATTICE's release to the build | ontologies and compilers at a tag | the tag in `lattice.pin`. A tag can be moved, so the commit is recorded beside it |

## Files the commands read and write

| File | Written by | Others who can write it | What a tampered, stale, swapped or truncated one does |
|---|---|---|---|
| a backup | `backup`, claimed with `CreateNew` so an existing file is refused (`Restore.fs:99`, `Restore.fs:167`), and put in rollback journal mode so it is one file (`Restore.fs:61`, `Restore.fs:176`). An operator's copy of a stopped log is also accepted | whoever can write where backups are kept | A file that is not a database, or fails the page check, is refused (`Restore.fs:262`). A backup with a write-ahead file beside it is refused (`Restore.fs:245`). A row damaged inside an entry, or a gap in the sequences, passes the restore and is refused at the first open, naming the sequence (`src/Obrys.Store/SparqlEngine.fs:943`, `SparqlEngine.fs:952`), after the log has been overwritten. A row with a digest that matches its patch is accepted, as in T15. A stale backup of this log is accepted by design and its later entries are gone. A backup of another Obrys log at this schema version is accepted, since nothing binds a backup to a log. A backup with rows removed from its tail reads as an older backup |
| the epoch record | `create` at epoch 1 begun, and `restore` first as allocated and then as begun (`Restore.fs:149`, `Restore.fs:305`, `Restore.fs:324`) | whoever can write its folder | Missing, malformed, over size or not ASCII is refused (`Restore.fs:298-299`). Behind the larger of the log's and the backup's epochs is refused (`Restore.fs:226`). Begun and ahead of the log is refused (`Restore.fs:229`). Allocated and ahead is accepted and the epochs between are reported as skipped (`Restore.fs:234`). Behind an epoch that only another backup or an earlier log holds is accepted, so that epoch is allocated again (T17) |
| `<record>.pending` | the record's write, with `FileMode.Create`, then flushed and renamed over the record (`EpochFile.fs:105-111`) | whoever can write its folder | Never read. A file planted there is overwritten, and a link planted there is followed, so the write lands where the link points. One left by a crash is overwritten by the next write |
| `<log>.restoring` | `restore`, a copy of the backup that gets the new epoch before it is copied over the log (`Restore.fs:249-250`) | whoever can write the log's folder | Removed with its companions before each restore and after it (`Restore.fs:249`, `Restore.fs:341`), so a file of an operator's at that name is deleted. Someone who can swap it can write the log directly |
| a plain copy of the log's file | an operator's copy tool | anyone who can read the log | After an unclean stop the last commits can be in `<log>-wal`, and a copy of the log alone lacks them. The restore cannot tell, since no write-ahead file is beside the copy, so it accepts an older state without a sign |
| the first entries' content | the caller of `initialise`. Today a fixture in tests, and from OB-3i the vocabularies shipped as static files of this repository | developers and continuous integration, so T6, T9 and T14 apply | Quads the doors refuse, a graph the store owns and a quad over the cap are refused before a write (`src/Obrys.Store/Initialise.fs:52`, `Initialise.fs:81`). A swapped, stale or truncated fixture is accepted on a new log, and nothing compares it to the release (T19) |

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
| T16 | **A hostile, stale or wrong backup.** An operator restores a file that was damaged, altered, taken from another log or is older than intended | the restore is refused while any process holds the log (`Restore.holdLog`) and for a backup with a write-ahead file beside it (`Restore.stage`). It copies the backup first and checks the copy, so a file swapped after the check is not used. The copy must pass SQLite's page check, be Obrys's log at this schema version, and replay with every check opening a dataset applies, each entry's sequence, epoch, metadata, stamp, caps, digest, text and patch rules and the control graph (`SparqlEngine.checkReplay`, given by `Operations.restore`). A copy that fails any of them is refused, with the sequence of the entry that fails, before the epoch record is read or the log touched, so the log, the record and the folder are as they were, each shown by a test. The backup is never written, and a backup written by the command is claimed with `CreateNew` | nothing binds a backup to its log, so another log's backup or an older one is accepted, and the digest catches damage and not an edit by someone who can write the file (T15). Entries removed from the end of a backup are not detected, since the file does not record the head it was taken at, so the runbook has the operator compare the head the restore reports with the head the backup command gave. A file copy of the database is safe only after a clean stop, and nothing detects one that is not. The replay holds the backup's graph in memory while it runs, so a restore needs the memory of a start-up |
| T17 | **A tampered, stale or swapped epoch record.** The record is changed or put back from an older copy, so an epoch is allocated twice or a restore is refused | the record's form is exact and small, missing, malformed and oversize are refused, and a record behind the log's or the backup's epoch, or begun beyond the log's, is refused (`Restore.fs:226`, `Restore.fs:229`). It is read by a restore alone, so a changed record cannot affect a running deployment. It is written to a flushed file and renamed, so a reader finds one record or the other. A stopped restore leaves it allocated, and the next restore reports the skipped epoch | a record put back to an epoch that is not behind the log's or the backup's passes. This is the case where the log is lost and the backups held an epoch above the record's, and the restore then allocates an epoch another backup already holds. A reused epoch gives two histories one epoch number, so an epoch and sequence held by a reader no longer say which history they came from. Anyone who can write the record can also refuse every restore, by setting it begun and ahead, and can burn epochs by setting it allocated and ahead. The folder is not flushed after the rename, so a power failure can bring the older record back, which is then refused as behind. The rename over an existing file has not been run on Windows |
| T18 | **A command that names a file it must not touch.** A destination or a path overlaps a file the commands manage, so a backup or a log is deleted or overwritten | paths are fully qualified and never joined (`Restore.fs:73-75`). The record, the backup and the destination are each refused where they are the log, its three companions or, for a restore, the staging file (`Restore.fs:78-82`, `Restore.fs:166`, `Restore.fs:280-281`). A backup destination that exists is refused (`Restore.fs:99`) | a backup destination of `<log>.restoring` is accepted and the next restore deletes it (`Restore.fs:249`). A destination, a log or a backup at `<record>.pending` is accepted, and the record's next write overwrites it (`EpochFile.fs:105`). The permissions of the files the commands make are the process's defaults and no check reads the permissions of their folders |
| T19 | **Wrong or swapped first entries.** `initialise` writes a fixture that is not the release's, or stops part way | the content passes the doors of `change`, a graph the store owns is refused, and each batch is cut to the cap (`Initialise.fs:52`, `Initialise.fs:81`). It writes only to a log with no entry, so it cannot replace or extend a populated one (`Initialise.fs:97`). A failure part way reports the positions written, and a second run is refused so an operator makes a new log. Each graph is published whole after its batches | the cause names the release the caller gives and not a digest of the content, since the metadata has no provenance field, so a swapped or truncated fixture on a new log cannot be told from the real one. The release and the principal are given by the caller and are not authenticated, as in T12 |

## Release conditions this model sets

1. No real asset data is held before sign-in, authorisation and T10 to T13 have answers that were tested.
2. No import is accepted before T3 has limits that were tested.
3. A penetration test by a person precedes the first release that holds real data (BL-03).

## Not yet modelled

Deployment, since none is decided: the host, transport security, secrets and the store's persistence. Each enters when its decision is made. Backup and restore of the log are modelled in T16 to T18. What is left is the permissions of the folders that hold the log, the epoch record and the backups, where backups are kept and who reads them, their retention, and the file store's backup, which arrives with OB-3e.

A backup is as sensitive as the log and is plain unless its disk is encrypted. Encryption at rest is the platform's, the cloud database's and blob storage's own. A database in a local file is plain on disk unless the disk is encrypted, so a deployment that holds real data does not use one without it ([OB-KDR-008](decisions/OB-KDR-008-storage-log-of-changes.md), answer 21).

Personal data stays out of the graph until erasure is designed, since a log of changes keeps every removed quad ([OB-KDR-008](decisions/OB-KDR-008-storage-log-of-changes.md)).
