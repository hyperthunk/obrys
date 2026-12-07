// SPDX-License-Identifier: MPL-2.0
/// What the log's tests share: a fresh folder for each test's files, removed after, the options and values of a small log, and a second process of this test program, started to hold or race a log.
module Obrys.Store.Sqlite.Tests.Support

open System
open System.Diagnostics
open System.IO
open System.Reflection
open Expecto
open Obrys.Store.Log
open Obrys.Store.Sqlite

/// A folder of its own under the system's temporary folder, removed with everything in it when disposed.
[<Sealed>]
type TempFolder() =
    let folder = Directory.CreateTempSubdirectory "obrys-log-"
    member _.Path = folder.FullName
    member _.File(name: string) = Path.Combine(folder.FullName, name)

    interface IDisposable with
        member _.Dispose() =
            if folder.Exists then
                folder.Delete true

/// Fails the test with the failure when a result is an error.
let ok (what: string) (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error failure -> failtestf "%s failed: %A" what failure

/// Caps small enough for a test to pass them with a few bytes. The compressed cap follows from the text's.
let smallCaps: Caps = Caps.Create(2048, 512) |> ok "the small caps"

let options (path: string) (caps: Caps) : SqliteLog.Options = { Path = path; Caps = caps; BusyTimeout = TimeSpan.FromSeconds 1.0 }

let text (field: string) (value: string) : LogText = LogText.create field value |> ok field

let record: LogText = text "record" "{\"created\":\"by the tests\"}"

/// A digest of 64 lower-case hex characters made from a number, so entries are told apart.
let digest (n: int64) : PatchDigest = PatchDigest.create ((sprintf "%016x" n).PadLeft(64, 'a')) |> ok "the digest"

let entry (n: int64) : Entry =
    { Metadata = text "metadata" (sprintf "{\"n\":%d}" n)
      Patch = CompressedPatch.Create(ReadOnlySpan(BitConverter.GetBytes n)) |> ok "the patch"
      Digest = digest n }

/// A new log at a path in the folder, created and then opened exclusively.
let createAndOpen (folder: TempFolder) (name: string) (caps: Caps) : ILog * string =
    let path = folder.File name
    SqliteLog.create (options path caps) record |> ok "create"
    SqliteLog.openFile (options path caps) |> ok "open", path

let expectAt (log: ILog) : Expectation =
    { Epoch = log.Epoch() |> ok "epoch"
      Head = log.Head() |> ok "head" |> Option.map (fun position -> position.Sequence) }

/// Every row of a log, read through its cursor.
let readAll (log: ILog) (first: Sequence) : Result<Row list, LogFailure> =
    log.ReadFrom first
    |> Result.bind (fun cursor ->
        use cursor = cursor

        let rec gather (acc: Row list) =
            match cursor.Next() with
            | Ok(Some row) -> gather (row :: acc)
            | Ok None -> Ok(List.rev acc)
            | Error failure -> Error failure

        gather [])

/// A connection of the test's own to a closed log's file, as an operator or an attacker with the file has.
let private raw (path: string) : Microsoft.Data.Sqlite.SqliteConnection =
    let builder = Microsoft.Data.Sqlite.SqliteConnectionStringBuilder()
    builder.DataSource <- path
    builder.Pooling <- false
    let connection = new Microsoft.Data.Sqlite.SqliteConnection(builder.ToString())
    connection.Open()
    connection

/// Runs statements on a closed log's file through a connection of the test's own.
let tamper (path: string) (statements: string list) : unit =
    use connection = raw path

    for statement in statements do
        use command = connection.CreateCommand()
        command.CommandText <- statement
        command.ExecuteNonQuery() |> ignore

/// One value read from a closed log's file through a connection of the test's own.
let scalar (path: string) (statement: string) : string =
    use connection = raw path
    use command = connection.CreateCommand()
    command.CommandText <- statement

    match command.ExecuteScalar() with
    | null -> ""
    | value -> string value

// ---------------------------------------------------------------------------------------------- a second process

/// The first argument that makes this test program a helper in place of a test run.
[<Literal>]
let HelperFlag = "--log-helper"

/// A second process of this test program, run as a helper, which reads commands on its input and answers one line for each.
[<Sealed>]
type Helper(arguments: string list) =
    let program = Environment.ProcessPath |> Option.ofObj |> Option.defaultWith (fun () -> failtest "The test program's path is not known.")

    let assembly =
        match Assembly.GetEntryAssembly() with
        | null -> failtest "The test program's assembly is not known."
        | found -> found.Location

    // Run through the host when the tests are, and as the program itself when it was started as one.
    let prefix =
        if String.Equals(Path.GetFileNameWithoutExtension program, "dotnet", StringComparison.OrdinalIgnoreCase) then [ assembly ] else []

    let start = ProcessStartInfo(program, prefix @ (HelperFlag :: arguments))

    do
        start.RedirectStandardInput <- true
        start.RedirectStandardOutput <- true
        start.UseShellExecute <- false

    let proc =
        match Process.Start start with
        | null -> failtest "The helper did not start."
        | started -> started

    /// Sends a line, with no wait for the answer.
    member _.Send(line: string) : unit =
        proc.StandardInput.WriteLine line
        proc.StandardInput.Flush()

    /// The helper's next line, waiting at most the time given.
    member _.Receive(wait: TimeSpan) : string =
        let answer = proc.StandardOutput.ReadLineAsync()

        if answer.Wait wait then
            answer.Result |> Option.ofObj |> Option.defaultValue "(no answer, the helper ended)"
        else
            failtestf "The helper did not answer within %O." wait

    /// Sends a line and gives the helper's answer, waiting at most the time given.
    member this.Ask(line: string, wait: TimeSpan) : string =
        this.Send line
        this.Receive wait

    /// The first line the helper writes, which reports how its open went.
    member this.Greeting(wait: TimeSpan) : string = this.Receive wait

    interface IDisposable with
        member _.Dispose() =
            if not proc.HasExited then
                try
                    proc.StandardInput.WriteLine "quit"
                    proc.StandardInput.Flush()
                with :? IOException ->
                    ()

                if not (proc.WaitForExit(TimeSpan.FromSeconds 10.0)) then
                    proc.Kill true

            proc.Dispose()

/// How long a helper is given to start and answer.
let helperWait = TimeSpan.FromSeconds 30.0
