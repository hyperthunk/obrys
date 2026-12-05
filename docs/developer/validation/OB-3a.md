<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-3a: Validation Pack

**Slice:** OB-3a, in the [foundations plan](../plans/foundations.md).
**Decisions:** [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md), with [OB-KDR-003](../../architecture/decisions/OB-KDR-003-web-layer-and-language-boundary.md) and its addendum, and [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md).
**Run:** 2026-12-05, Linux x64, .NET SDK 10.0.404, on a tree with every `bin` and `obj` deleted. Authored by an agent in autonomous mode, so each result below was read in full. `vyd` did not run in this session (its Python package failed to import), so the status record was edited by hand.

## Commands and results

| Command | Result |
|---|---|
| `dotnet restore --force-evaluate` | Restored all ten projects, no warning. Eight lock files changed (see below). |
| `dotnet restore --locked-mode` | Restored all ten projects, no `NU19xx` report. |
| `dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet test -c Release --no-build` | Passed. 599 tests, 0 failed, 0 skipped. Run twice with the same totals. |
| the contract's `git grep` for the terms that must not be published, over tracked and untracked files | Printed nothing. |

Counts per test project, each run with `dotnet test --project tests/<project> -c Release --no-build`:

| Test project | Framework | Tests | Passed |
|---|---|---|---|
| Obrys.Domain.Tests | Expecto, FsCheck 3 | 6 | 6 |
| Obrys.Store.Tests | Expecto, FsCheck 3 | 570 | 570 |
| Obrys.Application.Tests | Expecto, FsCheck 3 | 13 | 13 |
| Obrys.Publication.Tests | MSTest | 3 | 3 |
| Obrys.Web.Tests | MSTest | 7 | 7 |

Obrys.Store.Tests held 4 tests before. A property runs 200 generated cases (`propertyConfig`), and a property that runs a query runs 60 (`enginePropertyConfig`), since each builds a dataset.

## Packages

`dotNetRdf.Core` 3.5.2 is referenced by `src/Obrys.Store` alone. `Directory.Packages.props` gives central versions for `dotNetRdf.Core` 3.5.2 and `AngleSharp` 1.11.0, and sets `CentralPackageTransitivePinningEnabled`. No other package and no test package was added.

Packages the lock file of `Obrys.Store` resolves for it, read from the file.

| Package | Resolved | Kind in the lock file |
|---|---|---|
| dotNetRdf.Core | 3.5.2 | Direct |
| AngleSharp | 1.11.0 | CentralTransitive, where `dotNetRdf.Core` asks for 1.4.0 |
| HtmlAgilityPack | 1.12.4 | Transitive |
| Newtonsoft.Json | 13.0.4 | Transitive |
| VDS.Common | 3.0.1 | Transitive |
| System.Reflection.TypeExtensions | 4.7.0 | Transitive |
| Microsoft.Extensions.Configuration, .Abstractions, .Primitives | 10.0.8 each | Transitive |
| System.Configuration.ConfigurationManager, System.Diagnostics.EventLog, System.Security.Cryptography.ProtectedData | 10.0.8 each | Transitive |

These are the packages OB-KDR-006 names, with AngleSharp at 1.11.0 where the package alone would resolve 1.4.0. AngleSharp is 1.11.0 in every lock file that lists it, eight of them. The audit reported nothing for any of them.

Lock files changed, eight of ten.

- Source projects: `Obrys.Store`, and `Obrys.Application`, `Obrys.Publication` and `Obrys.Web`, which reach it through `Obrys.Application`. `Obrys.Domain` did not change.
- Test projects: `Obrys.Store.Tests`, `Obrys.Application.Tests`, `Obrys.Publication.Tests` and `Obrys.Web.Tests`. `Obrys.Domain.Tests` did not change.
- The pin makes `dotNetRdf.Core` appear as `CentralTransitive` in every lock file that reaches the store, so a check on the lock files cannot tell who references it. The layer check reads project files for that reason.
- `Obrys.Web` and its tests gain fewer packages than the others, since the web framework supplies `Microsoft.Extensions.*` and `System.Diagnostics.EventLog`.

## What was built

| File | Lines | Holds |
|---|---|---|
| `src/Obrys.Store/EncodeForUri.fs` | 125 | the encoding, the function as an `ISparqlExpression`, its factory, the one registration and a count of registered factories |
| `src/Obrys.Store/Replacement.fs` | 125 | the replacement at the spans the engine's tokeniser reports, each span compared before it is cut |
| `src/Obrys.Store/Check.fs` | 154 | the check, with `SERVICE` and `LOAD` |
| `src/Obrys.Store/SparqlEngine.fs` | 219 | the one entry point, the terms and results in our own types, and the probe of the engine's own function |
| `tests/Obrys.Store.Tests` | 2 820 | every file of the project, of which `SpikeCases.fs` is 1 867 lines of translated data and the rest are the tests below with their harness and generators |

The engine module is `internal`, and `Obrys.Store.Tests` sees it through `InternalsVisibleTo`. `AssetStore.fs` and its tests are as they were. The public surface of `Obrys.Store` did not change, and `NullabilityTests` still passes.

- **The function** was at an IRI in the `urn` scheme when this pack was run, and is now at `https://www.nebularis.org/obrys/fn#encode-for-uri` (see the choices below). It encodes as UTF-8 and keeps A-Z a-z 0-9 - _ . ~. It returns a simple literal, and raises `RdfQueryException` for an argument that is not a plain, `xsd:string` or language-tagged literal, which is how the engine learns an expression has no value. Its `Variables` are its argument's.
- **Registration** takes a lock of our own and runs once. Every entry point calls it first, so no caller has to remember to.
- **The check** reports each hit with a reason and a path, and refuses the built-in in both forms, an unknown function, a `CALL` of a built-in IRI, a `CALL` whose function is computed, a `SERVICE` and a `LOAD`. It walks projections, the WHERE pattern, GROUP BY, HAVING, ORDER BY, BIND, LET, FILTER, sub-queries, EXISTS and NOT EXISTS, aggregate arguments, and an update's WHERE pattern.
- **The entry point** has `runQuery`, `runUpdate`, `inspectQuery` and `inspectUpdate` (parse and check text as it stands), `replaceCalls`, `quads`, and `upstreamEncodeForUri`. Each returns a `Result` whose error is `ParseFailed`, `NotReplaced`, `Refused` or `EvaluationFailed`. No engine type is in a signature, and a variable that is not bound is absent from its row.
- **The engine returns null in two places the source does not annotate.** The engine's own `ENCODE_FOR_URI` gives a literal whose text is null. The entry point turns that into `EvaluationFailed`, and our function raises a type error for it, so it never passes for a value. The probe reads it as an absent option. A literal's language and datatype, a graph's name and a token's value are read as options where they enter.

## The tests

| File | Holds |
|---|---|
| `SpikeCaseTests.fs`, `SpikeCases.fs` | the 262 cases of the spike with their ids, translated mechanically from `Cases.cs` with a throwaway program and run through `runQuery` and `runUpdate`. 261 give their expected value. q15z holds no call of the function and is pinned to the engine's own defect (TSD-85), asserting today's wrong answer so that a corrected engine fails it |
| `SpellingTests.fs` | e01 to e10 of the spike (a QName, the namespace IRI in both cases, a lower-case keyword with a space and a line break, the same text in a string and a comment left untouched, `CALL` of the XPath IRI and of ours, the empty prefix, an update, a relative IRI against `BASE` refused, a computed `CALL` refused), and a call after an astral character and a line break |
| `EngineProperties.fs` | the function agrees with `Uri.EscapeDataString` on strings of generated code points, writes only unreserved characters and `%XX`, round-trips, and is deterministic over a repeat and a permutation. A query in any spelling gives the rows our own function gives and the check finds nothing after replacing. Replacing is idempotent. Text with no call comes back unchanged, whatever its strings and comments say, and is never refused for a call |
| `RefusalTests.fs` | an unknown function refused and not answered with unbound, in a query, an update, a sub-query and an EXISTS. A refused update changes nothing. Each of the 260 cases with a call is refused by the check when the replacement is skipped. `SERVICE` and `LOAD` are refused, each in several positions. Malformed text is `ParseFailed` |
| `UpstreamTests.fs` | pins the engine's own `ENCODE_FOR_URI` on a raw processor, with no replacement and no check, through `upstreamEncodeForUri`. Its value today is no text and the language tag `a%20b/c:d`. The test fails when it is corrected |
| `LayerTests.fs` | no project file but `Obrys.Store.fsproj` references a package starting `dotNetRdf`, no source file under `src` or `tests` outside `src/Obrys.Store` holds the engine's namespace, and the store references `dotNetRdf.Core` and nothing else of the library |
| `PinTests.fs` | fails when the store's lock file shows `dotNetRdf.Core` asking for AngleSharp 1.5.0 or later, which is TD-03 |
| `RegistrationTests.fs` | sixteen threads asking at once register once. One query case and one update case are run alone in a fresh process of the test assembly, where nothing has registered the function |

### The 262 cases and the extras

A case's expectation is a canonical string, `name=term` pairs in name order. The ASK, CONSTRUCT and update cases use the spike's forms. The four differential cases (q10c, q11h, q18k, q18l) take their expectation from the answer to a control query with no call of the function, as in the spike. The spike's `Unreach` field is dropped, since it described the algebra rewrite.

The cases and the extras ran under the parser's `Extended` syntax, where the spike ran the 262 under SPARQL 1.1 and the extras under `Extended`. All 261 still pass, and `CALL` parses only there, so the entry point used it for both. That changed on 2026-12-05, see the last section.

### The function and `Uri.EscapeDataString`

They agree on every generated string, which includes the printable ASCII range with every reserved character, the controls, the rest of the basic plane and the astral planes. RFC 3986 section 2.3 gives A-Z a-z 0-9 - . _ ~ as unreserved, and `fn:encode-for-uri` keeps those and writes every other UTF-8 byte as `%` and two upper-case hex digits. A lone surrogate is written as U+FFFD by both. No class of input was found where they differ.

## Seeded faults

Each was applied to the tree, the suite was run, and the change was reverted. The tree was clean of every seed afterwards, and the totals above come from the run after the last revert.

| # | Seeded fault | What failed |
|---|---|---|
| 1 | `dotNetRdf.Core` added to `Obrys.Application.fsproj` and a file in `src/Obrys.Application` that names the engine's namespace | `no project but Obrys.Store references the library`, with `Obrys.Application.fsproj references dotNetRdf.Core`, and `no source file outside src/Obrys.Store names the library's namespace`, with `src/Obrys.Application/Seeded.fs`. 2 of 566 failed |
| 2 | the check returns no hit | 271 of 566 failed. They include the 260 skipped-replacement cases and the unknown-function, `SERVICE`, `LOAD`, `CALL` and `BASE` tests, and a refused update that changed nothing. The 261 value cases still passed, which is why the refusals are tested on their own |
| 3 | the replacement returns the text unchanged | 270 failed. The case q01 reported `Refused [BuiltInKeyword at query/projection ?e]` |
| 4 | the replacement unchanged and the check empty, which is a forgotten replacement with no guard | 253 failed. The case q01 reported `EvaluationFailed "The engine gave a literal with no text."`, the engine's wrong value caught where it enters |
| 5 | `~` left out of the unreserved characters | 48 failed. The property `the function agrees with Uri.EscapeDataString` reported `Failed after 8 tests`, the input `"~怖Vs"`, `Original seed: (6620714203266429679UL, 17589378780193230377UL)` and a line to replay it. Many cases failed with the wrong rows |
| 6 | the registration call removed | 273 failed. `sixteen threads` saw sixteen zeros where it expected sixteen ones, and q01 was `Refused` for an `UnknownFunction` with the function's IRI of that day |
| 7 | the call to register removed from `replaceCalls` alone | the suite passed in a full run, since another test registered first. Run alone, `q02 BIND top level` failed with `Refused [UnknownFunction ...]`. This is a fault by test order. With the fresh-process tests added, the full run failed 2 of 568, `a query case run alone in a fresh process passes` and `an update case ...`, and printed the child's failure |
| 8 | the lock file's AngleSharp minimum of `dotNetRdf.Core` changed from 1.4.0 to 1.6.0 | `PinTests` failed with `dotNetRdf.Core now asks for AngleSharp 1.6.0, which is past the advisory. Remove the pin from Directory.Packages.props and TD-03 ...` |

The upstream test and the q15z test were not seeded. Each asserts a value the engine gives today, and each fails by construction when the engine gives another. Fault 4 shows the first value arriving, as an error from our entry point.

## Order and a cold process

- The whole suite ran twice with 599 passed each time. The tests run in parallel, and each builds its own dataset.
- One test alone, run as `dotnet Obrys.Store.Tests.dll --filter "<name>"` from `tests/Obrys.Store.Tests/bin/Release/net10.0`, passed with 1 of 1 for q02, u03 and the sixteen threads on the final tree. e07, x06 (an ORDER BY case) and the upstream test passed alone earlier in the session on the same source.
- Two of the suite's own tests do the same in a fresh process, so a regression in the registration's place is not left to someone running one test.

## A fault found in review

The replacement cut a built-in IRI or QName wherever it appeared, so a data IRI as a triple object or a VALUES member was rewritten to ours and the query answered about another term. The tokeniser gives a left bracket token (59) after an IRI that is called, also for an empty argument list, which is 59 then a right bracket (60), and it gives a comment as a token (90), which the scan now skips. The scan keeps a built-in IRI or QName span only if the next token is a left bracket or the IRI is the first argument of a `CALL`. `SpellingTests` holds it with six tests that failed before the fix (an IRI as a triple object, as a VALUES member, as a subject and predicate, a namespace IRI as an object, a QName as an object, and an IRI as a second `CALL` argument), and with tests that a call is still replaced after a space, a line break or a comment, as an IRI and as a QName, and with an empty argument list. After the fix a clean tree gives a locked restore with no report, 0 warnings, and 615 tests passed, which are 6, 586, 13, 3 and 7 for Domain, Store, Application, Publication and Web. The 262 cases, the refusals and e07 are unchanged.

## Records changed

- `docs/developer/technical-debt.md` has TD-03, the AngleSharp pin, and TD-04, the function with its replacement and check. Each names the test that says when it can go.
- `docs/developer/status/foundations.md` has the OB-3a row at `built 2026-12-05` and a history line. The plan row stays.
- `docs/architecture/threat-model.md` has T3 and T5 answered further. T1 is unchanged, since no query takes a value yet. T3 still has no limit on size and time.
- `spikes/README.md` says the cases now live in `tests/Obrys.Store.Tests`. The spikes are not deleted.

### The threat model

The slice adds an engine inside the process and no way in. No request chooses a query, and the dataset is in memory. The entry point refuses `SERVICE` and `LOAD`. A `FROM` or `USING` of a remote IRI over an empty dataset returned an empty answer in 102 ms with no error. That does not show the engine makes no remote fetch, since this session has no network, so T3 says so.

## What could not be shown

- **Windows, and the workflow.** Run after the push. The workflow passed on Linux and on Windows at `8a0ddde` and again at `7a012c6`, the commit that holds the fault found in review, so the tests that start a child process and read project files have run on both systems.
- **`vyd`.** It failed to import in this session, so the index was not asked and the board was not rebuilt. The status record was edited by hand.
- **A case count in a scheduled run.** As for OB-2a, none exists.
- **The query a LATTICE compiler writes.** OB-Q4 is open. The cases are the spike's, and a query of LATTICE's is not among them.
- **The engine's other departures.** The one case that fails on the engine alone, q15z, is pinned and not worked around.
- **`FROM` and `USING` of a remote IRI.** See the threat model.
- **A property over generated values run through the engine.** The strings are generated for the function alone, since placing one in a query would be string concatenation into SPARQL. Characters of every class run through the engine in the spike's `k04` and the two astral tests.

## Choices the records did not make

- **The function's IRI** was an IRI in the `urn` scheme with the segments `obrys`, `fn` and `encode-for-uri` when this pack was run, since the repository stated no namespace of its own. It moved on 2026-12-05 to `https://www.nebularis.org/neuro-semantic/obrys/fn#encode-for-uri`, under the namespace the maintainer stated, and later the same day to `https://www.nebularis.org/obrys/fn#encode-for-uri`, since Obrys is an application and not part of LATTICE's namespace (OB-KDR-002, last addendum). The runs above used the earlier IRI, and the old spelling is left out of this file so that a search for it over the repository finds only the spikes.
- **The syntax** was the parser's `Extended`, so that `CALL` parses. `Sparql_1_1` would refuse a `CALL` as a parse error and leave the check of it unreached. The maintainer agreed on 2026-12-05 to refuse it, see the last section.
- **Where the entry point lives** is `Obrys.Store.SparqlEngine`, one module, internal. The function, the replacement and the check are three modules before it, each internal, and only `SparqlEngine` runs a query.
- **The result types** are `Term` (`Iri`, `Literal` with a language and a datatype as options, `Blank`), `Triple`, `Quad`, and `QueryResult` (`Solutions`, `Answer`, `Triples`). A literal's datatype is absent for a simple literal, an `xsd:string` literal and a language-tagged one.
- **The failures** are `ParseFailed`, `NotReplaced` (a token's position did not hold the expected text), `Refused of Hit list` and `EvaluationFailed`. A refusal is a value, and the engine's `RdfException` is turned into a value at the boundary.
- **A dataset** is a class that wraps the engine's store, owned by one thread at a time. There is no way yet to add data except an update, which is how the tests seed it.
- **The probe of the engine's own function** is inside `SparqlEngine.fs`, so that module stays the only caller of the engine, and its query is a constant.
- **No `PrivateAssets` on the package.** Setting `PrivateAssets="compile"` on the reference would stop another project from compiling against the engine's types, which the layer test checks by reading files. It was not done, since it changes how the package reaches the projects that reference the store.

## Changes of 2026-12-05: SPARQL 1.1, three refused path forms, parser exceptions

Run on Linux x64, .NET SDK 10.0.404, from a tree with every `bin` and `obj` outside `spikes/` deleted, by an agent in autonomous mode. Each result was read in full.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | Restored all ten projects, no `NU19xx` report. |
| `dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet test -c Release --no-build` | Passed. 732 tests, 0 failed, 0 skipped. |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

| Test project | Tests | Passed | Before |
|---|---|---|---|
| Obrys.Domain.Tests | 6 | 6 | 6 |
| Obrys.Store.Tests | 703 | 703 | 586 |
| Obrys.Application.Tests | 13 | 13 | 13 |
| Obrys.Publication.Tests | 3 | 3 | 3 |
| Obrys.Web.Tests | 7 | 7 | 7 |

### What changed

- **The parser reads SPARQL 1.1.** `SparqlEngine.fs` sets `Sparql_1_1` in place of `Extended`. `CALL` and `LET` are a `ParseFailed` in a query and in an update, in a BIND, a FILTER, a projection, an ORDER BY and an EXISTS. The tests e05, e06, e10 and the CALL of a variable keep their ids and assert it. The 262 cases use no extended syntax, and 261 give their expected value as before.
- **The case q17c is asserted as refused, and its expectation is not asked of the engine.** Its text, `^s:next|s:kind` with a constant start, holds an alternative inside a path, which the new check refuses. It keeps its id and text. The loss is that no case now shows the replacement working beside an alternative path.
- **`CALL` in the replacement is gone.** The tokeniser still gives a `CALL` token under `Sparql_1_1`, so the scan could have kept following it, but a text holding a `CALL` can never run, since the parser refuses it in every position tried. The scan no longer follows `CALL`, and the first argument of a `CALL` is left alone like any other term. The check keeps its `CALL` and `LET` handling, with a comment that the entry point cannot reach it. No test reaches it, since a text holding either does not parse.
- **The check refuses three path forms.** A negated property set, the zero-or-one form and an alternative, anywhere inside a path, as `PathNegatedSet`, `PathZeroOrOne` and `PathAlternative`. The star, the plus, a sequence and an inverse stay allowed. The parser keeps every path as a path pattern with its path object, including a sequence of plain properties, an inverse and a negated set with an inverse member, so the check sees each form as written. 99 refusal tests cover nine forms in the main pattern, an OPTIONAL, a MINUS, a UNION, a GRAPH, an EXISTS and a NOT EXISTS in a FILTER, an EXISTS in a BIND, a sub-query, an update's WHERE and a DELETE and INSERT. Seven tests show the kept forms refused nowhere and evaluating to the right rows.
- **A parser exception that is not an `RdfParseException` is a `ParseFailed`** that names the exception type. Only the parse step is covered. Evaluation keeps its two catches, and 27 queries meant to make evaluation raise each came back as a value and none raised, so we have no evidence that evaluation needs more.
- **TSD-122 is narrower than recorded.** The recorded query, with a prefixed name in a triple pattern inside an EXISTS inside a BIND, parses and runs on 3.5.2, with and without our function registered. The `NullReferenceException` comes from a prefixed name in an expression inside that EXISTS, for example `FILTER(?t != s:none)`, in a query and in an update. A test documents each, and the record needs this correction.

### Seeded faults

| # | Seeded fault | What failed |
|---|---|---|
| 9 | the walk of path patterns in `Check.fs` returns no hit | 100 of 703 failed. 99 were the path refusals, each with `Not refused for the path:` and the text, for example `Sequence did not contain PathNegatedSet`, and one was the q17c test. The tests that the kept forms evaluate still passed |
| 10 | the catch of any parser exception removed from `SparqlEngine.fs` | 1 of 703 failed, the TSD-122 test, with `Object reference not set to an instance of an object` in place of a `ParseFailed` |

Each was applied, the suite was run, and the change was reverted. The totals above come from the run after the last revert.

### Not shown

- Windows. The workflow runs after the push.
- The 27 evaluation queries are a small sample. They do not show that evaluation never raises another exception.
