<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: what a change and a replay cost on a dataset with a log

Run on 2026-12-07 with Microsoft.Data.Sqlite 10.0.15 (SQLite 3.53.3), dotNetRDF 3.5.2, .NET runtime 10.0.15, on Linux with 4 cores, 16 GiB of memory and an ext4 disk. Written by an agent.

For OB-3c3, which builds the named operation `change` and the opening of a dataset from its log, as [OB-KDR-008](../../docs/architecture/decisions/OB-KDR-008-storage-log-of-changes.md) answers 49 and 55 describe. It measures them through the public surfaces of `Obrys.Store` and `Obrys.Store.Sqlite` as shipped. OB-3c6 owns the fuller measurements.

## Question

What does `change` cost from its door to its apply, for patches of 1, 100 and 500 quads, and what does opening a dataset from its log cost, replay with every check, at logs of 10,000 to 1,000,000 quads.

## Method

Each quad has an IRI subject and predicate, a typed integer literal and one of 16 named graphs of example.org, and every subject is new. Each change adds its quads only, with metadata at a fixed time, so no clock is read. A change is timed from the call to its return, covering the door's acceptance checks, the patch rules under the read lock, the canonical text, gzip, the digest, the guarded append with its fsync, and the apply under the write lock. Ten changes warm up first and are not counted.

A replay is the time of `openDataset` over a log filled by `change`, every entry read through the cursor and checked again before it is applied. The memory is the live heap after a forced collection, after the open less before it.

```bash
mise exec -- dotnet run --project spikes/log-change -c Release
```

## Found

| Change | Runs | Median ms | p95 ms | Max ms | Median a quad |
|---|---|---|---|---|---|
| 1 quad | 500 | 0.552 | 0.794 | 3.429 | 552 µs |
| 100 quads | 300 | 5.901 | 7.426 | 307.857 | 59 µs |
| 500 quads | 100 | 8.422 | 18.075 | 459.908 | 17 µs |

| Replay | File | Fill by `change` | Open | A quad | Heap after |
|---|---|---|---|---|---|
| 100 entries of 100, 10,000 quads | 0.2 MiB | 0.2 s | 0.19 s | 19 µs | 31 MiB |
| 1,000 entries of 100, 100,000 quads | 2.0 MiB | 3.7 s | 2.96 s | 30 µs | 302 MiB |
| 2,000 entries of 500, 1,000,000 quads | 9.8 MiB | 35.1 s | 32.10 s | 32 µs | 3,009 MiB |

A change of one quad costs about what an append costs in [log-append](../log-append/README.md), 0.4 ms, plus 0.15 ms. The maximum at 100 and 500 quads is one collection of the runtime and was not repeated by a second change.

Replay costs 20 to 32 µs a quad, of which reading the patch is 5 to 7 µs by [patch-codec](../patch-codec/README.md). So a million quads open in about 32 s. The heap after replay is about 3 KiB a quad, more than twice the 1,258 MiB for a million triples in [five-million-triples](../five-million-triples/README.md). Every subject and object here is a new node, which may explain part of it. The difference is not explained, and is for OB-3c6, before any claim about start-up time at five million quads.
