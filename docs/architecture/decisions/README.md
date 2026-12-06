<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Decision records

A decision that shapes the architecture, the model or the toolchain is recorded here as `OB-KDR-nnn`, numbered in order. A record is Proposed until the maintainer accepts it, and an accepted record is changed only by an addendum or a later record that supersedes it.

| ID | Decision | Status |
|---|---|---|
| [OB-KDR-001](OB-KDR-001-licences.md) | Code and the ontology's extracted files under MPL-2.0, documents under CC-BY-SA-4.0, contributions by sign-off | Accepted, 2026-12-03 |
| [OB-KDR-002](OB-KDR-002-repository-layout-and-toolchain.md) | The repository's layout, F# and C# on .NET 10, LATTICE at a pinned release, and Вивід for the index and the board | Accepted, 2026-12-03 |
| [OB-KDR-003](OB-KDR-003-web-layer-and-language-boundary.md) | The web layer in C# on ASP.NET Core with Razor components, behind an F# application layer | Accepted, 2026-12-04 |
| [OB-KDR-004](OB-KDR-004-lattice-compilers-and-generated-files.md) | LATTICE's compilers run at design time from the pinned release, and their output is committed | Accepted, 2026-12-04 |
| [OB-KDR-005](OB-KDR-005-testing.md) | Properties and models first, on Expecto and FsCheck 3, with MSTest for pages and NSubstitute for C# | Accepted, 2026-12-04 |
| [OB-KDR-006](OB-KDR-006-dotnetrdf.md) | dotNetRDF's core package holds the graph and runs LATTICE's compiled SPARQL, behind the store, with a transitive pin and a function of our own in place of one faulty built-in | Accepted, 2026-12-05 |
| [OB-KDR-007](OB-KDR-007-eligibility-evaluated-at-run-time.md) | Eligibility is evaluated at run time from criteria held as data, by a plan and an evaluator written in F#, with LATTICE's compiled SPARQL as the oracle | Accepted, 2026-12-05 |
| [OB-KDR-008](OB-KDR-008-storage-log-of-changes.md) | A log of changes in a relational database is the authority and the in-memory graph is rebuilt from it, with a snapshot to bound start-up, files behind an interface of our own, and cloud packages in projects of their own | Proposed, 2026-12-06 |
