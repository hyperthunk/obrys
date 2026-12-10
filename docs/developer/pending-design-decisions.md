<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Pending design decisions

A design question that must be answered before something can be built. A row leaves when a decision record answers it.

| # | Decision | Raised | Cost of deferring | Options known | Waits for | Bears on |
|---|---|---|---|---|---|---|
| 1 | Whether coverage runs from a `mise` task. OB-2d was asked for one, and OB-KDR-002's addendum of 2026-12-05 keeps `mise.toml` to `[tools]` and every command a plain `dotnet` command, never a `mise run` task | 2026-12-07, OB-2d | none. `dotnet fsi tools/coverage.fsx` runs it with or without mise | keep the plain command, or add `[tasks."test:coverage"]` with `run = "dotnet fsi tools/coverage.fsx"` to `mise.toml` and an addendum to OB-KDR-002 that allows tasks | the maintainer | OB-KDR-002, OB-KDR-005 |
