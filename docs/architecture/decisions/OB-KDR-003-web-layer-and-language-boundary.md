<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-KDR-003: The web layer is C# on ASP.NET Core, behind an F# application layer

**Status:** Accepted, 2026-12-04
**Date:** 2026-12-03
**Related:** [OB-KDR-002](OB-KDR-002-repository-layout-and-toolchain.md), whose decisions 2, 3 and 7 this record changes

## Context

OB-KDR-002 put the web host in F# and left the F# layer on ASP.NET Core open. We compared Falco, Oxpecker and Giraffe on their dependencies, their published advisories and how each encodes markup. None has a published advisory. Each is kept by one or two maintainers, and each adds a release schedule that must follow the framework's. One of them writes text into markup without encoding it unless the caller asks. ASP.NET Core's own page model, Razor components, encodes by default, is kept by the framework's publisher on the framework's schedule, and is written in C#.

## Decision

1. **`Obrys.Web` is written in C#** on ASP.NET Core, with Razor components rendered on the server. It takes no web framework beyond ASP.NET Core.
2. **A new project, `Obrys.Application`, in F#, stands between the web layer and the domain.** It exposes the use cases as methods over records, with the collection, option and asynchronous types C# reads directly. F# types that read poorly from C#, such as unions and curried functions, do not cross it.
3. **`Obrys.Web` and `Obrys.Publication` depend on `Obrys.Application` alone**, never on `Obrys.Domain` or `Obrys.Store`. `Obrys.Domain` and `Obrys.Store` stay in F#.
4. **A page holds no rule.** A decision about an asset, a standard or a check is made below the application layer, and a page shows its result.
5. **Markup is encoded by the framework's default.** Raw markup is written only where a test names the value and shows where it was made safe.

## Consequences

- No third-party web code to follow for advisories. The cost is a second language at one more project boundary and an application layer to keep.
- The components can later be compiled for the browser, which keeps a way to work offline open without deciding it.
- The application layer is the one place a second front end, such as a document add-in or a command line, would call.
- Decision 2 of OB-KDR-002 gains a fifth project, its decision 3 now reads F# for the domain, the store and the application layer and C# for the web layer and publication, and its decision 7 is settled.

## Alternatives considered

- **Oxpecker**, which encodes by default and has one third-party dependency. It keeps one language, and adds a framework with one maintainer.
- **Giraffe**, the longest established. Its view engine has not changed since 2021 and it had no build for .NET 10 when we looked.
- **Falco.** Its markup is not encoded unless asked, and attributes are never encoded.
- **Minimal APIs in F# with pages built by hand.** No third-party code, and we would write and keep the encoding ourselves.
