<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-KDR-001: Licences and contributions

**Status:** Accepted, 2026-12-03
**Date:** 2026-12-03
**Related:** none

## Context

Obrys is meant to be used and contributed to. It builds on LATTICE, whose code is under MPL-2.0 and whose documents and ontologies are under CC-BY-SA-4.0.

## Decision

1. **Code is under MPL-2.0.** A change to a file of Obrys is published under the same licence, and Obrys may be combined with code under another licence.
2. **Documents and the applied ontology are under CC-BY-SA-4.0.**
3. **Each file says its licence** in an SPDX header, or `REUSE.toml` says it for a file that cannot carry one. `LICENSES/` holds each licence's text.
4. **Contributions are signed off** under the Developer Certificate of Origin 1.1. No contributor agreement is asked for.
5. **LATTICE's ontologies are distributed unmodified**, at a pinned release, under their own licence and with their notices.

## Consequences

- The licences match LATTICE's, so code and cases can move between the two projects without a relicensing question.
- With no contributor agreement, the licence of a contributed file cannot later be changed without its contributors.
- A dependency is taken only where its licence is compatible with MPL-2.0, and its licence is checked before it is added.

## Alternatives considered

- **Apache-2.0**, which asks for nothing back when a file is changed.
- **AGPL-3.0**, which many organisations do not permit, and they are the intended users.

## Addendum, 2026-12-05: the ontology follows LATTICE's split

**Status:** Proposed, 2026-12-05

The Context above says LATTICE's ontologies are under CC-BY-SA-4.0. That was wrong. At LATTICE's `main` a module's README, which is the literate source of its ontology, carries CC-BY-SA-4.0, and the Turtle extracted from it carries MPL-2.0, written by the extractor as each file's first line.

Obrys writes its applied ontology the same way (OB-Q8 of the [foundations plan](../../developer/plans/foundations.md)), so decision 2 is replaced by these three.

2a. **Documents are under CC-BY-SA-4.0.** A module's README is a document, including the fenced blocks its ontology is extracted from.
2b. **The ontology's extracted files are under MPL-2.0**: the specification, vocabulary and shapes written under `ontology/<module>/`. So are the files LATTICE's compilers write from them, and the SPARQL and RDF fixtures of the tests, as code.
2c. **An example graph written by hand is under MPL-2.0**, as LATTICE's are.

Consequences.

- The licences now match LATTICE's file for file, so LATTICE's extractor writes the right header with no change, and a term or a shape can move between the projects without a relicensing question.
- One text is published under two licences: a block in a README under CC-BY-SA-4.0 and the same block in a Turtle file under MPL-2.0. We are the author of both, so each is ours to grant. A contributor's sign-off covers both, since a change to a README is a change to the files extracted from it.
- A reader who takes the Turtle owes what MPL-2.0 asks, a changed file published under the same licence, and not the share-alike of the documents.
- No ontology file exists yet, so nothing is relicensed.

On acceptance the root README's licence line is changed to say the same.
