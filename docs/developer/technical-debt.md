<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Technical debt

A shortfall in something that exists. A row leaves when a plan takes it on, or when a change closes it and a Validation Pack records how.

| # | Debt | Spotted | Cost while it stays | Likely home | Bears on |
|---|---|---|---|---|---|
| TD-03 | AngleSharp is pinned to 1.11.0 in `Directory.Packages.props`, with `CentralPackageTransitivePinningEnabled`, because `dotNetRdf.Core` 3.5.2 asks for 1.4.0, which the audit reports an advisory against (GHSA-pgww-w46g-26qg, fixed in 1.5.0) | 2026-12-05 | the store runs on an AngleSharp newer than the one the package was built against, and the pin changes the lock file of every project that reaches `Obrys.Store` | remove the pin and the setting when a `dotNetRdf.Core` release asks for 1.5.0 or later. `PinTests` in `tests/Obrys.Store.Tests` fails on the day the lock file shows that and names this row | OB-KDR-006, OB-3a |
| TD-04 | `ENCODE_FOR_URI` on `dotNetRdf.Core` 3.5.2 returns a literal with no text and the partly encoded text as its language tag. `Obrys.Store` carries a function of our own, a replacement of the built-in in query and update text, and a check that refuses a call left in, all in `EncodeForUri.fs`, `Replacement.fs` and `Check.fs` | 2026-12-05 | about 400 lines that follow the engine's tokeniser and parsed classes, and a refusal of a query that spells the built-in in a way the tokeniser cannot find, such as a relative IRI resolved against a `BASE` | when a release corrects the built-in, remove the function, the replacement and the check's rows for the built-in, and keep the rest of the check. The test `UPSTREAM DEFECT` in `UpstreamTests.fs` fails on the day it does. BL-06 reports the defect | OB-KDR-006, OB-3a, BL-06 |

Closed 2026-12-05, each recorded in the [hardening Validation Pack](validation/hardening-2026-12-05.md): TD-01, the workflow's actions pinned by commit, and TD-02, the advisory failure shown by a seeded fault.
