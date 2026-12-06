// SPDX-License-Identifier: MPL-2.0
/// The function is registered with the engine once for the process, whatever order the tests run in and however many threads ask (OB-KDR-006, decision 5).
module Obrys.Store.Tests.RegistrationTests

open System
open System.Diagnostics
open System.IO
open System.Threading
open System.Threading.Tasks
open Expecto
open Obrys.Store

/// Runs one test of this assembly alone in a fresh process, where nothing has registered the function before it. A suite that passes only because an earlier test registered it passes in this process in the wrong way, and the child fails.
let private runAloneInANewProcess (filter: string) : int * string =
    let assembly = typeof<Obrys.Store.Tests.SpikeCases.Case>.Assembly.Location
    let host = defaultArg (Option.ofObj Environment.ProcessPath) "dotnet"
    let hostIsDotnet = String.Equals(Path.GetFileNameWithoutExtension host, "dotnet", StringComparison.OrdinalIgnoreCase)
    let start = ProcessStartInfo(host, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false)

    if hostIsDotnet then
        start.ArgumentList.Add assembly

    for argument in [ "--filter"; filter; "--minimum-expected-tests"; "1"; "--no-progress" ] do
        start.ArgumentList.Add argument

    match Process.Start start with
    | null -> failtest "The child process did not start."
    | child ->
        use child = child
        // Both streams are read to the end before waiting, so a full pipe cannot stop the child.
        let output = child.StandardOutput.ReadToEndAsync()
        let errors = child.StandardError.ReadToEndAsync()

        if not (child.WaitForExit(TimeSpan.FromMinutes 2.0)) then
            child.Kill true
            failtest "The child process did not finish in two minutes."

        child.ExitCode, output.Result + errors.Result

[<Tests>]
let tests =
    testList
        "Registration"
        [ // In a process where this is the only engine test to run, the first of the sixteen calls does the registration and the rest wait for it. In a full run it is already done, and the test shows it is not done again.
          testCase "sixteen threads asking at once register the function exactly once"
          <| fun () ->
              use start = new ManualResetEventSlim(false)

              let calls =
                  [ for _ in 1..16 ->
                        Task.Run(fun () ->
                            start.Wait()
                            EncodeForUri.ensureRegistered ()
                            EncodeForUri.registeredFactoryCount ()) ]

              start.Set()
              Task.WaitAll(calls |> List.map (fun call -> call :> Task) |> Array.ofList)
              let counts = calls |> List.map (fun call -> call.Result)

              Expect.equal counts (List.replicate 16 1) "A thread saw the function registered more than once, or not at all."
              Expect.equal (EncodeForUri.registeredFactoryCount ()) 1 "The function is registered more than once."

          testCase "asking again changes nothing"
          <| fun () ->
              EncodeForUri.ensureRegistered ()
              EncodeForUri.ensureRegistered ()
              Expect.equal (EncodeForUri.registeredFactoryCount ()) 1 "A second call registered the function again."

          testCase "a query case run alone in a fresh process passes"
          <| fun () ->
              let code, output = runAloneInANewProcess "The spike's cases.each case gives its expected value.q02 BIND top level"
              Expect.equal code 0 (sprintf "The case failed in a cold process:\n%s" output)

          testCase "an update case run alone in a fresh process passes"
          <| fun () ->
              let code, output = runAloneInANewProcess "The spike's cases.each case gives its expected value.u03 INSERT..WHERE BIND value in template"
              Expect.equal code 0 (sprintf "The case failed in a cold process:\n%s" output)

          testCase "a query runs in a process that has asked for nothing else first"
          <| fun () ->
              // The entry point registers the function itself, so no caller has to remember to.
              let dataset = SparqlEngine.Dataset.Create()

              let result = SparqlEngine.runQuery dataset "SELECT ?e WHERE { BIND(ENCODE_FOR_URI(\"a b\") AS ?e) }"
              Expect.equal result (Ok(SparqlEngine.Solutions([ "e" ], [ Map.ofList [ "e", SparqlEngine.Literal("a%20b", None, None) ] ]))) "The first query in the process did not give the encoded text." ]
