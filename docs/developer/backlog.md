<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Backlog

Things we want built that no plan owns yet. A row leaves when a plan is written for it.

| ID | Idea | Raised | Why we want it | What exists | Status | Waits for | Bears on |
|---|---|---|---|---|---|---|---|
| BL-01 | A threat model, one document, as `AGENTS.md` asks under Hardening. A first proposal is at [threat-model.md](../architecture/threat-model.md), 2026-12-05, awaiting the maintainer's review | 2026-12-04, the maintainer | a slice that adds a way in, a store or a kind of principal has nothing to revise | nothing | open | the first slice that adds a way in beyond the read-only pages | OB-5 |
| BL-02 | A load and performance harness, run with one command and called by a scheduled workflow, comparing with a baseline measured in the same run | 2026-12-04, the maintainer | no figure exists for how Obrys behaves under load | nothing | open | OB-5, and OB-Q5 on the driver | OB-Q5 |
| BL-03 | Dynamic scanning of the application started from a build, on a schedule, and a penetration test by a person before the first release that holds real data | 2026-12-04, the maintainer | faults only a running application shows go unseen | nothing | open | OB-5 | BL-01 |
| BL-04 | A repository catalogue, read through Вивід, so that tools and documents name folders in one place. .NET code takes a file it needs through its project file and needs no catalogue at run time | 2026-12-04, the maintainer | each tool repeats a path in its own way | Вивід's catalogue feature | open | the first tool that finds a folder | OB-3 |
| BL-05 | A list of components carried by each release | 2026-12-04, the maintainer | a release cannot be traced to what it was built from | deterministic builds and lock files | open | the first release | |
