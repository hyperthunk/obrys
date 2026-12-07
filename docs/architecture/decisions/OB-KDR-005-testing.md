<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-KDR-005: Tests are properties and models first, on Expecto and FsCheck, with MSTest for pages

**Status:** Accepted, 2026-12-04
**Date:** 2026-12-04
**Related:** [OB-KDR-002](OB-KDR-002-repository-layout-and-toolchain.md), [OB-KDR-003](OB-KDR-003-web-layer-and-language-boundary.md)

## Context

Obrys evaluates standards over a graph of assets and reports a decision for each. A wrong decision is a silent fault, and examples chosen by hand reach few of the cases a graph can hold. The first skeleton used MSTest alone, with a few examples for each project.

## Decision

1. **A law is tested as a property.** Where a function has a law, such as a round trip, an order that does not matter, an idempotent step or a bound, a test states it over generated input. An example test stands beside it only to document a case.
2. **A component that holds state is tested against a model.** The test generates sequences of commands, runs them on the component and on a small model of it, and compares after each step. The store and an aggregate's version history are the first.
3. **The F# test projects use Expecto with FsCheck 3**, run under `dotnet test`. Generators are shared modules, one for each source project, and a property labels its cases.
4. **C# is tested from F#** where the subject is behaviour. **MSTest stays** for tests of rendered pages, which are written in C#.
5. **Mocking: NSubstitute in C#.** In F#, an object expression or a passed function stands in for a dependency, with no library.
6. **A test package is referenced by test projects alone.** A check fails if a source project references one.
7. **A failing property's seed is recorded** in the test's output, and a fault found by a property gets an example test that pins it.

## Consequences

- Five third-party packages enter the test projects and none ships: Expecto, Expecto.FsCheck, FsCheck, YoloDev.Expecto.TestSdk and NSubstitute. Each is watched for advisories with the rest.
- Two test frameworks run under one `dotnet test`.
- A property suite takes longer than an example suite. A slow property is given a smaller case count in the ordinary run and its full count in a scheduled run.

## Alternatives considered

- **MSTest alone.** One publisher, and no generated input without writing the generators' engine ourselves.
- **FsCheck 2**, which the maintainer's earlier suites use. Version 3 is the maintained line and keeps the state machine.
- **Hedgehog**, whose shrinking is integrated. It has no state machine as developed as FsCheck's.

## Addendum, 2026-12-07: code coverage

Proposed, 2026-12-07, by OB-2d. Not yet accepted.

1. **coverlet measures coverage**, through its extension for Microsoft.Testing.Platform, `coverlet.MTP`, MIT, published by the coverlet project of the .NET Foundation. `Directory.Build.targets` adds it to every project that sets `IsTestProject`, and to no source project, so the check of decision 6 holds. It measures nothing unless a run passes its option, so `dotnet test` is unchanged. It is the sixth third-party test package, and it raises the testing platform the F# test projects resolve from 2.3.3 to 2.5.2, the line the MSTest projects already use.
2. **ReportGenerator merges and reports**, Apache-2.0, as a local tool pinned in `dotnet-tools.json` at the root. One HTML report, a text summary and a summary for the workflow's job page are written to `artifacts/coverage/`, which git ignores.
3. **One command runs it**, `dotnet fsi tools/coverage.fsx`, a plain `dotnet` command as OB-KDR-002 asks, the same on Linux and on Windows.
4. **What is measured.** Obrys's own assemblies, with the test assemblies, other packages, code marked `ExcludeFromCodeCoverage` or `GeneratedCode`, and the web host's `Program.cs` excluded, each in `tools/coverage.testconfig.json`. Compiler-generated code is measured, since the F# compiler marks as generated the closures and the second halves of long functions it splits off (`name$cont@line`), which hold most of some functions' logic. Excluding them, coverlet's default, left whole functions out of the figures.
5. **The gate is on line coverage overall**, all test projects merged, a little under the measured baseline, stated once as `lineGate` in the script. Branch coverage is reported and not gated, since the two tools measured counted branches in F# code differently by half.
6. **Continuous integration runs it on the Linux leg**, after the ordinary test step, writes the summary to the job's page and keeps the HTML report as an artifact.
7. **A process started apart**, such as the web host driven by a browser suite, is measured by `coverlet.console` with the same filters, and its report is merged with the suite's by giving it to the same ReportGenerator call. Nothing runs that way yet.

**Alternatives considered.** Each was run against this repository on 2026-12-07, and OB-2d's Validation Pack has the figures.

- **Microsoft's code coverage**, `Microsoft.Testing.Extensions.CodeCoverage`, with `dotnet-coverage` for a process started apart. Dynamic instrumentation, no measurable cost, compiler-generated code measured by default, and a server mode that suits a long-lived host. Rejected for its licence, the Microsoft .NET Library terms, closed source. The MSTest package already brings it into the two C# test projects, transitively.
- **coverlet's MSBuild and VSTest forms**, `coverlet.msbuild` and `coverlet.collector`. Neither works under Microsoft.Testing.Platform, which every test project runs on. The first measured nothing and reported nothing, and the second was refused as an unknown option.
- **AltCover**, MIT, written in F#. Its integration with `dotnet test` reaches only VSTest in the released 9.0.189. Instrumenting the built assemblies works, but the instrumented `Obrys.Eligibility` references AltCover's recorder, which fails the test that it references FSharp.Core alone, and for the store's tests it reported 21 per cent of sequence points visited where the other two tools reported about 88 per cent of lines, which we did not explain.
