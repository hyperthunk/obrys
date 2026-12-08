<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# The web host's garbage collector

How an operator reads and changes the collector the web host runs under. The decision is [OB-KDR-008](../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answer 38. The figures are from the [log-costs](../../spikes/log-costs/README.md) spike.

## The mode as built

`src/Obrys.Web/Obrys.Web.csproj` states all three settings, so no default of the SDK or the runtime decides them, and the build writes them into `Obrys.Web.runtimeconfig.json` beside `Obrys.Web.dll`.

| Setting | Value | `runtimeconfig.json` | Environment variable |
|---|---|---|---|
| server collector | on | `System.GC.Server: true` | `DOTNET_gcServer` |
| concurrent (background) collection | on | `System.GC.Concurrent: true` | `DOTNET_gcConcurrent`, which does not turn it off (below) |
| dynamic adaptation (DATAS) | on | `System.GC.DynamicAdaptationMode: 1` | `DOTNET_GCDynamicAdaptationMode` |

At start-up the host logs one line at information level that names the mode in force, read from the runtime and not from configuration, so it shows what an override gave. For example, `Started with the collector server, concurrent True, latency Interactive, dynamic adaptation 1, heaps 4, heap hard limit 0`. `heaps` is the count of heaps the server collector may use, and dynamic adaptation starts with one and adds heaps as allocation needs them. `heap hard limit` is in bytes as the runtime reports it. Under a memory limit the runtime sets one of its own, as below, and 0 means it has none.

## Changing it

- **The server collector off**, for the workstation collector: `DOTNET_gcServer=0`.
- **Dynamic adaptation off**: `DOTNET_GCDynamicAdaptationMode=0`. It raised the peak working set up to 2.9 times in the measurements below and gave no better reads, so leave it on unless a measurement of the deployment says otherwise.
- **Concurrent collection off**: set `System.GC.Concurrent` to `false` in the deployed `Obrys.Web.runtimeconfig.json`, or build with `-p:ConcurrentGarbageCollection=false`. On runtime 10.0.15 `DOTNET_gcConcurrent=0` does not turn it off where `runtimeconfig.json` turns it on, though the two variables above do override theirs. A test of the web host pins this, so an upgrade that changes it fails the test suite.
- The collector reads every setting once, at start, so a change needs a restart, with the gap in service of a replay the [backup runbook](backup-and-restore.md) describes.

Check the start-up line after every change.

## A small memory limit

In a container with a memory limit, the runtime treats the limit as the machine's memory. Unless a limit is set, the heap may commit up to 75 percent of it, and no less than 20 MB, and the collector compacts harder once 90 percent of it is in use.

- **The replay must fit.** At start-up the heap holds the whole graph, about 2,340 MiB a million quads with a peak working set near 3,300 MiB in every mode with dynamic adaptation on. A limit under that cannot hold the graph, whatever the mode.
- **Keep dynamic adaptation on.** It is what keeps the server collector's peak near the workstation collector's.
- **To lower the heap's ceiling**, set `DOTNET_GCHeapHardLimitPercent` (hexadecimal, so `0x3C` for 60 percent) or `DOTNET_GCHeapHardLimit` in bytes (hexadecimal). The process fails with an out-of-memory error once the heap needs more, rather than being stopped by the container.
- **The workstation collector** saves no memory in the measurements below. Choose it only where the deployment's own measurement shows a gain.

## What each mode cost

From the log-costs spike's `all-gc`, on one machine at 4 and 2 cores. Readers of a short plan ran on every core but one for ten seconds after a replay, beside a write every 1 to 10 ms and plans over the whole scheme built without pause. A million quads with a scheme of 100,000 members.

| Mode | Cores | Replay s | Peak working set MiB | Worst read ms | Reads over 100 ms |
|---|---|---|---|---|---|
| workstation concurrent | 4 | 30.6 | 3,307 | 168 | 99 |
| workstation concurrent | 2 | 33.7 | 3,307 | 213 | 30 |
| workstation non-concurrent | 4 | 29.1 | 3,176 | 198 | 107 |
| server concurrent, adaptation on (as built) | 4 | 18.3 | 3,326 | 28.5 | 0 |
| server concurrent, adaptation on (as built) | 2 | 21.2 | 3,307 | 67.6 | 0 |
| server concurrent, adaptation off | 4 | 19.1 | 4,376 | 112 | 3 |
| server non-concurrent | 4 | 19.2 | 3,430 | 65.8 | 0 |
| server non-concurrent | 2 | 23.5 | 3,178 | 49.9 | 0 |

At 100,000 quads the server collector with adaptation on peaked at 545 to 619 MiB against 691 to 707 MiB for the workstation collector, and with adaptation off at 1,108 to 1,805 MiB. Less the collector's pauses the worst read was 8 to 50 ms in every mode, so the rest of each worst read is the collector's. Only 2 and 4 cores were measured, so how adaptation behaves on many cores is not shown.
