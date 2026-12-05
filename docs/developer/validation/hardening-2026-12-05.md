<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Hardening, 2026-12-05: Validation Pack

**Closes:** TD-01 and TD-02 of the [technical debt register](../technical-debt.md), both raised 2026-12-04 against the Hardening section of `AGENTS.md`.
**Run:** 2026-12-05, Linux x64, .NET SDK 10.0.404. Authored by an agent in autonomous mode, so each result below was read in full.

## TD-02, a package with a known advisory fails the restore

`Directory.Build.props` now states the audit, where before it rested on the SDK's default: `NuGetAudit` on, `NuGetAuditMode` `all` so transitive packages are audited, and `NuGetAuditLevel` `low` so every severity reports. Under warnings as errors each report fails the restore.

Each fault was seeded in `tests/Obrys.Web.Tests` and `Directory.Packages.props`, then removed. The tree was restored in locked mode afterwards and `git status` showed the property change alone.

| Seeded fault | Command | Result |
|---|---|---|
| none | `dotnet restore --locked-mode` | Restored all ten projects |
| a direct reference to Newtonsoft.Json 12.0.3 | `dotnet restore tests/Obrys.Web.Tests --force-evaluate` | Failed, exit 1, `error NU1903` naming GHSA-5crp-9r3c-p9vr |
| a direct reference to Microsoft.AspNetCore.Mvc.NewtonsoftJson 3.1.0, which brings Newtonsoft.Json 12.0.2 transitively | the same | Failed, exit 1, `error NU1903` naming the transitive package |
| Newtonsoft.Json 12.0.3 already written into the lock file, the case of an advisory published after a package was locked | `dotnet restore --locked-mode`, the workflow's own command | Failed, exit 1, `error NU1903` |

Not shown: a low or moderate advisory, since the three faults used one high advisory. The audit reads the advisory data of the package source at restore time, so a restore with no network reports nothing.

## TD-01, the workflow's actions pinned by commit

| Action | Was | Now |
|---|---|---|
| `actions/checkout` | `v4`, a tag that moves, on a deprecated Node version | commit `3d3c42e5aac5ba805825da76410c181273ba90b1`, release v7.0.1 |
| `actions/setup-dotnet` | `v4`, the same | commit `0f4a354dd5547a28c70b7853dbd95d5b67886e73`, release v6.1.0 |

Each commit was read with `git ls-remote` against the action's repository. Both tags are lightweight, so the tag's identifier is the commit. Dependabot's `github-actions` updates move a pinned commit and its version comment together.

The workflow passed on `ubuntu-latest` and `windows-latest` at commit `ed06c2c`, read from the commit's check runs.
