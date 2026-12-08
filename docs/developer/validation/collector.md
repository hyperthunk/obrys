<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# The collector's mode: Validation Pack

**Branch:** `leaning/collector`, built ahead of the ratification of 2026-12-08, its T8.
**Decisions:** [OB-KDR-008](../../architecture/decisions/OB-KDR-008-storage-log-of-changes.md), answer 38.
**Run:** 2026-12-08, Linux x64 with 4 cores and 16 GiB of memory, of which the runtime reported 10,256 MiB free to the process, .NET SDK 10.0.404 and runtime 10.0.15. Authored by an agent in autonomous mode, so each result below was read in full.

## What was found before building

- **The Web SDK sets the server collector.** `Sdks/Microsoft.NET.Sdk.Web.ProjectSystem/targets/Microsoft.NET.Sdk.Web.ProjectSystem.props:20` of SDK 10.0.404 sets `ServerGarbageCollection` to true where a project leaves it unset, and `Microsoft.NET.Sdk.targets:572-582` writes `ServerGarbageCollection`, `ConcurrentGarbageCollection` and `GarbageCollectionAdaptationMode` into `runtimeconfig.json` as `System.GC.Server`, `System.GC.Concurrent` and `System.GC.DynamicAdaptationMode`. The web host built from `main` carries only `System.GC.Server: true`.
- **The runtime turns dynamic adaptation on with the server collector.** A process on runtime 10.0.15 with only `System.GC.Server: true` reported `IsServerGC` true, latency mode `Interactive` and `GCDynamicAdaptationMode` 1 from `GC.GetConfigurationVariables`. Microsoft's garbage collector configuration page, as updated 2026-02-09, says DATAS is "enabled by default starting in .NET 9", and that background collection is the default.
- **In a container**, the same page says the runtime treats a memory limit as the machine's memory, the heap hard limit defaults to the larger of 20 MB and 75 percent of the limit, and the collector compacts harder above 90 percent of it.
- **The environment cannot turn concurrency off** where `runtimeconfig.json` turns it on. On runtime 10.0.15 `DOTNET_gcConcurrent=0` left latency mode `Interactive` under `System.GC.Concurrent: true`, while `DOTNET_gcServer=0` and `DOTNET_GCDynamicAdaptationMode=0` overrode theirs. With the setting absent, as on `main`, `DOTNET_gcConcurrent=0` gave `Batch`. So stating concurrency in the project changes how an operator turns it off, and the runbook says so.

## What was built

- **`src/Obrys.Web/Obrys.Web.csproj`** states `ServerGarbageCollection`, `ConcurrentGarbageCollection` and `GarbageCollectionAdaptationMode`. The project is the one place, since the SDK turns each property into `runtimeconfig.json`, which ships beside the host and which an operator can read and edit, and since an environment variable in a launch profile or a service definition reaches only the hosts started that way.
- **`CollectorMode.Describe`**, logged once at start-up at information level, names the collector, concurrency, latency mode, dynamic adaptation, heap count and heap hard limit as the runtime reports them, so the line shows an override.
- **`docs/developer/collector.md`**, a runbook for the collector, how to change each setting and what each mode cost in OB-3c6. It is a page of its own beside the backup runbook, since its subject is not the log.
- **The log-costs spike** gains the mode `server concurrent adaptation`, the three settings stated as the web host states them.

## Commands and results

Every command from the repository root unless it says otherwise. The full-suite run and the measurement ran alone on the machine.

| Command | Result |
|---|---|
| `dotnet restore --locked-mode` | exit 0 |
| `dotnet build -c Release` | 0 warnings, 0 errors. The built `Obrys.Web.runtimeconfig.json` carries `System.GC.Server: true`, `System.GC.Concurrent: true` and `System.GC.DynamicAdaptationMode: 1` |
| `dotnet fsi tools/coverage.fsx` | 1,074 passed, 0 failed, 1,068 before and the collector's six. Line coverage 89.7 percent against the gate of 88, branch 78.6 percent. `Obrys.Web` 93.3, `CollectorMode` 90.9, its one uncovered arm the case of a runtime that reports none of the three variables |
| `dotnet build -c Release` in `spikes/log-costs` | 0 warnings, 0 errors |
| `bin/Release/net10.0/LogCosts all-gc --sizes 100000,1000000 --cores 4,2 --modes "server concurrent adaptation;workstation concurrent"` in `spikes/log-costs` | exit 0 in 743 s, every check passed, figures below |

The collector's tests in `tests/Obrys.Web.Tests/CollectorTests.cs` check that the project states each setting once, that the built `runtimeconfig.json` carries each, that the description names this process's collector, and, by starting the built host on a loopback port the system picks, that it logs the project's mode, that it logs an override of the server collector and of dynamic adaptation by the environment, and the runtime assumption that the environment does not turn concurrency off.

## The worst read under the mode as set

`all-gc` in `spikes/log-costs` with the modes `server concurrent adaptation`, the three settings stated as the web host states them, and `workstation concurrent` beside it on the same day, three runs each, medians with the lowest and highest. Ten seconds after a replay, readers of a short plan on every core but one, a writer every 1 to 10 ms and plans over the whole scheme built without pause, as in OB-3c6.

| Mode | Cores | Quads, scheme | Replay s | Peak MiB | Worst read ms | Less collector ms | Reads over 100 ms | Write p50 ms | Build p50 ms |
|---|---|---|---|---|---|---|---|---|---|
| workstation concurrent | 4 | 100k, 10k | 4.5 | 698 | 157 (150 to 184) | 11.6 | 88 | 38.1 | 366 |
| workstation concurrent | 2 | 100k, 10k | 4.2 | 692 | 165 (158 to 186) | 8.9 | 30 | 20.8 | 273 |
| server concurrent adaptation | 4 | 100k, 10k | 2.8 | 614 | 27.8 (21.5 to 30.1) | 22.0 | 0 | 11.2 | 181 |
| server concurrent adaptation | 2 | 100k, 10k | 3.3 | 544 | 34.6 (34.5 to 36.9) | 11.3 | 0 | 18.8 | 155 |
| workstation concurrent | 4 | 1M, 100k | 33.4 | 3,306 | 157 (150 to 180) | 16.5 | 120 | 36.8 | 3,894 |
| workstation concurrent | 2 | 1M, 100k | 34.5 | 3,320 | 202 (166 to 208) | 8.1 | 28 | 20.1 | 2,746 |
| server concurrent adaptation | 4 | 1M, 100k | 19.1 | 3,431 | 28.8 (24.7 to 44.8) | 16.2 | 0 | 9.9 | 2,392 |
| server concurrent adaptation | 2 | 1M, 100k | 22.1 | 3,210 | 53.8 (38.3 to 77.7) | 12.1 | 0 | 20.9 | 2,005 |

The mode as set gives what OB-3c6 found for the server collector with adaptation by default, within the runs' spread: a worst read of 28 to 54 ms against 157 to 202 ms for the workstation collector, no read over 100 ms, and replay 36 to 43 percent faster at a million. Its peak working set at a million on 4 cores was 3,431 MiB, 4 percent over the workstation collector's 3,306 and 3 percent over OB-3c6's 3,326, and on 2 cores 3 percent under. 5 million quads was not run, since the spike's estimate for it is over 60 percent of the memory free.

## Seeded faults

Each fault was built into the web host alone, `dotnet test tests/Obrys.Web.Tests -c Release` was run, and the files were restored. Of the 13 web tests, the collector's six caught each.

| Fault | Caught by |
|---|---|
| g1, `ConcurrentGarbageCollection` left out of the project | the project's three settings, the built `runtimeconfig.json`, and the runtime assumption, since with the setting absent `DOTNET_gcConcurrent=0` does turn concurrency off |
| g2, `ConcurrentGarbageCollection` false | the project's settings, `runtimeconfig.json`, and the three tests that start the host |
| g3, `GarbageCollectionAdaptationMode` 0 | the project's settings, `runtimeconfig.json`, and the host started under the project's mode |
| g4, the start-up line reports concurrency inverted | the three tests that start the host |
| g5, no start-up line | the three tests that start the host, each after its 60 s wait |

## What could not be shown

- **A container with a memory limit set on purpose.** No container runtime was used. The runtime here reported a heap hard limit of 10,753,837,056 bytes, the 10,256 MiB it reported free to the process, so it saw some limit, but the 75 percent default was not tested against a limit we set.
- **More than 4 cores**, and 5 million quads, as in OB-3c6.
- **Windows.** The host test starts `dotnet Obrys.Web.dll` and reads its standard output. It ran on Linux only.

## Choices for the maintainer

- The mode, server, concurrent, with dynamic adaptation, as T8 leans.
- The runbook as a page of its own, `docs/developer/collector.md`, or a section of the backup runbook.
- Whether the start-up line is enough, or the host should also refuse to start in a mode other than the configured one. It does not, since an operator's override is meant to take effect.
