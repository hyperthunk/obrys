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
