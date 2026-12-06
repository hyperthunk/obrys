<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: a reversible IRI encoding at the store's boundary, with functions of our own, on dotNetRDF

**Run:** 2026-12-06, dotNetRdf.Core 3.5.2 (the in-memory `TripleStore`, Leviathan) and AngleSharp 1.11.0, .NET SDK 10.0.404 and runtime 10.0.15, Linux. Written by an agent.
**For:** TD-16 in the [technical debt register](../../docs/developer/technical-debt.md), following the [iri-as-written spike](../iri-as-written/README.md), which found that only a reversible encoding of our own (its M5) gave an IRI back as written, and that it showed through wherever SPARQL reads an IRI's text. This spike measures how far that encoding goes, and how far it goes with functions of our own in place of the engine's.

## Questions

Two options are measured, separately and together.

- **(a)** A reversible encoding at the boundary. An IRI is held as written where `System.Uri` gives it back unchanged and it does not start with the encoding's prefix. Any other IRI is held as the prefix followed by an encoding of its UTF-8 bytes. Every text that enters (Turtle, TriG, N-Quads, SPARQL queries and updates, the graph API) is rewritten, and every IRI that leaves is decoded.
- **(b)** Functions of our own for `STR`, `IRI`, `URI`, `ENCODE_FOR_URI` and the `xsd:string` cast, which decode a held IRI before reading its text and encode an IRI they make.

1. At every place SPARQL 1.1 observes or makes an IRI's text, is the answer right under (a), and under (a) and (b).
2. Can (b) be built, and does text substitution hold up against a custom expression factory or a rewrite of the algebra.
3. Can `ORDER BY`, `MIN` and `MAX` follow the code points of the IRI as written.
4. Do the inputs the iri-as-written probe refused go through: a base and relative IRIs, `\u` escapes, escapes in local names, prefixed names whose expansion needs encoding, and IRI-like text in comments and strings. Is rewriting at the tokeniser's spans sound, and what would a tokeniser of our own cost.
5. Can two IRIs collide, is the encoding injective and total over legal IRIs, which prefix can it use under the project's base, and what leaks.
6. What does it cost on a load of 100,000 triples, with 0, 10 and 100 percent of IRIs needing encoding.
7. Does a seeded property test find no silent wrong answer, and does it catch a seeded fault.

## Method

Three modes run the same cases. **Ships** is the engine as it ships. **A** rewrites text with the codec alone. **AB** also replaces the functions in (b). Each case has an oracle written from the specification, and each result is sorted as right, wrong, refused loudly (our rewriter refuses, or the engine raises), or raised.

- The codec is lower-case hex of UTF-8 under the placeholder prefix `https://example.org/as-written/`. Base32hex is tried as a shorter form. A second setting, every IRI held encoded, encodes every IRI but those in the namespaces the engine reads as datatypes or functions (XML Schema, RDF, the XPath functions, the SPARQL namespace and our own functions), so that typed literals, casts and `DATATYPE` keep working.
- The rewriter runs the engine's own tokenisers (Turtle W3C, TriG, N-Quads RDF 1.1, SPARQL 1.1) and cuts only at IRI and prefixed-name spans. It finds an IRI's span by its brackets, decodes `\u`, `\U` and local-name escapes itself, resolves a relative IRI against the base by RFC 3986 section 5.2, and writes every prefixed name out in full. Each cut is checked against the token's value, and a mismatch refuses the whole text.
- With (b), the keywords `STR`, `IRI`, `URI` and `ENCODE_FOR_URI`, and the XPath `encode-for-uri` and `xsd:string` cast IRIs before a `(`, are replaced at their spans by IRIs of our own functions, served by a custom expression factory registered globally. `IRI` carries the query's base inside its own function IRI. `GROUP_CONCAT`'s argument is wrapped in our `STR`.
- Data is loaded through TriG and holds an ASCII IRI, `café` written as `café`, an upper-case host, the percent-encoded spelling of `café` as a separate IRI, a predicate and a datatype outside ASCII, and two named graphs.

## Results

`results.txt` holds every row. The tables below group them.

### 1. Observation points

73 query points and 15 updates. "Where needed" is the codec's default, "every IRI" the order-keeping setting. The (a) column is the codec where needed.

| Points | Engine as it ships | (a) | (a)+(b), where needed | (a)+(b), every IRI |
|---|---|---|---|---|
| `STR`, `IRI()` and `URI()` of a string, `IRI()` of a relative string with `BASE`, `IRI()` of an IRI and of the URI form, `IRI(STR(?s)) = ?s` | wrong but `URI()`, relative `IRI()` and `IRI()` of an IRI | wrong but `IRI()` of an IRI and of the URI form | right | right |
| `STRSTARTS`, `STRENDS`, `CONTAINS`, `REGEX`, `REPLACE`, `SUBSTR`, `STRLEN`, `UCASE`, `LCASE`, `STRBEFORE`, `STRAFTER`, `CONCAT`, `MD5`, `ENCODE_FOR_URI` over `STR`, the `xsd:string` cast | wrong but `REGEX` and `LCASE` | wrong | right | right |
| `DATATYPE`, `STRDT` with a constant, `DATATYPE` = a constant | wrong but the comparison | right | right | right |
| `STR(DATATYPE)`, `STRDT` with `IRI()` | wrong on `STR(DATATYPE)` | wrong | right | right |
| `sameTerm`, `=` on two spellings, `!=`, `IN`, `isIRI` | wrong on `sameTerm` | right | right | right |
| `ORDER BY ?s` | wrong | wrong | wrong | right |
| `ORDER BY STR(?s)` | wrong | wrong | right | right |
| `MIN`, `MAX` | right | wrong | wrong | right |
| `ORDER BY` over `rdf:type` and another IRI | right | right | right | wrong |
| `GROUP_CONCAT` over `STR` and of an IRI | wrong | wrong | right | right |
| `SAMPLE`, `COUNT DISTINCT`, `GROUP BY ?s` | wrong | right | right | right |
| `VALUES`, `IF` and `COALESCE`, `BIND`, `EXISTS`, property paths (sequence, inverse, one or more) | wrong on `VALUES`, `IF` and two paths | right | right | right |
| `GRAPH ?g`, `GRAPH <g>`, `FROM`, `FROM NAMED` | wrong | right | right | right |
| `PREFIX` whose namespace the engine rewrites, `BASE`, `\u` in an IRI, an IRI in a string | right | right | right | right |
| `STR` in a projection, `GROUP BY` and `HAVING`, inside `EXISTS`, in a sub-query, split by a comment | wrong | wrong | right | right |
| type errors (`STRLEN`, `CONCAT`, `REGEX`, `ENCODE_FOR_URI` of an IRI, `<` on IRIs), `UUID`, a typed literal, a cast by its IRI, `DATATYPE` of a computed literal | right | right | right | right |
| `ASK`, the `CONSTRUCT` template, `DESCRIBE` | wrong | right | right | right |
| 13 updates (`INSERT DATA`, `DELETE DATA`, `DELETE WHERE`, `DELETE INSERT WHERE`, `WITH`, `USING`, `CLEAR`, `DROP`, `CREATE`, `COPY`, `MOVE`, `ADD`, `BASE`) | wrong | right | right | right |
| `STR` and `IRI()` in an update's `WHERE` | wrong | wrong | right | right |

`SERVICE` and `LOAD` send the held form, which no other party can read. The text sent is in `results.txt`. In every setting a held form that leaves the store is wrong, so a guard on outbound text is needed (question 5).

### 3. Ordering

The engine orders IRIs by their parsed components, scheme, user information, host, port as a number, then path, query and fragment, so even IRIs `System.Uri` leaves alone come out of code point order. On the engine as it ships, `ORDER BY` gives `http://b.example.org/`, `http://example.org:9/`, `http://example.org:10/`, `http://example.org/`, `http://example.org.uk/`, `http://a@z.example.org/`, where code point order is `http://a@z.example.org/`, `http://b.example.org/`, `http://example.org.uk/`, `http://example.org/`, `http://example.org:10/`, `http://example.org:9/`. `FILTER(?s < ?o)` on two IRIs is a type error, as SPARQL 1.1 has it.

Over 299 distinct generated IRIs, every pair, encoded text compared ordinally against the IRI as written by code point:

| Encoding | Pairs out of order | Length against the IRI as written |
|---|---|---|
| hex of UTF-8, lower case | 0 of 44551 | 2.05 |
| base32hex of UTF-8, lower case, no padding | 0 of 44551 | 1.65 |
| base64url of UTF-8 | 1994 of 44551 | 1.38 |
| percent-encoding of every byte but `A-Z a-z 0-9 - . _ ~` | 574 of 44551 | 1.61 |
| the IRI as written, as UTF-16 ordinal | 15 of 44551 | 1.00 |

The same 299 IRIs on the engine through the boundary:

| Held | `ORDER BY ?s`, rows out of place | `MIN` | `MAX` |
|---|---|---|---|
| hex, where needed | 273 of 299 | wrong | wrong |
| hex, every IRI | 0 of 299 | right | right |
| base32hex, every IRI | 0 of 299 | right | right |

### 4. Inputs

- Our resolution gives all 42 examples of RFC 3986 section 5.4. Through a Turtle load with `@base`, (a)+(b) gives 42 and the engine as it ships 39. The engine raises on `<g:h>`, gives `<//g>` as `http://g/`, and reads `<http:g>` as relative.
- An absolute IRI with dot segments, `<http://example.org/a/../b>`, is held as written. RFC 3986 section 5.2.2 would remove them. Which is right for an absolute IRI in Turtle is open.

| Input | Engine as it ships | (a)+(b) |
|---|---|---|
| Turtle, a base outside ASCII, a relative base, a base in SPARQL form | wrong | right |
| Turtle, a relative namespace | wrong | right |
| Turtle, `\u`, `\U` and an escaped ASCII character in IRIs | raised | right |
| Turtle, `\u` that makes a space or a `>` | wrong, percent-encoded | refused loudly |
| N-Quads, `\u` in a subject and a graph name | right | right |
| Turtle, escapes in local names | right | right |
| Turtle, a percent-encoding in a local name, upper hex | right | right |
| Turtle, a percent-encoding in a local name, lower hex (`ex:a%7e`) | raised | raised, the engine's tokeniser |
| Turtle, prefixed names whose expansion the engine rewrites, including `<http://example.org>` with `a` giving `http://example.orga` | wrong | right |
| Turtle, IRI-like text in comments and strings, CRLF, tabs, an astral character before an IRI | wrong | right |
| SPARQL, `\u` in an IRI, an escape in a local name, `STR` in a comment, a string and a variable name | right | right |
| SPARQL, a percent-encoding in a local name | wrong | right |
| SPARQL, a `\u` in a local name, or a code point escape outside a string or IRI, which section 19.2 reads before parsing | raised | raised, the engine's tokeniser |

### 5. Collisions and safety

- An IRI written under the prefix is itself encoded, so `https://example.org/as-written/687474…` written by a user is held apart from the held form of `café`. The store holds two triples and gives each back as written.
- Over 10,307 distinct generated IRIs, hex where needed, hex for every IRI and base32hex for every IRI each give 10,307 distinct held texts, 10,307 distinct nodes, 10,307 held forms stable under `System.Uri`, and 10,307 that decode to the IRI as written.
- Total over legal IRIs `System.Uri` refuses or changes, such as `http://example.org:99999/a`, `http:`, `http://[v7.x]/a`, `http://example.org:/a` and `http://ex%41mple.org/`, each held and given back. Text that is not an IRI, `%zz`, a space or a relative reference, is refused.
- Candidate prefixes under the project base, each with the held form of `café`. `https://www.nebularis.org/obrys/as-written/`, `https://www.nebularis.org/obrys/iri#`, `urn:x-obrys:iri:` and a mixed-case path are stable. `https://www.nebularis.org:443/obrys/x/` is not, since `System.Uri` drops the default port.
- The engine's N-Quads writer, given what the store holds, writes the held form. Read back through the boundary it becomes a third IRI. A guard that refuses outbound text holding the prefix finds it.

### 6. Cost

100,000 triples of Turtle, five a subject, subject and object IRIs outside ASCII in the share given. Median of three runs. Memory available stayed near 14.5 GB, so each step stayed under 60 percent of it.

| IRIs needing encoding | Held | Rewrite ms | Parse and load ms | Load on the engine as it ships ms | Decode every quad ms | Text grows | Heap held MiB | Heap as it ships MiB |
|---|---|---|---|---|---|---|---|---|
| 0 | where needed | 233 | 1519 | 1058 | 62 | 0 percent | 218 | 218 |
| 10 | where needed | 232 | 1054 | 872 | 61 | 14 percent | 219 | 220 |
| 100 | where needed | 428 | 1623 | 1408 | 99 | 140 percent | 232 | 238 |
| 0 | every IRI | 523 | 2275 | 1069 | 113 | 196 percent | 231 | 218 |

At 0 percent the rewritten text equals the input, so the gap between the two load columns is presumably variation between runs, not the encoding. The codec alone, over 100,000 IRIs, encodes an ASCII IRI in 185 ns and decodes it in 13 ns. Outside ASCII it takes 699 ns and 302 ns, and the held form is 86.8 characters against 26.9.

### 7. Property test

400 IRIs generated from seed 20261206 go through about seventeen doors each (loads, the graph API, query constants, `STR`, `IRI()`, prefixed names, escapes, updates), 6,544 checks in each setting.

| Run | Silently wrong | Refused loudly |
|---|---|---|
| (a)+(b), where needed | 0 | 23 |
| (a)+(b), every IRI | 0 | 23 |
| seeded fault `off`, the codec off | 1967 | |
| seeded fault `no-prefix-guard`, an IRI under the prefix not encoded | 146 | |
| seeded fault `forget-decode` | 3441 | |
| seeded fault `str-no-decode`, our `STR` reads the held form | 548 | |
| seeded fault `trust-token-value`, the rewriter trusts the token's value over its text | 0 | 63 |

The 23 refusals are all one engine defect, a lower-hex percent-encoding in a local name (`ex:as-written%7e`), refused by the Turtle and SPARQL tokenisers. Each fault exits 1, the last because the check that the only refusals are that defect fails.

## Answers

1. **Observation points.** (a) alone is right where the engine compares or returns terms: equality, `sameTerm`, `IN`, `DATATYPE`, `SAMPLE`, `COUNT DISTINCT`, `GROUP BY`, `VALUES`, paths, `GRAPH`, `FROM`, the query forms and the data updates. It is wrong wherever SPARQL reads an IRI's text or makes an IRI from text. (a)+(b) is right at every point but `ORDER BY ?s`, `MIN` and `MAX` where only some IRIs are encoded. With every IRI encoded those are right too, and the one residue is the order of an IRI in an exempt namespace, such as `rdf:type`, against an encoded one. `SERVICE` and `LOAD` are wrong in every setting.
2. **Building (b).** It builds, in about 94 lines for the functions and their factory. The factory is reached only by a function's IRI, so the keywords are replaced in the text at the tokeniser's spans, as the [extension function spike](../encode-for-uri-extension-function/README.md) found for `ENCODE_FOR_URI`. Text substitution reached every position here, `GROUP BY`, `HAVING`, sub-queries and updates included, where the [algebra rewrite](../encode-for-uri-algebra-rewrite/README.md) failed in `GROUP BY`, `HAVING` and `ORDER BY`. A factory alone cannot replace a keyword, and no algebra rewrite was tried here. The cost of text substitution is that it depends on the engine's tokeniser, whose spans are checked at each cut.
3. **Ordering.** The engine orders IRIs by components, and its ordering comparer is built inside the engine, so a comparer of our own cannot be put in its place. An encoding whose ordinal order is the order of the bytes, hex or base32hex, applied to every IRI, makes the engine's order the code point order of the IRIs as written, since every held form then shares a scheme, host and path prefix. Encoding only where needed leaves 273 of 299 rows out of place. The exempt namespaces stay out of order against encoded IRIs.
4. **Inputs.** Every input the iri-as-written probe refused now goes through, with three refused loudly by engine defects (a lower-hex percent-encoding in a local name, a `\u` in a local name, a code point escape outside strings and IRIs), and `\u` that makes an illegal character refused by our rewriter. Rewriting at the tokeniser's spans is sound only where each cut is checked. The tokeniser's positions are off for some punctuation and directives, and its value sometimes keeps an escape undecoded, so the rewriter finds the span by brackets and compares decoded text, and a seeded fault that trusts the value is refused loudly, not silently. A tokeniser of our own for Turtle, TriG, N-Quads and SPARQL lexing is a hypothesis of 400 to 600 lines, not built. Since the rewriter writes every prefixed name out in full, a tokeniser of our own that read the three forms the engine refuses would plausibly carry them past the engine's parser, which is a hypothesis not tried.
5. **Safety.** No collision was found. The encoding is injective, stable and reversible over 10,307 IRIs in every setting, and total over legal IRIs `System.Uri` refuses. An IRI under the prefix is encoded again, which keeps it apart. A prefix under the project base works if it has no default port. A held form leaks through any engine writer, `SERVICE` and `LOAD`, and read back it becomes another IRI, silently. A guard on outbound text finds it.
6. **Cost.** Rewrite costs about 230 ms per 100,000 triples where little is encoded, and about 430 to 520 ms where everything is. Loads cost 1.0 to 2.3 s. Decoding every quad costs 60 to 110 ms. The heap held differs by at most 13 MiB of about 220 to 240. Encoding every IRI roughly doubles the rewrite and the load against the engine as it ships, and triples the text.
7. **Property.** No silent wrong answer in 6,544 checks per setting, and every seeded fault fails the run.

## The art of the possible

This describes what the measurements allow. It decides nothing.

**Correct.** With every IRI held encoded, an IRI is given back as written at every door tried, two spellings stay two terms, every SPARQL 1.1 point that reads or makes an IRI's text answers by the IRI as written, and `ORDER BY`, `MIN` and `MAX` follow code point order. Relative IRIs resolve by RFC 3986, which the engine as it ships does not.

**Wrong, and how it shows.**

| Residue | Silent or loud |
|---|---|
| order of an IRI in an exempt namespace against an encoded IRI | silent |
| `ORDER BY ?s`, `MIN`, `MAX` if only some IRIs are encoded | silent |
| a held form leaving through an engine writer, `SERVICE` or `LOAD`, without the guard | silent, loud with the guard |
| a lower-hex percent-encoding in a local name, a `\u` in a local name, a code point escape outside strings | loud, the engine's tokeniser raises |
| `\u` that makes a space or `>` | loud, our rewriter refuses |
| a tokeniser span or value that disagrees with the text | loud, our rewriter refuses |
| dot segments in an absolute IRI kept | silent if the choice is wrong, open |
| a SPARQL feature the cases did not reach | unknown, hypothesis that it is silent |

**Code we would own.** About 450 lines measured: the codec 78, resolution 103, the rewriter 158, the functions 94, and a decode at each exit. A guard on outbound text would add some tens of lines. A tokeniser of our own, if wanted, is a further 400 to 600 lines by hypothesis.

**Risks**, each a hypothesis.

- The rewriter depends on the engine's tokenisers, and an upgrade that moves their spans or values would be refused loudly by the checks, not silently.
- Every function that reads an IRI's text must be ours. A built-in the replacement list misses, or a new one in an upgrade, would read the held form silently. A check that refuses a parsed query holding a built-in we have not replaced, as in the extension function spike, would make that loud.
- Every exit must decode. Any new exit, a writer, a result format or a log, is a place to leak.
- Everything held is longer, about 2 times for hex and 1.65 for base32hex, which costs in text and load time but measured little in heap here.

## Files

| File | Holds |
|---|---|
| `Codec.cs` | the encoding, its settings and seeded faults, the IRI check and code point comparison |
| `Resolve.cs` | RFC 3986 section 5.2 resolution and the decoding of escapes |
| `Rewrite.cs` | the rewrite of Turtle, TriG, N-Quads and SPARQL at the tokeniser's spans |
| `Functions.cs` | the functions of (b) and their factory |
| `Engine.cs` | a store in each mode, and the report |
| `Points.cs` | question 1 |
| `Ordering.cs`, `Inputs.cs`, `Safety.cs`, `Cost.cs`, `Property.cs` | questions 3 to 7 |
| `Program.cs` | the harness |
| `upstream-ntriples-writer.md` | a report for dotNetRDF on its writers' IRI output, not filed |

`results.txt`, `bin/` and `obj/` are generated and ignored.

## Run

```bash
mise exec -- dotnet run --project spikes/iri-encoding -c Release
mise exec -- dotnet run --project spikes/iri-encoding -c Release -- property fault=off
```

The first takes about 75 seconds, writes `results.txt` beside this file and ends with `DONE, 210 checks, every check passed`. The second runs the property test with a seeded fault, writes no file, and ends with a count of failed checks and exit code 1. The other faults are `no-prefix-guard`, `forget-decode`, `str-no-decode` and `trust-token-value`. A part can be run alone by naming it: `points`, `points-every-iri`, `ordering`, `inputs`, `safety`, `cost`, `property`, `property-every-iri`.

## Limits

- One engine version, the in-memory store and Leviathan. Another store or engine was not tried.
- The oracle for `GROUP_CONCAT` of an IRI is our reading, that the aggregate takes each value's string form. The oracle for `DESCRIBE` is the engine's default description.
- Generated IRIs come from one seed and a generator of our own. They cover ASCII, the BMP, astral characters, percent-encodings, ports, user information and IP literals, not every form RFC 3987 allows. `IsIri` checks the IRIREF production and percent-encodings, not all of RFC 3987.
- Cost was measured on one machine, three runs each.
- The prefix is a placeholder.
