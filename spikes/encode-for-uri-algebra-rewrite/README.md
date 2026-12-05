<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: `ENCODE_FOR_URI` on dotNetRDF by a rewrite of the parsed algebra

**Run:** 2026-12-05, dotNetRdf.Core 3.5.2, .NET SDK 10.0.404, Linux. Written by an agent.
**For:** [OB-KDR-006](../../docs/architecture/decisions/OB-KDR-006-dotnetrdf.md), which holds the findings.

The engine returns a literal with no text for `ENCODE_FOR_URI`. This spike replaces each call on the parsed algebra with a correct one, and runs 262 cases, 228 queries and 34 updates, with and without the replacement.

| File | Holds |
|---|---|
| `Cases.cs` | the cases and their expected values |
| `EncodeFix.cs` | the rewrite |
| `Guard.cs` | the check that lists any call left unrewritten, and the refusal |
| `Bypass.cs` | the ways of calling the engine that skip the rewrite |
| `Program.cs` | the harness |

```bash
dotnet run --project spikes/encode-for-uri-algebra-rewrite
```

A pass is 261 of 262 with the rewrite, 18 of them refusals for `GROUP BY`, `HAVING` and `ORDER BY`, and the one failure a case that holds no call to the function and fails on the engine alone. With the query parsed without the engine's own placement of filters and binds, 252 pass, the ten others failing on engine defects the decision record names. Run again from this folder on 2026-12-05 with those totals.
