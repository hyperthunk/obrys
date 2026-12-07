// SPDX-License-Identifier: MPL-2.0
/// The size caps and the checks of each row read (OB-KDR-008, answers 29 and 56, PRI-75). An entry over a cap is refused before any parameter is bound, and a row read back is checked again, its sizes before its bytes, so a damaged or oversized row stops the read at its sequence.
module Obrys.Store.Sqlite.Tests.CapsTests

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store.Log
open Obrys.Store.Sqlite
open Obrys.Store.Sqlite.Tests.Generators
open Obrys.Store.Sqlite.Tests.Support

/// A metadata size and a patch size, each at, under or just over its cap.
let private sizesArb: Arbitrary<int * int> =
    let around (cap: int) = Gen.oneof [ Gen.choose (1, cap); Gen.constant cap; Gen.choose (cap + 1, cap + 64) ]
    let shrink (m, p) =
        seq {
            if m > 1 then yield m / 2, p
            if p > 1 then yield m, p / 2
        }

    Arb.fromGenShrink (Gen.zip (around smallCaps.Metadata) (around smallCaps.Patch), shrink)

let private sized (metadata: int) (patch: int) : Entry =
    { Metadata = text "metadata" (String('m', metadata))
      Patch = CompressedPatch.Create(ReadOnlySpan(Array.create patch 1uy)) |> ok "the patch"
      Digest = digest 1L }

[<Tests>]
let tests =
    testList
        "The size caps and the checks of a row read"
        [ testPropertyWithConfig propertyConfig "an entry over a cap is refused with its field, size and cap and changes nothing, and one within both is appended" (Prop.forAll sizesArb (fun (metadata, patch) ->
              use folder = new TempFolder()
              let log, _ = createAndOpen folder "caps.db" smallCaps
              use log = log
              log.Append(expectAt log, entry 1L) |> ok "the first append" |> ignore
              let before = readAll log Sequence.first |> ok "the read before"
              let result = log.Append(expectAt log, sized metadata patch)
              let after = readAll log Sequence.first |> ok "the read after"

              let expected =
                  if metadata > smallCaps.Metadata then Error(TooLarge(Field.Metadata, int64 metadata, int64 smallCaps.Metadata))
                  elif patch > smallCaps.Patch then Error(TooLarge(Field.Patch, int64 patch, int64 smallCaps.Patch))
                  else Ok 2L

              let rowsAgree =
                  match expected with
                  | Ok _ -> after.Length = 2 && List.head after = List.head before
                  | Error _ -> after = before

              (Result.map (fun (p: Position) -> p.Sequence.Value) result = expected && rowsAgree)
              |> Prop.label (sprintf "gave %A, rows before %d and after %d" result before.Length after.Length)
              |> Prop.classify (Result.isOk expected) "within both caps"))

          testCase "a row over the reader's caps is refused at its sequence when read, and the rows before it are read"
          <| fun () ->
              use folder = new TempFolder()
              let path = folder.File "larger.db"
              let larger = Caps.Create(1024 * 1024, 4096) |> ok "the larger caps"
              SqliteLog.create (options path larger) record |> ok "create"

              (use log = SqliteLog.openFile (options path larger) |> ok "the open with larger caps"
               log.Append(expectAt log, entry 1L) |> ok "a small append" |> ignore
               log.Append(expectAt log, sized 100 (smallCaps.Patch + 10)) |> ok "an append over the small caps" |> ignore)

              use log = SqliteLog.openFile (options path smallCaps) |> ok "the open with small caps"
              use cursor = log.ReadFrom Sequence.first |> ok "the cursor"
              Expect.isTrue (cursor.Next() |> ok "the first row" |> Option.isSome) "The first row is read."
              Expect.equal (cursor.Next()) (Error(TooLarge(Field.Patch, int64 smallCaps.Patch + 10L, int64 smallCaps.Patch))) "The second row is refused for its size."

          testCase "a row whose digest was changed in the file is refused at its sequence when read"
          <| fun () ->
              use folder = new TempFolder()
              let log, path = createAndOpen folder "digest.db" smallCaps

              (use log = log

               for n in 1L .. 3L do
                   log.Append(expectAt log, entry n) |> ok "an append" |> ignore)

              tamper path [ "PRAGMA ignore_check_constraints = ON"; "UPDATE log_entry SET patch_digest = upper(patch_digest) WHERE sequence = 2" ]
              use log = SqliteLog.openFile (options path smallCaps) |> ok "the reopen"

              match readAll log Sequence.first with
              | Error(RowMalformed(2L, reason)) -> Expect.stringContains reason "digest" "The refusal names the digest."
              | other -> failtestf "The read gave %A." other

          testCase "a row whose epoch comes before an earlier row's is refused at its sequence when read"
          <| fun () ->
              use folder = new TempFolder()
              let log, path = createAndOpen folder "epochs.db" smallCaps

              (use log = log
               log.Append(expectAt log, entry 1L) |> ok "an append" |> ignore
               log.BeginEpoch(Epoch.create 2L |> ok "epoch 2", record) |> ok "the new epoch"
               log.Append(expectAt log, entry 2L) |> ok "an append" |> ignore
               log.Append(expectAt log, entry 3L) |> ok "an append" |> ignore)

              tamper path [ "UPDATE log_entry SET epoch = 1 WHERE sequence = 3" ]
              use log = SqliteLog.openFile (options path smallCaps) |> ok "the reopen"

              match readAll log Sequence.first with
              | Error(RowMalformed(3L, _)) -> ()
              | other -> failtestf "The read gave %A." other

          testCase "an epoch's record over its cap is refused and the epoch is unchanged"
          <| fun () ->
              use folder = new TempFolder()
              let log, _ = createAndOpen folder "record.db" smallCaps
              use log = log
              let large = text "record" (String('r', smallCaps.Metadata + 1))
              Expect.equal (log.BeginEpoch(Epoch.create 2L |> ok "epoch 2", large)) (Error(TooLarge(EpochRecord, int64 smallCaps.Metadata + 1L, int64 smallCaps.Metadata))) "Refused for its size."
              Expect.equal (log.Epoch() |> Result.map (fun e -> e.Value)) (Ok 1L) "The epoch did not move." ]
