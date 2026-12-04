<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# OB-2a: Validation Pack

**Slice:** OB-2a, in the [foundations plan](../plans/foundations.md).
**Decisions:** [OB-KDR-005](../../architecture/decisions/OB-KDR-005-testing.md), [OB-KDR-003](../../architecture/decisions/OB-KDR-003-web-layer-and-language-boundary.md) and its addendum of 2026-12-04.
**Run:** 2026-12-04, Linux x64, .NET SDK 10.0.404, on a tree with every `bin` and `obj` deleted. Authored by an agent in autonomous mode, so each result below was read in full.

## Commands and results

| Command | Result |
|---|---|
| `dotnet restore --force-evaluate` | Restored all ten projects. The five source lock files did not change, and the three F# test lock files changed. |
| `dotnet restore --locked-mode` | Restored all ten projects. |
| `dotnet build -c Release --no-restore` | Build succeeded, 0 warnings, 0 errors. |
| `dotnet test -c Release --no-build` | Passed. 33 tests, 0 failed, 0 skipped. |

Counts per test project, each run with `dotnet test --project tests/<project> -c Release --no-build`:

| Test project | Framework | Tests | Passed |
|---|---|---|---|
| Obrys.Domain.Tests | Expecto, FsCheck 3 | 6 | 6 |
| Obrys.Store.Tests | Expecto, FsCheck 3 | 4 | 4 |
| Obrys.Application.Tests | Expecto, FsCheck 3 | 13 | 13 |
| Obrys.Publication.Tests | MSTest | 3 | 3 |
| Obrys.Web.Tests | MSTest | 7 | 7 |

A property runs 200 generated cases (`maxTest = 200` in each `Generators` module).

## What was built

- **Null rule.** No `| null` remains in the three F# projects. `Asset.create` and `AssetCatalogue.Register` take a `string`, and a null passed by a caller that ignores nullness is refused as blank, which an example test pins. `RegisterOutcome` is replaced by the union `RegisterResult` (`Registered of AssetSummary`, `Refused of string`) with `Match`, which takes one function for each case. `OptionExtensions` in `Obrys.Application` gives C# `IsSome`, `IsNone` and `Match` for an F# option. `Program.cs` reads the result with `Match`. `InteropTests.cs` in `Obrys.Web.Tests` reads both from C#.
- **Test stack.** The three F# test projects run Expecto 11.1.1 with Expecto.FsCheck 11.1.1, FsCheck 3.6.0 and YoloDev.Expecto.TestSdk 0.16.1. Each has a `Generators` module. Examples that stated a law are now properties, and an example remains where it documents a case.
- **Model-based test.** `ModelTests.fs` in `Obrys.Store.Tests` uses `FsCheck.Experimental`. The model is the list of trimmed names. The commands are `Add` of a new name, `Add` of a name already added, and `ReadAll`, in sequences of up to 30, compared after each step.
- **Package check.** `PackageTests.fs` in `Obrys.Application.Tests` fails if a project file under `src/` references, or its lock file resolves, a package whose id starts with a test package's name.
- **Null check.** `NullabilityTests.fs` in `Obrys.Application.Tests`, described under its seeded fault below.

## Expecto.FsCheck binds FsCheck 3

It does. Expecto.FsCheck 11.1.1 ships `Expecto.FsCheck3.dll`, its nuspec depends on `FsCheck >= 3.0.0`, and the lock files resolve FsCheck 3.6.0 beside it. The `FsCheck.Experimental` state machine used by the store test is in the FsCheck 3.6.0 package.

## Seeded fault 1, the null check

`Asset.create` was changed to take `string | null`. The check failed with one finding and every other test in the project passed, then the change was reverted.

```
failed Public signatures.none of Obrys.Domain, Obrys.Store or Obrys.Application admits null
  These public signatures admit null:
  Obrys.Domain.AssetModule.create (parameter name). Should be empty.
```

A second seeding, a member returning `(string | null) option` on `AssetCatalogue`, failed with `Obrys.Application.AssetCatalogue.Seeded (return value)`, which shows an option's payload is read. It was reverted.

### What the null check sees and cannot see

F# with nullness checking on writes the same nullable metadata as C#, so `NullabilityInfoContext` reads it. The check reads every public and protected method, constructor, property, field and event of every exported type in the three assemblies. It reads each parameter and return value, nested through generic arguments and array elements. It also fails on a `Nullable<T>` and on a type declared `AllowNullLiteral`.

It exempts two things, both found by the first run, which failed on them.

- **An F# option.** F# marks an option parameter or result nullable because None is null at run time. The option itself is allowed, since the addendum makes it the way an absent value crosses, and its payload is read as any other type.
- **`Equals(obj)` and `CompareTo(obj)`.** F# generates them for every record and union, and the base class library fixes their parameter as nullable. Only a parameter of type `object` on a method of those two names is exempt.

It cannot see a value that is null at run time through `Unchecked.defaultof`, a cast or an unannotated C# library. It does not read a member that is neither public nor protected, and it reads a type from another assembly only as a signature type.

## Seeded fault 2, the package check

`<PackageReference Include="Expecto" />` was added to `src/Obrys.Store/Obrys.Store.fsproj`. The check failed and the file was restored.

```
failed Packages.no source project references or resolves a test package
  A source project holds a test package:
  Obrys.Store.fsproj references Expecto. Should be empty.
```

## Seeded fault 3, the model-based test

Not asked for, and run to show the model test finds a fault. `InMemoryAssetStore.Add` was changed to skip an asset already held, then reverted. Both the property over a list of assets and the state machine failed. The state machine reported the sequence of commands with the model after each step, the label of the failing step (`Add "h "`), `Original seed: (13941428579484580365UL, 16296194612214984301UL)` and a line to replay it, `etestPropertyWithConfig (401885405887605322UL, 1387808011427456563UL, Some 1) "..."`. That is how a failing property's seed is recorded (OB-KDR-005, decision 7). Its shrinking did not shorten the sequence of 30 commands, so a failure is readable only from the step the label names.

## What could not be shown

- **Windows.** Not run. The workflow shows it after the push.
- **A scheduled run with a larger case count** (OB-KDR-005, consequences). Each module has one `propertyConfig`, and no scheduled run exists yet.
- **A fault found by a property pinned by an example test** (decision 7). No property found a fault in the code as it stands.
- **NSubstitute.** No test needs it, so it is in no project and not in `Directory.Packages.props`.
- **A mock in F#.** None needed, so decision 5 is not exercised.

## Choices the records did not make

- **`dotnet test` runs on Microsoft.Testing.Platform.** YoloDev.Expecto.TestSdk 0.16.1 is built on it and does not bring Microsoft.NET.Test.Sdk. With the .NET 10 SDK, the platform needs `"test": { "runner": "Microsoft.Testing.Platform" }` in `global.json`. Each test project is an `Exe`, the F# ones set `EnableExpectoTestingPlatformIntegration`, and the two MSTest projects set `EnableMSTestRunner`. The other route is to add Microsoft.NET.Test.Sdk, a sixth package, to the F# test projects and keep the VSTest runner.
- **`TryGet` was left out.** Its `out` value must be annotated as possibly null when the option is empty, which the null check would have to exempt.
- **The package check matches ids by prefix** (`Expecto`, `FsCheck`, `MSTest`, `NSubstitute`, `YoloDev.Expecto.TestSdk`, `Microsoft.NET.Test.Sdk`, `Microsoft.Testing.`, `xunit`, `NUnit`, `coverlet`) and reads both the project files and the lock files.
- **Both checks live in `Obrys.Application.Tests`**, the one test project that reaches all three assemblies and the repository root.

## Windows

The workflow passed on Linux and on Windows at commit `75f975c`.
