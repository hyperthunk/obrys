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
