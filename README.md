<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Obrys

Obrys is a knowledge graph for enterprise architecture and technology. It holds assets, architectural elements, and the policies, standards and controls that govern them, and it evaluates the controls against the assets.

It is built on [LATTICE](https://github.com/nebularis/lattice), whose layers below Instrument supply the model: identity, versions and evidence, governed vocabularies, quantities, parties, reusable wordings, and three-valued checks over a class of subjects. Obrys adds an applied ontology for the domain and an application on .NET.

**Status.** Early. The repository holds its working agreement, its decisions, its plan and the skeleton of its solution. No code is released.

## Build and test

The .NET SDK named in `global.json` is all a build needs. A developer who uses mise gets that SDK from `mise.toml` once the file is trusted, and runs the same `dotnet` commands. From the root, run `dotnet restore --locked-mode`, then `dotnet build` and `dotnet test`. Every test project runs on Microsoft.Testing.Platform, which `global.json` selects for `dotnet test`, so one project runs with `dotnet test --project tests/Obrys.Domain.Tests`. The F# tests use Expecto with FsCheck 3 and the C# tests use MSTest (OB-KDR-005). Package versions are stated in `Directory.Packages.props` and restored from the `packages.lock.json` beside each project, so a change to a package is restored once without `--locked-mode` and the changed lock files are committed.

### Coverage

`dotnet fsi tools/coverage.fsx` builds in Release and runs the whole suite with code coverage, and `dotnet fsi tools/coverage.fsx --no-build` runs what a Release build left. Every test project carries coverlet's extension for Microsoft.Testing.Platform, which measures nothing unless a run asks for it, so `dotnet test` alone is unchanged. The script merges each test project's result with ReportGenerator, a local tool restored from `dotnet-tools.json`, prints a summary by assembly and class, and writes an HTML report to `artifacts/coverage/report/index.html`, which git ignores. It fails when a test fails, and when the line coverage of Obrys's own assemblies, all test projects merged, is under the gate, `lineGate` at the top of the script. Branch coverage is shown and not gated. What is measured and what is excluded is in `tools/coverage.testconfig.json`. Continuous integration runs it on the Linux leg, writes the summary to the job's page and keeps the HTML report as the artifact `coverage-report`. The tool, the gate and the exclusions are proposed in OB-KDR-005's addendum of 2026-12-07.

## Layout

| Path | Holds |
|---|---|
| `ontology/` | the applied ontology, its shapes, schemes and examples |
| `src/` | the application's projects, `Obrys.Domain`, `Obrys.Store` and `Obrys.Application` in F#, `Obrys.Web` and `Obrys.Publication` in C# (OB-KDR-003) |
| `tests/` | one test project for each source project |
| `tools/` | scripts that set up and check a checkout, such as the setup for a cloud session |
| `docs/architecture/decisions/` | decision records, `OB-KDR-nnn` |
| `docs/developer/` | plans, sketches, status records, Validation Packs and the registers |
| `LICENSES/` | the text of each licence a file names |

## Licences

Code is under [MPL-2.0](LICENSES/MPL-2.0.txt), and so are the ontology's files extracted from a module's README. Documents, a module's README among them, are under [CC-BY-SA-4.0](LICENSES/CC-BY-SA-4.0.txt). Each file says which in an SPDX header, or `REUSE.toml` says it for a file that cannot carry one. LATTICE's ontologies are fetched at a pinned release and keep their own licence.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Contributions are signed off under the Developer Certificate of Origin, and AI-assisted contributions are disclosed as [GENAI_CONTRIBUTION.md](GENAI_CONTRIBUTION.md) asks.
