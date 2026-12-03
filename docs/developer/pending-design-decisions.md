<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Pending design decisions

A design question that must be answered before something can be built. A row leaves when a decision record answers it.

| # | Decision | Raised | Cost of deferring | Options known | Waits for | Bears on |
|---|---|---|---|---|---|---|
| PDD-01 | **Which layer the web host uses on ASP.NET Core is not chosen.** | 2026-12-03, the maintainer | `Obrys.Web` cannot be started | [OB-KDR-003](../architecture/decisions/OB-KDR-003-web-layer-and-language-boundary.md) proposes C# with Razor components behind an F# application layer, over Falco, Oxpecker and Giraffe | the maintainer's acceptance of OB-KDR-003 | OB-KDR-002, OB-2 |
| PDD-02 | **Where the system of record is kept is not chosen.** | 2026-12-03, the maintainer | `Obrys.Store` has no target | a relational database with a row for each aggregate and its version, or a document database with a document for each aggregate, the graph held in memory either way | the first vertical slice, OB-4, which shows how large an aggregate is | OB-KDR-002, OB-4 |
