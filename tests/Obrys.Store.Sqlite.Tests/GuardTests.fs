// SPDX-License-Identifier: MPL-2.0
/// The guard on append (OB-KDR-008, what the store must show, and answer 53). Writers that expect the same head race to append, and each round has one winner, the others are refused, and the log holds one row more. Shown with threads on one log, with two connections and with two processes, the last two with the file shared as a server database would share it.
module Obrys.Store.Sqlite.Tests.GuardTests

open System
open System.Threading
open System.Threading.Tasks
open Expecto
open Obrys.Store.Log
open Obrys.Store.Sqlite
open Obrys.Store.Sqlite.Tests.Support

/// Races one append from each log at the expectation, all released by one barrier. Gives each result.
let private race (logs: ILog list) (expected: Expectation) (n: int64) : Result<Position, LogFailure> list =
    use barrier = new Barrier(List.length logs)

    logs
    |> List.mapi (fun index log ->
        Task.Run(fun () ->
            barrier.SignalAndWait() |> ignore
            log.Append(expected, entry (n * 10L + int64 index))))
    |> List.map (fun task -> task.Result)

/// Checks a round had one winner at the next sequence and every other writer refused with the head moved to it.
let private oneWinner (round: int) (expected: Expectation) (results: Result<Position, LogFailure> list) : unit =
    let next = (expected.Head |> Option.map (fun s -> s.Value) |> Option.defaultValue 0L) + 1L
    let winners = results |> List.choose (function Ok position -> Some position.Sequence.Value | Error _ -> None)
    Expect.equal winners [ next ] (sprintf "Round %d had winners %A, and should have one at %d. Results %A." round winners next results)

    for result in results do
        match result with
        | Ok _ -> ()
        | Error(HeadMoved(was, now)) ->
            Expect.equal was (expected.Head |> Option.map (fun s -> s.Value)) "The refusal names the head expected."
            Expect.equal now (Some next) "The refusal names the head the winner made."
        | Error other -> failtestf "Round %d refused a loser with %A, not the head moved." round other

let private rounds (log: ILog) (count: int) (writers: ILog list) : unit =
    for round in 1..count do
        let expected = expectAt log
        oneWinner round expected (race writers expected (int64 round))

    let rows = readAll log Sequence.first |> ok "the read"
    Expect.equal (rows |> List.map (fun row -> row.Position.Sequence.Value)) [ 1L .. int64 count ] "The log holds one row for each round, in order, with no gap."

[<Tests>]
let tests =
    testList
        "The guard on append"
        [ // An example, since the law is about interleavings no generator controls. Many rounds stand in for the cases.
          testCase "four threads on one log race 50 times, and each round has one winner and three refusals"
          <| fun () ->
              use folder = new TempFolder()
              let log, _ = createAndOpen folder "threads.db" smallCaps
              use log = log
              rounds log 50 [ log; log; log; log ]

          testCase "two connections race 100 times with the file shared, and each round has one winner and one refusal"
          <| fun () ->
              use folder = new TempFolder()
              let path = folder.File "connections.db"
              SqliteLog.create (options path smallCaps) record |> ok "create"
              use first = SqliteLog.openShared (options path smallCaps) |> ok "the first connection"
              use second = SqliteLog.openShared (options path smallCaps) |> ok "the second connection"
              rounds first 100 [ first; second ]

          testCase "a writer whose epoch was moved by another connection is refused and changes nothing"
          <| fun () ->
              use folder = new TempFolder()
              let path = folder.File "epoch.db"
              SqliteLog.create (options path smallCaps) record |> ok "create"
              use first = SqliteLog.openShared (options path smallCaps) |> ok "the first connection"
              use second = SqliteLog.openShared (options path smallCaps) |> ok "the second connection"
              first.Append(expectAt first, entry 1L) |> ok "the first append" |> ignore
              let stale = expectAt second
              first.BeginEpoch(Epoch.create 3L |> ok "epoch 3", record) |> ok "the new epoch"
              Expect.equal (second.Append(stale, entry 2L)) (Error(EpochMoved(1L, 3L))) "The stale writer is refused with both epochs named."
              Expect.equal (readAll first Sequence.first |> ok "the read" |> List.length) 1 "The refused append wrote nothing."
              let position = second.Append(expectAt second, entry 3L) |> ok "the append in the new epoch"
              Expect.equal (position.Epoch.Value, position.Sequence.Value) (3L, 2L) "The sequence continues across the epoch."

          testCase "two processes race 30 times with the file shared, and each round has one winner and one refusal"
          <| fun () ->
              use folder = new TempFolder()
              let path = folder.File "processes.db"
              SqliteLog.create (options path smallCaps) record |> ok "create"
              use first = new Helper([ "race"; path ])
              use second = new Helper([ "race"; path ])
              Expect.equal (first.Greeting helperWait) "opened" "The first process opened the log."
              Expect.equal (second.Greeting helperWait) "opened" "The second process opened the log."

              for round in 0..29 do
                  let line = sprintf "append 1 %d" round
                  first.Send line
                  second.Send line
                  let answers = [ first.Receive helperWait; second.Receive helperWait ]
                  let won = answers |> List.filter (fun answer -> answer = sprintf "won %d" (round + 1))
                  let lost = answers |> List.filter (fun answer -> answer.StartsWith(sprintf "lost HeadMoved (Some %d" round) || (round = 0 && answer.StartsWith "lost HeadMoved (None"))
                  Expect.equal (won.Length, lost.Length) (1, 1) (sprintf "Round %d answered %A." round answers)

              first.Send "quit"
              second.Send "quit"
              use log = SqliteLog.openShared (options path smallCaps) |> ok "the reading connection"
              let rows = readAll log Sequence.first |> ok "the read"
              Expect.equal (rows |> List.map (fun row -> row.Position.Sequence.Value)) [ 1L .. 30L ] "The log holds one row for each round, in order, with no gap." ]
