<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-4, the first vertical slice: sketch

**Status:** a sketch, cut again on 2026-12-05 around [OB-KDR-007](../../architecture/decisions/OB-KDR-007-eligibility-evaluated-at-run-time.md), for the maintainer's review. The answers the maintainer gave that day and on 2026-12-06 are recorded below as decided. The rest is proposed.
**Slice:** OB-4 of the [foundations plan](../plans/foundations.md), proposed here as four slices.

## What the slice must show

Obrys rests on one claim. A standard written as clauses, whose criteria are held as data in LATTICE's Eligibility terms and name concepts of vocabularies a deployment loads, gives each asset a decision of Permitted, Denied or Undetermined, with the evidence the decision read and the reason where it is Undetermined. The criteria and the vocabularies arise while the application runs, so the decision is reached by a plan and an evaluator in F# and by no step of a build. OB-4 tests that claim on the smallest case that can fail in each way.

## The case

One standard with one clause, for example "an application runs on a relational database, and not on one whose vendor has ended support". The clause holds one condition that matches by hierarchy, with a required concept and an excluded one beneath it. One small vocabulary of technology types that we ship, about a dozen concepts, and one concept that only the fixture's deployment adds, beneath one of ours. Twenty invented assets.

| Decision | What the twenty assets cover |
|---|---|
| Permitted | typed by a concept beneath the required one that is neither the exclusion nor above or beneath it, ours and the deployment's |
| Denied | typed by the excluded concept or one beneath it (L10). Typed by a member of the scheme outside the required concept, one above it, a sibling, or one joined to nothing in a scheme with links |
| Undetermined | no type, `MissingCandidate`. Several types, `SeveralCandidates`. A type outside the scheme, `OutsideScheme`. A type that is the required concept itself, which is strictly above the exclusion beneath it, `AboveExclusion` (L11) |

Amended 2026-12-06 to what the evaluator decides, row by row, under this clause in `ExampleTests.fs` ("The sketch's table of assets") and over the store's fixtures in `EligibilityReaderTests.fs`. The table first had the required concept Permitted and a type joined to nothing Undetermined, which LATTICE's laws do not give. The natural clause therefore leaves an asset typed only by the broad concept Undetermined until it is typed more precisely. This is LATTICE's meaning, since the asset may or may not fall under the exclusion, and the page that shows such a decision must say why (OB-5).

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

- **The plan.** Read a condition. Resolve its scheme contract to a scheme for the time and scopes given, by LATTICE's rule: the binding whose scopes are a strict superset wins, a tie is a conflict, and no applicable binding falls back to the contract's bound scheme. Read the walked relation. Refuse a scheme whose relation holds a cycle among its members under hierarchical match, and under a match by equality evaluate it and list the cycle as a warning (decided 2026-12-06, below). Ignore a link with an end outside the members, as LATTICE's plan module and reference evaluator do, and list it as a warning (decided 2026-12-06, below). Hold the required and excluded concepts, the strategy, and whether the scheme has any link of the relation.
- **The evaluator.** Given a plan and a candidate, decide by LATTICE's table: an absent candidate, several, one outside the scheme, or no scheme, is Undetermined with its reason. A match of an exclusion is Denied. A concept strictly above an exclusion and otherwise admitted is Undetermined. A scheme with no link of the relation and a candidate not named is Undetermined. A match of a required concept is Permitted. Anything else is Denied.
- **The walk.** Ancestors by the relation, breadth first with a visited set, over asserted triples of the union of the graphs, among the scheme's members, ignoring an object that is not an IRI. The graph API spike showed this agrees with a hand-written oracle in every case and what a caller must do to keep it so.
- **Interpreted or kept.** A plan is built once for a version of a criterion, its resolved binding and its vocabulary, and kept until one of them changes. Whether the kept thing is the plan or a function made from it is decided by measurement and changes no result.

## Tests, by OB-KDR-005

- **The example.** The twenty assets give the expected decision, evidence and reason for each.
- **A model.** A few lines of F# decide from sets and a parent map. A generator builds schemes, as trees, diamonds, flat schemes and schemes with a deployment's additions, with conditions and candidates. The evaluator agrees with the model on every generated case. A shrinker of our own removes assets, then concepts, then links.
- **The oracle.** For the fixture's condition the committed compiled query, run through `Obrys.Store`'s entry point, agrees with the evaluator on every generated graph. A difference is read against the engine's recorded defects before either is called wrong. The spikes showed the query's form for "at or beneath" right, and its form for "above" wrong where the relation has a cycle. Only hierarchical match asks what is above, and the plan refuses a cycle there.
- **Laws.** The order of triples changes no decision. Adding a concept beneath a required one changes no decision of a candidate it does not offer, where the scheme already has a link between two members. Adding a concept beneath an excluded one changes nothing above the exclusion that was already Undetermined. Removing a fact that offers the one candidate, places it in the scheme, or links it towards a required concept on no route to an exclusion never moves a decision to Permitted, under a condition that is not negated. A scheme with a cycle among its members is refused and never evaluated under hierarchical match, and under a match by equality each question is decided as without the cycle. The two laws as first written here do not hold, and `ExampleTests.fs` holds a counterexample for each. Over a flat scheme the first link moves an unnamed member from NoHierarchy to Denied (L14). Removing a link that placed the candidate beneath an exclusion, an excluded concept, the only required concept (L12 then admits every member), one of two candidates, or any fact under negation can move a decision to Permitted. The narrowed forms are in `LawTests.fs`, and the [Validation Pack](../validation/OB-4a.md) lists them.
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

## Decided by the maintainer, 2026-12-06

- A link of the walked relation with an end outside the scheme's members is ignored and listed as a warning, as LATTICE's plan module and reference evaluator do, and only a cycle among the members is refused ([OB-KDR-007](../../architecture/decisions/OB-KDR-007-eligibility-evaluated-at-run-time.md), addendum of 2026-12-06).
- A cycle among the members is refused only for a condition that walks the hierarchy. A condition matched exactly or by set is evaluated on a cyclic scheme, and the cycle is listed as a warning ([OB-KDR-007](../../architecture/decisions/OB-KDR-007-eligibility-evaluated-at-run-time.md), second addendum of 2026-12-06).
- A decision reaches a page through `Obrys.Application`'s own types. `Obrys.Web` and `Obrys.Publication` never reference `Obrys.Eligibility`.
- Questions 1 and 2 below were answered on 2026-12-05, and are marked so.

## Open, for the maintainer

**1. What the evaluator reads the graph through.** Answered by the maintainer, 2026-12-05, with OB-KDR-007 and the addendum to OB-KDR-002 for a project for eligibility. `Obrys.Eligibility` states the reader, `IGraphReader`, and `Obrys.Store` implements it. The question as it was put follows. Only `Obrys.Store` may name a type of the engine (OB-KDR-006). The new project therefore states a small reader of its own, a few lookups by subject and predicate and by predicate and object over terms of our own, and `Obrys.Store` implements it. The alternative is to put the plan and evaluator inside `Obrys.Store`, which is simpler and ties them to the engine, against the wish to replace them whole with what LATTICE generates. Leaning the reader.

**2. The project's name, and where it sits in the layer rule.** Answered by the maintainer, 2026-12-05, in the same addendum to OB-KDR-002. The project is `Obrys.Eligibility`, referencing no package and no project, with `Obrys.Store` and `Obrys.Application` depending on it. The question as it was put follows. Leaning `Obrys.Eligibility`, depending on nothing but F#'s core library, with `Obrys.Store` and `Obrys.Application` depending on it. A new project is a change to the layout, so it is an addendum to OB-KDR-002.

**3. The modules' names.** Answered by the maintainer, 2026-12-05, and recorded as an addendum to OB-KDR-002. Governing instruments are the module `governance` at `https://www.nebularis.org/governance#`, prefix `govn`. The enterprise's data is the module `estate` at `https://www.nebularis.org/it-asset-management#`, prefix `itam`.

**4. Whether a refusal by use is by concept or by hierarchy.** Adding a concept beneath an excluded one moves every concept above it from Permitted to Undetermined, so a check of whether a concept is named is not enough. Leaning that the application answers "which decisions would this change move" by evaluating before and after over the assets it holds, and refuses or warns on a difference. Not in OB-4, and OB-4a's interface is shaped so that it can be asked.

**5. How a whole vocabulary is replaced.** A criterion names concepts by IRI. LATTICE's binding swaps the scheme and leaves those IRIs as written, so a replacement works where it holds the same concepts or places its own beneath them. Otherwise the route LATTICE accepts is a lift through an exact mapping, which no compiler of LATTICE's implements. Leaning that OB-4 supports extension beneath our concepts and a rebinding to a scheme that holds them, and that the lift through a mapping is a later slice with a question raised in LATTICE first.

**6. Where a shipped vocabulary lives and how an edit is recorded.** With the storage decision, which follows.

## Order

1. The maintainer's answers to questions 1 to 3, and the addendum for the new project.
2. OB-4a briefed and built.
3. OB-3, when LATTICE has a release Obrys can pin, then OB-4b.
4. OB-4c and OB-4d.
