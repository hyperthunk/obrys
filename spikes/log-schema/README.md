<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: the schema of the log of changes, one block per entry or one row per quad

Run on 2026-12-06 with Microsoft.Data.Sqlite 10.0.15 (SQLite 3.53.3), PostgreSQL 16.15 with Npgsql 10.0.4, dotNetRdf.Core 3.5.2, .NET SDK 10.0.404 and runtime 10.0.15, on Linux with 4 cores. Written by an agent.

For [OB-KDR-008](../../docs/architecture/decisions/OB-KDR-008-storage-log-of-changes.md), which makes a log of changes in a relational database the authority. It measures the one thing that decision leaves open, the schema of that log. The choice stays with the maintainer.

## Question

Which schema should the log have, and what does each cost in size and in time.

- **Block.** `log_entry(epoch, sequence, metadata, patch, patch_digest)` with primary key (epoch, sequence). The patch is one text block in line form, `+|- s p o g .`, stored as text and as gzip.
- **Row per quad.** The same `log_entry` without the patch, and `log_quad(epoch, sequence, ordinal, op, s, p, o, g)` with a foreign key to `log_entry`. One variant stores the terms as text. The other keeps a `term(id, text)` dictionary and integer references.

We measure size, append, the sequence guard, replay, tail read and rebuild, and four history queries, with and without the indexes the history queries want.

## Method

Every datum is invented, domain neutral and under `example.org`, a pure function of the seed 20261205 and a target size. The model and the term generator are copied from [five-million-triples](../five-million-triples/README.md), not referenced. The log is generated as a stream. Entries hold 1 to about 500 quads, skewed towards small ones, and about 3 percent of the quads are drafts that an entry adds and a later entry removes. Adds less removes equal the generated final quads, checked by an order-independent digest (count, sum and xor of 64-bit hashes) that never holds the set in memory.

| Final triples | Entries | Lines in the log | Patch text | gzip | brotli |
|---|---|---|---|---|---|
| 100,000 | 790 | 106,107 | 14.4 MiB | 1.0 MiB | 0.9 MiB |
| 1,000,000 | 8,159 | 1,060,397 | 142.9 MiB | 10.4 MiB | 10.3 MiB |
| 5,000,000 | 40,927 | 5,300,165 | 718.2 MiB | 52.2 MiB | 52.4 MiB |

The compression is gzip at the framework's `CompressionLevel.Optimal`. The framework's brotli at its Optimal setting (quality 4) is measured beside it and is no smaller at 5 million, so gzip is used throughout. The patch digest is the SHA-256 of the patch text and is kept in every schema.

| Variant | Schema |
|---|---|
| block-text | patch as text (PostgreSQL: `STORAGE EXTERNAL`, so no compression) |
| block-text-toast | PostgreSQL only, patch as text with the default pglz compression |
| block-gzip | patch as gzip bytes |
| quad-text | `log_quad` with the four terms as text |
| quad-dict | `log_quad` with four integers into `term`, foreign keys enforced |

The history queries are these. The block schemas answer the first three by scanning every block in the client.

| Query | Asks |
|---|---|
| Q1 | every entry that touched a subject |
| Q2 | every change to a subject and predicate |
| Q3 | a named graph as of a position, once the vocabulary graph (about 20,000 quads) as of the last entry, once one asset graph (one sixth of the quads) as of the middle |
| Q4 | the entries of one principal in a time range |

The indexes are `ix_entry_principal_time(principal, transaction_time)` on every variant and `ix_quad_sp(s, p)` on the quad variants. They are built after the load and measured as a separate step. Q1 to Q3 use 60 parameters for the quad variants and 5 scans for the block variants, shuffled by a fixed seed so any few are a mix of concept and asset subjects.

Appends run in their own transactions, 200 of one quad, 30 to 100 of 100 quads and 10 to 50 of 500 quads by size, after three warm-up appends. On PostgreSQL a append sends its quads and term lookups as array parameters (`unnest`), one round trip. The `--pg-rows` option sends one statement per quad, to show the round-trip cost.

Plain ADO.NET and parameters for every value. SQLite runs with WAL, `synchronous=FULL`, foreign keys on and a 64 MiB cache. PostgreSQL is a private server started for the run (locale C, UTF8, local trust, loopback only, `shared_buffers` 256 MB, `max_wal_size` 2 GB, `fsync` and `synchronous_commit` on), with no password and no stored credential. Bulk load is `COPY` in binary on PostgreSQL and one transaction of prepared inserts on SQLite.

**The sequence guard** is tested in each variant at each size. A second insert at a position that exists is refused and changes nothing, with the entry first, with the quads first and with the terms first. Quads at a new position without an entry are refused by the foreign key. The test counts rows of `log_entry`, `log_quad` and `term` before and after, and re-verifies the stored entry's digest from stored data. A race of two connections at one position runs 10 rounds, and every round has exactly one winner, one unique violation for the other and a coherent entry.

**Memory and disk safety.** A step runs only if its estimate is within 60 percent of what is free. Memory is the lower of the runtime's figure and `MemAvailable`, disk is the free space of the run's folder. The estimate for a step comes from a size function checked by 17 self checks, with constants for the runtime, the database and the in-memory graph (1,280 bytes a triple, from the earlier spike), and from the bytes a triple measured by the smaller sizes of this run (`work/calibration.tsv`). `--max-triples` caps the size, `--allow` overrides a refusal for a step, `--share` changes the 60 percent, and `--avail-mem-mb` and `--free-disk-mb` simulate a smaller machine. The `plan` command prints each decision without running.

| | Memory | Disk | Allowed at 60 percent | What ran |
|---|---|---|---|---|
| This machine | 10.0 GiB (MemAvailable about 14 GiB) | about 20 GiB free | 6.0 GiB and about 12 GiB | everything but the 5 million rebuild, which needs 7.6 GiB and was run with `--allow` in its own process |
| A laptop with 8 GB and 2 GiB free, 20 GiB of disk | 2.0 GiB | 20 GiB | 1.2 GiB and 12 GiB | every load, replay and query step at all three sizes except PostgreSQL quad-dict at 5 million (1.2 GiB needed against 1.2 GiB allowed). The rebuild runs at 100,000 (567 MiB) and is refused at 1 million (1.8 GiB) and 5 million (7.6 GiB) |
| The same laptop with 5 GiB of disk | 2.0 GiB | 5 GiB | 1.2 GiB and 3.0 GiB | as above, and PostgreSQL quad-text (4.0 GiB) and quad-dict (3.2 GiB) at 5 million are also refused for disk. PostgreSQL needs 2 GiB for its WAL at any size, so its steps are the first to go |

The rebuild into dotNetRDF ran in its own process for each database and variant, and the load, queries and appends in another. An earlier run did them in one process and the rebuild's large heap of URI nodes slowed every later gen2 collection, which showed as block-scan outliers of about 1.6 s at 1 million in every block variant. The figures here come from the separated run.

## Results

Every figure is from the final run, `results.txt`, which ends `DONE in 1486 s`, and from two follow-up runs, one of the rebuild at 5 million and one with `--pg-rows`. Answers that differed between schemas, in any of the 3 sizes, 9 variants and every query: 0. Replay equals the generator's quads (count and hash) in every variant at every size. The guard refused and changed nothing in every variant at every size, and the race gave 10 of 10 in all.

### Size on disk, MiB (bytes a final triple)

| Database | Schema | 100,000 | 1,000,000 | 5,000,000 | History indexes added at 5,000,000 |
|---|---|---|---|---|---|
| sqlite | block-text | 15.1 (158) | 149.9 (157) | 753.4 (158) | +0.8 |
| sqlite | block-gzip | 1.5 (15) | 15.4 (16) | 77.4 (16) | +0.8 |
| sqlite | quad-text | 17.4 (182) | 171.1 (179) | 862.8 (181) | +407.4 |
| sqlite | quad-dict | 6.3 (66) | 55.1 (58) | 273.8 (57) | +90.6 |
| pg | block-text | 15.5 (163) | 153.8 (161) | 773.0 (162) | +1.3 |
| pg | block-text-toast | 2.0 (21) | 20.6 (22) | 103.4 (22) | +1.3 |
| pg | block-gzip | 1.4 (15) | 14.1 (15) | 70.3 (15) | +1.3 |
| pg | quad-text | 24.3 (255) | 240.1 (252) | 1,203.0 (252) | +459.7 |
| pg | quad-dict | 18.9 (199) | 167.9 (176) | 832.1 (175) | +113.1 |

### Bulk load of the whole log, seconds (of which beyond generating the entries)

| Database | Schema | 1,000,000 | 5,000,000 | Index build at 5,000,000 |
|---|---|---|---|---|
| sqlite | block-text | 1.8 (1.1) | 8.7 (5.4) | 0.1 |
| sqlite | block-gzip | 1.6 (0.9) | 8.3 (5.0) | 0.1 |
| sqlite | quad-text | 4.9 (4.2) | 23.4 (20.1) | 4.3 |
| sqlite | quad-dict | 7.1 (6.4) | 40.3 (37.0) | 2.0 |
| pg | block-text | 1.5 (0.8) | 8.0 (4.7) | 0.0 |
| pg | block-text-toast | 1.8 (1.1) | 10.2 (6.9) | 0.0 |
| pg | block-gzip | 1.5 (0.8) | 8.9 (5.6) | 0.0 |
| pg | quad-text | 6.1 (5.4) | 33.8 (30.5) | 3.7 |
| pg | quad-dict | 22.8 (22.1) | 135 (131) | 1.9 |

### Append of one entry in its own transaction at 5,000,000, median / p95 in milliseconds, without the history indexes

| Database | Schema | 1 quad | 100 quads | 500 quads |
|---|---|---|---|---|
| sqlite | block-text | 0.314 / 0.409 | 0.391 / 0.616 | 0.590 / 1.4 |
| sqlite | block-gzip | 0.348 / 0.461 | 0.524 / 0.702 | 1.2 / 1.5 |
| sqlite | quad-text | 0.403 / 0.625 | 0.794 / 1.6 | 3.5 / 8.4 |
| sqlite | quad-dict | 0.421 / 1.4 | 1.6 / 9.0 | 5.6 / 25.6 |
| pg | block-text | 0.385 / 0.611 | 0.577 / 0.793 | 1.2 / 1.9 |
| pg | block-text-toast | 0.347 / 0.519 | 0.568 / 0.832 | 1.2 / 2.1 |
| pg | block-gzip | 0.441 / 0.649 | 0.588 / 0.942 | 1.2 / 3.4 |
| pg | quad-text | 0.620 / 0.883 | 1.3 / 1.7 | 4.3 / 6.3 |
| pg | quad-dict | 1.2 / 1.6 | 5.2 / 6.8 | 20.8 / 29.3 |

With the indexes in place the quad variants take longer, for example PostgreSQL quad-text 8.2 / 11.1 ms for 500 quads at 5 million. The block variants do not change. The full tables for all three sizes are in `results.md` after a run. The 1 and 100 and 500 quad appends at 1,000,000 with one statement per quad on PostgreSQL (`--pg-rows`) are below, beside the array path of the main run.

| PostgreSQL at 1,000,000, median ms | 1 quad | 100 quads | 500 quads |
|---|---|---|---|
| quad-text, array parameters | 0.593 | 1.4 | 4.2 |
| quad-text, one statement per quad | 0.426 | 7.8 | 39.4 |
| quad-dict, array parameters | 1.1 | 4.9 | 16.0 |
| quad-dict, one statement per quad | 1.0 | 23.3 | 83.5 |

### Replay, tail and rebuild

Replay is the whole log read back into memory, the tail the last 1 percent of the entries. The dictionary schema must read the term table first (the figure in the table), or join in SQL (in brackets).

| Database | Schema | Replay s at 5,000,000 | Tail ms at 5,000,000 | Rebuild s at 1,000,000 |
|---|---|---|---|---|
| sqlite | block-text | 2.83 | 29.2 | 16.1 |
| sqlite | block-gzip | 2.43 | 28.3 | 14.9 |
| sqlite | quad-text | 5.40 | 60.4 | 15.2 |
| sqlite | quad-dict | 5.11 | 782 (joins 98.4) | 11.5 |
| pg | block-text | 2.29 | 40.2 | 14.2 |
| pg | block-text-toast | 2.57 | 40.1 | 15.9 |
| pg | block-gzip | 2.72 | 48.8 | 13.5 |
| pg | quad-text | 2.97 | 36.8 | 13.1 |
| pg | quad-dict | 2.43 | 351 (joins 271) | 11.4 |

The rebuild into a dotNetRDF `TripleStore` at 5 million, for the three SQLite schemas that were run, took 82.4 s (block-gzip), 76.4 s (quad-text) and 69.5 s (quad-dict), each equal to the generator's quads, with peak working sets of 7,309, 7,611 and 8,483 MiB against an estimate of 7.6 GiB. The earlier spike's rebuild from a file took 79.8 s. So the schema is not what a rebuild costs. The graph is, and it is a minute or more at 5 million whichever schema feeds it.

### History queries at 5,000,000, median (p95) in milliseconds

| Database | Schema | Q1 without indexes | Q1 with | Q2 without | Q2 with | Q4 without | Q4 with |
|---|---|---|---|---|---|---|---|
| sqlite | block-text | 749 (1,067) | 816 (996) | 843 (1,156) | 829 (987) | 46.1 (48.0) | 0.111 (0.305) |
| sqlite | block-gzip | 1,175 (1,265) | 1,039 (1,142) | 1,005 (1,184) | 1,029 (1,102) | 29.0 (31.7) | 0.089 (0.174) |
| sqlite | quad-text | 520 (558) | 0.031 (0.042) | 516 (557) | 0.026 (0.053) | 2.6 (2.8) | 0.112 (0.240) |
| sqlite | quad-dict | 223 (251) | 0.033 (0.055) | 205 (250) | 0.031 (0.061) | 3.8 (5.4) | 0.078 (0.190) |
| pg | block-text | 960 (1,071) | 921 (939) | 1,130 (1,229) | 933 (983) | 3.2 (7.1) | 0.299 (0.647) |
| pg | block-text-toast | 1,256 (1,346) | 1,291 (1,415) | 1,356 (1,444) | 1,137 (1,177) | 12.3 (14.2) | 0.419 (0.622) |
| pg | block-gzip | 1,261 (1,331) | 1,287 (1,339) | 1,309 (1,368) | 1,382 (1,415) | 6.6 (13.2) | 0.380 (0.481) |
| pg | quad-text | 191 (214) | 0.201 (0.363) | 199 (235) | 0.226 (0.315) | 2.9 (4.7) | 0.387 (0.528) |
| pg | quad-dict | 99.2 (110) | 0.335 (0.529) | 111 (127) | 0.424 (0.541) | 2.9 (4.5) | 0.177 (0.359) |

Q3, a graph as of a position, needs every quad of the graph read whichever the schema, and the indexes do not help it.

| Q3 at 5,000,000, median ms, without / with indexes | Vocabulary graph | One asset graph |
|---|---|---|
| sqlite block-text | 811 / 804 | 689 / 695 |
| sqlite block-gzip | 1,133 / 1,193 | 992 / 912 |
| sqlite quad-text | 572 / 3,188 | 1,083 / 3,807 |
| sqlite quad-dict | 299 / 2,380 | 1,014 / 3,037 |
| pg block-gzip | 1,241 / 1,356 | 956 / 1,046 |
| pg quad-text | 216 / 238 | 767 / 881 |
| pg quad-dict | 1,936 / 1,915 | 2,710 / 2,612 |

## What it means

**The trade.** The block is far smaller, appends in under 1.3 ms at any entry size and holds the whole entry in one row, so the guard is one primary key and an entry cannot be half written. It answers a history query only by reading blocks, which costs 0.7 to 1.4 s at 5 million. The row per quad answers Q1 and Q2 in 0.03 ms (SQLite) to 0.2 to 0.4 ms (PostgreSQL) with the `(s, p)` index, but it pays for that in size, in append and in a guard that spans two tables.

- **Size.** At 5 million the gzip block is 77 MiB on SQLite and 70 MiB on PostgreSQL, 16 and 15 bytes a triple. The dictionary schema is 274 and 832 MiB, and with the index 364 and 945 MiB. Text rows are 863 and 1,203 MiB, and 1,270 and 1,663 MiB with the index. The `(s, p)` index alone costs 5 to 7 times the whole gzip block on the text rows and 1.2 to 1.6 times on the dictionary rows. PostgreSQL's default compression of text (block-text-toast) gets 103 MiB with no code of ours, and `STORAGE EXTERNAL` (block-text) keeps it uncompressed at 773 MiB. A column left at its default is compressed by pglz, so the 773 MiB figure is the cost of a choice.
- **Append.** One quad costs about the same everywhere (0.3 to 0.6 ms, bounded by the commit's fsync, except quad-dict on PostgreSQL at 1.2 ms). A 500 quad entry costs 0.6 to 1.2 ms as a block, 3.5 to 4.3 ms as text rows, and 5.6 to 20.8 ms with a dictionary. The dictionary pays for term lookups and foreign key checks, on PostgreSQL by a factor of three to five over text rows. Sending one statement per quad on PostgreSQL makes the quad variants 5 to 9 times slower for 100 and 500 quads, so round trips decide it more than the schema does.
- **Replay, tail and rebuild.** Replay of the whole log is 2.3 to 2.8 s as a block and 2.4 to 5.4 s as rows. Tail reads take 28 to 49 ms for blocks and text rows, but the dictionary schema reads 351 to 782 ms unless a join is used, and the join then costs 98 to 271 ms. The rebuild is dominated by the in-memory graph, a minute or more at 5 million.
- **History.** The quad variants without an index scan in 0.1 to 0.5 s at 5 million, which is already faster than scanning blocks. With the `(s, p)` index they take well under a millisecond. Principal and time (Q4) is cheap everywhere once `ix_entry_principal_time` exists, 0.1 to 0.4 ms, and that index costs about 1 MiB, so it belongs to either schema. Q3 does not favour rows. With the `(s, p)` index present SQLite's planner chooses the index for Q3 and slows it by 3.5 to 8 times (572 to 3,188 ms for the vocabulary graph), as `explain` shows, so an index for history can harm another query and a planner hint or a separate table would be needed.
- **Correctness.** All schemas replay to the same quads and answer every query the same.

**Leaning, for the maintainer to decide.** Make the gzip block the authoritative log. Replay, tail and append are what the log does, the block is the smallest by a factor of 3.5 to 17, its guard is one row, and a history query by scan costs about a second at 5 million, which is acceptable for a rare question. If interactive history by subject or predicate is needed, add it as a derived, rebuildable index of rows (subject, predicate, sequence) beside the block, which the log never depends on. That hybrid is not measured here, and its cost should be taken from the quad-dict rows above only as an upper bound. Row per quad as the authority would have to be justified by a need to query history inside the database without an extra structure, and by a size of 3.6 to 12 times the block (with the dictionary) or 11 to 17 times (as text) being acceptable.

## Limits of the measurement

- The data are invented and repetitive. The gzip ratio of 14 and the dictionary's saving are likely better than for real data. Each subject appears in one or two entries, so Q1 and Q2 return few entries, and a subject that is changed often would return more and widen the gap in the rows' favour.
- One machine, with the data in the page cache and a fast fsync. Some append runs were bimodal, around 0.3 and 4 ms. A disk that is slower on a commit raises every append by the same amount and narrows the relative gaps.
- Block scans are in the client, with no filter in the database. A prefilter (a bloom of subjects in the entry's row, for example) would cut the scan and is not measured.
- Hybrid designs are not measured.
- The PostgreSQL appends use the array path. The per-row figures are from a separate run at 1 million.
- The 5 million rebuild ran for the three SQLite schemas only, as the process has to be given 7 to 8 GiB.
- The PostgreSQL server was a private one on this machine, with its data directory outside the scratch folder, because the folder's permissions did not let the server's user in. It was stopped and removed afterwards.
- `transaction_time` is stored as bigint milliseconds in both databases.
- The sizes are of the database files after the load and a checkpoint, with the WAL settled. PostgreSQL's WAL (up to 2 GiB) is outside them.

## Files

| File | Content |
|---|---|
| `Program.cs`, `Runner.cs` | commands, options, the run of each size and variant |
| `Db.cs`, `Log.cs` | the schemas, the bulk loaders, the appender with the guard, replay and the queries |
| `LogGen.cs`, `LogPatch.cs`, `Model.cs`, `Terms.cs` | the data, the line form and the compression |
| `Sizing.cs` | the memory and disk check |
| `Rebuild.cs` | the rebuild into dotNetRDF |
| `SelfCheck.cs`, `Explain.cs`, `Report.cs` | the self checks, the query plans and the tables |

`work/`, `results.txt` and `results.md` are generated and ignored.

## Run

```bash
mise exec dotnet@10.0 -- dotnet run --project spikes/log-schema -c Release -- selfcheck
mise exec dotnet@10.0 -- dotnet run --project spikes/log-schema -c Release -- plan
mise exec dotnet@10.0 -- dotnet run --project spikes/log-schema -c Release -- all
```

`all` takes about 25 minutes here. PostgreSQL needs a server you start yourself, a private one with local trust auth and a user `obrys` who may create databases, listening on 127.0.0.1 port 54329 or the one given by `--pg-host` and `--pg-port`. Use `--dbs sqlite` for SQLite alone. It writes `results.txt` and ends with `DONE in N s`. `report` turns it into `results.md`. Add `--rebuild-sizes 1000000,5000000 --allow` for the 5 million rebuild.
