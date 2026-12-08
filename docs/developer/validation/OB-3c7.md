<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3c7: Validation Pack

**Slice:** OB-3c7, a change of the commit metadata's format, in the [sketch of OB-3c](../sketches/ob-3c-log-of-changes.md).
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 63, 64 and 65, with answers 5, 6, 16, 47, 56, 57 and 58, and items T2, T3 and T4 of the [review of 2026-12-08](../ratification-2026-12-08.md). LATTICE's provenance model, ADR-A65 (Proposed), read on LATTICE's branch `eligibility/conformance-corpus` for its names alone.
**Run:** 2026-12-08, Linux x64 with 4 cores and 15 GiB of memory, .NET SDK 10.0.404 and runtime 10.0.15, on the branch `ob-3c7` from `4108a99`, with every `bin` and `obj` under `src/` and `tests/` deleted before the build. Authored by an agent in autonomous mode, so each result below was read in full. `vyvid.toml` is not trusted on this machine.

## Commands and results

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | Restored all sixteen projects, no `NU1xxx` report and no audit finding. |
| `dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors, 20.4 s. |
| `dotnet test -c Release --no-build` | Passed. 1,082 tests, 0 failed, 0 skipped, 39.1 s. |
| `dotnet fsi tools/coverage.fsx --no-build` | Passed, 1,082 tests. Line coverage 90.0 % (2,692 of 2,989), branch coverage 79.7 % (1,642 of 2,059). Gate of 88 % met. `Obrys.Store.Commit` 94.8 %, `Obrys.Store.Initialise` 93.1 %, `Obrys.Store.SparqlEngine` 89.1 %. |
| `dotnet build spikes/log-costs -c Release` | Build succeeded, 0 warnings, after a one-line change to its call of the metadata's writer. |
| `dotnet build spikes/log-change`, `log-restore`, `log-append` `-c Release` | Each succeeded, 0 warnings, unchanged. |
| `dotnet build spikes/patch-codec -c Release` | Failed, 97 distinct errors, the same 97 on `4108a99` without this change (T20 of the review). Not fixed here, since it needs the store's file list and order rewritten. |
| a `git grep` for the terms that must not be published | Printed nothing. |

The suite held 1,068 tests before the slice. `Obrys.Store.Tests` gained 14, and every other project is unchanged.

The uncovered lines of `Commit.fs` are the getters of `CommitMetadata` and `SourceDigest`, which the tool reports as unreached though every test calls them, `ToString`, and four short escapes of RFC 8785's writer that no well-formed field can hold, since an opaque identifier is printable ASCII.

## What was built

| Path | Holds |
|---|---|
| `src/Obrys.Store/Commit.fs` | format 2 with its provenance, the authority and the source digest as closed types, the time with its offset and its canonical text, the well-formed pack digest and profile, the door's check, the reader of both formats |
| `src/Obrys.Store/SparqlEngine.fs` | the one write path writes through the door's check with the authority its patch gives. Replay checks the authority against the patch and refuses a format 1 entry after a format 2 one |
| `src/Obrys.Store/Initialise.fs` | the digest of the whole content as every entry's source |
| `tests/Obrys.Store.Tests/CommitTests.fs`, `LogDatasetTests.fs`, `RestoreDatasetTests.fs`, `ImportTests.fs`, `LogSupport.fs` | the properties and examples below |
| `spikes/log-costs/Program.fs` | one line, the call of the door's writer |
| `docs/developer/sketches/ob-3c-log-of-changes.md`, `docs/architecture/threat-model.md` (T19 and the first entries' row), `docs/developer/backup-and-restore.md` (the `initialise` row) | the fields as built |

**Format 2.** The door writes this, as one line, with its keys in the order RFC 8785 gives them.

```json
{"cause":{"identifier":"request-1","kind":"https://www.nebularis.org/obrys/store#change"},"format":2,"hlc":"1796634001000:0000:obst-single","packDigest":"https://www.nebularis.org/obrys/store#noPackPinned","principal":"principal-1","profile":"https://www.nebularis.org/obrys/store#noProfileDeclared","provenance":{"authority":"authoritative"},"recordedAt":"2026-12-07T09:00:01Z"}
```

An entry of `initialise` adds `"source":"sha256:<64 hex digits>"` after the authority, and a time given at an offset is written at it, for example `2026-12-08T14:35:00.5+05:30`.

**The authority of each write path.** The store sets it from the entry's patch, so no caller passes one.

| Write path | Authority |
|---|---|
| `change`, `batchInPlace`, `retire`, the inverse batches of `rollBackInPlace` | `authoritative` |
| `stage` and `adopt` batches, and `initialise`'s batches | `authoritative`, with the control quads that travel with them. A batch that brings no triple writes control quads alone and is `derived-operational` |
| `publish`, `openInPlace`, `closeInPlace` (also the closing marker of a roll back), and `initialise`'s publishes | `derived-operational` |

**What a format 1 entry's absent provenance means.** Nothing was recorded, which is not the same as nothing being known or there being no source. Its authority can be computed by the same rule from its patch, since the rule depends on the patch alone. Its source is unknown, and a format 1 entry of `initialise` has no digest of its content. Its time is the instant in UTC, and the `Z` is the store's conversion, so the host's offset is unknown and was not zero for that reason. A format 1 entry is never rewritten (answer 56).

## The done condition

| Brief | Shown by |
|---|---|
| round trip of the metadata in both formats, every authority, with and without a source, offsets across their range and times at the edges | `Commit metadata`, "the reader reads back what the writer wrote", a property over generated metadata in both formats, offsets from -14:00 to +14:00 with -09:30, +05:30, +05:45 and the ends, and instants from the first tick of 1970 to the last a stamp holds |
| canonical text stable under key order and white space | "the canonical text is the same whatever the order of keys and the white space", a property that writes the text again with keys in a seeded order and white space between tokens, reads it to the same canonical text, and refuses it unless it is that text |
| one text for one value | "one value has one text", a property over pairs of times, and "another spelling of a time", a property that `+00:00`, `-00:00` and trailing zeros read to the same value and are refused as not canonical |
| times at the edges | "a time at the edges", eight accepted texts with their values and 22 refused texts |
| format 1 then format 2 replays, and a backup and a restore carry both | `A dataset across a restore, and initialise`, "a log of format 1 entries then format 2 entries", a property against the model of the changes before the backup, after it and after the restore, with the formats read from the restored log and from the backup |
| a well-formed pack digest or profile not in force replays, a malformed one is refused at its position, the door refuses any value but the one in force | `Replay of a damaged log`, three new examples, and "the door writes format 2 alone" |
| the door writes format 2 with the values in force and the authority of its kind | the imports model, which now checks every entry after every command on generated sequences of every named operation |
| `initialise`'s source reproducible from the fixture alone, independent of order and batches | the `initialise` property, which computes the digest from the content, compares every entry's source with it, and writes the content again in another order under the default cap |

## Seeded faults

Each was applied to the committed source, `Obrys.Store.Tests` built and run, and the source restored. Every one failed at least one test.

| # | Seeded fault | Caught by |
|---|---|---|
| f01 | the offset dropped, the time written in UTC | 4 tests, the round trip, one value one text, another spelling and the edges |
| f02 | `Z` and `+00:00` both read, as distinct texts | another spelling, and the reader's refusals |
| f03 | the authority an open text, so an unknown value is read at replay | the replay's refusals, the authority's names, and the reader's refusals |
| f04 | a source read without its algorithm | the replay's refusals, the source's form, the pack digest's form, and the reader's refusals |
| f05 | the door writes format 1 | 8 tests, among them the door, the imports model at both sizes, `initialise` and the mixed formats |
| f06 | replay still compares the profile and the pack digest with the ones in force | replay accepts values not in force, the round trip, and the door |
| f07 | `initialise`'s source a digest of the content in the order given | the `initialise` property |
| f08 | `initialise`'s source the digest of each batch's own patch | the `initialise` property |
| f09 | a pack digest read with any text after `sha256:` | the replay's refusals, and the pack digest's form |
| f10 | replay reads format 1 after format 2 | the mixed formats at replay |
| f11 | replay does not compare the authority with its patch | the replay's refusals |
| f12 | the fraction always written to seven digits | the edges, and the reader's refusals |
| f13 | an offset past 14:00 read | the edges |

## What could not be shown

- **Windows.** Not run. The slice is `built` only once the workflow passes on both systems.
- **A real pinned pack digest and a declared profile.** Neither exists, so the forms replay accepts are a commitment for OB-3 and for the first profile, not a check against real values (choices 8 and 9).
- **The figures of `main` after `4108a99`.** `main` has moved since the branch point, with answers 66 to 69 and the merges of `leaning/import-estimate`, `leaning/publish-check` and `leaning/collector`. `git merge-tree` of `ob-3c7` with `main` at `175ae4a` reports no conflict. Nothing here was built or run on that merge, and a merge is the maintainer's.
- **The git hooks.** None is installed in this checkout, so no hook ran at these commits. The checks they run were not run by hand, apart from the grep above.
- **The cost of the source digest at a deployment's size.** `initialise` already held the whole content as one patch, and now hashes its text once. Not measured.
- **`vyd misses --near`.** "commit metadata provenance format" answered near, at 0.70, from OB-KDR-008 as one claim, which an entry for each of answers 63 to 65 would carry. "order independent digest of content initialise source" was a miss, which a standard for content digests, naming the order-independent sum of answer 59 and the patch digest of answer 57 with what each is for, would carry. The index's TSD-63 records that rdflib writes `Z` as `+00:00`, which bears on choice 6.

## Decisions to ratify

1. **The authority values Obrys admits, two of ADR-A65's names.** `authoritative` where an entry's patch touches a quad outside the control graph, and `derived-operational` where it touches the control graph alone. Options were one value, `authoritative`, for every entry, since the whole log is the authority and the cause's kind already tells bookkeeping apart, which loses what answer 63 asks the field to say. Or a value for each kind set by each write path, which fails for `initialise`, whose batches and publishes share one kind. Or an Obrys value for bookkeeping, which leaves LATTICE's names. LATTICE gives `derived-operational` to derived content with a `derivedFrom`, which answer 63 defers, so our use of it for bookkeeping with no `derivedFrom` is a reading to confirm with LATTICE.
2. **The store sets the authority, and replay checks it is the one the patch gives.** The other option is replay accepting any known value, which lets a hand-written row claim bookkeeping for content.
3. **The form of `source`, `sha256:` and 64 lower-case hex digits**, the store's form of a SHA-256 digest with the algorithm named before it as LATTICE's contracts name it. Options were the bare 64 digits the store writes elsewhere, which do not say their algorithm, or an object of algorithm and value, which is longer and has two fields to check.
4. **A source is given by the store alone today**, by `initialise`, through an internal function, so the public surface is unchanged. The other option is a public parameter of `CommitMetadata` now, before any caller has a source, which waits for the file store (OB-3e).
5. **`initialise`'s source is the SHA-256 of the whole content written as one patch that adds it**, answer 57's text of the sorted canonical lines, on every entry it writes. It depends on the content alone, since the patch sorts its lines and holds no duplicate, and an auditor reproduces it from the fixture with the patch's encoding and any SHA-256 tool. The order-independent digest of staged content in `Imports.fs` was considered and not used. It is a sum modulo 2^256 of each line's SHA-256, an additive multiset hash, and by the literature on such hashes, not checked here, collisions can be found with far less work than for SHA-256 itself, which suits a check of what batches wrote and is weaker as the identity of a fixture. No standard tool computes it. Its advantage, being computed as batches stream, is not needed, since `initialise` already holds the whole content.
6. **The time's canonical text is XML Schema 1.1's for an `xsd:dateTime`**, the clock time at the host's offset, the fraction to the tick with no trailing zero and none where it is zero, and `Z` for a zero offset, never `+00:00` or `-00:00`. Options were seven digits always, as format 1 writes, which also gives one text for one value and differs from the canonical form a reader of XML Schema expects, and `+00:00` for zero, which rdflib writes (TSD-63) and XML Schema's canonical form does not.
7. **Offsets from -14:00 to +14:00 in whole minutes**, which is XML Schema 1.1's range and the framework's, and an instant from 1970 to the last a stamp holds, as before. The year written at an offset may be 1969 or 2286 for an instant at the ends.
8. **A pack digest is well formed when it is `obst:noPackPinned` or `sha256:` and 64 lower-case hex digits.** This commits OB-3 to one SHA-256 digest in one field for the release and Obrys's ontology version, where the sketch had two fields (answer 6). Options were any text within a bound, which no form chosen by OB-3 could break and which checks almost nothing, or a format 3 when OB-3 chooses.
9. **A profile is well formed when it is `obst:noProfileDeclared` or an http or https IRI of at most 512 characters that the store holds as written and that is outside the store's namespace.** The bound is a proposal. The namespace rule refuses the pack's coined value as a profile, which is the likeliest mistake.
10. **Replay refuses a format 1 entry after a format 2 entry**, naming its position, since no build writes one and a log that holds one was altered. The other option is reading the formats in any order.
11. **A format 1 entry's pack digest and profile are held to the same well-formed forms**, and a format 1 time must be in UTC.
12. **The door's check refuses as `MetadataRefused`**, which no caller can reach and which means a fault in the store.
13. **The time held compares the instant and the offset**, through a type of its own, since the framework's equality of a time compares the instant alone and would let a test pass with the offset lost.
14. **The epoch record's time in `Restore.fs` is left in UTC.** It is not commit metadata, and the record's form is review item T13.

## Proposed wording for TD-25's closure

"Closed 2026-12-08 by OB-3c7. Every entry `initialise` writes records in its provenance, as `source`, the SHA-256 of the whole content written as one patch, which depends on the content alone. Nothing compares it with a release's digest at the write, since none is known before OB-3i, and the digest is not authenticated (threat model T15 and T19)."
