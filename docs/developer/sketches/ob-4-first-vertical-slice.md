<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-4, the first vertical slice: sketch

**Status:** a sketch, 2026-12-05, for the maintainer's review. Nothing here is decided.
**Slice:** OB-4 of the [foundations plan](../plans/foundations.md). It depends on OB-3, which gives the pinned LATTICE release, and on [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md).

## What the slice must show

Obrys rests on one claim. A standard written as clauses, with an Eligibility profile bound to evidence in an asset graph, gives each asset a decision of Permitted, Denied or Undetermined, with the evidence the decision read, using LATTICE's layers and compilers and nothing invented beside them. OB-4 tests that claim on the smallest case that can fail in each of the three ways.

## The case

One standard with one clause, for example "an application that holds personal data runs on a technology whose support has not ended". Twenty invented assets, chosen so that each decision value has several subjects and each has a different reason.

| Decision | Reasons the twenty assets cover |
|---|---|
| Permitted | holds personal data on a supported technology. Holds none, so the clause does not apply |
| Denied | holds personal data on a technology past its end of support, on one or on several |
| Undetermined | the data classification is absent. The technology's end of support is absent. The application names no technology |

Undetermined is the value the slice exists for. A model that folds an absent fact into Denied or Permitted is the fault OB-4 is built to find.

## The pieces

| Piece | Written by | Kept in |
|---|---|---|
| the applied ontology: application, technology, their classifications, the runs-on relation | us | `ontology/obrys/`, see question 1 |
| the clause, as a library clause of a standard | us, in LATTICE's terms for clauses | the same |
| the Eligibility profile and its evidence binding | us | the same |
| the compiled SPARQL for the profile | LATTICE's eligibility compiler, at design time | committed, with a regeneration check (OB-KDR-004) |
| the twenty assets | us, as Turtle | `tests/` fixtures |
| loading, evaluation and the decision type | F#, in `Obrys.Store` and `Obrys.Domain` | `src/` |

The terms of LATTICE's layers the ontology builds on are read from the pinned release once OB-3 has fetched it, and the index is asked for each with `--kind term` before one is declared. This sketch names none of them from memory.

## Tests, by OB-KDR-005

- **The example.** The twenty assets give the expected decision for each subject, and each decision names the evidence it read.
- **A property over generated graphs.** A generator builds asset graphs from a small model of the case, in which the expected decision is computed by a few lines of F#. The compiled query must agree with the model for every generated graph. This is where a fault in the engine or the binding shows.
- **Laws.** The order of triples does not change a decision. Adding an asset that the clause does not apply to changes no other asset's decision. Removing a fact a decision read moves it to Undetermined and never to Permitted.
- **The regeneration check.** The committed SPARQL equals what the compiler writes from the committed profile.

## Design questions

Answered by the maintainer, 2026-12-05.

**1. Literate from the start.** The ontology is written as literate READMEs and the Turtle is built by LATTICE's extractor, run from the pinned tree. The spike showed the extractor runs outside a LATTICE checkout, and its MPL-2.0 header agrees with OB-KDR-001's addendum. Until LATTICE takes the link base from the project, a README of ours holds no relative link.

**2. Separate modules.** The ontology of governing instruments, which covers a standard, a policy, guidance, a pattern and a principle, is its own module. The ontology that describes an enterprise's data as it bears on its architecture is another. A standard never becomes part of the asset model.

**3. Generated files are committed.** The compiled SPARQL and the extracted Turtle are committed, so that a release tag names them and a reader, a person or an agent, can be given them. Leaning for the place, not yet confirmed: a `generated` folder beside the profile, owned by the regeneration check, never under `src/`.

**4. What a decision carries.** A union of three cases in F#, each with the evidence it read as subject, property and value, read from C# by a `Match` with one function for each case. Undetermined names the fact that was absent. No provenance until a write path exists.

**6. A shrinker of our own.** It removes assets, then facts, so a failure is reported as the smallest graph that disagrees.

Open.

**5. Does evaluation write?** To be read from the compiler's output in OB-3. OB-3a built both the query path and the update path.

**7. The vocabularies of types.** Raised by the maintainer, 2026-12-05. No two enterprises model their assets alike, and a source such as a configuration management database is configured differently in each deployment. The type markers a standard's eligibility criteria name are therefore concepts of SKOS hierarchies, several of them, which a deployment extends and adapts, and which may be edited in a deployment and not in this repository. LATTICE's index answers that its Eligibility layer has a condition that matches by hierarchy over a concept scheme, and that a check returns Undetermined where the scheme lacks the structure it needs. What is not decided:

Answered by the maintainer, 2026-12-05.

- **(a) A vocabulary is in OB-4**, one small scheme. The clause names a broad concept, and the assets are typed by narrower ones, one of them a concept only the fixture's deployment adds.
- **(b) What a deployment may change.** It adds narrower concepts and mappings below the ones we ship, and does not remove ours. Re-parenting is not banned outright. The constraint is use: a change that breaks a concept, or a hierarchy, that a standard or policy in force names is refused, and the application can say which instruments name a concept. Whether the refusal is by hierarchy or by concept is open.
- **(c) An asset with no type, or with a concept joined to no concept a clause names, is Undetermined.**
- **(d) Vocabularies are loaded, not compiled in.** Eligibility criteria point at whatever vocabularies a deployment has loaded, and a deployment may replace a whole vocabulary with its own. How a criterion names a concept that a replacement vocabulary must then supply is open, and is the question the study of LATTICE's Vocabulary layer and its studio is to inform.

Open, and each to be answered before OB-4 is briefed.

- **(e) The engine.** A hierarchy is walked by a property path, which joins OB-Q4. A spike runs the paths a hierarchical condition needs through `Obrys.Store`'s entry point.
- **(f) A simulator.** Obrys builds the evaluator in .NET, so a page that tries a criterion against a vocabulary and an asset can call the code a real evaluation calls. Not in OB-4, and OB-4's entry point is shaped so that it can.
- **(g) Storage that is not the in-memory graph.** Two pluggable stores, one for a deployment's files and one for the data behind the graph, each with a local form that needs no cloud account. A decision record of its own, not part of OB-4.

## Order

1. OB-3, and with it the answers to questions 1 and 5.
2. OB-KDR-006 accepted, the package added with its pin, and the rewrite built with its tests.
3. OB-Q4 read against the queries the compiler wrote.
4. OB-4 briefed from this sketch.
