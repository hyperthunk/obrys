<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-KDR-007: Eligibility is evaluated at run time, from criteria held as data, by a plan and an evaluator written in F#

**Status:** Accepted, 2026-12-05
**Date:** 2026-12-05
**Related:** [OB-KDR-004](OB-KDR-004-lattice-compilers-and-generated-files.md), whose decisions 1 and 3 this record narrows for Eligibility. [OB-KDR-006](OB-KDR-006-dotnetrdf.md), whose decision 2 it replaces. [OB-KDR-005](OB-KDR-005-testing.md)

## Context

Obrys is a deployment of LATTICE. An architect writes a standard in the running application, and its clauses state criteria in LATTICE's Eligibility terms. Those criteria are data that arises while the application runs, and so are the vocabularies they name, which a deployment extends, adapts or replaces. Assets arrive later as RDF, and each criterion is evaluated against them.

OB-KDR-004 has LATTICE's compilers run at design time and their output committed, and OB-KDR-006 has a profile evaluated by that compiled SPARQL. Both assume the criteria are known when the application is built. They are not. LATTICE's compiled query also holds the resolved scheme, the required and excluded concepts and whether the scheme has a hierarchy, so a deployment that binds another scheme needs a new compilation, and LATTICE's compilers are written in Python.

LATTICE intends to generate run-time components, compilers and interpreters alike, for several platforms from its formal definitions. Until it does, Obrys writes the .NET components it needs by hand, in a form the generated ones can replace.

Three spikes inform the choice, each in `spikes/` with its method and results.

- **Property paths.** dotNetRDF 3.5.2 passes 737 of 886 cases of the paths a hierarchy needs, with a comparison that tells no row from one row with nothing bound ([the spike](../../../spikes/property-paths-skos-hierarchy/README.md)). The forms LATTICE's compiled query uses pass on data without cycles. Eight defects surround them, among them `+` omitting the start node on a cycle, `+` with a constant end giving an unbound row that makes `EXISTS` wrong, and `EXISTS` answering wrongly for a solution that leaves its variable unbound. The compiled query reaches each `EXISTS` only with one candidate, so we expect the last not to change a decision.
- **The graph API against SPARQL.** A walk of our own over asserted triples, with a visited set and no reasoner, agrees with a hand-written oracle in every closure case. The graph API and the query engine use the same indexes, read from the library's source and measured. The walk is faster in each timing taken, 4 ms against 50 ms for the assets under the root of 2,000 concepts.
- **The reasoners.** The library's SKOS reasoner keeps one parent for a concept, copies mapping links up a hierarchy and does not end on a cycle. Inference runs once and is never retracted. Nothing in Obrys may rest on them.

A probe of 2026-12-05 ran the nested decision expression of LATTICE's compiled query on the engine, with full IRIs, and it gave the expected decision for each of six candidates. The same expression with prefixed names inside an `EXISTS` makes the engine's parser throw.

## Decision

1. **Eligibility criteria are evaluated at run time from the graph that holds them.** Authoring a criterion, or loading or binding a vocabulary, needs no build, no release and no process outside the application.
2. **A plan is built in F# from the criteria.** It reads a condition or a profile, resolves the binding of its scheme contract to a scheme for the context and time it is given, refuses a scheme whose walked relation holds a cycle or whose members the walk would leave, and holds the required and excluded concepts, the relation and the strategy. It follows LATTICE's Eligibility and Vocabulary layers and the laws they state, and invents no semantics. *Since the [addendum of 2026-12-06](#addendum-2026-12-06-a-link-that-leaves-the-scheme) a link that leaves the members is ignored and reported as a warning, and only a cycle among the members is refused. Since the [second addendum of that day](#addendum-2026-12-06-a-cycle-is-refused-only-where-the-condition-walks) a cycle is refused only for a condition that walks the hierarchy, and is otherwise reported as a warning.*
3. **An evaluator in F# decides from a plan and the facts**, reading the graph through the store and walking a hierarchy in its own code. It gives Permitted, Denied or Undetermined with the evidence it read, and for Undetermined the reason, in the terms LATTICE names. Whether a plan is interpreted on each use or turned once into a function and kept is a matter of speed, decided by measurement, and changes no result.
4. **The plan and the evaluator sit behind one interface**, stated in types of our own, so that components LATTICE generates can take their place. Nothing outside them knows how a decision was reached.
5. **One code path.** A page that tries a criterion against a vocabulary and an asset calls the function a real evaluation calls.
6. **LATTICE's compiled SPARQL is the oracle and not the run-time path.** For fixture profiles the compilers still run at design time from the pinned release, and their output is committed, by OB-KDR-004. Tests require the evaluator to agree with that query on generated graphs, with LATTICE's conformance cases and with the corpus of its reference evaluator. OB-KDR-006's entry point runs the oracle, and stays the only caller of the engine.
7. **No reasoner.** Obrys references no inference package, and a closure is computed where it is needed.
8. **A compiler from the plan to SPARQL is not built now.** It may be added over the same plan where a readable or portable form of a criterion is wanted, and it then writes full IRIs and only the path forms the spikes showed correct.

## Consequences

- A second implementation of LATTICE's Eligibility semantics exists until LATTICE generates one. The tests of decision 6 are what keeps the two in agreement, and a disagreement is reported to LATTICE as well as fixed here.
- OB-KDR-004's "no compiler is ported to .NET" holds for the compilers, and no longer means that nothing of LATTICE's semantics is written in .NET. OB-KDR-006's decision 2 is replaced by decisions 3 and 6.
- The engine's path defects do not reach a decision. They can still reach the oracle, so a difference between the evaluator and the oracle is read against the recorded defects before either is called wrong.
- A vocabulary loaded in a deployment never passes through LATTICE's compiler, so the plan's checks of decision 2 are the only ones it meets.
- The evaluator reads a consistent view of the graph, the union where data lies in several graphs, and takes a snapshot before a change. These rules are tested. *Since 2026-12-06 no snapshot is taken: the store builds a plan from the engine's own indexes with every write held off until the plan is built, by OB-KDR-006's addendum of that date, and a decision is then made from the plan alone. The plan is built by the store's `eligibilityPlan`, and no caller holds a reader of the graph.*
- The first vertical slice is cut again around the plan and the evaluator.

## Alternatives considered

- **Python inside the .NET process, or a Python worker behind a message broker.** Each reuses the reference compiler unchanged. Each puts a second run time, and the second a broker as well, into every deployment, including one on a laptop.
- **A compiler in F# that writes SPARQL, as the run-time path.** The artefact matches LATTICE's and can be read. Every decision then rests on the part of the engine where the spikes found the most defects, and the plan must be written either way.
- **Compilation at design time alone.** Criteria and bound vocabularies would change only with a release of the application.

## Open

- **LATTICE's engine-neutral corpus is thin**, read from its sources on 2026-12-05. Four eligibility cases give eight decisions, one of them hierarchical, with no diagnostic, no scoped or timed binding and nothing for the laws on exclusions alone, flat schemes, readings, closures or set comparison. The semantics are tested well, in Python, by about 195 tests of the compilers and 81 of the reference evaluator, whose sweeps already write their inputs as Turtle. A corpus another implementation runs as data is better made in LATTICE, where the manifest and the runner are, and it needs three decisions there: how an expected diagnostic and an expected refusal are written, how a case states its resolution time and scope, and whether a diagnostic is compared. Until it exists, decision 6 rests on agreement with the compiled query over graphs we generate, and on the four cases.
- LATTICE's reference evaluator decides from values already read and has no plan, and its compiler's plan reads the graph and has no evaluator. The two together are the model for decisions 2 and 3. The reasons for Undetermined exist today only in the compiled query's rows.

## Answered by the maintainer, 2026-12-05

- **The first plan covers** the concept conditions with exact, set and hierarchical matching and a question's single candidate. Evidence bindings come next.
- **The interface of decision 4 lives in a project of its own**, which a component LATTICE generates replaces whole.

## Addendum, 2026-12-06: a link that leaves the scheme

Accepted by the maintainer, 2026-12-06. It narrows decision 2.

- **A scheme whose walked relation holds a cycle among its members is refused.**
- **A link of the walked relation with an end outside the scheme's members is ignored.** The walk stays among the members, a link whose subject or object is not a member is not read, and evaluation carries on. This is what LATTICE's plan module and reference evaluator do, so a decision does not change when a component LATTICE generates replaces ours (decision 4). Whether the scheme has any link of the relation (L14) counts links between two members alone. A cycle that passes through a concept outside the scheme is broken by the restriction and is not refused, as in the plan module. The reference evaluator ignores the same links and refuses no cycle.
- **An ignored link is reported as a warning.** The plan lists each link of the relation with one end a member and the other outside the members or not an IRI, and the entry gives the list as facts, so the application can show it. A link between two concepts outside the scheme touches no member and is not listed.

LATTICE's compiled query does not check membership on the way along a path, so there a route through a concept outside the scheme can join two members. This has been reported to LATTICE. The oracle of OB-4b may therefore differ from the evaluator on such a graph, and a difference there is read against this addendum before either is called wrong.

## Addendum, 2026-12-06: a cycle is refused only where the condition walks

Accepted by the maintainer, 2026-12-06. It narrows decision 2 and the first addendum's refusal of a cycle.

- **A cycle among the scheme's members is refused only for a condition that walks the hierarchy**, which is a condition under `elg:HierarchicalMatch`. L9 gives hierarchical match no truth condition over a cyclic scheme, and `elg:HierarchyWellFoundednessShape` reports a cycle only for a hierarchically matched condition.
- **A condition matched exactly or by set is evaluated on a cyclic scheme.** It decides by equality and never follows a link, so a cycle changes none of its decisions. Where it reads the scheme, which it does for exclusions only (L12), membership is unaffected and the cycle is reported as a warning beside the ignored links of the first addendum. A condition with a required concept reads no scheme and reports nothing.
- **A cycle is among the members, as before.** A cycle that passes through a concept outside the scheme is broken by the restriction of the walk, is no cycle of the scheme, and is neither refused nor reported as one.

LATTICE made the same decision for its own sources on the same day, narrowing its plan module, which refused a cycle for every condition that needs the scheme, to match L9 and the shape. Our plan and LATTICE's therefore agree, and a component LATTICE generates decides as ours does (decision 4).
