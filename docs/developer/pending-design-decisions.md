<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Pending design decisions

A design question that must be answered before something can be built. A row leaves when a decision record answers it.

| # | Decision | Raised | Cost of deferring | Options known | Waits for | Bears on |
|---|---|---|---|---|---|---|
| PDD-01 | **Which F# layer the web host uses on ASP.NET Core is not chosen.** | 2026-12-03, the maintainer | `Obrys.Web` cannot be started | Falco, Oxpecker and Giraffe, with plain minimal APIs as the baseline. Handlers stay plain functions over the request so the choice is cheap to change | a comparison of their dependencies and vulnerability records | OB-KDR-002, OB-2 |
| PDD-02 | **Where the system of record is kept is not chosen.** | 2026-12-03, the maintainer | `Obrys.Store` has no target | a relational database with a row for each aggregate and its version, or a document database with a document for each aggregate, the graph held in memory either way | the first vertical slice, OB-4, which shows how large an aggregate is | OB-KDR-002, OB-4 |
