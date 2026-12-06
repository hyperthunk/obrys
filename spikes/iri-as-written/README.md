<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: holding an IRI as written at every door of the store on dotNetRDF

**Run:** 2026-12-06, dotNetRdf.Core 3.5.2 (the in-memory `TripleStore` and `InMemoryDataset`, Leviathan), .NET SDK 10.0.404 and runtime 10.0.15, Linux. Written by an agent.
**For:** TD-16 in the [technical debt register](../../docs/developer/technical-debt.md), answer 35 of [OB-KDR-008](../../docs/architecture/decisions/OB-KDR-008-storage-log-of-changes.md), and the check of the log's line form that answer 30 leaves open.

## Questions

1. Can the store hold an IRI exactly as written at every door, a Turtle load, `INSERT DATA`, `DELETE DATA`, a query's constants, a query's results (SELECT bindings, CONSTRUCT, the enumeration of quads), and inside a graph, where two spellings must be two nodes. If so, by which mechanism, at what cost and with what limits.
2. Does the line form of a log entry's patch, `+|- s p o g .` in [log-schema](../log-schema/README.md), meet LATTICE's rules for patches and digests, and what would have to change.

## Method

Part A reads the library source, in a clone of the dotNetRDF repository at the tag `v3.5.2`, which `git describe --tags` prints in that clone. Every path below is under `Libraries/dotNetRdf.Core/`. Part B runs code on the 3.5.2 package. A dataset is made as `Obrys.Store` makes one, and a spelling is read back as the store's `toTerm` reads it, `Uri.OriginalString`.

Each of 19 IRIs is taken through each door. The table holds a control, an IRI outside ASCII in its path, its query and its fragment, an upper-case host, an upper-case scheme, `:80` on `http`, `:443` on `https`, `/a/../b`, `/./`, a percent-encoding in lower and in upper hex, a percent-encoded unreserved character (`%7E`), an empty path, a fragment, a percent-encoded space, a `urn:` IRI in mixed case and one outside ASCII, and a `mailto:` IRI with an upper-case host. Every IRI is under `example.org`.

Five mechanisms are tried.

| | Mechanism |
|---|---|
| M1 | a factory of our own as `UriFactory.Root` and as the graph's `UriFactory`, and interning off |
| M2 | `UriCreationOptions.DangerousDisablePathAndQueryCanonicalization`, in that factory and on nodes the graph API makes |
| M3 | a handler of our own under the Turtle parser, and the Turtle tokeniser's token text |
| M4 | a subclass of `UriNode` that compares, hashes and orders by the text as written |
| M5 | a reversible encoding of our own at the store's boundary. An IRI that `System.Uri` gives back unchanged is left alone. Any other IRI, and any IRI under the encoding's own prefix, is held as that prefix followed by the lower-case hex of its UTF-8 bytes. Turtle and SPARQL text is rewritten at the spans the engine's tokeniser reports, as the [extension function spike](../encode-for-uri-extension-function/README.md) replaces `ENCODE_FOR_URI`, and every IRI is decoded on the way out |

The probe's prefix is `https://example.org/as-written/`, a placeholder. A real one would be a namespace of our own, which is a decision.

## Part A, what the source says

- **Every parser rewrites before any hook.** The Turtle parser resolves an IRI token with `ParserHelper.TryResolveUri` (`Parsing/ParserHelper.cs:92`), the SPARQL query parser with `TryCreatePatternItem` (`Parsing/SPARQLQueryParser.cs:3830`) and the update parser at `Parsing/SparqlUpdateParser.cs:1094`. Each calls the static `Tools.ResolveUri`, which returns `new Uri(...).AbsoluteUri` for an absolute IRI (`Core/Tools.cs:126` to `:130` and `:157`). Only then is the factory asked for a `Uri` and the handler for a node. Prefixes and the base are made the same way (`Parsing/TurtleParser.cs:381`, `:407`).
- **The factory keeps what it is given.** `CachingUriFactory.Create` makes `new Uri(uri)` from the string it receives (`Core/CachingUriFactory.cs`), so `OriginalString` is the text the parser passed, already rewritten. `UriFactory.Root` is a public static field (`Core/UriFactory.cs:40`).
- **Node equality, hashing and order use the URI form.** A URI node's hash is that of `AbsoluteUri` (`Core/BaseUriNode.cs:55`). `Equals` calls `EqualityHelper.AreUrisEqual` (`Core/BaseUriNode.cs:101` to `:111`), which compares the scheme and host ignoring case, the port as a number, and `PathAndQuery` and `Fragment`, both escaped forms (`Core/EqualityHelper.cs:60` to `:81`). `CompareTo` calls `ComparisonHelper.CompareUris` on the same components (`Core/BaseUriNode.cs:303`, `Core/EqualityHelper.cs:252`). The graph's indexes key on `FastVirtualNodeComparer`, which ends in `x.CompareTo(y)` for URI nodes (`Core/TripleComparers.cs:38`, `:138`). `ToString` is `AbsoluteUri` (`Core/BaseUriNode.cs:211`). None of these members is sealed, so a subclass may override them.
- **The N-Triples writer has a form of its own.** `NTriplesFormatter.FormatUri` writes `Uri.ToString()`, which unescapes percent-encodings, with fixes for a trailing `/` and `/#`, and then escapes each character outside ASCII as `\u` (`Writing/Formatting/NTriplesFormatter.cs:271` to `:292`). So `…/caf%C3%A9` is written `<…/caf\u00E9>`, which a reader reads as `…/café`, another IRI. The writer also writes `^^xsd:string` on a simple literal.

## Part B, results

### Each IRI on the engine as it ships, and through the boundary

"as written" is the IRI as written, "URI form" is `System.Uri`'s `AbsoluteUri`, and "escaped, as written" is a `\u` escape that reads back as the IRI as written. The engine's Turtle load, `INSERT DATA`, CONSTRUCT template and `STR()` gave the same answer on every row, so they are one column. So did M1's factory in every column, M3's handler, and interning off, each "URI form" exactly where the third column differs from the second. The graph API and a SELECT binding of what it held gave "as written" on every row.

| IRI | as written | `AbsoluteUri` | with the option (M2) | engine's parsers and `STR()` | N-Triples writer | one node with the URI form | through the boundary (M5) |
|---|---|---|---|---|---|---|---|
| control | `http://example.org/plain` | unchanged | as written | as written | as written | one spelling | as written |
| non-ASCII path | `http://example.org/café` | `…/caf%C3%A9` | as written | URI form | escaped, as written | yes | as written |
| non-ASCII query | `http://example.org/find?q=été` | `…?q=%C3%A9t%C3%A9` | as written | URI form | escaped, as written | yes | as written |
| non-ASCII fragment | `http://example.org/a#é` | `…/a#%C3%A9` | as written | URI form | escaped, as written | yes | as written |
| upper-case host | `http://EXAMPLE.org/a` | host lowered | URI form | URI form | URI form | yes | as written |
| upper-case scheme | `HTTP://example.org/a` | scheme lowered | URI form | URI form | URI form | yes | as written |
| `http` and `:80` | `http://example.org:80/a` | port dropped | URI form | URI form | URI form | yes | as written |
| `https` and `:443` | `https://example.org:443/a` | port dropped | URI form | URI form | URI form | yes | as written |
| `/a/../b` | `http://example.org/a/../b` | `…/b` | as written | URI form | URI form | yes | as written |
| `/./` | `http://example.org/./a` | `…/a` | as written | URI form | URI form | yes | as written |
| lower hex | `http://example.org/caf%c3%a9` | `…/caf%C3%A9` | as written | URI form | `…/caf\u00E9`, another IRI | yes | as written |
| upper hex | `http://example.org/caf%C3%A9` | unchanged | as written | as written | `…/caf\u00E9`, another IRI | one spelling | as written |
| `%7E` | `http://example.org/%7Eme` | `…/~me` | as written | URI form | URI form | yes | as written |
| empty path | `http://example.org` | `…org/` | as written | URI form | as written | yes | as written |
| fragment | `http://example.org/a#Part` | unchanged | as written | as written | as written | one spelling | as written |
| space | `http://example.org/a%20b` | unchanged | as written | as written | as written | one spelling | as written |
| `urn:`, mixed case | `urn:example:Thing` | unchanged | as written | as written | as written | one spelling | as written |
| `urn:`, non-ASCII | `urn:example:café` | `urn:example:caf%C3%A9` | as written | URI form | escaped, as written | yes | as written |
| `mailto:` | `mailto:someone@EXAMPLE.org` | host lowered | URI form | URI form | URI form | yes | as written |

"One node with the URI form" means that the IRI as written and its URI form, both made by the graph API, were `Equals`, had one hash and compared as 0, a graph holding both held one triple, in the first spelling, and a lookup by either found it. On the engine as it ships a SELECT constant and a `DELETE DATA` in either spelling found and removed a triple the graph API held as written. With the encoding off, 21 of the 378 pairs of the 28 distinct texts in the table were one node, for example `HTTP://example.org/a`, `http://EXAMPLE.org/a`, `http://example.org:80/a` and `http://example.org/./a`.

"Through the boundary" holds at every door tried, Turtle load, `INSERT DATA`, a CONSTRUCT template, a SELECT constant, a SELECT binding and `DELETE DATA`. Where the URI form differs from the IRI as written, a constant in the URI form found no row, a `DELETE DATA` in the URI form removed nothing, and the two spellings were held as two triples. The 28 texts encode to forms `System.Uri` leaves alone, no two are one node, and each decodes to the text it came from.

### The mechanisms

| | Rewrites it prevents | At which doors | Equality and lookup | What breaks | Our code |
|---|---|---|---|---|---|
| graph API as it ships | all four, as `Uri.OriginalString` | `addTriples` in, the enumeration of quads and a SELECT binding out | the URI form. Two spellings are one node and the first written is kept. A constant or `DELETE DATA` in either spelling hits it | `STR()` gives the URI form, and the N-Triples writer a third form | none |
| M1 factory, interning off | none | none | unchanged | nothing, and nothing gained. The factory is asked for the URI form at the Turtle load, `INSERT DATA` and a query's constant | about 10 lines |
| M2 the option | outside ASCII, dot segments, hex case, an unreserved escape and an empty path, on a `Uri` made from the text as written. Not host case, scheme case or a default port | none of the parsers, for M1's reason | a node made with the option is not equal to the same IRI made without it for each IRI the option keeps apart, and for the plain fragment `…/a#Part` as well, so a query's constant, made without it, finds none of them | the equality between nodes from the graph API and from the parsers | about 10 lines |
| M3 handler and tokeniser | the handler none, since it receives the URI form. The tokeniser's token holds the text as written on every row | Turtle only, and only with a Turtle reader of our own over the tokeniser. The SPARQL parsers have no handler | still the URI form, so two spellings stay one node | not built. It is a Turtle grammar of our own, and leaves SPARQL as it is | hypothesis, several hundred lines |
| M4 subclass | none at the parsers | a node of ours, made by the graph API | two spellings are two nodes, and a lookup by a node of ours finds its own. A node of the engine's, as written or in the URI form, finds none, and a SELECT constant finds none | equality is not symmetric. `engine.CompareTo(ours)` is 0 and `ours.CompareTo(engine)` is not, and `Equals` likewise, so an index holding both kinds is inconsistent. Every node the parsers and the evaluator make is the engine's | about 12 lines, unusable without replacing every node the parsers make |
| M5 the boundary | all four, at every door tried | Turtle load, `INSERT DATA`, `DELETE DATA`, a query's constants, `VALUES`, a CONSTRUCT template, SELECT bindings, a graph name, a datatype IRI, a prefixed name over a namespace the engine would rewrite | as written | whatever reads an IRI's text inside SPARQL, listed below | 83 lines for the codec and the rewriter, and a decode on each way out |

### Where the encoding shows through, M5

Run with `http://example.org/café` and `http://example.org/plain` held through the boundary.

| Case | Result |
|---|---|
| `FILTER(STRSTARTS(STR(?s), "http://example.org/"))` | plain only |
| `FILTER(REGEX(STR(?s), "caf"))` | none |
| `STRLEN(STR(?s))` for café | 79 |
| `FILTER(?s = IRI("http://example.org/café"))` | none, since `IRI()` of a string makes the URI form at run time |
| `FILTER(?s = <http://example.org/café>)` | café, since the constant is rewritten |
| `isIRI(?s)` for café | true |
| `DATATYPE(?o)` of a literal typed `…/dt/é` | the encoded IRI, which the boundary decodes on the way out |
| `ORDER BY ?s`, with `…/zz` also held | plain, zz, café. The engine as it ships gives café, plain, zz |
| an IRI inside a string literal | left alone |
| `@base` and a relative IRI | refused by the probe |
| an IRI written with a `\u` escape in SPARQL | refused by the probe's span check |

## Answer

Not achievable inside dotNetRDF 3.5.2 by a setting, a factory, a handler or a node type. Every parser turns an IRI token into `AbsoluteUri` in a static helper before any hook is called, and node equality, hashing and order compare the URI form, so even the graph API, which keeps the text as written, makes two spellings one node.

Achievable at the store's doors by M5, a reversible encoding of our own at the boundary, at a cost of about 80 lines for the codec and the rewriter in the probe and a decode wherever an IRI leaves the store. Every door tried gave back the IRI as written, and two spellings were two IRIs. Its limits, as run:

- SPARQL that reads an IRI's text sees the encoding for an IRI that `System.Uri` would rewrite, `STR()` and everything over it, such as `STRSTARTS`, `REGEX` and `STRLEN`. By the same route `ENCODE_FOR_URI(STR(?s))` would encode the encoding, which is a hypothesis, not run.
- `IRI()` or `URI()` of a string at run time makes the URI form, which matches no encoded IRI.
- `ORDER BY` over IRIs puts an encoded IRI after the others.
- An encoded IRI is about twice as long plus the prefix, so memory and the log grow for such IRIs alone.
- The probe refuses a base, a relative IRI, a `\u` escape inside an IRI and an escape in a local name. A store would need to resolve or refuse each, which is more code (hypothesis, tens of lines).

Whether these limits meet answer 35 is for the maintainer. The options we see, none settled:

1. M5 with the limits above recorded, and its namespace chosen.
2. M5 with `STR`, `IRI` and `URI` replaced by functions of ours that decode and encode, as `ENCODE_FOR_URI` is replaced today. Not tried. Ordering would remain.
3. A change to dotNetRDF, `Tools.ResolveUri` returning the text as written and URI nodes compared, hashed and ordered by it, offered upstream under BL-06. Not tried, and the size of the change in the evaluator is not known.
4. Another engine.
5. TD-16's other route, a refusal of any IRI the parsers rewrite.

## Limits of the probe

- One engine version, in memory, on one platform. `TriG`, N-Quads, `DELETE INSERT WHERE` templates, property paths and the SPARQL results formats were not tried through the boundary.
- The rewriter's cost per query was not measured.
- The probe takes answer 35 literally for an absolute IRI with dot segments. Whether Turtle and SPARQL resolution should remove them from an absolute IRI as written is a question we have not settled, and implementations may differ (hypothesis).

## The log's line form against LATTICE's rules

Read in a checkout of LATTICE, with `graph:ask` and the documents its answers name. Nothing was changed there.

**What LATTICE says.**

- ADR-A143, decision 1: a digest of RDF content is SHA-256 over the RDFC-1.0 canonical N-Quads of the content, in lower-case hex. Decision 2: the layer that stores a digest names which triples form the content.
- ADR-A132, its notes on the caller library: canonical N-Triples escape only backslash, quote, line feed and carriage return, write `xsd:string` plain, keep a typed literal's lexical form and lower-case a language tag, and lines sort by their UTF-8 bytes. A request digest nests each content part, each the sorted canonical lines of that part.
- The Persistence README, its patch log: a write's added and removed triples are two sets, computed by the caller against the state it read, disjoint, the removed ones in the old state and the added ones not, and the new state the old less the removed plus the added. A digest of a change is the asserted lines then the retracted lines. No blank node is written, since a reparse would make a new one.
- The identity guide, section 8.1: hash the RDFC-1.0 canonical N-Quads without normalising terms. Section 8.2: never canonicalise only for the hash while storing the terms as written.
- The patterns guide, section 20.2: RDF Patch is the wire form if a patch log is exported.

**Whether `LogPatch.cs` meets them.** It does not, in five places.

| Rule | `LogPatch.cs` and `Terms.cs` in log-schema | What would change |
|---|---|---|
| a term as held, with no normalisation | an IRI is written as `AbsoluteUri` (`Terms.Canon`), the URI form, which also breaks answer 35 | write the IRI as held, `OriginalString`, or the decoded text under M5 |
| canonical escapes | no escape at all, and `Terms.Next` would misread a literal holding a quote | escape backslash, quote, line feed and carriage return, and read them back |
| order | lines in the order of the entry's operations, adds and removes mixed | each part sorted by UTF-8 bytes, the added lines then the removed |
| the digest | SHA-256 of the whole text, stored as bytes | SHA-256 in lower-case hex over the parts as LATTICE nests them, or over RDFC-1.0 N-Quads of each part. Which, and which triples form the content, is ours to name (ADR-A143, decision 2) |
| the patch rules | not checked. An entry may add and remove one quad | the two sets disjoint, each removed quad present before the entry and each added one absent |

Three further points are open rather than broken. The line always has four terms, so the default graph has no spelling, where canonical N-Quads leave the graph out. Blank nodes do not occur in the spike's data, and the store accepts them today, where LATTICE writes none in a payload, so the store would refuse or skolemise them before they reach the log. The `+` and `-` markers are not RDF Patch's `A` and `D`, which matters only for an export. That RDFC-1.0 writes an IRI unchanged is our reading of the specification, not checked in this run.

## Files

| File | Content |
|---|---|
| `Engine.cs` | the IRIs, a dataset as the store makes one, the report |
| `Doors.cs` | `System.Uri` on each IRI and each door on the engine as it ships |
| `Mechanisms.cs` | M1 to M4 |
| `Boundary.cs` | M5, the codec, the rewriter, its doors and its limits |
| `Program.cs` | the harness |

`results.txt`, `bin/` and `obj/` are generated and ignored.

## Run

```bash
mise exec -- dotnet run --project spikes/iri-as-written -c Release
mise exec -- dotnet run --project spikes/iri-as-written -c Release -- fault
```

The first takes a few seconds, writes `results.txt` beside this file and ends with `DONE, 60 checks, every check passed`. The checks are those of M5, that the encoding is stable, that no two held forms are one node, that each round-trips, and that every door gives the IRI as written. The second turns the encoding off as a seeded fault, writes no file, and ends with `30 of 60 checks failed` and exit code 1.
