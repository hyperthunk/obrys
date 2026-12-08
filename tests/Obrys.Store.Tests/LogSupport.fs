// SPDX-License-Identifier: MPL-2.0
/// What the tests of a dataset with a log share: a fresh folder for each test's files, removed after, a SQLite log made by the create command, metadata and entries made as the store makes them, a log that loses its next race to a writer of the test's own, a log of rows the test gives, and a second process of this test program that holds a log.
module internal Obrys.Store.Tests.LogSupport

open System
open System.Diagnostics
open System.IO
open System.Reflection
open Expecto
open Obrys.Store
open Obrys.Store.Canonical
open Obrys.Store.Commit
open Obrys.Store.Log
open Obrys.Store.Sqlite
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms

/// A folder of its own under the system's temporary folder, removed with everything in it when disposed.
[<Sealed>]
type TempFolder() =
    let folder = Directory.CreateTempSubdirectory "obrys-store-"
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

let options (path: string) : SqliteLog.Options = { Path = path; Caps = Caps.Default; BusyTimeout = TimeSpan.FromSeconds 1.0 }

let private record: LogText = LogText.create "record" "{\"created\":\"by the store's tests\"}" |> ok "the record"

/// A new, empty log at a path in the folder, made by the create command and closed.
let createLog (folder: TempFolder) (name: string) : string =
    let path = folder.File name
    SqliteLog.create (options path) record |> ok "create"
    path

let openLog (path: string) : ILog = SqliteLog.openFile (options path) |> ok "open the log"

/// A dataset opened in development from the log at the path.
let openAt (path: string) : Dataset = openDataset (openLog path) Development |> ok "open the dataset"

/// A fixed instant, so no test reads the clock.
let baseTime = DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero)

let at (millis: int64) : DateTimeOffset = baseTime.AddMilliseconds(float millis)

let metadataAt (millis: int64) : CommitMetadata = CommitMetadata.create "request-1" "principal-1" (at millis) |> ok "the metadata"

let dispose (dataset: Dataset) : unit = (dataset :> IDisposable).Dispose()

/// The quads a dataset shows, as the log's quads, failing on one the log would refuse.
let liveQuads (dataset: Dataset) : Set<LogQuad> =
    quads dataset |> ok "quads" |> List.map (fun quad -> acceptQuad quad |> ok "a quad the dataset holds") |> Set.ofList

/// A quad in a named graph of example.org, with a literal object.
let quad (subject: string) (value: string) : Quad =
    { Graph = Some "https://example.org/obrys/log/graph"
      Triple = { Subject = Iri("https://example.org/obrys/log/" + subject); Predicate = Iri "https://example.org/obrys/log/p"; Object = Literal(value, None, None) } }

let logQuad (subject: string) (value: string) : LogQuad = acceptQuad (quad subject value) |> ok "a quad of the tests"

// ---------------------------------------------------------------------------------------------- entries as the store writes them

/// The metadata text of an entry of `change` at a time after a stamp, as the door writes it, format 2 and authoritative.
let metadataText (millis: int64) (after: Stamp option) : string * Stamp =
    let stamp = nextStamp (at millis) after |> ok "the stamp"
    Commit.seal (Commit.record Obrys.Domain.Namespaces.ChangeCause (metadataAt millis) stamp Authoritative) |> ok "the door's text", stamp

/// The metadata text of an entry of `change` at a time after a stamp, in format 1, as a build before answer 63 wrote it.
let format1Text (millis: int64) (after: Stamp option) : string * Stamp =
    let stamp = nextStamp (at millis) after |> ok "the stamp"
    let recorded = { Commit.record Obrys.Domain.Namespaces.ChangeCause (metadataAt millis) stamp Authoritative with Form = Format1; RecordedAt = HostTime((at millis).ToUniversalTime()) }
    Commit.write recorded, stamp

/// Every entry's sequence and metadata, read through the log's cursor.
let recordedIn (log: ILog) : (int64 * Recorded) list =
    let cursor = log.ReadFrom Sequence.first |> ok "the cursor"
    use cursor = cursor

    let rec gather (found: (int64 * Recorded) list) =
        match cursor.Next() |> ok "a row" with
        | Some row -> gather ((row.Position.Sequence.Value, Commit.read row.Entry.Metadata.Text |> ok "the metadata") :: found)
        | None -> List.rev found

    gather []

/// An entry holding this metadata text and this patch, sealed as the store seals it.
let entryOf (caps: Caps) (metadata: string) (patch: Patch.Patch) : Entry =
    let compressed, digest = Patch.seal caps patch |> ok "seal"
    { Metadata = LogText.create "metadata" metadata |> ok "the metadata text"; Patch = compressed; Digest = digest }

let addOnly (quads: LogQuad list) : Patch.Patch = Patch.create quads [] |> ok "the patch"

/// A log that appends an entry of the test's own before the next append it is given, so that append loses the race. The entry reuses the metadata of the one it beats, whose stamp is after the head's, and adds one quad.
[<Sealed>]
type RacingLog(inner: ILog) =
    let mutable rival: LogQuad option = None

    member _.Inner = inner
    member _.RaceNext(quad: LogQuad) = rival <- Some quad

    interface ILog with
        member _.Caps = inner.Caps
        member _.Head() = inner.Head()
        member _.Epoch() = inner.Epoch()

        member _.Append(expected, entry) =
            match rival with
            | Some quad ->
                rival <- None
                inner.Append(expected, entryOf inner.Caps entry.Metadata.Text (addOnly [ quad ])) |> ok "the rival's append" |> ignore
                inner.Append(expected, entry)
            | None -> inner.Append(expected, entry)

        member _.ReadFrom(first) = inner.ReadFrom first
        member _.BeginEpoch(epoch, text) = inner.BeginEpoch(epoch, text)
        member _.Dispose() = inner.Dispose()

/// A log of the rows the test gives, read through a cursor as a database's are, for replay's checks of rows a database would not write. It takes no append.
[<Sealed>]
type RowsLog(rows: Result<Row, LogFailure> list, head: Position option, epoch: Epoch) =
    member val Disposed = false with get, set

    interface ILog with
        member _.Caps = Caps.Default
        member _.Head() = Ok head
        member _.Epoch() = Ok epoch
        member _.Append(_, _) = Error(Fault "a log of given rows takes no append")

        member _.ReadFrom(_) =
            let mutable remaining = rows

            Ok
                { new IRowCursor with
                    member _.Next() =
                        match remaining with
                        | [] -> Ok None
                        | next :: rest ->
                            remaining <- rest
                            next |> Result.map Some

                    member _.Dispose() = () }

        member _.BeginEpoch(_, _) = Error(Fault "a log of given rows takes no epoch")
        member this.Dispose() = this.Disposed <- true

let positionAt (epoch: int64) (sequence: int64) : Position =
    { Epoch = Epoch.create epoch |> ok "the epoch"; Sequence = Sequence.create sequence |> ok "the sequence" }

// ---------------------------------------------------------------------------------------------- a second process

/// The first argument that makes this test program a helper in place of a test run.
[<Literal>]
let HelperFlag = "--store-helper"

/// A second process of this test program, run as a helper that opens the log at a path and reports how its open went.
[<Sealed>]
type Helper(path: string) =
    let program = Environment.ProcessPath |> Option.ofObj |> Option.defaultWith (fun () -> failtest "The test program's path is not known.")

    let assembly =
        match Assembly.GetEntryAssembly() with
        | null -> failtest "The test program's assembly is not known."
        | found -> found.Location

    let prefix =
        if String.Equals(Path.GetFileNameWithoutExtension program, "dotnet", StringComparison.OrdinalIgnoreCase) then [ assembly ] else []

    let start = ProcessStartInfo(program, prefix @ [ HelperFlag; path ])

    do
        start.RedirectStandardInput <- true
        start.RedirectStandardOutput <- true
        start.UseShellExecute <- false

    let proc =
        match Process.Start start with
        | null -> failtest "The helper did not start."
        | started -> started

    /// The helper's first line, which reports how its open went.
    member _.Greeting() : string =
        let answer = proc.StandardOutput.ReadLineAsync()

        if answer.Wait(TimeSpan.FromSeconds 30.0) then
            answer.Result |> Option.ofObj |> Option.defaultValue "(no answer, the helper ended)"
        else
            failtest "The helper did not answer within 30 s."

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
