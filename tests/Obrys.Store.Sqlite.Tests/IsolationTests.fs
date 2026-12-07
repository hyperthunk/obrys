// SPDX-License-Identifier: MPL-2.0
/// Isolation as the log claims it on SQLite, verified against the settings the log sets (PRI-59, the OB-3c sketch's section 7). One process holds the file, and a second is refused at open (answer 53). A reader sees the rows up to the head it met, in order and whole, while appends commit beside it.
module Obrys.Store.Sqlite.Tests.IsolationTests

open System
open System.Threading.Tasks
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store.Log
open Obrys.Store.Sqlite
open Obrys.Store.Sqlite.Tests.Generators
open Obrys.Store.Sqlite.Tests.Support

let private appendMany (log: ILog) (count: int) : unit =
    for _ in 1..count do
        let expected = expectAt log
        let n = (expected.Head |> Option.map (fun s -> s.Value) |> Option.defaultValue 0L) + 1L
        log.Append(expected, entry n) |> ok "an append" |> ignore

let private sequences (rows: Row list) : int64 list = rows |> List.map (fun row -> row.Position.Sequence.Value)

/// Rows already in the log, rows appended after the cursor opened, and how many rows the cursor reads before the appends.
let private interleavingArb: Arbitrary<int * int * int> =
    Arb.fromGenShrink (
        gen {
            let! before = Gen.choose (0, 30)
            let! after = Gen.choose (0, 30)
            let! readFirst = Gen.choose (0, before)
            return before, after, readFirst
        },
        fun (before, after, readFirst) ->
            seq {
                if after > 0 then yield before, after - 1, readFirst
                if before > 0 then yield before - 1, after, min readFirst (before - 1)
                if readFirst > 0 then yield before, after, readFirst - 1
            }
    )

[<Tests>]
let tests =
    testList
        "Isolation on SQLite"
        [ testCase "a second process is refused at open while this one holds the log, and opens it once this one has disposed it"
          <| fun () ->
              use folder = new TempFolder()
              let log, path = createAndOpen folder "held.db" smallCaps

              (use second = new Helper([ "hold"; path ])
               Expect.equal (second.Greeting helperWait) "refused HeldByAnotherProcess" "The second process is refused while the first holds the file.")

              log.Dispose()
              use third = new Helper([ "hold"; path ])
              Expect.equal (third.Greeting helperWait) "opened" "A process opens the log once the first has disposed it, so disposal released the file."

          testCase "this process is refused at open while a second process holds the log, and opens it once that one has closed it"
          <| fun () ->
              use folder = new TempFolder()
              let path = folder.File "other.db"
              SqliteLog.create (options path smallCaps) record |> ok "create"
              use holder = new Helper([ "hold"; path ])
              Expect.equal (holder.Greeting helperWait) "opened" "The second process opened the log."

              match SqliteLog.openFile (options path smallCaps) with
              | Error SqliteLog.HeldByAnotherProcess -> ()
              | other -> failtestf "The open should be refused while another process holds the file, and gave %A." other

              Expect.equal (holder.Ask("close", helperWait)) "closed" "The second process closed the log."
              use log = SqliteLog.openFile (options path smallCaps) |> ok "the open after the other process closed"
              Expect.equal (log.Head()) (Ok None) "The log opened is the empty one."

          testCase "a second connection in this process is refused at open too"
          <| fun () ->
              use folder = new TempFolder()
              let log, path = createAndOpen folder "twice.db" smallCaps
              use log = log

              match SqliteLog.openFile (options path smallCaps) with
              | Error SqliteLog.HeldByAnotherProcess -> ()
              | other -> failtestf "The second open should be refused, and gave %A." other

          testPropertyWithConfig propertyConfig "a cursor gives the rows up to the head it met, in order with no gap, however many appends commit while it reads" (Prop.forAll interleavingArb (fun (before, after, readFirst) ->
              use folder = new TempFolder()
              let log, _ = createAndOpen folder "prefix.db" smallCaps
              use log = log
              appendMany log before
              use cursor = log.ReadFrom Sequence.first |> ok "the cursor"
              let next () = cursor.Next() |> ok "a read"
              let first = List.init readFirst (fun _ -> next ())
              appendMany log after

              let rec rest (acc: Row list) =
                  match next () with
                  | Some row -> rest (row :: acc)
                  | None -> List.rev acc

              let seen = (first |> List.choose id) @ rest []
              (sequences seen = [ 1L .. int64 before ]) |> Prop.label (sprintf "saw %A" (sequences seen))))

          testCase "a reader on one connection sees the rows up to the head it met while another connection appends 200 rows beside it"
          <| fun () ->
              use folder = new TempFolder()
              let path = folder.File "beside.db"
              SqliteLog.create (options path smallCaps) record |> ok "create"
              use reader = SqliteLog.openShared (options path smallCaps) |> ok "the reader"
              use writer = SqliteLog.openShared (options path smallCaps) |> ok "the writer"
              appendMany writer 50
              use cursor = reader.ReadFrom Sequence.first |> ok "the cursor"
              let writing = Task.Run(fun () -> appendMany writer 200)

              let rec drain (acc: Row list) =
                  match cursor.Next() |> ok "a read" with
                  | Some row -> drain (row :: acc)
                  | None -> List.rev acc

              let seen = drain []
              writing.Wait()
              Expect.equal (sequences seen) [ 1L .. 50L ] "The reader saw the 50 rows the head held when it opened, whole and in order."
              Expect.equal (readAll reader Sequence.first |> ok "the second read" |> sequences) [ 1L .. 250L ] "A cursor opened after sees all 250."

          testCase "after disposal every operation is refused as closed, and so is a cursor opened before"
          <| fun () ->
              use folder = new TempFolder()
              let log, _ = createAndOpen folder "closed.db" smallCaps
              appendMany log 2
              let cursor = log.ReadFrom Sequence.first |> ok "the cursor"
              log.Dispose()
              Expect.equal (log.Head()) (Error Closed) "Head."
              Expect.equal (log.Epoch()) (Error Closed) "Epoch."
              Expect.equal (log.Append({ Epoch = Epoch.first; Head = None }, entry 1L)) (Error Closed) "Append."
              Expect.equal (log.ReadFrom Sequence.first |> Result.map ignore) (Error Closed) "Read from."
              Expect.equal (log.BeginEpoch(Epoch.create 2L |> ok "epoch 2", record)) (Error Closed) "Begin epoch."
              Expect.equal (cursor.Next()) (Error Closed) "A cursor opened before."
              log.Dispose() ]
