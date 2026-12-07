// SPDX-License-Identifier: MPL-2.0
/// The log against a model of an append-only sequence, on generated command sequences in two tiers (OB-KDR-005, decision 2, the OB-3c2 row of the sketch's section 9).
module Obrys.Store.Sqlite.Tests.ModelTests

open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store.Sqlite.Tests.Generators
open Obrys.Store.Sqlite.Tests.LogModel

let private band (commands: Command list) : string =
    match List.length commands with
    | 0 -> "no command"
    | n when n < 10 -> "1 to 9 commands"
    | n when n < 100 -> "10 to 99 commands"
    | _ -> "100 commands or more"

let private has (test: Command -> bool) (commands: Command list) : bool = List.exists test commands

[<Tests>]
let tests =
    testList
        "The log against a model of an append-only sequence"
        [ testTiers "every command gives what the model gives, the heads agree after each, and the rows agree at the end and after each reopen" commandsArb (fun commands ->
              let problem = run commands

              problem.IsNone
              |> Prop.label (defaultArg problem "")
              |> Prop.classify true (band commands)
              |> Prop.classify (commands |> has (function
                  | Append((Behind _ | Ahead _ | Empty), _, _) -> true
                  | _ -> false)) "with an append at a stale or future head"
              |> Prop.classify (commands |> has (function
                  | BeginEpoch(step, _) when step > 0 -> true
                  | _ -> false)) "with a new epoch"
              |> Prop.classify (commands |> has (function
                  | Reopen -> true
                  | _ -> false)) "with a reopen") ]
