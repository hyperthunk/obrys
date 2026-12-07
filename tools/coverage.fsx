// SPDX-License-Identifier: MPL-2.0
// Runs the whole test suite with code coverage, merges each test project's result into one report under artifacts/coverage/, prints its summary, and fails when the overall line coverage is under the gate (OB-KDR-005, addendum of 2026-12-07, Proposed).
//
//   dotnet fsi tools/coverage.fsx               builds in Release, then runs
//   dotnet fsi tools/coverage.fsx --no-build    runs what a Release build left
//
// It exits with the test run's code when a test fails, and with the report tool's code when the gate is not met. What is measured and what is excluded is in tools/coverage.testconfig.json. The report tool's version is in dotnet-tools.json.

open System.Diagnostics
open System.IO

/// The gate, a percentage of the coverable lines of Obrys's own assemblies covered by the suite, all test projects merged. Set a little under the baseline measured on 2026-12-07 (OB-2d's Validation Pack). Raise it when the measured figure has risen past it, never lower it to pass a change. Branch coverage is reported and not gated, since the branches counted in F# code differ by half between the two tools measured, and neither count is plainly right.
let lineGate = 88

let root = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, ".."))
let output = Path.Combine(root, "artifacts", "coverage")
let results = Path.Combine(output, "results")
let report = Path.Combine(output, "report")

/// Runs dotnet from the root with the arguments as given, with no shell between, and returns its exit code.
let dotnet (arguments: string list) : int =
    let start = ProcessStartInfo("dotnet", WorkingDirectory = root, UseShellExecute = false)
    arguments |> List.iter start.ArgumentList.Add
    use running = Process.Start start
    running.WaitForExit()
    running.ExitCode

let build =
    match fsi.CommandLineArgs |> Array.toList |> List.tail with
    | [] -> Ok true
    | [ "--no-build" ] -> Ok false
    | other -> Error(sprintf "unknown arguments %A. The one option is --no-build." other)

let steps (build: bool) : int =
    if Directory.Exists output then
        Directory.Delete(output, true)

    let test =
        [ "test"; "--configuration"; "Release" ]
        @ (if build then [] else [ "--no-build" ])
        @ [ "--results-directory"; results
            // Each test application writes to a folder of its own, so no two reports share a name.
            "--results-directory-layout"; "per-module"
            "--coverlet"
            "--config-file"; Path.Combine(root, "tools", "coverage.testconfig.json") ]

    match dotnet test with
    | 0 ->
        match dotnet [ "tool"; "restore" ] with
        | 0 ->
            let code =
                dotnet
                    [ "tool"; "run"; "reportgenerator"
                      sprintf "-reports:%s" (Path.Combine(results, "**", "*.cobertura.*.xml"))
                      sprintf "-targetdir:%s" report
                      "-reporttypes:Html;TextSummary;MarkdownSummaryGithub"
                      "-title:Obrys"
                      "-verbosity:Warning"
                      sprintf "minimumCoverageThresholds:lineCoverage=%d" lineGate ]

            let summary = Path.Combine(report, "Summary.txt")

            if File.Exists summary then
                printfn "%s" (File.ReadAllText summary)

            printfn "Report: %s" (Path.Combine(report, "index.html"))
            match code with
            | 0 -> printfn "Gate: line coverage of at least %d%%, met." lineGate
            | _ -> eprintfn "Gate: line coverage of at least %d%%, NOT MET, or the report could not be written. The report tool exited with %d." lineGate code

            code
        | code -> code
    | code ->
        eprintfn "The test run failed, so no coverage report was written."
        code

match build with
| Ok build -> exit (steps build)
| Error reason ->
    eprintfn "%s" reason
    exit 2
