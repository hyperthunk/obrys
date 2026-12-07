<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: what an append and a read cost on the log as built

Run on 2026-12-07 with Microsoft.Data.Sqlite 10.0.15 (SQLite 3.53.3), .NET runtime 10.0.15, on Linux with 4 cores, 16 GiB of memory and an ext4 disk. Written by an agent.

For OB-3c2, which builds the log of [OB-KDR-008](../../docs/architecture/decisions/OB-KDR-008-storage-log-of-changes.md) over SQLite. [log-schema](../log-schema/README.md) chose the schema with a harness of its own. This spike measures the log through its public interface, `Obrys.Store.Sqlite`, with the settings, the guard and the cursor as shipped, and gives the evidence for the caps on an entry's size.

## Question

What does an append cost at entry sizes up to the ceiling of the caps, what does a read cost, and do the figures hold on a log of the size log-schema found for five million triples.

## Method

Each patch is seeded random bytes, as incompressible as gzip's output, so a size here is the compressed size stored. The caps are at their ceilings, 16 MiB of text, so the compressed bound is 18,875,392 bytes. Each append runs in its own transaction with the guard and the commit's fsync, as a deployment's would, timed from the call to its return. The expected head is read before the clock starts.

1. For each size, a fresh log, three warm-up appends, then 200 to 10 timed appends, then one read of every row through the cursor.
2. A log of 40,000 entries of 1,330 bytes, the mean of log-schema's gzip blocks at five million triples (52.2 MiB over 40,927 entries), then 50 appends each of 1 KiB, 64 KiB and 1 MiB on top of it, a reopen, three reads of every row and one read of the last 1 percent.

Before each step the program checks that its estimate of disk and memory is under 60 percent of what is free, and skips the step otherwise. Every file is in a fresh temporary folder, deleted at the end.

```bash
mise exec -- dotnet run --project spikes/log-append -c Release
```

## Found

### Append and read by entry size, on a fresh log

| Entry, compressed | Appends | Append median ms | p95 ms | Read per entry ms |
|---|---|---|---|---|
| 1 KiB | 200 | 0.375 | 0.580 | 0.050 |
| 16 KiB | 200 | 0.425 | 3.936 | 0.048 |
| 64 KiB | 200 | 0.713 | 4.083 | 0.123 |
| 256 KiB | 100 | 1.332 | 10.021 | 0.637 |
| 1 MiB | 50 | 4.053 | 26.513 | 2.123 |
| 4 MiB | 20 | 34.810 | 46.322 | 7.007 |
| 18 MiB, the bound at the ceiling | 10 | 118.302 | 149.337 | 27.689 |

### A log of 40,000 entries

- The fill took 11.3 s, append median 0.198 ms, p95 0.402 ms, p99 1.991 ms.
- On top of it, a 1 KiB append took 0.134 ms median and 0.274 ms p95, 64 KiB took 0.320 and 3.237 ms, and 1 MiB took 6.143 and 19.669 ms. The size of the log did not change the cost of an append.
- The reopen, with every setting read back, took 2.1 ms on a file of 132 MiB.
- A read of all 40,150 rows, 103 MiB of patches, took 0.75, 0.77 and 0.82 s, 19 to 21 µs a row. The cursor runs two statements a row, one for the shape and sizes and one for the content, and holds none between calls.
- The last 1 percent, 400 rows of which 100 are the 64 KiB and 1 MiB entries, read in 82.8 ms.

### What it says about the caps

- An append costs a fixed 0.2 to 0.4 ms, the commit's fsync, and grows with size above about 64 KiB, near 30 ms a MiB once the entry is large.
- Text compresses about 14 to 1 in log-schema's data, so the default cap of 4 MiB of text stores about 300 KiB and appends in 1 to 2 ms. Only text that does not compress reaches the bound of 4.6 MiB, about 35 ms.
- At the ceiling of 16 MiB of text, an entry that does not compress holds the file's write lock for about 120 ms and takes about 28 ms to read. That is the upper bound we propose, with the default a quarter of it.
- The metadata's cap, 16 KiB by default and 64 KiB at its ceiling, is within the 16 KiB and 64 KiB rows, so it adds under a millisecond.

### Beside log-schema

A full read here, 0.75 s at 40,000 entries, is the read alone. log-schema's replay of 2.43 s at 5 million also decompressed and parsed each block. Appends of about 1 KiB agree, 0.2 to 0.4 ms here against 0.3 to 0.6 ms there.

## Limits

- One machine, the data in the page cache and a fast fsync. As in log-schema, some appends were bimodal, about 0.4 and 4 ms, which shows in the p95 from 16 KiB up. A disk slower to commit raises every append.
- Random bytes are the worst case for the stored size and not for anything else. Compression time is not here, since the store compresses before it calls the log.
- One run. The figures are for comparing sizes, never a budget.

## Files

| File | Content |
|---|---|
| `Program.fs` | the steps, the memory and disk check and the tables |
| `LogAppend.fsproj` | the project, which references `Obrys.Store.Sqlite` and nothing else. That project builds with the repository's settings and central versions, since it is the code measured |
