<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: `ENCODE_FOR_URI` on dotNetRDF by an extension function

**Run:** 2026-12-05, dotNetRdf.Core 3.5.2, .NET SDK 10.0.404, Linux. Written by an agent.
**For:** [OB-KDR-006](../../docs/architecture/decisions/OB-KDR-006-dotnetrdf.md), which holds the findings.

A function of our own under an IRI is registered with the engine, and each call of the built-in is replaced by a call of it. The spike runs the 262 cases of the [algebra rewrite spike](../encode-for-uri-algebra-rewrite/README.md), tries five ways of making the replacement, and repeats that spike's ways round.

| File | Holds |
|---|---|
| `Ext.cs` | the function and its factory |
| `Replace.cs` | the ways of replacing the built-in: by the tokeniser's spans, by printing and parsing again, by a walk of the parsed query |
| `Guard.cs` | the check that refuses a parsed query still holding the built-in or an unknown function |
| `Bypass.cs`, `Harness.cs`, `Program.cs` | the ways round, and the harness |
| `Cases.cs` | the cases, unchanged from the first spike |

```bash
dotnet run --project spikes/encode-for-uri-extension-function
```

A pass is the line `e: engine tokeniser locates spans, text cut there: PASS 261/262` in the second phase, where the function is registered globally, and `DONE` as the last line. The first phase registers the function with one parser alone and shows 220 of 262, with 41 refused, which is why registration is global. Run again from this folder on 2026-12-05 with those totals.
