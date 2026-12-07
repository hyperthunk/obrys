// SPDX-License-Identifier: MPL-2.0
/// A model of the log as an append-only sequence (OB-KDR-005, decision 2), the commands that drive it and the log alike, and a shrinker of our own.
///
/// A command names what it expects relative to the state it meets, the head, a place behind or ahead of it, the epoch or one beside it, so removing commands from a sequence leaves every other command valid, which the shrinker relies on.
module Obrys.Store.Sqlite.Tests.LogModel

open System
open FsCheck
open FsCheck.FSharp
open Obrys.Store.Log
open Obrys.Store.Sqlite
open Obrys.Store.Sqlite.Tests.Generators
open Obrys.Store.Sqlite.Tests.Support

/// The head a writer expects, relative to the log's.
type HeadChoice =
    | AtHead
    | Behind of int
    | Ahead of int
    | Empty

/// The epoch a writer expects, relative to the log's.
type EpochChoice =
    | Current
    | Earlier
    | Later

/// An entry as the generator makes it. Each value is one the log's types take.
type EntrySpec = { Metadata: string; Patch: byte array; Digest: string }

/// Which cap an oversized entry passes.
type Over =
    | MetadataOver
    | PatchOver

/// Where a read starts, relative to the log.
type FromChoice =
    | FromFirst
    | FromPercent of int
    | PastHead of int

type Command =
    | Append of HeadChoice * EpochChoice * EntrySpec
    | AppendOver of Over * EntrySpec
    | Read of FromChoice * take: int option
    | Head
    | CurrentEpoch
    | BeginEpoch of step: int * record: string
    | Reopen

/// The model's state, the rows in order and the current epoch.
type State = { Rows: (int64 * int64 * string * byte array * string) list; Epoch: int64 }

let initial: State = { Rows = []; Epoch = 1L }

/// What a command gives, in a form the model and the log can both give and that compares by value.
type Outcome =
    | Appended of Result<int64 * int64, LogFailure>
    | Rows of Result<(int64 * int64 * string * byte array * string) list, LogFailure>
    | HeadIs of Result<(int64 * int64) option, LogFailure>
    | EpochIs of Result<int64, LogFailure>
    | Begun of Result<unit, LogFailure>
    | Reopened

let private headOf (state: State) : int64 option = state.Rows |> List.tryLast |> Option.map (fun (_, sequence, _, _, _) -> sequence)

let headSequence (state: State) (choice: HeadChoice) : int64 option =
    match choice, headOf state with
    | AtHead, head -> head
    | Empty, _ -> None
    | Behind steps, Some head when head - int64 steps >= 1L -> Some(head - int64 steps)
    | Behind _, _ -> None
    | Ahead steps, head -> Some(defaultArg head 0L + int64 steps)

let epochValue (state: State) (choice: EpochChoice) : int64 =
    match choice with
    | Current -> state.Epoch
    | Earlier -> max 1L (state.Epoch - 1L)
    | Later -> state.Epoch + 1L

let fromSequence (state: State) (choice: FromChoice) : int64 =
    let head = defaultArg (headOf state) 0L

    match choice with
    | FromFirst -> 1L
    | FromPercent percent -> max 1L (head * int64 percent / 100L)
    | PastHead steps -> head + int64 steps

/// The entry a spec stands for, over its cap where the command asks.
let entryOf (caps: Caps) (over: Over option) (spec: EntrySpec) : Entry =
    let metadata =
        match over with
        | Some MetadataOver -> String('m', caps.Metadata + 1)
        | _ -> spec.Metadata

    let patch =
        match over with
        | Some PatchOver -> Array.create (caps.Patch + 1) 7uy
        | _ -> spec.Patch

    { Metadata = text "metadata" metadata
      Patch = CompressedPatch.Create(ReadOnlySpan patch) |> ok "the patch"
      Digest = PatchDigest.create spec.Digest |> ok "the digest" }

let private size (value: string) = int64 (Text.Encoding.UTF8.GetByteCount value)

/// The model's answer to a command and its next state.
let step (caps: Caps) (state: State) (command: Command) : Outcome * State =
    match command with
    | Append(headChoice, epochChoice, spec) ->
        let expectedHead = headSequence state headChoice
        let expectedEpoch = epochValue state epochChoice

        if expectedEpoch <> state.Epoch then
            Appended(Error(EpochMoved(expectedEpoch, state.Epoch))), state
        elif expectedHead <> headOf state then
            Appended(Error(HeadMoved(expectedHead, headOf state))), state
        else
            let next = defaultArg (headOf state) 0L + 1L
            Appended(Ok(state.Epoch, next)), { state with Rows = state.Rows @ [ state.Epoch, next, spec.Metadata, spec.Patch, spec.Digest ] }
    | AppendOver(MetadataOver, _) -> Appended(Error(TooLarge(Field.Metadata, int64 caps.Metadata + 1L, int64 caps.Metadata))), state
    | AppendOver(PatchOver, spec) ->
        // The metadata is checked first, so a spec whose metadata is also over its cap is refused for that.
        if size spec.Metadata > int64 caps.Metadata then
            Appended(Error(TooLarge(Field.Metadata, size spec.Metadata, int64 caps.Metadata))), state
        else
            Appended(Error(TooLarge(Field.Patch, int64 caps.Patch + 1L, int64 caps.Patch))), state
    | Read(from, take) ->
        let first = fromSequence state from
        let rows = state.Rows |> List.filter (fun (_, sequence, _, _, _) -> sequence >= first)

        let taken =
            match take with
            | Some count -> List.truncate count rows
            | None -> rows

        Rows(Ok taken), state
    | Head -> HeadIs(Ok(state.Rows |> List.tryLast |> Option.map (fun (epoch, sequence, _, _, _) -> epoch, sequence))), state
    | CurrentEpoch -> EpochIs(Ok state.Epoch), state
    | BeginEpoch(stepBy, _) ->
        let offered = max 1L (state.Epoch + int64 stepBy)

        if offered <= state.Epoch then
            Begun(Error(EpochNotAfter(offered, state.Epoch))), state
        else
            Begun(Ok()), { state with Epoch = offered }
    | Reopen -> Reopened, state

let private rowTuple (row: Row) = row.Position.Epoch.Value, row.Position.Sequence.Value, row.Entry.Metadata.Text, row.Entry.Patch.Bytes.ToArray(), row.Entry.Digest.Hex

/// Reads rows through a cursor, all of them or a number, and disposes the cursor.
let readRows (log: ILog) (first: int64) (take: int option) : Result<(int64 * int64 * string * byte array * string) list, LogFailure> =
    Sequence.create first
    |> Result.bind log.ReadFrom
    |> Result.bind (fun cursor ->
        use cursor = cursor

        let rec gather (acc: Row list) =
            match take with
            | Some count when acc.Length >= count -> Ok(List.rev acc)
            | _ ->
                match cursor.Next() with
                | Ok(Some row) -> gather (row :: acc)
                | Ok None -> Ok(List.rev acc)
                | Error failure -> Error failure

        gather [] |> Result.map (List.map rowTuple))

/// The log's answer to a command, and the log to use next, which a reopen replaces.
let apply (caps: Caps) (path: string) (state: State) (log: ILog) (command: Command) : Outcome * ILog =
    match command with
    | Append(headChoice, epochChoice, spec) ->
        let expected =
            { Epoch = Epoch.create (epochValue state epochChoice) |> ok "the epoch"
              Head = headSequence state headChoice |> Option.map (fun value -> Sequence.create value |> ok "the head") }

        Appended(log.Append(expected, entryOf caps None spec) |> Result.map (fun position -> position.Epoch.Value, position.Sequence.Value)), log
    | AppendOver(over, spec) ->
        let expected = { Epoch = Epoch.create state.Epoch |> ok "the epoch"; Head = headOf state |> Option.map (fun value -> Sequence.create value |> ok "the head") }
        Appended(log.Append(expected, entryOf caps (Some over) spec) |> Result.map (fun position -> position.Epoch.Value, position.Sequence.Value)), log
    | Read(from, take) -> Rows(readRows log (fromSequence state from) take), log
    | Head -> HeadIs(log.Head() |> Result.map (Option.map (fun position -> position.Epoch.Value, position.Sequence.Value))), log
    | CurrentEpoch -> EpochIs(log.Epoch() |> Result.map (fun epoch -> epoch.Value)), log
    | BeginEpoch(stepBy, recordText) ->
        let offered = Epoch.create (max 1L (state.Epoch + int64 stepBy)) |> ok "the offered epoch"
        Begun(log.BeginEpoch(offered, text "record" recordText)), log
    | Reopen ->
        log.Dispose()
        Reopened, SqliteLog.openFile (options path caps) |> ok "the reopen"

/// The caps every sequence runs under.
let caps: Caps = smallCaps

/// Runs a sequence on a new log and on the model. Gives the first disagreement, or none.
let run (commands: Command list) : string option =
    use folder = new TempFolder()
    let log, path = createAndOpen folder "model.db" caps

    let rec go (index: int) (state: State) (log: ILog) (remaining: Command list) : string option * ILog =
        match remaining with
        | [] ->
            let expected = state.Rows
            let actual = readRows log 1L None

            if actual = Ok expected then None, log
            else Some(sprintf "after the last command the rows read are %A and the model has %A" actual expected), log
        | command :: rest ->
            let expected, next = step caps state command
            let actual, log = apply caps path state log command

            if actual <> expected then
                Some(sprintf "command %d, %A, gave %A where the model gives %A" index command actual expected), log
            else
                let head = log.Head() |> Result.map (Option.map (fun position -> position.Epoch.Value, position.Sequence.Value))
                let modelHead = next.Rows |> List.tryLast |> Option.map (fun (epoch, sequence, _, _, _) -> epoch, sequence)

                if head <> Ok modelHead then
                    Some(sprintf "after command %d, %A, the head is %A where the model has %A" index command head modelHead), log
                else
                    let afterReopen =
                        match command with
                        | Reopen ->
                            let rows = readRows log 1L None
                            if rows = Ok next.Rows then None else Some(sprintf "after the reopen at command %d the rows are %A and the model has %A" index rows next.Rows)
                        | _ -> None

                    match afterReopen with
                    | Some problem -> Some problem, log
                    | None -> go (index + 1) next log rest

    let problem, last = go 0 initial log commands
    last.Dispose()
    problem

// ---------------------------------------------------------------------------------------------- the generators

/// Text within the metadata's cap.
let private withinCap: Gen<string> = logText |> Gen.filter (fun value -> size value <= int64 caps.Metadata)

let entrySpec: Gen<EntrySpec> =
    gen {
        let! metadata = withinCap
        let! patch = patchBytes
        let! digest = digestText
        return { Metadata = metadata; Patch = patch; Digest = digest }
    }

let private headChoice: Gen<HeadChoice> =
    Gen.frequency [ 12, Gen.constant AtHead; 2, Gen.choose (1, 3) |> Gen.map Behind; 2, Gen.choose (1, 3) |> Gen.map Ahead; 1, Gen.constant Empty ]

let private epochChoice: Gen<EpochChoice> = Gen.frequency [ 12, Gen.constant Current; 1, Gen.constant Earlier; 1, Gen.constant Later ]

let private fromChoice: Gen<FromChoice> =
    Gen.frequency [ 3, Gen.constant FromFirst; 3, Gen.choose (0, 100) |> Gen.map FromPercent; 1, Gen.choose (1, 3) |> Gen.map PastHead ]

let command: Gen<Command> =
    Gen.frequency
        [ 20, Gen.map3 (fun h e s -> Append(h, e, s)) headChoice epochChoice entrySpec
          1, Gen.map2 (fun o s -> AppendOver(o, s)) (Gen.elements [ MetadataOver; PatchOver ]) entrySpec
          3, Gen.map2 (fun f t -> Read(f, t)) fromChoice (Gen.optionOf (Gen.choose (0, 5)))
          2, Gen.constant Head
          1, Gen.constant CurrentEpoch
          1, Gen.map2 (fun s r -> BeginEpoch(s, r)) (Gen.choose (-1, 3)) withinCap
          1, Gen.constant Reopen ]

/// A sequence of commands, about twice the size in length, and 200 to 400 at the large size.
let commands: Gen<Command list> =
    Gen.sized (fun size ->
        let length = if size >= largeSize then Gen.choose (200, 400) else Gen.choose (0, 2 * size)
        length |> Gen.bind (fun n -> Gen.listOfLength n command))

// ---------------------------------------------------------------------------------------------- the shrinker

let private simpler (spec: EntrySpec) : EntrySpec option =
    let plain = { Metadata = "m"; Patch = [| 0uy |]; Digest = String('0', 64) }
    if spec = plain then None else Some plain

/// Drops a half, a quarter, an eighth and a sixteenth of the commands, then single commands from the last, then makes each entry plain, so a failure is reported as a short sequence of plain entries. Each step leaves fewer commands or fewer entries that are not plain, so shrinking ends.
let shrink (commands: Command list) : Command list seq =
    seq {
        let n = List.length commands

        for part in [ 2; 4; 8; 16 ] do
            let chunk = n / part

            if chunk >= 1 then
                for start in 0..chunk .. n - chunk do
                    yield (List.take start commands) @ (List.skip (start + chunk) commands)

        for index in n - 1 .. -1 .. 0 do
            yield List.removeAt index commands

        for index in 0 .. n - 1 do
            let replaced =
                match commands[index] with
                | Append(h, e, spec) -> simpler spec |> Option.map (fun plain -> Append(h, e, plain))
                | AppendOver(o, spec) -> simpler spec |> Option.map (fun plain -> AppendOver(o, plain))
                | BeginEpoch(s, r) when r <> "r" -> Some(BeginEpoch(s, "r"))
                | _ -> None

            match replaced with
            | Some command -> yield List.updateAt index command commands
            | None -> ()
    }

let commandsArb: Arbitrary<Command list> = Arb.fromGenShrink (commands, shrink)
