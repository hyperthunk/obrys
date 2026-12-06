<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-4a: Validation Pack

**Slice:** OB-4a, in the [foundations plan](../plans/foundations.md).
**Decisions:** [OB-KDR-007](../../architecture/decisions/OB-KDR-007-eligibility-evaluated-at-run-time.md), with [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md) and [OB-KDR-006](../../architecture/decisions/OB-KDR-006-dotnetrdf.md), and the [sketch](../sketches/ob-4-first-vertical-slice.md).
**Run:** 2026-12-05, Linux x64, .NET SDK 10.0.404, on a tree with every `bin` and `obj` deleted. Authored by an agent in autonomous mode, so each result below was read in full. `vyd` 0.2.37 ran, but this repository's `vyvid.toml` is not trusted on this machine, so the index answered nothing of ours and the board was not rebuilt. The status record was edited by hand.

## Commands and results

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | Restored all twelve projects, no `NU19xx` report. |
| `dotnet build --no-restore --configuration Release` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet test --no-build --configuration Release` | Passed. 811 tests, 0 failed, 0 skipped. |
| the contract's `git grep` for the terms that must not be published, over tracked and untracked files | Printed nothing. |

Counts per test project, each run with `dotnet test --project tests/<project> -c Release --no-build`:

| Test project | Framework | Tests | Passed | Before |
|---|---|---|---|---|
| Obrys.Domain.Tests | Expecto, FsCheck 3 | 6 | 6 | 6 |
| Obrys.Eligibility.Tests | Expecto, FsCheck 3 | 61 | 61 | new |
| Obrys.Store.Tests | Expecto, FsCheck 3 | 721 | 721 | 703 |
| Obrys.Application.Tests | Expecto, FsCheck 3 | 13 | 13 | 13 |
| Obrys.Publication.Tests | MSTest | 3 | 3 | 3 |
| Obrys.Web.Tests | MSTest | 7 | 7 | 7 |

A property of `Obrys.Eligibility.Tests` runs 300 generated cases (`propertyConfig` in `Generators.fs`), and the model property asks every question of each case, the case's own candidates and each concept offered alone.

## Packages

No package was added, and no version moved. `Obrys.Eligibility` references FSharp.Core alone, through the SDK, and has no project reference. `Obrys.Eligibility.Tests` references the test packages the other F# test projects already use, Expecto, Expecto.FsCheck, FsCheck and YoloDev.Expecto.TestSdk, at their central versions.

Lock files changed, eight of ten, each by project entries only, since `Obrys.Store` now references `Obrys.Eligibility`:

- Source projects: `Obrys.Store`, and `Obrys.Application`, `Obrys.Publication` and `Obrys.Web`, which reach it through `Obrys.Application`. `Obrys.Domain` did not change.
- Test projects: `Obrys.Store.Tests`, `Obrys.Application.Tests`, `Obrys.Publication.Tests` and `Obrys.Web.Tests`. `Obrys.Domain.Tests` did not change.
- Two lock files are new, for `Obrys.Eligibility` and `Obrys.Eligibility.Tests`.

## What was built

| File | Lines | Holds |
|---|---|---|
| `src/Obrys.Eligibility/Terms.fs` | 54 | the project's own `Term` and `Fact`, and the IRIs it reads, internal |
| `src/Obrys.Eligibility/Decision.fs` | 78 | `Reason`, `Decision` with `Evidence` and `Match`, and `Refusal` |
| `src/Obrys.Eligibility/Reader.fs` | 14 | `IGraphReader` and `ResolutionContext` |
| `src/Obrys.Eligibility/Walk.fs` | 36 | the breadth-first walk with a visited set, and the path it took, internal |
| `src/Obrys.Eligibility/Plan.fs` | 290 | `Plan`, opaque, and its building: the strategy, the wildcard policy, the relation, the concepts, the negation, the contract's resolution and the scheme read once |
| `src/Obrys.Eligibility/Evaluator.fs` | 89 | the decision table, internal |
| `src/Obrys.Eligibility/Evaluation.fs` | 17 | the one public entry, `plan`, `decide` and `evaluate` |
| `src/Obrys.Store/EligibilityReader.fs` | 53 | the store's reader, a snapshot of the union of the dataset's graphs, internal |
| `src/Obrys.Store/SparqlEngine.fs` | 46 added | `loadTurtle` and `addTriples`, so a dataset can be filled without an update |

The public surface:

```fsharp
type Term = Iri of string | Literal of lexical: string * language: string option * datatype: string option | Blank of string
type Fact = { Subject: Term; Property: Term; Value: Term }
type Reason = MissingCandidate | SeveralCandidates | OutsideScheme | AboveExclusion | NoHierarchy | NoApplicableBinding  // member Iri
type Decision = Permitted of evidence: Fact list | Denied of evidence: Fact list | Undetermined of reason: Reason * evidence: Fact list
    // member Evidence, member Match(onPermitted, onDenied, onUndetermined) for C#
type Refusal = NoMatchStrategy | UnsupportedStrategy | UnsupportedWildcard | NoConcepts | SeveralValues | UnreadableValue
             | UnknownRelation | NoContract | NoScheme | ConflictingBindings | Cycle   // each with what it names, Cycle under hierarchical match alone
type Warning = IgnoredLink of link: Fact | CycleAmongMembers of scheme: Term * relation: Term * through: Term   // member Match for C#, added 2026-12-06
type IGraphReader = abstract Objects: subject: Term * property: Term -> Term list
                    abstract Subjects: property: Term * value: Term -> Term list
type ResolutionContext = { At: DateTimeOffset; Scopes: Set<Term> }
type Plan    // no public member
module Evaluation =
    val plan: IGraphReader -> ResolutionContext -> Term -> Result<Plan, Refusal>
    val decide: Plan -> Fact list -> Decision
    val evaluate: IGraphReader -> ResolutionContext -> Term -> Fact list -> Result<Decision, Refusal>
    val warnings: Plan -> Warning list   // replaced ignoredLinks: Plan -> Fact list, 2026-12-06
```

`evaluate` is `plan` then `decide`, and a test holds it. A later question of which decisions a change would move is answered by evaluating with a reader of the graph before the change and one of the graph after. Nothing of that question is built.

### The decision table

Applied in this order for one question, then negation. LATTICE's sources are the Eligibility README at section 5.1, lines 247 to 254 of `ontology/eligibility/README.md`, the laws at lines 1163 to 1192 of the same file, and the reference evaluator `decide_concept_match` in `tools/reference/eligibility/src/reference_eligibility/denotation.py`.

| Order | When | Decision | LATTICE |
|---|---|---|---|
| 1 | the scheme is needed and the contract resolves to none at the time | Undetermined, NoApplicableBinding | README line 249, L9 and L12 (lines 1163, 1172), `denotation.py` 111 and 119, `sparql_backend.py` 276 for the precedence over a missing candidate |
| 2 | no candidate, or several distinct values | Undetermined, MissingCandidate or SeveralCandidates | README line 249, `sparql_backend.py` 289 to 290 |
| 3 | the scheme is needed and the candidate is not a member | Undetermined, OutsideScheme | README line 249, `denotation.py` 101 |
| 4 | the candidate matches an excluded concept | Denied | README line 250, L10 (line 1166), `denotation.py` 127 |
| 5 | hierarchical over a scheme with no link of the relation | Permitted where the candidate is a required concept, otherwise Undetermined, NoHierarchy | README line 252, L14 (line 1178), `denotation.py` 132 |
| 6 | no required concept matches, and one is named | Denied | README line 254, `denotation.py` 139 |
| 7 | hierarchical, admitted, and strictly above an excluded member | Undetermined, AboveExclusion | README line 251, L11 (line 1169), `denotation.py` 144 to 151 |
| 8 | otherwise | Permitted | README line 253, L12 for exclusions only, `denotation.py` 154 |
| then | the condition is negated | Permitted and Denied swap, Undetermined keeps its reason | L16 (line 1184) |

The scheme is needed under hierarchical match and where the condition names no required concept, as the plan module decides (`tools/mork_compilers/src/mork_compilers/eligibility_ir.py`, lines 628 to 635).

## The tests

| File | Holds |
|---|---|
| `tests/Obrys.Eligibility.Tests/Model.fs` | the generated case, the graph it stands for, a reader of our own over a list of facts, and the model, which decides from sets and a fixed point of the links and shares no code with the evaluator |
| `Generators.fs` | cases in four shapes (a tree, a diamond, a flat scheme, and additions), links always to an earlier concept so a generated scheme has no cycle, and the shrinker of our own, which removes candidates, then concepts, then links, then noise links, then the flags |
| `ModelTests.fs` | the evaluator agrees with the model on every question, every fact of a decision is in the graph or offered, and the evidence names the candidates read |
| `LawTests.fs` | the laws below |
| `ExampleTests.fs` | a case for each reason, the counterexamples below, each refusal, and binding resolution |
| `SurfaceTests.fs` | the dependency tests, the public surface, and the one code path |
| `tests/Obrys.Store.Tests/EligibilityFixtures.fs` | Turtle written by hand in LATTICE's terms with `example.org` IRIs, loaded into five graphs |
| `EligibilityReaderTests.fs` | the union view, the term round trip, the snapshot, a fact in two graphs, broken Turtle adding nothing, a decision for each strategy over the fixtures, and binding resolution over the fixtures |
| `LayerTests.fs` | `Obrys.Eligibility` references no project, and of the source projects only `Obrys.Store` and `Obrys.Application` reference it |
| Web and Publication `BoundaryTests.cs` | `Obrys.Eligibility` added to the projects they must not reference |

### Each law and the test that holds it

| Law | Test |
|---|---|
| permutation and repeat | `the order of the facts changes no decision, a repeated fact changes none, and a repeat of an evaluation gives the same decision` |
| adding beneath a required concept | `adding a concept beneath a required one changes no decision of a candidate it does not offer, where the scheme already has a link` |
| adding beneath an excluded concept | `adding a concept beneath an excluded one changes nothing above the exclusion that was Undetermined` |
| removing a fact never moves a decision to Permitted | `removing a fact that offers the one candidate, places it in the scheme or links it towards a required concept never moves a decision to Permitted, under a condition that is not negated` |
| a cyclic scheme is refused only where the condition walks it | `a scheme whose walked relation holds a cycle among its members is refused under hierarchical match and never evaluated, and under a match by equality each question is decided as without the cycle and the plan warns of it (L9)`, and `a cycle of one link` |
| L9 | `L9, under hierarchical match a Permitted candidate is a member at or below a required member ...` |
| L10 | `L10, a candidate that matches an excluded concept is Denied, whether or not it matches a required one` |
| L11 | `L11, under hierarchical match an admitted candidate strictly above an excluded concept, and beneath none, is Undetermined` |
| L12 | `L12, a condition with exclusions only admits a member it does not exclude, and with no resolved scheme is Undetermined for every candidate, an excluded one included` |
| L14 | `L14, under hierarchical match over a scheme with no link of the relation, a member the condition does not name is Undetermined, before default inclusion` |
| L16 | `L16, a negated condition swaps Permitted and Denied, and Undetermined keeps its reason` |

L13 is a static constraint on a condition's concepts and is not evaluated. L15, L17 and L18 concern profiles, evidence bindings and set comparison, which are out of scope.

### Laws as the sketch first wrote them

Two of the sketch's laws do not hold under LATTICE's semantics, and `ExampleTests.fs` holds a counterexample for each. We test a narrowed form.

- **Removing a fact never moves a decision to Permitted.** It does where the fact removed is a link that placed the candidate beneath an exclusion, an `elg:excludedConcept`, the only `elg:requiredConcept` (the condition becomes exclusions only, and L12 admits every member), one of two candidates, or anything under negation. The narrowed law removes the candidate fact, the scheme membership, or a link on a route towards a required concept that is not on a route to an exclusion, for a condition that is not negated.
- **Adding beneath a required concept changes nothing.** It does over a flat scheme, where an unnamed member moves from NoHierarchy to Denied once the scheme has a link (L14). The narrowed law holds where the scheme already has a link.
- The sketch's examples "a type joined to nothing" and "typed by the required concept" are Denied and AboveExclusion under LATTICE where the scheme has links and an exclusion sits beneath the required concept. The tests assert LATTICE's answers.

## Seeded faults

Each was applied, the affected projects were built and run, and the change was reverted. The tree was clean of every seed afterwards, and the totals above come from a clean build and run after the last revert.

| # | Seeded fault | What failed |
|---|---|---|
| 1 | no AboveExclusion (L11) | 3 of 61, the AboveExclusion example, the L11 law and the model agreement |
| 2 | no NoHierarchy (L14) | 4 of 61 |
| 3 | no OutsideScheme | 5 of 61, among them the removal law, L9 and the evidence property |
| 4 | MissingCandidate folded into Denied | 2 of 61 |
| 5 | the cycle check off | 2 of 61, `a cycle of one link` and the cycle law |
| 6 | a strict superset of scopes read as any superset | 1 of 61, the tie example, and 1 of 721, the fixture's tie in June |
| 7 | the check for links leaving the scheme off | 1 of 61, `a member's link to a concept outside the scheme` |
| 8 | the walk's sort of neighbours removed | nothing failed. The plan already sorts each member's links, so the walk's sort has no effect on what it is given, and the seed changes no behaviour |
| 9 | exclusion no longer takes precedence over admission | 5 of 61, among them L10, the model agreement and the diamond |
| 10 | negation off | 3 of 61 and 1 of 721, the fixture's negated condition |
| 11 | a project reference to `Obrys.Domain` added to `Obrys.Eligibility.fsproj` | 2 of 61, the project file and lock file tests, and 1 of 721, the layer test. The assembly test still passed, since the compiler writes no reference to an assembly that nothing uses |
| 12 | the store's reader reads the default graph alone | 15 of 721 |
| 13 | the sub-property check of a named relation off | 1 of 61, `a relation that is not declared a sub-property of skos:broader` |
| 14 | `fnd:validTo` read as inclusive | 1 of 61 and 2 of 721 |
| 15 | `evaluate` no longer the same path as `plan` then `decide` | 4 of 61, among them `evaluate gives what plan then decide give, for every question` |

A walk with no visited set was not run, since the cycle check walks a cyclic scheme and the run would not end. Seed 8 shows a check that is redundant today, and we kept the sort so that the walk does not depend on its caller.

## Records changed

- `docs/developer/status/foundations.md` has the OB-4a row at `built 2026-12-05` and a history line. The plan row stays.
- `docs/developer/technical-debt.md` has TD-05 to TD-08.
- `docs/architecture/threat-model.md` is unchanged. The slice adds no way in: no request reaches the plan, and the reader reads a dataset filled from committed text. A wrong decision from our own evaluator is a new source of T5's threat, and OB-4b's oracle is the answer the plan gives it, so we left the row as it is until then.

## What could not be shown

- **Windows, and the workflow.** Run after the push. The surface tests read project and lock files, as earlier slices' tests do.
- **LATTICE's oracle and conformance cases.** They are OB-4b. The model is ours, written from the decision table, so the evaluator and the model could share a misreading of it.
- **`vyd`.** It ran, but this repository's `vyvid.toml` is not trusted here, so neither the index nor the board covered this work.
- **Cost.** The reader copies the dataset into a snapshot, and the cycle check walks from every member. Neither was measured.

## Choices the records did not make

- **The plan reads the scheme once.** It holds the members, each member's links sorted, and whether any link exists, so `decide` reads no graph and is pure over the plan and the candidates.
- **The store's reader is a snapshot.** It indexes the union of the dataset's quads when it is made, so a plan sees one consistent view and a later change is not seen. It is internal, as the dataset is.
- **`Obrys.Eligibility` has its own term types**, and the store converts. A shared type would need a project both reference. Whether the two should share one is open, TD-09.
- **Fixtures are F# string literals**, so no new kind of directory was needed.
- **Evidence is deterministic.** The candidates are sorted, the walk takes neighbours in sorted order, and each evidence list is made distinct.
- **A time must be an `xsd:dateTime` with a zone.** One with no zone is refused as unreadable, since it names no instant.
- **A link with an end outside the scheme's members is ignored and listed as a warning**, by OB-KDR-007's addendum of 2026-12-06, as LATTICE's plan module and reference evaluator ignore it. Until that day the plan refused the scheme.
- **A contractless condition with exclusions only is refused**, as LATTICE's plan module refuses it.
- **A cycle among the members is refused only under hierarchical match**, by OB-KDR-007's second addendum of 2026-12-06. A condition matched exactly or by set that reads the scheme is evaluated, and the plan lists the cycle as a warning. Until that day the plan refused the cycle for every condition that reads the scheme. A condition that does not walk reads `skos:broader`, whatever relation it names, as it did before.

## LATTICE's ambiguities and disagreements

- **A link leaving the scheme.** The plan module (`eligibility_ir.py`, `_ordering`), the reference evaluator (`Scheme.over` in `denotation.py`) and L9 restrict the walk to members, and since 2026-12-06 we follow them (OB-KDR-007's addendum). The two agree on which links are read and on L14, which counts links between two members alone. They differ on a cycle, which the plan module refuses among the members and the reference evaluator does not check. The compiled query's walk (`sparql_backend.py`) does not check membership on the way, so a path through a non-member may join two members there. This has been reported to LATTICE, and OB-4b's oracle may differ from the evaluator on such a graph.
- **A contractless condition with exclusions only.** The reference evaluator gives it the open reading, where every candidate not excluded is admitted. The plan module refuses it.
- **An unresolved contract with no candidate.** The reference evaluator gives no reason. The compiled query gives NoApplicableBinding, ahead of MissingCandidate. We follow the compiled query.
- **The cycle check's reach.** The plan module refused a cycle for every condition that needs the scheme, exact match with exclusions only included, while L9 and `elg:HierarchyWellFoundednessShape` concern hierarchical conditions only. We followed the plan module until 2026-12-06, when the maintainer decided for LATTICE and for Obrys alike that only a condition that walks is refused (OB-KDR-007's second addendum). The two now agree.
- **The sketch's removal law** is not a law of LATTICE (see above). LATTICE states no monotonicity law for removal, and its README could say why not.

## Addendum, 2026-12-06: a link that leaves the scheme

The maintainer decided that the plan follows LATTICE's plan module and reference evaluator (OB-KDR-007's addendum of 2026-12-06). The sections above record the slice as built on 2026-12-05, and this one records what changed.

- **The plan.** `readScheme` in `Plan.fs` holds a member's links to members alone, lists every link of the relation with one end a member and the other outside the members or not an IRI, and refuses a cycle among the members. `HasLinks` counts links between two members. The refusal `LinkLeavesScheme` is removed, since nothing produced it any longer, and seed 7 above has no object.
- **The surface.** `Evaluation.ignoredLinks: Plan -> Fact list` gives the list, sorted, and is empty where the plan read no scheme. A surface test pins the entry's four functions.
- **The model and generators.** A case has stray links of the walked relation, some at random with an end outside the scheme and some in pairs from a member through an outsider to a member. The model walks the links whose two ends are members, and states the list the plan must give. The shrinker removes stray links after the scheme's own links.
- **The examples.** A link out of the scheme and one into it, a route member to outsider to member that does not connect the two members, the flat reading where the only links are ignored ones, a cycle through an outsider that is not refused, a link between two outsiders that is not listed, a literal value that is listed, and no list where the plan reads no scheme. In `Obrys.Store.Tests` the fixtures gain a graph of three stray links, the decisions over the fixtures are unchanged, and a test reads the list through the store's reader. No test of the store covered the refusal before.

| # | Seeded fault | What failed |
|---|---|---|
| 16 | the plan stops ignoring, holding every link to an IRI and the links of the outsiders it reaches | 15 of 72 in `Obrys.Eligibility.Tests`, among them four of the new examples, the model agreement, the list property, the removal law and the laws L9, L10, L11, L12, L14 and L16, and 2 of 727 in `Obrys.Store.Tests`, the flat fixture scheme and the list over the fixtures |

The seed was reverted, and the tree held no trace of it before the run below.

The sketch's table of assets was amended on the same day, and `ExampleTests.fs` checks each row under the sketch's clause ("The sketch's table of assets, row by row"). T5 of the threat model now names the evaluator as a source of a wrong decision.

### Run, 2026-12-06

Linux x64, .NET SDK 10.0.404, on the tree as committed, by an agent in autonomous mode, each result read in full. The baseline before any change, `dotnet build --configuration Release` then `dotnet test --no-build --configuration Release`, built with 0 warnings and passed 821 tests.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | Restored all twelve projects, no `NU19xx` report, and no lock file changed. |
| `dotnet build --no-restore --configuration Release` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet test --no-build --configuration Release` | Passed. 832 tests, 0 failed, 0 skipped. |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

| Test project | Tests | Passed | Before |
|---|---|---|---|
| Obrys.Domain.Tests | 6 | 6 | 6 |
| Obrys.Eligibility.Tests | 76 | 76 | 66 |
| Obrys.Store.Tests | 727 | 727 | 726 |
| Obrys.Application.Tests | 13 | 13 | 13 |
| Obrys.Publication.Tests | 3 | 3 | 3 |
| Obrys.Web.Tests | 7 | 7 | 7 |

"Before" is the baseline of 2026-12-06, which already held tests added after the run of 2026-12-05. In `Obrys.Eligibility.Tests` two examples left, the refusal and the literal link that listed nothing, and twelve came: seven for ignored links, three for the sketch's table, the property for the list and the surface test of the entry. In `Obrys.Store.Tests` one came, the list over the fixtures.

Not shown: Windows and the workflow, which run after the push, and agreement with LATTICE's compiled query, which is OB-4b. `vyd` still answers nothing of ours here, since this repository's `vyvid.toml` is not trusted on this machine.

## Addendum, 2026-12-06: a cycle is refused only where the condition walks

The maintainer decided that a cycle among the members is refused only for a condition under hierarchical match, in LATTICE and here alike (OB-KDR-007's second addendum of 2026-12-06). L9 states the acyclicity requirement for hierarchical match, and `elg:HierarchyWellFoundednessShape` targets a condition whose strategy is `elg:HierarchicalMatch` alone. Exact match and set membership decide by equality and follow no link.

- **The plan.** `readScheme` in `Plan.fs` takes whether the condition walks. A cycle among the members is refused where it does, and otherwise the first member on it, in sorted order, is held. The cycle check itself is unchanged, and TD-06 still describes its cost.
- **The surface.** `Evaluation.warnings: Plan -> Warning list` replaces `ignoredLinks`, which nothing outside the tests called. `Warning` has the cases `IgnoredLink` and `CycleAmongMembers`, the second named apart from the refusal `Cycle`, and a `Match` for C#, since `Decision` has one for the same reason. The cycle comes first, then the ignored links, sorted. The surface tests pin the new type and the entry's four functions.
- **The model and generators.** One generated case in five has a link from a member back down from a concept at or above it, so cyclic schemes reach every matching. The model refuses a cyclic case under hierarchical match, decides any other case as before, and states the warnings the plan must give. Every law property but the cycle law is over cases the plan builds.
- **The law.** A scheme whose walked relation holds a cycle among its members is refused under hierarchical match and never evaluated, and under a match by equality each question is decided as on the same scheme without the cycle, evidence included, and the plan warns of it. The permutation law now also holds the plan's warnings.
- **The examples.** A hierarchical condition on a cyclic scheme refused for every question. For exact match and for set membership with exclusions only, every row of the decision table that applies (MissingCandidate, SeveralCandidates, OutsideScheme, the exclusion, default inclusion, negation, and NoApplicableBinding with no warning) and the warning, and each question decided as without the cycle. A cycle of one link warned of. An exact condition with a required concept on a cyclic scheme, which reads no scheme and warns of nothing. A scheme with no cycle carrying no cycle warning. A cycle through a concept outside the scheme, under hierarchical match and under exact match, giving its ignored links and no cycle. The model naming the same member of a cycle as the plan. `Match` on a warning.
- **The store.** No test of `Obrys.Store.Tests` covered the refusal. The test of the ignored links over the fixtures reads them through `warnings`, and the fixtures are unchanged.

Before the change, with the tests written and the plan unchanged, 14 of 86 in `Obrys.Eligibility.Tests` failed, each on a cyclic scheme under a match by equality.

| # | Seeded fault | What failed |
|---|---|---|
| 17 | the plan refuses a cycle among the members for every condition that reads the scheme | 13 of 86 in `Obrys.Eligibility.Tests`, among them five examples of the cycle, the cycle law, the model agreement, the warnings property and the laws L10, L12 and L16, which find a refusal where the model expects a decision. None of 727 in `Obrys.Store.Tests` |
| 18 | the plan never refuses a cycle | 6 of 86, the hierarchical example of the cycle, `a cycle of one link`, the cycle law, the model agreement, the warnings property and the model's example of the member named. None of 727 |

Each seed was reverted, and the tree held no trace of it before the run below.

### Run, 2026-12-06, after the cycle's narrowing

Linux x64, .NET SDK 10.0.404, by an agent in autonomous mode, each result read in full. The baseline before any change, `dotnet build --configuration Release` then `dotnet test --no-build --configuration Release`, built with 0 warnings and passed 832 tests.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | Restored all twelve projects, no `NU19xx` report, and no lock file changed. |
| `dotnet build --no-restore --configuration Release` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet test --no-build --configuration Release` | Passed. 842 tests, 0 failed, 0 skipped. |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

| Test project | Tests | Passed | Before |
|---|---|---|---|
| Obrys.Domain.Tests | 6 | 6 | 6 |
| Obrys.Eligibility.Tests | 86 | 86 | 76 |
| Obrys.Store.Tests | 727 | 727 | 727 |
| Obrys.Application.Tests | 13 | 13 | 13 |
| Obrys.Publication.Tests | 3 | 3 | 3 |
| Obrys.Web.Tests | 7 | 7 | 7 |

In `Obrys.Eligibility.Tests` ten came: four for exclusions only on a cyclic scheme, two matchings each, the hierarchical refusal, the cycle of one link, no cycle warning without a cycle, the cycle through an outsider under exact match, the model's member of a cycle, and `Match` on a warning. The example of an exact condition with a required concept moved into the list of the cycle and asserts more. The cycle law and the warnings property replace their earlier forms.

Not shown: Windows and the workflow, which run after the push, and agreement with LATTICE's compiled query, which is OB-4b. `vyd` still answers nothing of ours here, since this repository's `vyvid.toml` is not trusted on this machine.

## Addendum, 2026-12-06: generators over a sized domain

The maintainer found the property tests' domain too small. A scheme had 1 to 7 members in one of four named shapes, with 1 to 3 concepts added beneath them, at most 2 outsiders, 2 required and 2 excluded concepts, a back link in one case of five and 300 cases a property and no use of FsCheck's size. The model and the laws were checked against small hierarchies alone. Nothing under `src/` changed.

### What changed in the tests

- **Size.** The member count comes from FsCheck's size, log-uniform up to ten times the size, with a quarter of cases in the top half and a few empty schemes. At size 100 it is 500 to 1,000.
- **Two tiers, both in the ordinary run.** Each property runs 200 cases with the size growing to 40 (up to 400 members) and 16 cases at size 100 (500 to 1,000 members). `OBRYS_PROPERTY_SCALE`, a whole number, multiplies both counts for a scheduled run (OB-KDR-005).
- **Links.** A random DAG over a shuffled order, split into one to many components. Each member takes a number of parents from a distribution with a long tail (none, sparse, tree-like, several, dense up to 30), chosen uniformly among the members before it, from the few just before it (long chains) or from the first few (wide, shallow fans), and some members are roots. One case in four then gains back links, any number, that close cycles of any length through a member, links to itself, or links between any two members.
- **Outside the scheme.** Outsiders in proportion to the scheme, stray links in both directions and between outsiders in any number, routes from a member through one to four outsiders to a member, routes that close a cycle through outsiders, and noise of the other relation between any two concepts, cycles included.
- **Conditions and candidates.** Any number of required and excluded concepts, drawn from members and outsiders and related to the ones already named as the same, a parent, a child, above or beneath, every strategy, negation, and none, one or several candidates leaning toward named concepts, their neighbours, ends of back links and ends of stray links.
- **Contracts.** A plain fallback, an unresolvable contract, or up to nine bindings with scopes from a pool of four, periods, closures, instants written in four zones, a fallback to our scheme, to theirs or none, and a context of a day and scopes. Their scheme's members are some of ours. One case in eleven carries a defect the plan refuses: no strategy, an unsupported one, two, another wildcard policy, an undeclared relation, no contract, an unreadable negation or a time with no zone.
- **The model.** It resolves the contract (Vocabulary README, 5.1), gives each refusal in the order the plan reads a condition, reads the relation the plan reads, which is `skos:broader` for a match by equality whatever relation the case names, finds what lies above a concept by a frontier that grows a set, memoised per concept, and finds cycles as strongly connected components by Kosaraju's two passes. It shares no code with the evaluator. Five tests check it on hand-written cases, a chain of a thousand members among them.
- **Questions.** A case of more than 64 concepts is asked its candidates, the named concepts, their neighbours, the ends of stray links, members on a cycle and an even sample of about 40 members and 8 outsiders. A smaller case is asked about every concept, as before. Each property builds one plan per graph and decides every question with it.
- **Shapes** are only labels computed from the case (`Classes`): size band, flat, forest, DAG with several parents, cyclic with one or several cyclic components, depth band, a route through outsiders, several linked components, strategy, negation and bindings. Every property classifies its cases with them.
- **The shrinker** keeps its order (candidates, concepts, links, the rest) and in each group first drops a half, a quarter, an eighth or a sixteenth of the members, a whole component, every outsider, every noise or stray link, or a run of links, before single removals. The pair arbitraries of the permutation, cycle and unrelated-component laws now shrink as well, through the same shrinker.
- **Laws** generate their precondition (`Wanted`) and check it again in their body, so a case the shrinker makes that no longer meets it passes. Two laws are new. A component unrelated to the candidate and the condition changes no decision, evidence included, and links of the other relation and links with an end outside the scheme change no decision, evidence included. The evidence property now also requires every link a warning names to be in the graph.
- **`GeneratorTests.fs`** samples both tiers with fixed seeds and asserts the distribution below, that the large tier lies in 500 to 1,000 and the ordinary one at most 400, that a sample repeats with its seed, and that four faults of the model's own shrink from a case of 500 or more members to 3 to 8 concepts.

### The measured distribution

2,600 cases, 60 at each size from 1 to 40 and 200 at size 100, each size with its own seed. Each count is the number of cases carrying the label. Decisions, reasons and refusals are the model's, for the case's candidates and for up to twelve concepts offered alone. The test asserts a floor for each, from 3 for a refusal to 200 for a strategy.

| Label | Cases | Label | Cases |
|---|---|---|---|
| members 0-1 | 211 | flat | 434 |
| members 2-7 | 596 | forest | 685 |
| members 8-31 | 541 | DAG with several parents | 895 |
| members 32-127 | 614 | cyclic, one cyclic component | 376 |
| members 128-499 | 438 | cyclic, several cyclic components | 210 |
| members 500-1000 | 200 | several linked components | 1,197 |
| depth 0 | 532 | a route through outsiders | 835 |
| depth 1-2 | 866 | stray links | 1,178 |
| depth 3-9 | 814 | noise | 1,610 |
| depth 10-49 | 355 | negated | 540 |
| depth 50 or more | 33 | bindings | 1,088 |
| strategy ExactMatch | 727 | resolved by a binding or the fallback | 259 |
| strategy SetMembership | 368 | resolved to their scheme | 127 |
| strategy HierarchicalMatch | 1,505 | unresolved | 285 |
| Permitted | 1,378 | Denied | 1,600 |
| Undetermined MissingCandidate | 171 | Undetermined SeveralCandidates | 299 |
| Undetermined OutsideScheme | 719 | Undetermined AboveExclusion | 92 |
| Undetermined NoHierarchy | 91 | Undetermined NoApplicableBinding | 259 |
| refusal Cycle | 252 | refusal ConflictingBindings | 34 |
| refusal NoConcepts | 24 | refusal NoContract | 17 |
| refusal NoMatchStrategy | 26 | refusal NoScheme | 16 |
| refusal SeveralValues | 31 | refusal UnknownRelation | 9 |
| refusal UnreadableValue | 26 | refusal UnsupportedStrategy | 29 |
| refusal UnsupportedWildcard | 26 | | |

Before, every scheme had 1 to 10 concepts in the scheme, depth at most 9, one fixed binding, no defect and no second scheme, and the refusals reachable were the cycle alone.

### Filters

Before, eleven law properties filtered the generated cases. Measured over 10,000 cases of the old generator, which ignored the size:

| Law | Cases kept before | Cases meeting the precondition now |
|---|---|---|
| adding beneath a required concept | 48.7% | 100% |
| adding beneath an excluded concept | 47.9% | 100%, hierarchical only |
| removal never moves to Permitted | 72.5% | 100% |
| the cycle law | 44.5%, by `Gen.filter` | 100% |
| L9 | 38.0% | 100% |
| L10 | 67.0% | 95.2% |
| L11 | 22.1% | 100% |
| L12 | 15.9% | 100% |
| L14 | 11.3% | 100% |
| L16 | 72.5% | 100% |
| an unrelated component, new | | 100% |
| links not read, new | | 100% |

"Now" is measured over 1,000 cases at the ordinary tier's sizes. L10 keeps 95.2% since a generated contract with bindings may resolve to no scheme. A precondition met is not the law's consequent exercised. L11's consequent, a candidate strictly above an exclusion, arises in 24.7% of its cases, and adding beneath an excluded concept finds a member above the exclusion in 50.9%. The one filter left in a generator is on a contract alone, which keeps the 93.1% of generated contracts that resolve without a refusal, for properties that need the plan to build. Over every case, 19.8% are refused, and the model agreement checks each refusal.

### Seeded faults

Each was applied to `src/Obrys.Eligibility` in the worktree, the Eligibility test project was built and run, and the change was reverted. The sizes come from a temporary log of the arguments each property received and of each successful shrink, which was removed before the run below. A size is members, or members and outsiders where it has both.

| # | Seeded fault | What failed | First failing case, large tier | Shrunk to |
|---|---|---|---|---|
| 19 | L11 ignored, a candidate strictly above an exclusion Permitted | 7 of 118, three examples, L11 and the model agreement in both tiers | 959 (L11), 814 and 109 (agreement) | 2 members, in 18 and 19 shrinks, 0.2 s and 0.1 s |
| 20 | the walk not restricted to members, following links through outsiders | 26 of 118, four examples and the laws and model properties in one or both tiers | 665 and 1 (L9) to 981 and 85 (L12) | 1 to 10 members and 0 to 4 outsiders, in 12 to 247 shrinks, the longest 38.5 s |
| 21 | the cycle refusal dropped | 11 of 118, and 10 in a second run once the cycle law could shrink | 964 and 467 (the cycle law), 577 and 151 (agreement) | 2 or 3 members, in 19 to 24 shrinks, 0.5 s at most |
| 22 | the walk stops after 64 concepts | 2 to 4 of 118 in 4 of 5 runs, the model agreement, the evidence property, L10 and L11, mostly in the ordinary tier | 975 (agreement), 605 (L11) | 65 or 66 members in the ordinary tier, the least the fault needs, in 27 s to 76 s. The large tier's shrinks stopped at 240 and 280 members, in 44 s and 73 s |

Seed 22 is a fault only a larger domain reaches. The suite as it stood before this addendum passed with it in each of three runs. Seeds 19 and 20 were measured before the shrinker gained its eighths and sixteenths and the pair arbitraries their shrinkers. Seed 22 was measured once before the eighths and sixteenths, when its shrinks ended at 240 and 88 members after 117 s, and four times after.

### Cost

On 40 hierarchical schemes of 500 to 1,000 members and up to 5,789 links, a plan took 2.9 ms at the median and 1.6 s at most, deciding every question the case asks took 0.3 ms at the median and 24 ms at most, and the model's answers took 1.3 ms and 37 ms. The longest plans are the dense schemes, where the cycle check TD-06 describes walks from every member.

### Run, 2026-12-06, the generators over a sized domain

Linux x64, .NET SDK 10.0.404, four cores, by an agent in autonomous mode, each result read in full. The baseline before any change, `dotnet build --configuration Release` then `dotnet test --no-build --configuration Release`, built with 0 warnings and passed 848 tests, and the Eligibility test project ran 86 tests in 1.8 s.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | Restored all twelve projects, no `NU19xx` report, and no lock file changed. |
| `dotnet build --no-restore --configuration Release` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet test --no-build --configuration Release` | Passed. 880 tests, 0 failed, 0 skipped, in 22.1 s. |
| `dotnet test --no-build -c Release --project tests/Obrys.Eligibility.Tests`, ten times | Passed in each of ten runs, 118 tests and 0 failed, in 19.3 s to 41.3 s of wall time, a median of 26.0 s. No run failed, so no seed is reported. |
| the contract's `git grep` for the terms that must not be published | Printed nothing. |

| Test project | Tests | Passed | Before |
|---|---|---|---|
| Obrys.Domain.Tests | 6 | 6 | 6 |
| Obrys.Eligibility.Tests | 118 | 118 | 86 |
| Obrys.Store.Tests | 733 | 733 | 733 |
| Obrys.Application.Tests | 13 | 13 | 13 |
| Obrys.Publication.Tests | 3 | 3 | 3 |
| Obrys.Web.Tests | 7 | 7 | 7 |

In `Obrys.Eligibility.Tests` thirty-two came. The eighteen properties each run in two tiers, two of them new laws, which adds twenty. The model has five tests on hand-written cases, and `GeneratorTests.fs` holds seven, the distribution, the tiers' bounds, a repeated sample and four shrinks.

Not shown: Windows and the workflow, which run after the push, and agreement with LATTICE's compiled query, which is OB-4b. No scheduled run sets `OBRYS_PROPERTY_SCALE` yet. `vyd` still answers nothing of ours here, since this repository's `vyvid.toml` is not trusted on this machine.

## Addendum, 2026-12-06: the cycle check, the shrinker and the order of refusals

Decided by the maintainer on 2026-12-06. Linux x64, 4 cores, .NET SDK 10.0.404 on runtime 10.0.15, by an agent in autonomous mode, each result read in full. The commits are `a6bf095` for the cycle check, `9c24355` for the shrinker and `3666b96` for the order of refusals. The run of the whole suite is in the [OB-3b pack's addendum of the same day](OB-3b.md), 889 tests passed.

### The cycle check, closing TD-06

The plan finds the first member on a cycle, in sorted order, by one iterative pass of Tarjan's strongly connected components over the links among the members, where it walked from every member before. A member linked to itself is on a cycle, and so is every member of a component of more than one. The member reported is the one the walk reported. A new example plans and walks a chain of 100,000 members, and adds a link that makes a cycle of its middle 20,001 members, which is refused naming c050000.

Measured by a one-off program, not committed, on 178 generated hierarchical schemes of 500 to 997 members and up to 7,745 links, drawn with seed 4242 at the large tier's size, the ones with no defect. Each plan ran once to warm up and three times timed, and the median of the three was kept. Both versions built 139 plans and refused 39 for a cycle, the same outcomes.

| Version | Median over the schemes | Most |
|---|---|---|
| before, a walk from every member | 2.733 ms, 2.640 ms in a second run | 2,925.2 ms, 2,750.9 ms in a second run, at 992 members and 7,745 links |
| after, one pass | 2.052 ms | 12.142 ms, on the same scheme |

The check before is quadratic, so the chain of 100,000 was not run on it.

| Seeded fault | What failed |
|---|---|
| a member linked to itself is not marked as on a cycle | 9 to 10 of 119 tests, among them "a cycle of one link", the cycle law in both tiers, agreement with the model, warnings and evidence |
| the last member on a cycle is reported, not the first | 13 of 119, among them the chain of 100,000, "the model and the plan name the same member of a cycle", three cyclic examples, agreement with the model, evidence, candidates and warnings |

### The shrinker, closing TD-12

- The shrinker drops every member linked to no other at once, then everything but one of the eight largest components, before it drops one component at a time.
- It contracts chains. A run of members, each unnamed with one link up and one down, is contracted by halves from its middle, for the eight longest runs, and then one such member at a time. Each link into a contracted member is joined to every member above it, so a cycle through it stays a cycle.
- The model asks a large case about a sample of its members chosen by a stable hash of their names, where it took every so many members by position. A removal moved the positional sample, so a shrink lost the question that showed the failure, and a case stuck at 425 concepts.
- `GeneratorTests` pins the seeded fault "the walk stops after 64 concepts", stated in the model's terms. The first failing case of a fixed sample at the large tier's size has 560 members and 151 outsiders, and must shrink to 65 or 66 concepts in at most 200 steps. It shrinks to 65 in 124 steps, in about 8 s.

On the cases we found, the stable sample did the work and the contraction did not. With the contraction steps filtered out, the pinned case shrank to 65 concepts in 119 steps and 5.8 s, and a second case of 572 members shrank to 65 in 155 steps against 154 with them, 30.3 s against 40.6 s. The witnesses there are trees, with no long chain of unnamed members, so the contraction finds nothing to do. It is kept for a failure that rests on a long chain, which we have not yet generated.

The fault applied to `Walk.fs` in the worktree, with the whole Eligibility project run three times before and three times after, then reverted. The example of a chain of 100,000 fails in each run, as it should. The other failures, each property's case shrunk and the time its test took:

| Shrinker | Run | Property, tier | Concepts | Shrinks | Time |
|---|---|---|---|---|---|
| before | 1 | L10, large | 65 | 112 | 38.4 s |
| before | 1 | L11, ordinary | 153 | 29 | 75.8 s |
| before | 1 | agreement with the model, large | 290 | 29 | 70.2 s |
| before | 2 | agreement with the model, ordinary | 65 | 66 | 50.2 s |
| before | 2 | L11, ordinary | 65 | 91 | 60.3 s |
| before | 3 | L10, large | 204 | 48 | 31.6 s |
| after | 1 | L11, ordinary | 65 | 64 | 30.6 s |
| after | 1 | L10, ordinary | 65 | 68 | 31.8 s |
| after | 2 | agreement with the model, ordinary | 65 | 54 | 40.0 s |
| after | 2 | L11, large | 158 | 110 | 99.5 s |
| after | 3 | agreement with the model, large | 121 | 102 | 43.5 s |
| after | 3 | agreement with the model, ordinary | 65 | 55 | 50.3 s |
| after | 3 | L11, large | 123 | 101 | 82.1 s |

Every case in the ordinary tier now reaches 65. In the large tier the properties' shrinks stopped at 121 to 158 concepts, against 204 and 290 before. The pinned test uses the same shrinker on the fault stated in the model's terms and reaches 65, and why the properties' shrinks stop earlier is not yet known.

### The order of refusals

The order in which the plan reads a condition is not part of its contract, so a condition with several defects is refused for one of them, unspecified. `Plan.fs` says so. The model gives the set of refusals that apply, and the evaluator agrees with it when it refuses for one of them. A case with one defect has one refusal, so agreement stays exact there. A refusal that rests on the strategy does not apply where the strategy cannot be read: the relation, a cycle, and the scheme unless the condition names no required concept. The example of the model's refusals now lists each set, and the distribution test labels a case with every refusal that applies. No seeded fault was run for this change. It widens what the tests accept, and a refusal outside the set, such as the last member of a cycle in the second fault of the cycle check, still fails agreement.

| Test project | Tests | Passed | Before |
|---|---|---|---|
| Obrys.Eligibility.Tests | 120 | 120 | 118 |

The two new tests are the chain of 100,000 and the pinned shrink. Five runs of the project after the last commit passed 120 of 120, in 24.3 s to 27.9 s.

Not shown: Windows and the workflow, which run after the push. `vyd` still answers nothing of ours here, since this repository's `vyvid.toml` is not trusted on this machine.

## Addendum, 2026-12-06: the chain contraction shown on a long chain

Decided by the maintainer on 2026-12-06. A failure that rests on a long chain was to be generated, and the contraction kept only if it helped there. Linux x64, .NET SDK 10.0.404, by an agent in autonomous mode, each result read in full. Nothing under `src/Obrys.Eligibility` changed.

### The case

`GeneratorTests.chained` takes an ordinary case the plan builds under hierarchical match over our scheme and adds a chain of new members, 50 to 2,000 links long, from the candidate up to a required member. No condition names a member of the chain between them. The fault is test-local and stated in the model's terms, "the walk stops after 40 links", so it stays in the suite with no fault in `src/`. The shrinker was run as `shrinkWhile` runs it, with the contraction and with `shrinkCaseWith false`, which leaves the contraction steps out, from a one-off script over the built test assembly that is not committed.

### Figures

With the failure seen on the case's own candidate alone, at the ordinary tier's largest size, seeds 1 and 2, and at the large tier's size, seed 3:

| Size, seed | Chain | Case | With contraction | Without |
|---|---|---|---|---|
| 40, 1 | 50 | 439 concepts | 42 concepts, 13 steps, 0.1 s | 51 concepts, 10 steps, 0.2 s |
| 40, 1 | 100 | 104 | 42, 6 steps, 0.2 s | 101, 2 steps, 0.1 s |
| 40, 1 | 300 | 576 | 42, 15 steps, 0.2 s | 301, 9 steps, 1.5 s |
| 40, 1 | 1,000 | 1,011 | 42, 11 steps, 0.5 s | 1,001, 4 steps, 16.3 s |
| 40, 1 | 2,000 | 2,343 | 42, 13 steps, 1.1 s | 2,001, 5 steps, 111.5 s |
| 40, 2 | 50 | 145 | 42, 10 steps, 0.2 s | 51, 7 steps, 0.1 s |
| 40, 2 | 100 | 311 | 42, 13 steps, 0.2 s | 101, 9 steps, 0.2 s |
| 40, 2 | 300 | 345 | 42, 8 steps, 0.1 s | 301, 2 steps, 0.6 s |
| 40, 2 | 1,000 | 1,067 | 42, 11 steps, 0.6 s | 1,001, 4 steps, 17.7 s |
| 40, 2 | 2,000 | 2,374 | 42, 13 steps, 1.4 s | 2,001, 5 steps, 69.1 s |
| 100, 3 | 50 | 1,044 | 42, 16 steps, 0.1 s | 51, 13 steps, 0.1 s |
| 100, 3 | 300 | 813 | 42, 15 steps, 0.3 s | 301, 9 steps, 1.4 s |
| 100, 3 | 2,000 | 2,757 | 42, 19 steps, 1.5 s | not run |

42 concepts is the least the fault needs, the candidate, 40 members and the required member. Without the contraction the shrinker removes everything but the chain and stops, since removing a member or a link of the chain breaks it.

With the failure seen on every question a property asks (`questions`), on the same cases of seeds 1, 2 and 3, both shrinkers reached 42 concepts in the same number of steps, 9 to 20, in 0.1 s to 0.6 s. There a shorter part of the chain is still asked about, so the shrinker drops the chain's lower end by runs of members and single removals, and the contraction has nothing to add.

### Outcome

The contraction stays. It is what shortens a chain whose two ends the failure needs, as on the case's own candidate, and it costs nothing measurable where the failure does not need both ends. No property in the suite today that can see a fault in the walk asks the case's candidates alone, so in the suite's own runs it is the stable sample that shrinks such a failure, as the addendum above found.

`GeneratorTests` pins it. "the walk stops after 40 links, a chain of 50, 300 or 2,000 links contracted to the 42 concepts that show it" shrinks the three cases of seed 1 to 42 concepts in at most 30 steps, and shrinks the chain of 300 without the contraction to more than 300 concepts. With `shrinkCase` seeded to leave the contraction out, that test failed, the chain of 50 shrunk to 51 concepts in 10 steps, and the other 120 tests passed.

| Test project | Tests | Passed | Before |
|---|---|---|---|
| Obrys.Eligibility.Tests | 121 | 121 | 120 |

`dotnet build -c Release` built with 0 warnings and 0 errors. `dotnet test --no-build -c Release` passed 907 tests, 906 before, in 31.9 s. Five runs of the Eligibility project passed 121 of 121, in 22.5 s to 25.4 s. The comment on the store reader's `find` gained one sentence, and `SurfaceTests` in `Obrys.Store.Tests` still passes.

TD-18 records that the large tier's properties stop at 121 to 158 concepts under the seeded fault of 64 concepts. This work does not explain it, since that fault's witnesses are trees with no long chain.
