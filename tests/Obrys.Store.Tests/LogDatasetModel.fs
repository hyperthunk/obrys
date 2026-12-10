// SPDX-License-Identifier: MPL-2.0
/// A model of a dataset with a log (OB-KDR-005, decision 2, the OB-3c sketch's section 8), the commands that drive it and the store alike, and a shrinker of our own.
///
/// The model holds the quads readers see, the quads a replay of the log gives, the position of each, and whether the dataset is behind its log or faulted. It reads the patch rules as sets, written here and sharing no code with the store's. A command names its quads relative to the state it meets, a share of the quads present to remove and quads of a fixed vocabulary to add, so removing commands from a sequence leaves every other command meaningful, which the shrinker relies on.
module internal Obrys.Store.Tests.LogDatasetModel

open System
open FsCheck
open FsCheck.FSharp
open Obrys.Store
open Obrys.Store.Canonical
open Obrys.Store.Log
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms
open Obrys.Store.Tests.Datasets
open Obrys.Store.Tests.LogSupport

/// What a write adds to the patch its shares make, so each refusal of a patch is reached.
type Twist =
    | Plain
    /// A quad already present, in the added part.
    | AddPresent
    /// A quad not present, in the removed part.
    | RemoveAbsent
    /// One quad in both parts.
    | InBoth
    /// Nothing in either part.
    | Empty
    /// A quad the door refuses, by the kind numbered.
    | DoorRefused of kind: int

type Write =
    { Twist: Twist
      /// The share of the quads present to remove, in percent.
      RemoveShare: int
      /// Quads of the vocabulary to add, those present dropped.
      Fresh: LogQuad list
      /// The supplied time, in milliseconds from the tests' fixed instant. Times go back as often as forward.
      Millis: int64 }

type Command =
    | Change of Write
    /// Another writer appends an entry adding this quad before the next append, so that append loses the race.
    | Race of LogQuad
#if OBRYS_FAULT_INJECTION
    /// The next apply after a committed append fails. A fault injector's command, so the Debug build alone generates it (STD-2).
    | FailApply
#endif
    /// The dataset is disposed and opened again from its log.
    | Reopen

type Scenario = { Commands: Command list }

/// The kinds of quad the door refuses, each in a named graph of example.org unless the kind is the default graph.
let doorRefused (kind: int) : Quad =
    let fine = quad "door" "x"
    let iri = fine.Triple

    match kind % 7 with
    | 0 -> { fine with Graph = None }
    | 1 -> { fine with Triple = { iri with Subject = Blank "b0" } }
    | 2 -> { fine with Triple = { iri with Subject = Iri "https://EXAMPLE.org/obrys/log/door" } }
    | 3 -> { fine with Graph = Some "https://example.org/obrys/log/../graph" }
    | 4 -> { fine with Triple = { iri with Object = Literal("1", None, Some "https://example.org:443/datatype") } }
    | 5 -> { fine with Triple = { iri with Predicate = Iri "https://example.org/obrys/log/a b" } }
    // Made from characters, since the compiler writes a lone surrogate in a literal as a replacement character.
    | _ -> { fine with Triple = { iri with Object = Literal(String [| 'a'; char 0xD800 |], None, None) } }

/// What the model expects of a command.
type Outcome =
    | Applied of sequence: int64
    | Refused
    | Lost
    | StaleRefused
    | FaultedRefused
    | Done

type Model =
    { /// The quads readers see.
      Live: Set<LogQuad>
      /// The quads a replay of the log gives.
      Logged: Set<LogQuad>
      Applied: int64
      Head: int64
      Behind: bool
      Faulted: bool
      RacePending: LogQuad option
      FailPending: bool }

let initial: Model =
    { Live = Set.empty
      Logged = Set.empty
      Applied = 0L
      Head = 0L
      Behind = false
      Faulted = false
      RacePending = None
      FailPending = false }

/// A write's parts against the quads present, as lists of the store's quads, and whether the door refuses one.
let resolve (live: Set<LogQuad>) (write: Write) : Quad list * Quad list * bool =
    let present = Set.toList live
    let removed = present |> List.indexed |> List.filter (fun (index, _) -> (index * 37 + 11) % 100 < write.RemoveShare) |> List.map snd
    let added = write.Fresh |> List.distinct |> List.filter (live.Contains >> not)
    let absent = write.Fresh |> List.tryFind (live.Contains >> not)
    let asQuads (quads: LogQuad list) = quads |> List.map toQuad

    match write.Twist with
    | Plain -> asQuads added, asQuads removed, false
    | AddPresent -> asQuads (added @ List.truncate 1 present), asQuads removed, false
    | RemoveAbsent -> asQuads added, asQuads (removed @ Option.toList absent), false
    | InBoth ->
        let both = Option.toList absent
        asQuads (added @ both |> List.distinct), asQuads (removed @ both), false
    | Empty -> [], [], false
    | DoorRefused kind -> doorRefused kind :: asQuads added, asQuads removed, true

/// The model's own reading of the patch rules, as sets: no duplicate in a part, the parts disjoint and not both empty, each removed quad present and each added quad absent.
let private keys (quads: Quad list) : string list = quads |> List.map (fun quad -> sprintf "%A" quad)

let private wellFormed (added: Quad list) (removed: Quad list) : bool =
    let a, r = keys added, keys removed
    List.distinct a = a && List.distinct r = r && Set.intersect (Set.ofList a) (Set.ofList r) |> Set.isEmpty && not (List.isEmpty a && List.isEmpty r)

let private logQuadsOf (quads: Quad list) : LogQuad list = quads |> List.map (fun quad -> acceptQuad quad |> ok "a quad the model resolved")

/// The model after a command, and what it expects of the store.
let step (model: Model) (command: Command) : Model * Outcome =
    match command with
    | Race quad -> { model with RacePending = Some quad }, Done
#if OBRYS_FAULT_INJECTION
    | FailApply -> { model with FailPending = true }, Done
#endif
    | Reopen ->
        { model with
            Live = model.Logged
            Applied = model.Head
            Behind = false
            Faulted = false
            RacePending = None
            FailPending = false },
        Done
    | Change write ->
        let added, removed, door = resolve model.Live write

        if door || not (wellFormed added removed) then model, Refused
        elif model.Behind then model, StaleRefused
        elif model.Faulted then model, FaultedRefused
        else
            let added, removed = logQuadsOf added, logQuadsOf removed

            if not (List.forall model.Live.Contains removed) || List.exists model.Live.Contains added then
                model, Refused
            else
                let after (state: Set<LogQuad>) = Set.union (Set.difference state (Set.ofList removed)) (Set.ofList added)

                match model.RacePending with
                | Some rival -> { model with Logged = Set.add rival model.Logged; Head = model.Head + 1L; Behind = true; RacePending = None }, Lost
                | None when model.FailPending -> { model with Logged = after model.Logged; Head = model.Head + 1L; Faulted = true; FailPending = false }, FaultedRefused
                | None -> { model with Live = after model.Live; Logged = after model.Logged; Head = model.Head + 1L; Applied = model.Head + 1L }, Applied(model.Head + 1L)

// ---------------------------------------------------------------------------------------------- generators and the shrinker

let private twistGen: Gen<Twist> =
    Gen.frequency
        [ 12, Gen.constant Plain
          2, Gen.constant AddPresent
          2, Gen.constant RemoveAbsent
          1, Gen.constant InBoth
          1, Gen.constant Empty
          2, Gen.choose (0, 6) |> Gen.map DoorRefused ]

/// A sequence of commands over one vocabulary, sized as datasets are, so the large tier writes 1,000 to 4,000 quads.
let scenarioGen: Gen<Scenario> =
    gen {
        let! count = quadCount
        let! words = vocabularyFor count |> Gen.map Log.vocabulary
        let! length = Gen.choose (1, 14)
        let perWrite = max 1 (count / 3)

        let command (index: int) =
            Gen.frequency
                [ 14,
                  gen {
                      let! twist = twistGen
                      let! share = Gen.elements [ 0; 0; 10; 50; 100 ]
                      let! size = Gen.choose (0, perWrite)
                      let! fresh = Gen.listOfLength size (Log.quadOf words)
                      let! millis = Gen.choose (0, 20_000)
                      return Change { Twist = twist; RemoveShare = share; Fresh = fresh; Millis = int64 millis }
                  }
                  2, Gen.constant (Race(Log.unique (1000 + index)))
#if OBRYS_FAULT_INJECTION
                  1, Gen.constant FailApply
#endif
                  3, Gen.constant Reopen ]

        let! commands = [ 0 .. length - 1 ] |> List.map command |> Gen.sequenceToList
        return { Commands = commands }
    }

let private shrinkWrite (write: Write) : Write seq =
    seq {
        for fresh in dropRuns write.Fresh do
            yield { write with Fresh = fresh }

        if write.Twist <> Plain then
            yield { write with Twist = Plain }

        if write.RemoveShare <> 0 then
            yield { write with RemoveShare = 0 }
    }

/// Removes commands first, a half, a quarter and so on, then single ones, then shrinks each write's quads, so a failure is reported as a short sequence of small writes.
let shrinkScenario (scenario: Scenario) : Scenario seq =
    seq {
        for commands in dropRuns scenario.Commands do
            yield { Commands = commands }

        for index in 0 .. List.length scenario.Commands - 1 do
            yield { Commands = without index scenario.Commands }

        for index in 0 .. List.length scenario.Commands - 1 do
            match scenario.Commands[index] with
            | Change write ->
                for smaller in shrinkWrite write do
                    yield { Commands = List.updateAt index (Change smaller) scenario.Commands }
            | _ -> ()
    }
    |> Seq.filter (fun shrunk -> not (List.isEmpty shrunk.Commands))

let scenarioArb: Arbitrary<Scenario> = Arb.fromGenShrink (scenarioGen, shrinkScenario)
