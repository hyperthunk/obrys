// SPDX-License-Identifier: MPL-2.0
/// The test program's entry point. With the helper flag first it is a second process that opens a log and holds it until told to quit, for the test that a disposed dataset has released its file, since SQLite's locks within one process are not the operating system's alone. Otherwise it runs the tests, as the generated entry point would.
module Obrys.Store.Tests.Program

open System
open Obrys.Store.Sqlite
open Obrys.Store.Tests.LogSupport

let private helper (path: string) : int =
    match SqliteLog.openFile (options path) with
    | Error failure ->
        Console.Out.WriteLine(sprintf "refused %A" failure)
        Console.Out.Flush()
        1
    | Ok log ->
        Console.Out.WriteLine "opened"
        Console.Out.Flush()
        Console.In.ReadLine() |> ignore
        log.Dispose()
        0

[<EntryPoint>]
let main (args: string array) : int =
    match List.ofArray args with
    | [ flag; path ] when flag = HelperFlag -> helper path
    | _ ->
        task {
            let! builder = Microsoft.Testing.Platform.Builder.TestApplication.CreateBuilderAsync args
            SelfRegisteredExtensions.AddSelfRegisteredExtensions(builder, args)
            use! app = builder.BuildAsync()
            return! app.RunAsync()
        }
        |> Async.AwaitTask
        |> Async.RunSynchronously
