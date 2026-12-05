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

**1. Where does the applied ontology live, and is it a literate specification?**

The maintainer asks whether Obrys can write its ontology as a literate README, as LATTICE's layers do, and build the Turtle with LATTICE's extractor. What reading the extractor at LATTICE's `main` shows:

- It is one script, `tools/literate_extract.py`, with `literate_grammar` and `lattice_repo_catalogue` beside it. It is not an installable package, so Obrys would run it from the tree OB-3 fetches.
- It finds a file named `repository-catalogue.md` at or above the README and reads the module's entry from it, and writes under `ontology/<module>/` of the root it is given. The catalogue's format is LATTICE's own: roles, kinds, and a module entry held in the README's extraction contract. Its kinds say where a module sits in LATTICE's tree, for example `applied` under `ontology/applied/`.
- It writes an SPDX header on each file, and the identifier is a constant in the script, MPL-2.0. OB-KDR-001 puts Obrys's ontology under CC-BY-SA-4.0, so the extractor as it stands would write the wrong licence on every file. This alone needs a change in LATTICE before option (a) can be taken.
- Whether it runs over a root that is not a LATTICE checkout has not been measured. LATTICE measured that for its compilers and not for this tool.

Options.

- **(a) Literate, with LATTICE's extractor run from the fetched tree.** One layout and one grammar across both projects, and a reader of LATTICE reads Obrys. Obrys then carries a `repository-catalogue.md` in LATTICE's format, and depends on a tool LATTICE has not offered for use outside its checkout. A change to the grammar at a later tag is a migration.
- **(b) Hand-written Turtle now, literate later.** Nothing new. The README and the Turtle can drift, which is the fault the extractor exists to prevent.
- **(c) Literate, with an extractor of our own.** No dependency on LATTICE's tooling, and a second implementation of a grammar LATTICE owns.

Leaning (a) as where Obrys ends, and (b) for OB-4. Option (a) needs two things from LATTICE first: the licence header taken from the project and not from a constant, and a measure, as LATTICE made for its compilers, of the extractor run outside a checkout over a module that is not LATTICE's. Both are a slice in LATTICE's plan for .NET services, proposed there and not here. The ontology in OB-4 is small enough that moving from (b) to (a) later costs little.

**2. One module or two?** The applied ontology for assets, and the standard with its profile, change for different reasons. Leaning two modules from the start, `obrys` for the asset model and one for the worked standard, so that a standard never becomes part of the model.

**3. Where is the compiled SPARQL kept?** OB-KDR-004 commits it. Leaning beside the profile it was compiled from, under a `generated` folder a check owns, never under `src/`.

**4. What does a decision carry across the language boundary?** A union of three cases in F#, each with its evidence, read from C# by a `Match` with one function for each case, as OB-KDR-003's addendum has it. Undetermined carries which fact was absent.

**5. Does evaluation write?** LATTICE's compiled eligibility may be a query alone or may write decisions as a graph. If it writes, OB-KDR-006's rewrite and the update path are on OB-4's path. To be read from the compiler's output in OB-3 before OB-4 is briefed.

**6. Does the generated-graph property need a shrinker of its own?** `AGENTS.md` says a model of any size does. Leaning yes, one that removes assets, then facts, so a failure is reported as the smallest graph that disagrees.

## Order

1. OB-3, and with it the answers to questions 1 and 5.
2. OB-KDR-006 accepted, the package added with its pin, and the rewrite built with its tests.
3. OB-Q4 read against the queries the compiler wrote.
4. OB-4 briefed from this sketch.
