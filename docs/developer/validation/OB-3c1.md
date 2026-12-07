<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3c1: Validation Pack

**Slice:** OB-3c1, in the [sketch of OB-3c](../sketches/ob-3c-log-of-changes.md), sections 3, 8 and 9.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answers 30, 35, 40, 41, 43, 44, 45, 57 and 61, with [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md) and [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md).
**Run:** 2026-12-07, Linux x64 with 4 cores, .NET SDK 10.0.404 and runtime 10.0.15, on a tree with every `bin` and `obj` outside `spikes/` deleted, at commit `830608d`. Authored by an agent in autonomous mode, so each result below was read in full.

## Commands and results

| Command | Result |
|---|---|
| `mise exec -- dotnet restore --locked-mode` | Restored every project, no `NU19xx` report and no audit finding. |
| `mise exec -- dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors, 18.0 s. |
| `mise exec -- dotnet test -c Release --no-build` | Passed. 999 tests, 0 failed, 0 skipped, 34.5 s. |
| `mise exec -- dotnet run --project spikes/patch-codec -c Release` | Ran to the end, every result checked, figures below. |
| the `git grep` for the terms that must not be published | Printed nothing. |

| Test project | Tests | Before |
|---|---|---|
| Obrys.Store.Tests | 807 | 766 |
| every other project | 192 | 192 |

The suite held 958 before the slice. The 41 new tests are in `CanonicalTests.fs` and `PatchTests.fs`, each property in both tiers where it takes a generated case.

## What was built

| Path | Holds |
|---|---|
| `src/Obrys.Store/Canonical.fs` | `LogIri`, `LogLiteral`, `LogObject` and `LogQuad`, whose values have passed the acceptance checks. `acceptIri`, `acceptLiteral`, `acceptObject` and `acceptQuad` with their refusals. `heldAsWritten`, the predicate `Datasets.parserStable` used, moved here. `line` and `readLine`, the canonical line and its reader |
| `src/Obrys.Store/Patch.fs` | `Patch`, with `create`, `ofQuads`, `inverse`, `checkAgainst` and `apply`. `encode`, `text`, `read` and `digest`. `seal` and `unseal`, an entry's patch over the existing gzip of `LogCompression` |
| `tests/Obrys.Store.Tests/Datasets.fs` | the `Log` generators, from the datasets' vocabulary less blank nodes, the default graph and IRIs the engine would rewrite, with lexical forms between U+E000 and U+FFFF beside astral ones, a case of a set and a patch over it, its shrinker, and candidate IRIs for the engine check. The datasets' generators are unchanged |
| `spikes/patch-codec` | the measurement below |

Both modules are internal, and `SurfaceTests` passes unchanged.

**The mapping onto LATTICE's encoding.** LATTICE's contract fixes canonical lines of triples and frames content parts inside its request digest, `enc([kind, target, expected, part1, part2, ...])`, each part `enc` of its lines. A line here is LATTICE's triple line with the graph's IRI written before the full stop, `<s> <p> o <g> .`, which is the N-Quads form. The stored text is `enc([enc(added lines), enc(removed lines)])`, the content parts alone without kind, target or expected position, and the digest is SHA-256 of its UTF-8 bytes in lower-case hex. Lines carry no line break, as LATTICE's do.

## The done condition

| Law | Shown by |
|---|---|
| read of write is identity, and write of read is identity on canonical text | `PatchTests`, both tiers |
| the reader refuses every non-canonical variant, naming part, line and offset | mutation of generated canonical text, both tiers, with sixteen crafted lines, swapped and repeated lines, an in-place dropped graph and blank subject, and five breaks of the framing. A property that any text one character from canonical is refused or is itself canonical. An example for each fault of a line in `CanonicalTests` |
| sort order equals byte order | the tuple-encoding property, both tiers, and a property over strings with characters between U+E000 and U+FFFF and astral ones |
| digest stable under permutation and repetition | text and digest equal for the parts given shuffled, reversed and again |
| the rules against a model | a model over a set with faults put in, both tiers, and `apply` then `inverse` restoring the set |
| the acceptance checks agree with the engine | accepted candidate IRIs written through `addTriples`, `loadTurtle` and `runUpdate` come back as many quads as IRIs and each as written. A sample shows both verdicts in hundreds |
| the text is LATTICE's | three texts and digests pinned, the digests taken by another tool |

## Seeded faults

Each was applied to the committed tree at `000db2f`, the store's suite was run, and the tree was restored.

| # | Seeded fault | Caught by |
|---|---|---|
| f01 | lines sorted by UTF-16 code units | 6 tests, the order property and the pinned texts among them |
| f02 | a quote left unescaped | 8 tests, the round trip in both tiers |
| f03 | a tab escaped | 8 tests, the round trip in both tiers |
| f04 | the digest taken over the compressed bytes | the seal property, both tiers |
| f05 | the patch rules not checked | the model, ordinary tier |
| f06 | a duplicate line accepted by the reader | the mutation property, both tiers |
| f07 | an out-of-order line accepted by the reader | the mutation property, ordinary tier |
| f08 | a language tag not made lower case | 10 tests |
| f09 | `xsd:string` written explicitly | 10 tests |
| f10 | the acceptance check without the engine's form | 4 tests, the engine agreement among them |
| f11 | a length counted in UTF-16 code units | 10 tests |
| f12 | the reader's comparison of a line with its quad's line removed | nothing, since the grammar refuses every variant first. Kept as a guard |
| f13 | an empty patch allowed | 3 tests |
| f14 | `inverse` gives the patch back | 3 tests |
| f15 | a length with a leading zero accepted | the mutation property, ordinary tier |
| f16 | the forbidden characters of an IRI not checked | 2 tests |

f05, f07 and f15 were caught in one tier of two in this run. Each is caught by a generated case that arises often enough in the ordinary tier and was not drawn among the large tier's four cases.

## Measurements

From `spikes/patch-codec`, one run, medians. Fuller notes in the [spike's README](../../../spikes/patch-codec/README.md).

| Step | 5,000 quads, 0.84 MiB | 500,000 quads, 86.3 MiB |
|---|---|---|
| make the patch, accept and sort | 27.0 ms, 185,000 quads/s | 2,305 ms, 217,000 quads/s |
| write the text | 0.59 ms, 8.5 million quads/s | 54.8 ms, 9.1 million quads/s |
| digest | 0.59 ms | 98.3 ms |
| read the text back | 18.4 ms, 272,000 quads/s | 3,489 ms, 143,000 quads/s |
| seal and unseal | 5.7 ms and 16.7 ms | over the 16 MiB ceiling, not run |

## Records changed

- `spikes/README.md` has the row for `patch-codec`.
- The status board, OB-KDR-008 and the threat model are unchanged. The slice adds no way in and no store.

## What could not be shown

- **Windows and the workflow.** Not run.
- **LATTICE's vectors.** Not run through the serialiser, since no LATTICE tree is fetched yet (OB-3). The rules were read from LATTICE's persistence contract and nothing was copied.
- **f12.** Not caught, as above.
- **`vyd misses --near`** reported a near answer from this slice on canonical lines, their tuple encoding and the digest, which a standard or a decision indexed for the patch's form would carry.

## Decisions to ratify

Each is the smallest reversible reading where the records were silent.

| Choice | Options |
|---|---|
| a quad's line is LATTICE's triple line with `<g>` before the full stop | keep, or another place for the graph |
| the stored text frames the two parts alone, with no kind, target or expected position | keep, or LATTICE's whole request digest with values coined for an entry |
| a length is decimal with no leading zero, refused otherwise | keep, or accept any digits |
| delete, U+007F, is a forbidden character of an IRI, as LATTICE's text names control characters though its verifier forbids only U+0000 to U+0020 | keep, or follow the verifier. The engine check refuses it either way |
| a language tag must match N-Quads' `LANGTAG` and is made lower case on acceptance | keep, or refuse a capital at acceptance as the reader does |
| a tag with a datatype other than `rdf:langString` is refused, where LATTICE's verifier writes the datatype and drops the tag | keep, or follow the verifier |
| a duplicate in a caller's part is refused, where LATTICE's canonical form drops it | keep, or drop it. The stored text is the same either way |
| a NUL in a literal is written as itself, as LATTICE's rule has it, since the patch is stored as gzip bytes | keep, or refuse it as the metadata does (answer 61) |
| `seal` and `unseal` in `Patch`, composing gzip and the digest | keep, or move them to OB-3c3 |
| the spike compiles the store's source files rather than an `InternalsVisibleTo` | keep, or a friend assembly |
