<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Technical debt

A shortfall in something that exists. A row leaves when a plan takes it on.

| # | Debt | Spotted | Cost while it stays | Likely home | Bears on |
|---|---|---|---|---|---|
| TD-01 | The workflow's two actions are pinned by version tag, where `AGENTS.md` asks for a commit. The run also warns that both target a deprecated Node version | 2026-12-04 | a moved tag would run code we did not review | a small change from a machine that can look up the commits, or Dependabot's first update | `.github/workflows/ci.yml` |
| TD-02 | That the workflow fails on a package with a known advisory has not been shown by a seeded fault | 2026-12-04 | the rule in `AGENTS.md` rests on the SDK's default behaviour, unverified | a slice that seeds a package with an advisory and records the failure | `Directory.Build.props` |
