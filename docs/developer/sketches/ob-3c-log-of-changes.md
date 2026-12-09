<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3c, the log of changes over a single-file database: sketch

**Status:** a sketch, 2026-12-06, for the maintainer's review. Nothing in it is decided. Where a choice is open it is a numbered question in the section "Open, for the maintainer", with a leaning that is a hypothesis until answered.
**Slice:** OB-3c of the [foundations plan](../plans/foundations.md), proposed here as six slices and one beside them.
**Rests on:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md) and its answers 1 to 41, [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md) with its addenda, [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md), [OB-KDR-007](../../architecture/decisions/OB-KDR-007-eligibility-evaluated-at-run-time.md), the [storage sketch](storage.md), and the spikes `log-schema`, `lock-cost`, `iri-as-written` and `five-million-triples`.

## What the slice must show

The plan's done condition for OB-3c, and OB-KDR-008's list of what the store must show, as tests. The store agrees with a model on generated sequences. Replay gives the same graph under a permutation of independent entries and on repetition. An entry without its commit metadata is refused. A write that loses a race on the sequence is refused and changes nothing, in the log or in the graph. Isolation is verified on the single-file database. A restore is a command that bumps the epoch. `Dataset` closes its connection on disposal. The workflow passes on Linux and on Windows.

## What LATTICE says, read on 2026-12-06

Read in LATTICE's checkout at `eee92035` on the branch `claude/extractor-debt-and-upstream-backlog`, dated 2026-12-05, which is not an ancestor of `origin/main` at `e1828ad9`. Each document cited below is the same at both commits. Rules were found with `graph:ask` and read in the documents its answers name. Nothing is quoted.

- **The patch log.** The Persistence layer's section 5.6.4 (MEC-61, PAT-30). A write records the triples it added and removed in two delta graphs named from its receipt. Each delta obeys the patch rules, the removed triples in the old state, the added ones not, and the new state the old less the removed plus the added, which the caller checks before it submits. A guard that loses a race writes none of it. A patch log keeps a copy that erasure by graph cannot reach.
- **The digest of a change.** The Persistence README's table of replace encodings gives the digest of a change as the asserted lines then the retracted lines. ADR-A132's dated note of 2026-10-20 nests the parts, each part one component of a length-prefixed tuple encoding, so a triple added and the same triple removed give different digests. The vectors in `contracts/persistence/` are the definition.
- **Canonical lines.** ADR-A132's dated note and `contracts/persistence/README.md`. One line a triple, sorted by the UTF-8 bytes of the line, no duplicate. A literal escapes backslash, quote, line feed and carriage return and nothing else, so a tab and any other character are written as themselves. `xsd:string` is written plain, a typed literal keeps its lexical form, a language tag is in lower case. An IRI holds none of `< > " { } | \ ^`, a grave accent, a space or a control character.
- **One canonicalisation.** ADR-A143, decision 1. A digest of RDF content is SHA-256 over the RDFC-1.0 canonical N-Quads of the content, in lower-case hex. Decision 2 has each layer name which triples form the content. The identity guide's section 8.1 (PAT-47) hashes terms as stored with no normalisation, and 8.2 forbids canonicalising only for the hash.
- **Blank nodes.** The Persistence README holds that a blank node never goes in a payload, since a reparse makes a new one, and the caller library cannot build one. Its payload encoding `dal:GroundNTriples` skolemises a blank node before it is sent. The identity guide's section 9 offers four patterns, a blank node kept in a sealed graph (PAT-44), a deterministic skolem from the source's own key (PAT-49), a random surrogate (PAT-50) and a label local to one revision.
- **Commit metadata.** PRI-54, from ADR-A75 (Proposed), lists cause, principal, pack digest, profile, transaction time and provenance scope. ADR-A65 (Proposed) gives a provenance scope's shape in RDF. LATTICE's TD-85 records that `CommitMetadata` exists in no code, so there is no serialisation of LATTICE's to mirror.
- **Transaction time.** PRI-56 makes time an input. ADR-A67 (Proposed), decision 1, calls transaction time monotone for each dataset.
- **The epoch.** The Persistence README's section 5.6.8 (MEC-64) and the identity guide's PAT-37. An epoch is bumped on a restore, a rebuild, a re-key or a migration, every position is the pair of epoch and sequence, and every write guards on the dataset's current epoch. Where the new epoch comes from is declared, and an epoch kept only in the restored data is warned, since restoring one backup twice reuses an epoch.
- **Guardrails.** PRI-55 (typed parameters, never concatenation), PRI-57 (a result-returning store method returns a cursor), PRI-59 (isolation verified against the actual store and configuration, STD-247).
- **Export.** The patterns guide names RDF Patch as the wire form if a patch log is ever exported.

## 1. Projects and dependencies

A proposal, for the maintainer to accept as an addendum to OB-KDR-002 (question 1).

| Project | Owns | References |
|---|---|---|
| `Obrys.Store` (exists) | the engine, `Dataset`, the named write operations, the patch type and its rules, the canonical serialiser and reader, the digest, compression and its caps, commit metadata and its checks, the IRI refusal, replay, the live and staged graphs, the memory estimate | `Obrys.Domain`, `Obrys.Eligibility`, `Obrys.Store.Log`, `dotNetRdf.Core` |
| `Obrys.Store.Log` (new) | the interface a database implements, its row and position types and its refusals, nothing else | nothing but FSharp.Core |
| `Obrys.Store.Sqlite` (new) | the schema, its statements, its settings, the size check before the driver, the sequence and epoch guard, the cursor over rows, the schema version check | `Obrys.Store.Log`, `Microsoft.Data.Sqlite` |
| `Obrys.Store.Postgres` (OB-3f), `Obrys.Store.SqlServer` (OB-3k) | the same for each database | `Obrys.Store.Log` and its package |

**The interface.** A database sees rows, never quads. A row is the epoch, the sequence, the metadata as text, the patch as compressed bytes and the patch digest as text. The operations are these, each a value of a record of functions or an F# interface, which is a matter for the build.

| Operation | Takes | Gives |
|---|---|---|
| head | nothing | the last position, or none for an empty log |
| append | the expected head and one row | the new position, or a refusal (the head moved, the epoch moved, a row too large, a database fault) |
| read from | a position | a cursor over rows in order, closed with the read (PRI-57) |
| epoch | nothing | the current epoch |
| begin epoch | the epoch the restore command allocated and its record | done, or a refusal, used only by the restore command |
| dispose | | the connection closed |

Compression, the digest and the canonical form stay in `Obrys.Store`, so each of the three databases stores the same bytes and none needs a codec. A database validates what it receives (PRI-75) by shape alone, positions positive, the digest 64 characters of lower-case hex, the metadata non-empty, each size under its cap.

**The direction of references.** `Obrys.Store` never references a database project, and a database project never references `Obrys.Store` or the engine. Whatever composes a deployment references `Obrys.Store` and the one database project its configuration names, and hands the log to the store when it opens a dataset. Where that composition lives is part of question 1, since `Obrys.Web` depends on `Obrys.Application` alone (OB-KDR-003).

**The layer tests**, in `tests/Obrys.Store.Tests/LayerTests.fs` beside the ones that hold the engine behind the store.

- `Microsoft.Data.Sqlite` is referenced by `Obrys.Store.Sqlite` alone, and later each database package by its own project alone, as the plan's rows for OB-3f and OB-3k ask.
- No source file outside a database project names `Microsoft.Data` or `System.Data.Common`.
- `Obrys.Store.Log` references no package and no project. A database project references `Obrys.Store.Log` alone among the projects.
- `Obrys.Store` references no database project.
- A test of the native SQLite library's version, which answer 29 asks for, in the database project's tests.
- `SurfaceTests` gains the named operations in its pinned public surface, and still finds no engine object, lock or reader outside `SparqlEngine`. A connection and a transaction join the names no member outside the owner may take or give.

A test project for each new source project, `tests/Obrys.Store.Log.Tests` (if the interface holds anything worth a law) and `tests/Obrys.Store.Sqlite.Tests`. The store's own tests run against the SQLite log through the interface, written so that OB-3f and OB-3k run the same tests against their database (answer 4).

## 2. The schema

The row of answer 30, and two small tables beside it. Every statement is a constant with parameters (PRI-55).

| Table | Columns | Purpose |
|---|---|---|
| `log_entry` | `epoch` integer, `sequence` integer, `metadata` text, `patch` bytes, `patch_digest` text. Primary key `(epoch, sequence)`. Each column not null, `sequence >= 1`, `epoch >= 1` | the log |
| `log_dataset` | one row, `epoch`, `schema_version`, `application` (a constant naming the file as Obrys's log) | the current epoch every append guards on, and the schema's version |
| `log_epoch` | `epoch`, the position it began at, the restore's record | one row for each epoch, written by the restore command |

**What an epoch means.** One unbroken history of the database. The first is 1. It moves only when the restore command restores the database to an earlier point, or when a migration rewrites entries (question 17). The sequence continues across an epoch, so the position after a restore to sequence 900 is (2, 901), and order is by sequence alone (question 14). A writer remembers the epoch it opened under, and an append in another epoch is refused.

**The sequence guard.** An append runs one transaction that reads the head and the current epoch, compares them with what the writer expects, and inserts the row at the next sequence. A row already at that position, or a head or an epoch that moved, refuses the append and leaves the database as it was. On SQLite the transaction begins immediate, so the read and the insert are one write. On a server database the primary key decides a race, and question 14 asks whether `sequence` should also be unique on its own, so two writers in two epochs cannot both write sequence 901.

**Metadata.** One text column, as answer 30 has it. The fields, by PRI-54 and answers 5, 6, 16, 17 and 63 to 65, as OB-3c7 built them. Each field is checked at the door and again at replay, and only the door compares the pack digest and the profile with the values in force (answer 65).

| Field | Holds | Checked at the store's door and again at replay |
|---|---|---|
| cause | a kind from a closed set coined in OB-3c (question 19), for example an edit, a staged batch, a publish, a marker of an import in place, the load of a shipped vocabulary or a restore, and an opaque identifier of the request or import | the kind in the set, the identifier present and bounded |
| principal | an opaque identifier, never a name or an address (answer 17) | present, bounded, printable ASCII (a hypothesis to be confirmed with sign-in's record) |
| pack digest | `obst:noPackPinned` until OB-3 pins a release (answer 47), then the digest of the pinned LATTICE release together with the version of Obrys's own ontology, as one field (answer 6) | well formed is `obst:noPackPinned` or `sha256:` and 64 lower-case hex digits. The door writes the value in force alone |
| profile | `obst:noProfileDeclared` until a persistence profile is declared (answer 16) | well formed is `obst:noProfileDeclared` or an http or https IRI the store holds as written, of at most 512 characters and outside the store's namespace. The door writes the value in force alone |
| transaction time, `recordedAt` | the time the host supplied, with its offset (answer 64), written in XML Schema 1.1's canonical form of an `xsd:dateTime`, to the tick, with no trailing zero in the fraction and none where it is zero, and `Z` for a zero offset. Format 1 wrote the instant in UTC with seven digits | read back to the same value, instant and offset, and refused unless the text is canonical. An offset from -14:00 to +14:00. Never compared with a clock or with another entry's time, and never an ordering key (answers 5, 58 and 62) |
| provenance | from format 2 (answer 63). `authority`, by ADR-A65's names, `authoritative` where the patch touches a quad outside the control graph and `derived-operational` where it touches the control graph alone. `source`, where known, the `sha256:` digest of what the content came from, which `initialise` gives as the digest of its whole content written as one patch (TD-25). No `derivedFrom` until a graph is derived. From OB-3e a file's digest | the authority one of the two names and, at replay, the one its patch gives. A source in its form |
| format | 1 or 2. The door writes 2. Replay reads both, and refuses a format 1 entry after a format 2 one and an unknown format, naming the position | a version this build reads |

How the metadata is written, a canonical JSON object by RFC 8785 or a small RDF description in ADR-A65's shape, is question 6. Neither is LATTICE's form, since LATTICE has none in code.

**The size cap** (answer 29). Two limits, one on the patch's text and one on its compressed bytes, with the metadata under a limit of its own. The store checks the text before it compresses, the database project checks both again before the driver sees the row, and replay checks the compressed size before reading and stops decompressing at the text limit, so a block that inflates beyond it is refused and not read whole. The values are question 16. A named write over the cap is refused with the size named, and an import larger than one entry is written as staged batches (section 4).

**Schema version and migration.** `log_dataset.schema_version` holds the version. The store opens a database only at the version this build was made for, and refuses any other with both versions named. A migration is an operator's command, never a step at start-up, and bumps the epoch where it rewrites entries (question 17). The one table and its few statements are written once for each database, and the same tests hold all three.

**SQLite's settings**, each read back at open and refused if the database did not take it, since some settings fall back in silence.

| Setting | Value | Why |
|---|---|---|
| `journal_mode` | `WAL` | a reader of the log, such as the restore command's check or a later follower, does not block the writer, and a commit writes the log and not the whole page. It needs the file's folder on a local disk, since WAL's shared memory does not work over a network share. The log-schema spike measured with it |
| `synchronous` | `FULL` | a commit is on disk when the append returns, so the log never loses an entry the graph already shows. `NORMAL` under WAL can lose the last commits on a power failure |
| `foreign_keys` | `ON` | `log_epoch` refers to a position, and OB-3d's snapshot table will refer to one. Off by default on every connection in SQLite, so it is set on each |
| `busy_timeout` | a few seconds, configured | a second connection waits for the lock rather than failing at once, so a lost race is told apart from a busy file |
| `locking_mode` | `EXCLUSIVE` or `NORMAL` | question 13. Exclusive keeps a second process out of the file |
| `trusted_schema` | `OFF` | no function or view in the file runs with our connection's rights, a hardening the file database allows (hypothesis that it costs nothing here) |
| `application_id` | a constant of ours | a file that is not Obrys's log is refused at open |

A missing database file is never created at start-up. Creating one is a command, so a wrong path in a deployment's configuration does not start an empty deployment (question 15).

## 3. The patch format

By answer 41 and LATTICE's rules as read above.

**A line.** One quad, `<s> <p> o <g> .` for a named graph and `<s> <p> o .` for the default graph, as canonical N-Quads spell it, if the default graph is kept (question 3). Terms are written as held, with no normalisation (identity guide 8.1).

- **An IRI** is written as held. Answer 40 makes the held form the written form, since an IRI the engine would rewrite never enters. An IRI holding a character LATTICE's lines forbid is refused at the door, so the serialiser never meets one. While answer 40 stands, every IRI in the log is ASCII. When its reversible encoding arrives, the log holds the IRI as written and never the encoding.
- **A literal** escapes backslash, quote, line feed and carriage return, and writes every other character as itself in UTF-8, as LATTICE's vectors do. Whether that agrees with RDFC-1.0 for the other control characters is question 5. A literal holding a lone surrogate has no UTF-8 form and is refused at the door.
- **`xsd:string`** is written plain. A typed literal keeps its lexical form as given, so `"1"` and `"01"` as integers stay two terms. A language tag is written in lower case, which is also what the engine gives back.
- **A blank node** is question 2. The leaning is that none enters the store, which is LATTICE's own rule for a payload.

**The two parts.** The added quads, then the removed quads, each sorted by the UTF-8 bytes of its lines, with no duplicate line in a part. How the boundary between them is written, and what the digest covers, is question 4. The leaning is LATTICE's tuple encoding, each part a length-prefixed list of length-prefixed lines, so the stored text is exactly the parts as LATTICE's request digest frames them, and its SHA-256 in lower-case hex is both "the digest of the patch's text before compression" of answer 30 and a digest by LATTICE's rule of answer 41. Each part's lines are RDFC-1.0's canonical N-Quads of that part only where no literal holds a tab, a backspace, a form feed, another control character or delete, which RDFC-1.0 escapes and LATTICE's rule does not (answer 45), and RDFC-1.0 ends each line with a line feed where the tuple encoding does not. The text is compressed with gzip for storage (answer 30).

**The checks at append**, made by `Obrys.Store` against the dataset as it stands, under the writer's hold (section 4), before anything reaches the log.

- The two parts are disjoint.
- Each removed quad is present, and each added quad is absent. The dataset here means every graph the store holds, the live, the staged, the retired and the store's own control graph, so the rules hold over the whole state replay rebuilds.
- Each part is free of duplicates once canonical, so two spellings that serialise alike are one quad. Two spellings that the engine holds as one node but that serialise apart cannot arrive, by answer 40.
- An entry with both parts empty is refused, as LATTICE's callers send nothing for no change, unless it is a marker entry whose change is its control triples.

**Our serialiser and reader.** Both in `Obrys.Store`, sharing no code with the engine's writers, since its N-Triples writer unescapes percent-encoding and writes `xsd:string` explicitly (BL-06). The reader accepts the canonical text and nothing else, so a line out of order, a duplicate, an escape LATTICE's rule does not use, a missing escape, an upper-case language tag or an explicit `xsd:string` is refused with the position and the line named. Its laws are in section 8. When OB-3 has fetched LATTICE's tree, a test runs LATTICE's canonical vectors from the fetched folder through the serialiser, since no LATTICE file is copied into this repository.

## 4. The write path

**The named operations.** Each takes the opaque `Dataset`, the commit metadata with the transaction time the host supplied, and what it changes. Each writes one entry, or one entry for each batch, and gives the new position or a refusal as a value. They replace `addTriples`, `loadTurtle` and `runUpdate` as ways to change a dataset backed by a log (question 18). The names are proposals.

| Operation | Changes | Entries |
|---|---|---|
| `change` | quads added to and removed from live graphs, as a patch the caller computed against the state it read, for example a vocabulary edit | one |
| `stage` | a batch of quads into a graph that is not yet live, for stage then publish | one for each batch |
| `publish` | makes a staged graph live under its name and retires the graph it replaces | one small entry, of control triples alone |
| `adopt` | a whole new named graph built outside the lock, made live under its name | one for each batch in the log, then one publish. In memory the graph is built apart and added in one step at the publish |
| `openInPlace`, `batchInPlace`, `closeInPlace` | batches written in place, readers seeing part of the import, between a marker that opens it and one that closes it | one for each |
| `retire` | removes the quads of a graph a publish retired, in batches readers never see | one for each batch |
| `initialise` | the first entries of a new deployment, the shipped vocabularies, built in OB-3i | as `adopt`, with the cause naming the release |

**Live, staged and retired graphs.** Readers skip a graph that is not live (answer 31, TD-15). The leaning of question 10 holds which graphs are staged, live and retired, and which imports in place are open, as triples in a control graph of the store's own, so every change to them is in a patch and replay rebuilds them with no rule of its own. A replacement is staged under a graph name derived from the logical name and the position of its first batch, and the publish entry maps the logical name to it and retires the old one, so the patch rules hold for every entry and the publish stays small. Readers see logical names. A caller's write to the control graph is refused at the door. The control graph's IRI and its terms are coined in OB-3c (question 19).

**The order of append and apply.** The log first, then the graph. The store checks the patch, appends the entry, and only on a committed append applies the patch to the graph in memory.

| Failure | What it leaves |
|---|---|
| a check refuses the patch | nothing in the log or the graph, and a refusal naming the reason |
| the append loses a race, or the epoch moved | nothing in the log or the graph, and a refusal. The dataset is behind the log and refuses further writes until it has caught up or been reopened (question 13) |
| the database fails during the append | the transaction rolls back, so nothing in the log or the graph. A fault, never a refusal, since nothing the caller sent was wrong |
| the apply fails after the commit | the log holds an entry the graph does not show. The dataset is marked faulted, every later operation on it is refused with that fault, and it is rebuilt by replay. The checks before the append are meant to make this unreachable, so it is a fault and a test seeds it |
| the process stops between commit and apply | nothing to repair. The next start replays the entry |

The alternative, the graph first and the log after with the patch undone on a failed append, is exact under the patch rules but makes the common failure, the database's, the one that needs an undo. Question 9 holds it.

**How the lock and the transaction nest.** Two locks, and the database transaction inside both or neither, never held while waiting for the reader lock.

1. A writer mutex, one for each dataset, serialises every write of the dataset, including the log append. Readers never take it.
2. The checks read the dataset under the reader lock, which readers share. No write can run, since the writer holds the mutex.
3. The append runs its transaction with no reader lock held, so a reader waits for no fsync.
4. The apply takes the write lock, which excludes every reader, applies the patch and releases it. This is the write that OB-KDR-006's addendum governs, and it is unchanged.

The position readers see is the last applied one, read under the same hold as the read, which answer 26's plan cache keys on. The leaning of question 9 is this order. Holding the write lock across the append is the simpler alternative and adds the commit's 0.3 to 1.2 ms (the log-schema spike) to every reader's stall behind a write.

**Stage then publish, adoption and batches.** By answers 31, 33 and 34.

- A deployment's configuration names its default unit, stage then publish unless changed. An import may name its unit. The store never changes unit on its own (answer 33).
- A staged batch takes the write lock for its own apply, about one batch's hold (23 to 29 ms for 5,000 triples in the lock-cost spike), and readers see nothing of the import until the publish.
- An adoption appends its batches to the log with the writer mutex released between them, so an edit can run between two batches, and builds the graph outside the dataset. Its publish adds the built graph to the dataset under the write lock, which the spike measured at 1.2 ms for a million triples. Between its first batch and its publish the dataset in memory lacks the staged quads that replay would hold, so the law that the live dataset equals a replay of its log compares what readers see and, separately, the staged content (section 8).
- **The memory estimate.** Before a replacement by stage then publish, the store estimates the old graph and the new held together, at the bytes a triple of the configured collection (about 1.28 KB for the default, the five-million spike) and the import's quad count, against the memory a provider reports as available times a configured share. Where it does not fit, the store refuses and names batches in place as the unit that fits, and starts nothing. The available figure is an input to the estimate, so a test passes it in. An import whose count is not known before it starts is question 20.
- **Batches in place.** The opening marker adds a control triple naming the graph and the import, and the closing marker removes it. A reader of the log can therefore tell an import in progress from a finished one. What a restart does with an open marker is question 11.
- **A plan over an open import in place** (answer 34). `eligibilityPlan` refuses while a marker is open, with a new case of `PlanFailure` naming the graph. Which plans it refuses, all or only those that read the graph, is question 12, since the store reads the union and does not yet know which graphs a plan reads.

**Where each refusal is made.** Every door an IRI or a write can enter by.

| Door | Refuses |
|---|---|
| the named write operations, by the graph API | an IRI the engine would rewrite (answer 40), with the IRI named, in a subject, a predicate, an object, a datatype or a graph name. An IRI holding a character canonical lines forbid. A blank node (question 2). A literal with a lone surrogate. A write to the control graph. A patch that breaks a rule. A patch or metadata over its cap. Metadata missing or malformed |
| Turtle text, while a door takes it (`loadTurtle`, and later an import) | the same, found before the parser runs, since the parser rewrites an IRI before any code of ours sees it. The engine's tokeniser reports each IRI token's span as it does for `ENCODE_FOR_URI` (OB-KDR-006, decision 5), and each is checked as written. A base or a relative IRI, until resolving them is designed |
| SPARQL update text, wherever it remains (question 18) | the same as Turtle, and a `DELETE INSERT WHERE` by the parse-level check, which already refuses what the engine gets wrong (answer 36) |
| SPARQL query text, `runQuery` | an IRI constant the engine would rewrite, since it would silently match the rewritten form |
| `eligibilityPlan` | a condition whose IRI the engine would rewrite, and a plan while an import in place is open |
| replay | each of the above again, in every entry read, since a row is input like any other (PRI-75) |

The test of "an IRI the engine would rewrite" is that the platform's URI type gives the IRI back unchanged as its absolute form, the predicate `Datasets.parserStable` already uses. A property shows that no two IRIs it accepts are one node to the engine.

## 5. Replay and start-up

**Open.** The store opens the log the configuration names, checks the schema version, the application identifier and the settings, and reads the epoch. A missing file is refused (section 2).

**Rebuild.** The store reads every entry from the first through the interface's cursor, so the log is never held whole (PRI-57), and for each one checks, in order, the position (the next sequence, with no gap and no repeat), the metadata, the compressed size, the decompressed text within its cap, the digest, that the text is canonical, that each term passes the doors' checks, that the authority the metadata records is the one the patch gives, and the patch rules against the state so far. It then applies the patch. Readers are not admitted until the rebuild has finished, so no one reads a partial graph.

**Determinism.** Replay is a fold of the apply over the entries. Two entries are independent where neither's quads, control triples included, meet the other's, so applying them in either order gives the same state and passes the same checks. The law is shown on the fold itself, with entries permuted where independent and the fold repeated (PRI-58). The store reads entries in sequence order alone, so no permutation reaches a real replay, and the law is what makes a snapshot with its tail (OB-3d) and a carried history trustworthy.

**The shipped vocabularies** (answer 1, built in OB-3i). A new deployment's log begins with one adoption for each shipped vocabulary, each graph's batches then its publish, with the cause naming the release and the static file's digest and the principal the application's own. OB-3c builds `initialise` with a test fixture in place of the static files, so the shape exists before OB-3i fills it.

**A corrupt or missing entry.** The rebuild stops at the first entry that fails a check, and the dataset is not opened. The refusal names the position and the check, and the restore command is the operator's way back. Opening read-only at the last good entry is question 15's alternative.

**`Dataset` becomes disposable** (answer 12, TD-11). It holds the log's connection and its two locks. Disposal waits for nothing, refuses every later operation with a value, closes the connection and disposes the locks. A test shows the file can be opened exclusively after disposal and not before.

## 6. Plans built outside the lock (answer 32)

Answer 32 has a plan copy the scheme's members and links under a short read and walk the copy with no lock held. Whether that belongs in OB-3c or a slice of its own is question 21.

**In OB-3c.** OB-3c brings the first real writers, edits and imports, and so the convoy of TD-14, a write waiting behind a plan's build with every reader behind it. Answer 39 measures the lock again once answer 32 is built, and OB-3c measures the lock anyway (section 8), so building both together gives one measurement of the rule that will ship. The change sits in `eligibilityPlan` and the reader, both in `Obrys.Store`.

**A slice of its own.** It does not touch the log, the schema or the patch, and has a different reviewer's question, whether a copy of the scheme changes no decision. It needs its own memory measurement, which answer 32 says is not yet made. It can run beside the log's first slices, since they touch the write side and it touches the read side, and its tests, `ConcurrencyTests` and the reader's model, are already in place. OB-3c is large without it.

The leaning is a slice of its own, OB-3m in section 9, built beside the log, with answer 39's measurement made after both.

## 7. Concurrency and isolation

**Within one process.** One writer at a time, by the writer mutex. Readers run together, and an apply excludes them (OB-KDR-006's addendum, unchanged).

**Two processes on one database file.** Each would hold its own graph, so a write by one leaves the other's graph behind the log. Two answers.

- Keep the second process out. SQLite's exclusive locking mode holds the file once the first process has written, and the second fails at open with a refusal that says another process holds the log. One writer, as the storage sketch's answer 3 has it.
- Let both open. The one that loses a race is refused and changes nothing, then reads the entries it missed before it may write again. The caller's patch was computed against an older state, so the store never retries it.

Question 13 holds the choice. Either way the guard of section 2 is built, since a server database cannot keep a second process out the same way, and the race is shown on the log interface with two connections.

**What isolation is verified on SQLite, and how** (PRI-59). The claim is that appends are serialisable, a reader of the log sees whole entries in sequence order, and a lost race changes nothing. The tests run against the settings the store sets, read back from the open connection.

- Two connections, then two processes, race appends at one position many times, and each round has exactly one winner, one refusal, and a head and row count that agree with one append.
- A reader with a long read open while appends commit sees a consistent prefix of the log, never a gap, which is the WAL's snapshot.
- A second process is refused or tolerated as question 13 decides.
- A test fails if any of the settings of section 2 reads back otherwise, and runs again when the native library's version or a setting changes, since the pinned version test names it.

Within one process SQLite's locks are not the operating system's alone, so the test that claims isolation between processes starts a second process.

## 8. Tests

By OB-KDR-005, a law as a property and the store against a model, using the sized generators and shrinkers of OB-3l in `tests/Obrys.Store.Tests` (`Datasets.fs`, `QuadModel.fs`, `Generators.testTiers`).

**What OB-KDR-008 asks, and the tests that show it.**

| OB-KDR-008 | Test |
|---|---|
| Replay is deterministic, under permutation of independent entries and on repetition | a property over generated logs in both tiers. Replay of a permutation that keeps dependent entries in order, and replay twice, give the same quads and the same control state |
| Every entry carries its commit metadata, and an entry without it is refused | at the store's door, a property that each malformed field is refused with nothing changed. At replay, a row written directly to the database with metadata missing, empty or malformed stops the rebuild at its position |
| A write that loses a race on the sequence is refused and changes nothing | on the log interface, two connections race. On the store, a log moved under a dataset by another connection refuses the dataset's next write, and the dataset's quads and the log's rows are as before |
| Isolation is verified on each database we claim | section 7, in `tests/Obrys.Store.Sqlite.Tests`, written as a suite OB-3f and OB-3k run against their database |
| A restore bumps the epoch, is a command, and restores the log and the file store to one point or refuses | the command restores a backup into a stopped deployment, records a new epoch at the next position, refuses while the log is open, and a dataset opened before it refuses to write after it. The file store's half waits for OB-3e (question 15) |

**The model.** `QuadModel.fs` gains the log. Its state is the set of quads, the control state (live, staged, retired, open imports), the entries written, and the head. Its commands are the named operations of section 4, each with metadata and a transaction time from a seeded generator, the reads it has today, `eligibilityPlan`, and two that only a test can run, reopen (dispose then replay) and a write by a second connection. After each command the store's quads, its control state, its head and its rows are compared with the model, and after a reopen the replayed dataset is compared too. A refusal the model predicts must be the refusal the store gives. The commands that write by SPARQL update text leave the model of a log-backed dataset (question 18).

**Laws.**

- The serialiser's output depends on the patch alone, not the order it was given in (a permutation and a repeat).
- The reader reads back what the serialiser wrote, and writes back what it read, for every generated patch.
- The reader refuses every text that is not canonical, from generated mutations of canonical text.
- The digest of the stored text equals the digest recomputed from the parts, and a change of one byte changes it.
- Applying a patch and then its inverse (the parts swapped) restores the state, for any patch that obeys the rules.
- The live dataset and a replay of its log agree at every position on what readers see.
- No two IRIs the doors accept are one node to the engine.
- A reader never sees a staged graph, an import by stage then publish is seen whole or not at all, and an import in place is seen batch by batch between its markers.

**The generators.** The vocabulary keeps its sixteen spellings of an IRI, now split between those the doors accept and those they refuse, so each refused spelling is shown refused at each door with nothing changed. Lexical forms gain a character between U+E000 and U+FFFF beside the astral ones, where sorting by UTF-16 and by UTF-8 disagree. Blank nodes leave the writes, or are shown refused, as question 2 decides. Logs are generated as sequences of named operations with their metadata, sized as datasets are, with the large tier writing logs of 1,000 to 4,000 quads.

**Seeded faults, each to be shown caught before the slice is built.**

| Fault | Caught by |
|---|---|
| lines sorted by UTF-16 code units | the canonical order property, on a line holding a character above U+E000 beside an astral one |
| a quote left unescaped, or a tab escaped | the round trip, and LATTICE's vectors once OB-3 fetches them |
| the digest taken over the compressed bytes | the digest law, and replay of any entry |
| the patch rules not checked | the model, on a removal of an absent quad, and replay of the log that holds it |
| the apply before the append, with the append failing | the lost race test, which finds the graph changed |
| the next sequence taken from the dataset's count, not the head | the race test |
| the IRI check left out of the Turtle door | the door property, on a host in upper case |
| a reader that reads staged graphs | the staged import law |
| a plan built while an import in place is open | answer 34's test |
| decompression with no cap | a row whose block inflates past the text limit, refused unread |
| `Dispose` that leaves the connection open | the exclusive open after disposal |
| an append that does not compare the epoch | a dataset opened before a restore that writes after it |
| a gap accepted at replay | a log with a row deleted directly |
| the memory estimate inverted | a replacement that should not fit, started |

**What is measured.** Times never fail a test. The harness lives under `spikes/` as `lock-cost` does, until BL-02's load harness exists, and runs against the store's own operations and not a copy.

- **The garbage collector's mode** (answer 38). Workstation and server collectors, server with and without the runtime's dynamic adaptation, at 50,000, one million and five million triples, on 2 and 4 cores. For each, replay time, peak working set, heap after a full collection, and readers' p99 and longest stall in the lock-cost workloads. The default is the maintainer's, chosen from these figures.
- **The lock** (answer 39). The authoring and plan-step workloads of `lock-cost` through the store's named operations, with schemes to 100,000 members, after OB-3m. A reader stall of more than a few hundred milliseconds at 100,000 members reopens the rule.
- **Append and replay**, beside the log-schema spike's figures for the gzip block on SQLite. Append of 1, 100 and 500 quads at five million (the spike's medians 0.35, 0.52 and 1.2 ms), and replay at one and five million (the spike read the log in 2.4 s and rebuilt the graph in 82 s at five million), now with the canonical reader, the digest and the rule checks, so the cost of each check is visible.

## 9. Slicing

Each slice ends green on both systems and has its own Validation Pack. The names are proposals.

| Slice | Delivers | Done when | Needs | Runs beside |
|---|---|---|---|---|
| OB-3c1 | the patch type, the canonical serialiser and reader, the digest, gzip with its caps, the patch rules as functions over a set, the IRI and literal acceptance checks as functions. Pure code in `Obrys.Store`, no database | the laws of section 8 for the codec and rules hold in both tiers, its seeded faults are caught, and no public surface changes | questions 2 to 5 answered | OB-3c2, OB-3m |
| OB-3c2 | `Obrys.Store.Log` and `Obrys.Store.Sqlite`, the schema, the settings read back, the guard, the cursor, the size check before the driver, the version check, the native version pin, the layer tests, the package's line in OB-KDR-008 | the log agrees with a model of an append-only sequence, a race has one winner and changes nothing, the isolation tests of section 7 pass with a second process, a wrong setting or version is refused, and the package decision's five safeguards (answer 29) are each shown | questions 1, 13, 14 and 16 answered | OB-3c1, OB-3m |
| OB-3c3 | the named `change`, commit metadata and its coined values, the order of append and apply, the writer mutex, opening, replay with its checks, `Dataset` disposable, the doors' refusals, and the old write operations retired from a log-backed dataset | the model with the log agrees on generated sequences, replay is deterministic, metadata is refused when malformed, a lost race changes nothing, disposal closes the connection, each door's refusal is shown, and TD-11, TD-16's part for OB-3c and TD-17's part for OB-3c are updated | OB-3c1, OB-3c2, questions 6 to 9, 15, 18 and 19 | |
| OB-3c4 | stage, publish, adopt, retire, the imports in place with their markers, the control graph, readers that skip what is not live, the configured default unit, the memory estimate and its refusal, and answer 34's refusal of a plan | the import laws hold, a refusal names the unit that fits, a restart with an open marker does what question 11 decides, a plan is refused while a marker is open, and TD-15 can close | OB-3c3, questions 10 to 12 and 20 | OB-3c5 |
| OB-3c5 | the restore command and the epoch, the epoch record of question 14, and `initialise` with a fixture in place of the static files | a restore bumps the epoch and records it, refuses while the log is open, and a stale dataset refuses to write after it | OB-3c3, questions 14 and 15 | OB-3c4 |
| OB-3c6 | the measurements of section 8, recorded in the pack beside the spikes' | each measurement run and recorded, and the maintainer has the figures to choose the collector's default | OB-3c4, OB-3m | |
| OB-3m | a plan built outside the lock (answer 32) | the reader's model and the eligibility laws hold with the copy, `ConcurrencyTests` hold, a write no longer waits for a plan's walk, and the copy's memory is measured | question 21 answered as a slice of its own | OB-3c1, OB-3c2 |

Added on 2026-12-07, from the answers and from what OB-3c2 left unshown.

- **OB-3c3** also builds the hybrid logical clock of answer 58 and its check at replay, and sets `synchronous` explicitly with the other settings read back, since OB-3c2 found it rests on the native build's default.
- **OB-3c4** also builds answer 59's law over staged content and the publish's check, and answer 60's test that the engine keeps the graph object it is given.
- **OB-3c6** also shows the build audit refusing a restore, with a package of a known advisory in a project outside the solution, since OB-3c2 asserts the audit's settings alone.
- **OB-3f** shows safeguard 5 of answer 29, a server connection that verifies its certificate, which does not apply to a file.

OB-3c1, OB-3c2 and OB-3m can start together. OB-3c3 joins the first two. OB-3c4 and OB-3c5 run side by side after it, and OB-3c6 closes the slice. The plan's row for OB-3c is built when OB-3c5 is, and its measurements when OB-3c6 is.

## Open, for the maintainer

Answered on 2026-12-07 and recorded as answers 42 to 56 of OB-KDR-008, with question 4 as answer 57. Where an answer differs from a leaning below, the answer holds. Question 8 was answered (b) and then settled by answer 58, under which an entry holds its time as given and a hybrid logical clock that rises.

**1. The projects, their names, and where a deployment chooses its database.** (a) `Obrys.Store.Log` for the interface, beside `Obrys.Store.Sqlite`, as section 1 proposes. A database project never sees the engine, even transitively, and each server database adds one project. One more project to keep. (b) The interface inside `Obrys.Store`, with the database project referencing it. One project fewer, and the database project then sees the engine's package transitively, so only a source scan keeps it out. (c) The schema and statements in `Obrys.Store` over the framework's data interfaces, with the database project holding only its connection. The least code, and the dialects' differences leak into the store. On the composition, (i) `Obrys.Application` references the store and every database project and chooses one by configuration, so every build carries every database package. (ii) A host project of its own that composes, which is a change to OB-KDR-003's rule that the web layer depends on the application layer alone. The named writes also need a public term type, which adds a third caller to TD-09. Leaning (a) and (i), with the store's own term type made public in a module apart from the engine, since it keeps the engine out of every database project and asks nothing of OB-KDR-003, and TD-09's decision is already due before OB-5.

**2. A blank node.** LATTICE's answer is that none enters a payload, the caller library cannot build one, and a ground encoding skolemises before it sends (Persistence README, ADR-A123). (a) Refuse a blank node at every door. Replay never meets one, the patch rules and digests need no canonical labelling, and the engine's habit of holding one label as two nodes in one graph and one node across two graphs (pinned in `DatasetModelTests`) cannot reach the log. An import holding blank nodes must be skolemised before it is offered. (b) Skolemise at the door, by the identity guide's source-local deterministic pattern (PAT-49), from the source's key and the node's path. Stable across re-ingestion, and needs a source key that a Turtle text written by hand does not have. (c) Skolemise at the door with a random surrogate (PAT-50). Simple, needs a seeded source in tests and a transaction claim for retries, and two loads of one file give two sets of nodes. (d) Keep blank nodes and label them canonically in each entry. The cost of RDFC-1.0's labelling, and a blank node in one entry can never be removed by a later one. Leaning (a) for OB-3c, with (b) designed when imports arrive, since nothing Obrys writes today needs a blank node and LATTICE writes none. It changes the store's generators and makes TD-10's case unreachable through the store.

**3. The default graph.** (a) Keep it, written as a quad with no graph, as canonical N-Quads spell it. Today's callers and tests write it. (b) Refuse it for new writes, so every quad is in a named graph, as every LATTICE patch-log write is and as answer 26 places vocabularies and instruments. (c) Keep it for reads of what is already there and refuse writes to it, which is (b) for a log that starts empty. Leaning (b), since a log has no "already there" and a quad in a named graph maps to LATTICE's delta graphs with no rule of its own. The engine's defect of TD-17 also touches the default graph alone.

**4. The boundary between the two parts, and what the digest covers.** Answer 30 says the digest is of the patch's text before compression, and answer 41 says the digest follows LATTICE's rules. LATTICE has two, ADR-A143's RDFC-1.0 digest of content and the nested request digest of ADR-A132's dated note. (a) The stored text is LATTICE's tuple encoding of the two parts, each a list of lines, and the digest is SHA-256 of that text. It meets both answers and LATTICE's framing of parts, and is less pleasant to read than lines. (b) Lines marked `A` and `D` as RDF Patch writes them, added first, and the digest of that text. Readable and close to the export form, and not a digest LATTICE computes. (c) Either form, with the digest LATTICE's whole request digest, its kind, target and expected position filled from the entry. Closest to a receipt, and it invents a mapping from an Obrys entry to LATTICE's kinds and targets. (d) Two digests, ADR-A143's for each part. Each part's digest is meaningful alone, and the entry has no single digest. Leaning (a). This is where answers 30 and 41 could be read as disagreeing, and the leaning reads them as agreeing.

**5. Which escapes, if LATTICE's two rules differ.** LATTICE's vectors escape four characters and write a tab, a bell and every other control character as themselves. Our reading, not checked, is that RDFC-1.0, which ADR-A143 names, may escape some control characters differently. The generators hold a tab and a bell. (a) Follow the vectors, which are LATTICE's definition for a patch log's lines. (b) Follow RDFC-1.0. (c) Refuse a literal holding a control character other than tab, line feed and carriage return until LATTICE says which. Leaning (a), and ask LATTICE whether the two agree, recording the answer in the `triple-stores` domain or LATTICE's own register. The first step is to check the hypothesis against RDFC-1.0's text.

**6. How the metadata is written.** (a) Canonical JSON by RFC 8785, which LATTICE's Persistence already names. The framework writes it with no package, and a carried history maps each field to LATTICE's terms by a table. (b) A small RDF description in ADR-A65's shape, written in our canonical lines. It carries to an RDF store as it is, and rests on a Proposed record's terms. (c) Columns for principal and transaction time beside the metadata, so the spike's index on principal and time (0.1 ms at five million) can exist. A change to answer 30's row. Leaning (a), with the index of (c) added later as a derived table if a question of history by principal needs speed, as answer 30 has for a question by subject.

**7. The pack digest before a release is pinned.** `lattice.pin` names no tag and Obrys has no ontology yet, and OB-3, which fetches the release, is not built. (a) A fixed value coined in OB-3c that says no pack is pinned, as answer 16 does for the profile, with the store refusing to open a log outside development while it is the value in force. (b) OB-3c waits for OB-3 and the first module. (c) A digest of `lattice.pin`'s text and a version constant. A value that looks like a digest and is not the release's. Leaning (a), since it says what is true and answer 20's development principal sets the same pattern.

**8. Whether transaction time rises with position.** Answer 5 says position alone orders entries and the time need not rise. LATTICE's ADR-A67 (Proposed) calls transaction time monotone for each dataset. This is a disagreement between an answer and a LATTICE record. (a) Keep answer 5, store the time as given, and report the difference to LATTICE. (b) Refuse an entry whose time is earlier than the head's, which reads the head's time in a guard. Not a clock, and a guard on time all the same. Leaning (a), since ADR-A67 is Proposed and answer 5 is accepted, and a guard on time is what PRI-56 avoids.

**9. The order of append and apply, and how the locks nest.** (a) The log first, with a writer mutex and the append outside the reader lock, as section 4 has it. A lost race or a database failure changes nothing anywhere, readers never wait for an fsync, and an apply that fails after a commit is a fault that forces a rebuild. Two locks to reason about. (b) The log first, with the append inside the write lock. One lock, and every reader waits for the commit behind a write. (c) The graph first, undone if the append fails. Exact under the patch rules, and the common failure needs the undo. Leaning (a), and it reads OB-KDR-006's rule that a write excludes readers as governing the apply and not the append. If the maintainer reads the rule as covering the append, (b).

**10. How the store knows which graphs are live.** (a) A control graph of the store's own, its triples written by the entries' patches, with a replacement staged under a derived name and a publish that maps the logical name, as section 4 has it. The patch rules hold for every entry, replay needs no rule of its own, and the history carries to an RDF store. Readers see logical names, so a graph's name in the dataset can differ from the name it is read by. (b) State private to the store, derived from the entries' causes. Simpler in memory, and the publish of a replacement either breaks the patch rules or removes the whole old graph in one entry, which the size cap refuses. (c) No replacement by stage then publish, only additions and new graphs, with a replacement by batches in place. Simple, and it goes back on answer 31. Leaning (a).

**11. A restart with an import in place still open.** Answer 31 says a restart resumes it or rolls it back. Resuming needs the import's bytes, which the file store holds from OB-3e. (a) Replay leaves the graph as the log says, the marker open and plans refused (answer 34), and an operator's command resumes it (from OB-3e) or rolls it back by appending the inverse of its batches and a closing marker. (b) Roll back at start-up, automatically. A write at start-up, under a principal of the application's own. (c) Resume at start-up, once the file store exists. Leaning (a), since a write nobody asked for at start-up is what answer 33 avoids for the unit.

**12. Which plans answer 34 refuses.** The store reads the union of every graph, so every plan reads every live graph. (a) Refuse every plan while any import in place is open. Safe and simple, and an import in place into an asset graph stops all evaluation for its length. (b) Refuse a plan where one of its lookups found a triple of the open graph. Narrow, and it misses a fact the import has not yet written, which is what answer 34 guards against. (c) Classify graphs now as vocabularies and instruments or the estate's data, read plans from the first alone, and refuse only for an open import there. Answer 26's separation, brought forward from OB-5. Leaning (a) in OB-3c, and (c) when OB-5 builds answer 26, since batches in place are the exception unit and (a) never lets a decision rest on part of a vocabulary.

**13. Two processes on one file.** (a) SQLite's exclusive locking mode, so a second process is refused at open. One writer as the storage sketch's answer 3 said. A tool that reads the log beside a running deployment, such as a backup by file copy, cannot, and a backup goes through SQLite's backup interface. (b) Both may open, and the loser of a race is refused and catches up before writing again. More code, and a second instance that follows the log comes nearer, which OB-KDR-008 records as a known limit. Leaning (a), with the race guard built and shown on the interface either way, since the server databases need it.

**14. The epoch's authority, and the sequence across epochs.** (a) The sequence continues across an epoch, order is by sequence alone, `sequence` is unique on its own as well as in the primary key, and the restore command allocates the new epoch and records it outside the database it restores, as LATTICE's restore-controlled authority does. A second restore of one backup cannot reuse an epoch. Adds a constraint beside answer 30's key, and needs a place for the record that the restore does not overwrite. (b) The same with the epoch kept in the database alone. LATTICE warns of it, since restoring one backup twice reuses an epoch. (c) The sequence restarts at 1 in each epoch, so order is by epoch then sequence and answer 30's key alone suffices. A position from before a restore can then look newer than one after it. Leaning (a), with the record's place decided with the restore runbook of answer 22.

**15. What OB-3c's restore covers, and what a damaged log does.** Answer 15 has a restore return the log and the file store to one point or refuse, and the file store arrives in OB-3e, after OB-3c. (a) OB-3c's restore restores the log alone, which is complete while no entry names a file, and OB-3e extends it and adds the refusal. (b) The restore moves to a slice after OB-3e, and OB-3c's done condition loses it. On a damaged log at start-up, (i) refuse to open, naming the position, or (ii) open read-only at the last good entry. On a missing file, refuse unless a create command is run. Leaning (a) and (i), since a deployment that serves a log it knows is damaged gives decisions nobody can defend.

**16. The size caps.** On the text, on the compressed bytes, and on the metadata. Leaning a cap on the text that bounds memory and parsing, with the batch size of a staged import well inside it, the value chosen from OB-3c2's measurement and stated in the store's configuration with a ceiling the configuration cannot raise.

**17. A schema migration.** (a) An operator's command, refused at start-up, that bumps the epoch when it rewrites any entry. (b) Applied at start-up. Leaning (a), as PAT-37 bumps the epoch on a migration and a deployment's log is its one authority.

**18. The write doors that exist today.** `addTriples`, `loadTurtle` and `runUpdate` change a dataset without a log. (a) A dataset backed by a log takes only the named operations, and the three stay for an in-memory dataset with no log that the oracle and the spike-case tests use, with the `DELETE INSERT WHERE` refusal (answer 36) in the parse-level check for every path. (b) Remove them, and move the oracle and the spike cases to a dataset built by the named operations. (c) Keep them as doors and compute each one's patch, which for an update with a `WHERE` is answer 36's later decision. Leaning (a). It changes `QuadModel.fs`, whose update commands stay on the dataset without a log.

**19. The values and IRIs OB-3c coins.** Under Obrys's namespace, `https://www.nebularis.org/obrys/`, as OB-KDR-002's addenda place a term of ours. The profile's value (answer 16), the pack value of question 7, the control graph and its terms, the pattern of a staged graph's name, and the causes' kinds. Leaning a module `store` with prefix `obst`, its terms written in the README of a literate module when OB-4b's modules exist and in `Obrys.Domain.Namespaces` until then. The names are the maintainer's.

**20. An import whose size is not known before it starts.** The memory estimate of answer 31 needs the count. (a) An import states its quad count, and one that cannot is refused for stage then publish. (b) The estimate runs before each batch, and a stage that stops fitting is abandoned, its staged quads retired. (c) An import is counted from the file store's bytes before it starts, from OB-3e. Leaning (a) in OB-3c and (c) when imports come through the file store.

**21. Plans built outside the lock.** Section 6. Leaning a slice of its own, OB-3m.

## Risks, and what the design does not cover

- **The log is not tamper-evident.** The patch digest catches a damaged block, and anyone who can write the database file can write a whole row with a matching digest, metadata included. A chain of digests across entries would make an edit visible, at the cost of a rule LATTICE does not state for a patch log. Not designed. The threat model is revised in OB-3c, since the slice adds a store, and T6 and T12 move from "due with the first write path" to what OB-3c answers.
- **The canonical form rests on our reading of two LATTICE documents** and is checked against LATTICE's vectors only once OB-3 fetches them. Until then the serialiser is held by our own laws.
- **Replay at five million is about a minute or more** (the spikes), and the checks of section 5 add to it. OB-3d's snapshot bounds it.
- **An adoption leaves the live dataset and a replay unequal** until its publish, in what readers cannot see. The law compares only what readers see, so a fault in staged content shows at the publish and not before.
- **The design rests on dotNetRDF's `TripleStore.Add` keeping the graph object it is given**, so an adoption's publish costs about a millisecond. The lock-cost spike called this documented behaviour, and a reading of the engine's source and history on 2026-12-07 found it is not. Nothing in its documentation or its tests states it. It has held in every version read, from 0.5.1 to 3.5.2, and the one change near it, the key moving from a graph's base URI to its name, came in 3.0.0 and was listed as breaking. A graph's name is fixed when it is built, so an adopted graph is built under its staged name from the start. A release that copies instead would make an adoption cost what a merge costs, and would change no result.
- **The store's term type becomes public**, so TD-09's question of two term types gains weight.
- **The garbage collector** gave the largest pauses in the lock-cost spike, outside the lock rule. OB-3c measures it and does not set it.
- **`quads`** returns a materialised list, which PRI-57 would not allow of a store method. It is internal and used by tests, and is not changed here.
- **Not covered.** Snapshots (OB-3d), the file store and the orphan sweep (OB-3e), PostgreSQL and SQL Server (OB-3f, OB-3k), configuration of secrets (OB-3h, though SQLite needs none), the shipped vocabularies' static files (OB-3i), the review of a release's vocabulary (OB-3j), the plan cache (answer 26, OB-5), erasure (answer 10), sign-in and the principal's mapping to a person (answers 17 and 20), the reversible IRI encoding that would end answer 40's refusal, an export to RDF Patch, and a derived index for questions of history.

## Against OB-KDR-008's answers

Read against each answer on 2026-12-06. "Later" names the slice that builds it.

| Answer | How this design meets it |
|---|---|
| 1 | the first entries' shape, `initialise`, in OB-3c5. The static files are OB-3i |
| 2 | later, OB-3j. Nothing here changes a deployment's log from a release |
| 3, 8, 15, 23 | the file store is OB-3e. OB-3c's restore covers the log alone, question 15 |
| 4 | the store's tests run through the log interface, ready to run against each database |
| 5 | the time is an input, stored and never compared. Question 8 records LATTICE's ADR-A67 against it |
| 6 | the pack digest is a field, and question 7 asks what it holds before OB-3 |
| 7 | the patch rules, the canonical form and the metadata mirror LATTICE. An entry spans graphs and has no receipt or aggregate, so "exactly" holds for the patch and not for LATTICE's receipt, which a carried history maps |
| 9 | the restore command and the epoch, OB-3c5 |
| 10, 17 | the principal is opaque. Erasure is not designed |
| 11, 16 | no profile is declared, and the profile holds one coined value |
| 12 | `Dataset` is disposable in OB-3c3 |
| 13, 39 | the lock rule is unchanged for the apply, and measured again after OB-3m. Question 9 asks whether the append sits outside it |
| 14, 19 | not touched. 19 is settled by 30 |
| 18, 28, 37 | SQLite first in its own project, plain ADO.NET, PostgreSQL next |
| 20, 21 | not touched |
| 22 | the log is never truncated, and backups go through SQLite's backup interface |
| 24, 27 | OB-3d. The schema leaves room for a snapshot table |
| 25 | not touched |
| 26 | the store gives the position readers see, for the cache OB-5 builds |
| 29 | the caps before the driver, the native version test, and the safeguards shown in OB-3c2 |
| 30 | the row as answered, with two small tables beside it and a question on `sequence` alone (14) |
| 31, 33 | stage then publish by default, adoption, batches in place with markers, the configured unit, the estimate and its refusal. Resume after a restart waits for OB-3e (question 11) |
| 32 | its own slice, OB-3m, if question 21 is answered so |
| 34 | the refusal, in its broad form (question 12) |
| 35, 40 | an IRI the engine would rewrite is refused at every door and at replay |
| 36 | `DELETE INSERT WHERE` refused by the parse-level check on every path |
| 38 | measured in OB-3c6, not set |
| 41 | canonical N-Quads in two sorted parts by our serialiser, with the boundary and the digest in question 4 and blank nodes in question 2 |
