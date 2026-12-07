// SPDX-License-Identifier: MPL-2.0
/// The test program's entry point. With the helper flag first it is a second process that holds or races a log for the isolation tests (the OB-3c sketch's section 7), since SQLite's locks within one process are not the operating system's alone. Otherwise it runs the tests, as the generated entry point would.
module Obrys.Store.Sqlite.Tests.Program

open System
open Obrys.Store.Log
open Obrys.Store.Sqlite
open Obrys.Store.Sqlite.Tests.Support

let private oneLine (value: 'a) : string = (sprintf "%A" value).Replace('\n', ' ').Replace('\r', ' ')

/// Answers each line of input until it reads quit or its input ends.
let private serve (log: ILog) : int =
    let rec loop () =
        match Console.In.ReadLine() with
        | null
        | "quit" -> 0
        | line ->
            match line.Split ' ' |> List.ofArray with
            | [ "append"; epoch; head ] ->
                let expected =
                    { Epoch = Epoch.create (int64 epoch) |> ok "the epoch"
                      Head = (match int64 head with
                              | 0L -> None
                              | value -> Some(Sequence.create value |> ok "the head")) }

                match log.Append(expected, entry (int64 head + 1L)) with
                | Ok position -> Console.Out.WriteLine(sprintf "won %d" position.Sequence.Value)
                | Error failure -> Console.Out.WriteLine(sprintf "lost %s" (oneLine failure))

                Console.Out.Flush()
                loop ()
            | [ "close" ] ->
                log.Dispose()
                Console.Out.WriteLine "closed"
                Console.Out.Flush()
                loop ()
            | _ ->
                Console.Out.WriteLine(sprintf "unknown %s" line)
                Console.Out.Flush()
                loop ()

    let code = loop ()
    log.Dispose()
    code

let private helper (arguments: string list) : int =
    let opened =
        match arguments with
        | [ "hold"; path ] -> Some(SqliteLog.openFile (options path smallCaps))
        | [ "race"; path ] -> Some(SqliteLog.openShared (options path smallCaps))
        | _ -> None

    match opened with
    | None ->
        Console.Out.WriteLine(sprintf "unknown %s" (String.Join(" ", arguments)))
        2
    | Some(Error failure) ->
        Console.Out.WriteLine(sprintf "refused %s" (oneLine failure))
        Console.Out.Flush()
        1
    | Some(Ok log) ->
        Console.Out.WriteLine "opened"
        Console.Out.Flush()
        serve log

[<EntryPoint>]
let main (args: string array) : int =
    match List.ofArray args with
    | flag :: rest when flag = HelperFlag -> helper rest
    | _ ->
        task {
            let! builder = Microsoft.Testing.Platform.Builder.TestApplication.CreateBuilderAsync args
            SelfRegisteredExtensions.AddSelfRegisteredExtensions(builder, args)
            use! app = builder.BuildAsync()
            return! app.RunAsync()
        }
        |> Async.AwaitTask
        |> Async.RunSynchronously
