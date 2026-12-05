<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-4, the first vertical slice: sketch

**Status:** a sketch, cut again on 2026-12-05 around [OB-KDR-007](../../architecture/decisions/OB-KDR-007-eligibility-evaluated-at-run-time.md), for the maintainer's review. The answers the maintainer gave that day are recorded below as decided. The rest is proposed.
**Slice:** OB-4 of the [foundations plan](../plans/foundations.md), proposed here as four slices.

## What the slice must show

Obrys rests on one claim. A standard written as clauses, whose criteria are held as data in LATTICE's Eligibility terms and name concepts of vocabularies a deployment loads, gives each asset a decision of Permitted, Denied or Undetermined, with the evidence the decision read and the reason where it is Undetermined. The criteria and the vocabularies arise while the application runs, so the decision is reached by a plan and an evaluator in F# and by no step of a build. OB-4 tests that claim on the smallest case that can fail in each way.

## The case

One standard with one clause, for example "an application runs on a relational database, and not on one whose vendor has ended support". The clause holds one condition that matches by hierarchy, with a required concept and an excluded one beneath it. One small vocabulary of technology types that we ship, about a dozen concepts, and one concept that only the fixture's deployment adds, beneath one of ours. Twenty invented assets.

| Decision | What the twenty assets cover |
|---|---|
| Permitted | typed by the required concept. Typed by a concept beneath it, ours and the deployment's |
| Denied | typed by the excluded concept or one beneath it. Typed by a concept of the scheme outside the required one |
| Undetermined | no type. Several types. A type outside the scheme. A type joined to nothing in it. A type strictly above the exclusion |

Each row of Undetermined has its own reason, and the test names it. A model that folds an absent fact into Denied or Permitted is the fault OB-4 is built to find.

The clause of the first sketch, about personal data and end of support, needs an evidence binding of several steps and a date. The maintainer agreed that the first plan covers concept conditions and a single candidate, with evidence bindings next, so that clause moves to slice OB-4c.

## The pieces

| Piece | Written by | Kept in |
|---|---|---|
| the module for governing instruments: a standard, a policy, guidance, a pattern, a principle, and their clauses | us, as a literate README in LATTICE's terms | `ontology/`, a module of its own |
| the module for an enterprise's data as it bears on architecture: application, technology, the relation between them, the property that types an asset | us, as a literate README | `ontology/`, a module of its own |
| the vocabulary of technology types, with its scheme contract and binding | us, as data a deployment loads | fixtures now. Where a shipped vocabulary lives is with the storage decision |
| the extracted Turtle | LATTICE's extractor, run from the pinned tree | committed, with a regeneration check |
| the plan and the evaluator, behind one interface | F#, by OB-KDR-007 | a project of their own under `src/` |
| what the evaluator reads the graph through | F#, implemented by `Obrys.Store` | the interface in the new project, see question 1 |
| the oracle: LATTICE's compiled SPARQL for the fixture's condition | LATTICE's compiler, at design time | committed, with a regeneration check (OB-KDR-004) |
| the twenty assets | us, as Turtle | `tests/` fixtures |

Every term of LATTICE's that the modules and fixtures use is read from LATTICE and asked of the index with `--kind term` before it is written. This sketch names none from memory.

## The plan and the evaluator

LATTICE splits this work across two pieces, read on 2026-12-05. Its compiler's plan module reads the graph and builds a plan for a condition or a profile, and has no evaluator. Its reference evaluator decides from values already read, and has no plan. The two together are the model.

- **The plan.** Read a condition. Resolve its scheme contract to a scheme for the time and scopes given, by LATTICE's rule: the binding whose scopes are a strict superset wins, a tie is a conflict, and no applicable binding falls back to the contract's bound scheme. Read the walked relation. Refuse a scheme whose relation holds a cycle, and one whose links leave its members. Hold the required and excluded concepts, the strategy, and whether the scheme has any link of the relation.
- **The evaluator.** Given a plan and a candidate, decide by LATTICE's table: an absent candidate, several, one outside the scheme, or no scheme, is Undetermined with its reason. A match of an exclusion is Denied. A concept strictly above an exclusion and otherwise admitted is Undetermined. A scheme with no link of the relation and a candidate not named is Undetermined. A match of a required concept is Permitted. Anything else is Denied.
- **The walk.** Ancestors by the relation, breadth first with a visited set, over asserted triples of the union of the graphs, ignoring an object that is not an IRI. The graph API spike showed this agrees with a hand-written oracle in every case and what a caller must do to keep it so.
- **Interpreted or kept.** A plan is built once for a version of a criterion, its resolved binding and its vocabulary, and kept until one of them changes. Whether the kept thing is the plan or a function made from it is decided by measurement and changes no result.

## Tests, by OB-KDR-005

- **The example.** The twenty assets give the expected decision, evidence and reason for each.
- **A model.** A few lines of F# decide from sets and a parent map. A generator builds schemes, as trees, diamonds, flat schemes and schemes with a deployment's additions, with conditions and candidates. The evaluator agrees with the model on every generated case. A shrinker of our own removes assets, then concepts, then links.
- **The oracle.** For the fixture's condition the committed compiled query, run through `Obrys.Store`'s entry point, agrees with the evaluator on every generated graph. A difference is read against the engine's recorded defects before either is called wrong. The spikes showed the query's form for "at or beneath" right, and its form for "above" wrong where the relation has a cycle, which the plan refuses.
- **Laws.** The order of triples changes no decision. Adding a concept beneath a required one changes no decision of a candidate that was not typed by it. Adding a concept beneath an excluded one changes nothing above the exclusion that was already Undetermined. Removing a fact a decision read never moves it to Permitted. A cyclic scheme is refused and never evaluated.
- **LATTICE's cases.** The four eligibility cases of its conformance corpus, read from the pinned tree, give their expected decisions. Its fuller corpus is taken when a release carries it.
- **One code path.** A test calls the function a page would call to try a criterion, and shows it is the function an evaluation calls.

## Proposed slices

| Slice | Delivers | Needs |
|---|---|---|
| OB-4a | the new project with the interface, the plan and the evaluator for concept conditions with exact, set and hierarchical matching and a single candidate, the graph reader implemented by `Obrys.Store`, the model, the generators with their shrinker, and the laws, over fixtures written by hand in LATTICE's terms | OB-3a. Not OB-3, since the fixtures name LATTICE's terms by IRI and need no fetched tree |
| OB-4b | the two modules as literate READMEs with their extracted Turtle and its check, the vocabulary with its contract and binding, the twenty assets, the oracle with its check, and LATTICE's four cases | OB-3, and from LATTICE a release in which the versioning task and the catalog run over another project's root |
| OB-4c | evidence bindings, so an asset is read directly and not posed as a question, and the clause about personal data and end of support | OB-4b |
| OB-4d | profiles, with several conditions under all-required and any-sufficient | OB-4c |

OB-4a can start now. It is where most of the risk is, and it waits on nothing outside this repository.

## Decided by the maintainer, 2026-12-05

- The ontology is literate from the start, built by LATTICE's extractor from the pinned tree, with no relative link in a README until LATTICE takes the link base from the project.
- Governing instruments and the enterprise's data are separate modules.
- Generated files, the extracted Turtle and the oracle's query, are committed.
- A decision is a union of three cases in F#, each with the evidence it read as subject, property and value, read from C# by a `Match`. Undetermined names its reason.
- The generated-graph property has a shrinker of our own.
- A small vocabulary is in the slice, with a concept only the fixture's deployment adds.
- A deployment adds narrower concepts and mappings and does not remove ours. A change that breaks a concept or a hierarchy that an instrument in force names is refused, so the application can say which instruments name a concept.
- An asset with no type, or with a concept joined to nothing a clause names, is Undetermined.
- Vocabularies are loaded and not compiled in, and a deployment may replace one whole.
- Eligibility is evaluated at run time (OB-KDR-007), the first plan covers concept conditions with a single candidate, and the interface lives in a project of its own.

## Open, for the maintainer

**1. What the evaluator reads the graph through.** Only `Obrys.Store` may name a type of the engine (OB-KDR-006). The new project therefore states a small reader of its own, a few lookups by subject and predicate and by predicate and object over terms of our own, and `Obrys.Store` implements it. The alternative is to put the plan and evaluator inside `Obrys.Store`, which is simpler and ties them to the engine, against the wish to replace them whole with what LATTICE generates. Leaning the reader.

**2. The project's name, and where it sits in the layer rule.** Leaning `Obrys.Eligibility`, depending on nothing but F#'s core library, with `Obrys.Store` and `Obrys.Application` depending on it. A new project is a change to the layout, so it is an addendum to OB-KDR-002.

**3. The modules' names.** Answered by the maintainer, 2026-12-05. Governing instruments are the module `governance`, at `http://www.nebularis.org/governance`, with the prefix `govn`. The enterprise's data is the module `estate`, at `http://www.nebularis.org/it-asset-management`, with a prefix of our choosing, leaning `itam`. These differ in form from the namespace OB-KDR-002's addendum states, `https://www.nebularis.org/neuro-semantic/obrys/<module>#`, in the scheme, the path and the character that ends the namespace. Which form holds, and whether a term is `...governance#Standard` or `...governance/Standard`, is asked of the maintainer before OB-4b writes a term. OB-4a coins no term.

**4. Whether a refusal by use is by concept or by hierarchy.** Adding a concept beneath an excluded one moves every concept above it from Permitted to Undetermined, so a check of whether a concept is named is not enough. Leaning that the application answers "which decisions would this change move" by evaluating before and after over the assets it holds, and refuses or warns on a difference. Not in OB-4, and OB-4a's interface is shaped so that it can be asked.

**5. How a whole vocabulary is replaced.** A criterion names concepts by IRI. LATTICE's binding swaps the scheme and leaves those IRIs as written, so a replacement works where it holds the same concepts or places its own beneath them. Otherwise the route LATTICE accepts is a lift through an exact mapping, which no compiler of LATTICE's implements. Leaning that OB-4 supports extension beneath our concepts and a rebinding to a scheme that holds them, and that the lift through a mapping is a later slice with a question raised in LATTICE first.

**6. Where a shipped vocabulary lives and how an edit is recorded.** With the storage decision, which follows.

## Order

1. The maintainer's answers to questions 1 to 3, and the addendum for the new project.
2. OB-4a briefed and built.
3. OB-3, when LATTICE has a release Obrys can pin, then OB-4b.
4. OB-4c and OB-4d.
