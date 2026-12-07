<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: what the log's patch costs to write and to read

Run on 2026-12-07 with .NET runtime 10.0.15 and workstation garbage collection, on Linux with 4 cores. Written by an agent.

For OB-3c1, which builds the patch of [OB-KDR-008](../../docs/architecture/decisions/OB-KDR-008-storage-log-of-changes.md) answers 41 and 57 in `Obrys.Store`. The patch's modules are internal to the store, so this program compiles the store's own source files beside its own and calls them as the store does. Nothing is copied, and the store's surface is unchanged.

## Question

What do making a patch, writing its text, taking its digest and reading the text back cost at 5,000 quads, a staged batch of the lock-cost spike, and at 500,000 quads, a large import, and does any step dominate.

## Method

Quads of a fixed mix, a third with an IRI object, then plain literals holding a quote and a line break, tagged literals with text outside ASCII and astral characters, integers and date-times, in twelve named graphs. Half are added and half removed. Each step runs once to warm up, then 21 times at 5,000 quads and 5 times at 500,000, after a full collection each time, and the median is printed. Each run checks that the text read back is the patch written, that its text is the same and that its digest agrees, and stops otherwise. At 5,000 quads the patch is also sealed and unsealed as an entry stores it, gzip within the caps at their ceilings.

```bash
mise exec -- dotnet run --project spikes/patch-codec -c Release
```

## Found

| Step | 5,000 quads, 0.84 MiB | 500,000 quads, 86.3 MiB |
|---|---|---|
| make the patch, accepting each quad and sorting | 27.0 ms, 185,000 quads/s | 2,305 ms, 217,000 quads/s |
| write the text | 0.59 ms, 1,438 MiB/s | 54.8 ms, 1,576 MiB/s |
| take the digest | 0.59 ms, 1,430 MiB/s | 98.3 ms, 878 MiB/s |
| read the text back | 18.4 ms, 272,000 quads/s | 3,489 ms, 143,000 quads/s |
| seal, gzip and digest | 5.7 ms, 46,744 bytes compressed | not run, the text is over the 16 MiB ceiling |
| unseal, gunzip, digest and read | 16.7 ms | not run |

Writing and the digest cost little. Making the patch and reading it back cost 5 to 7 µs a quad, most of it the acceptance check of each IRI, which parses it with the platform's URI type to compare its absolute form, and on reading, writing the line again to compare it with the text. IRIs repeat across a patch, graphs and predicates above all, so a check made once for each distinct IRI within one read would cut it. Not built, since 5,000 quads read in about 18 ms. A replay of five million quads would spend in the order of 35 s in reading alone at this rate, which OB-3c6 measures with the rest of replay.

A patch of 500,000 quads is 86 MiB of text and cannot be one entry under the ceiling of 16 MiB, so an import of that size is written as batches, as answer 31 has it.
