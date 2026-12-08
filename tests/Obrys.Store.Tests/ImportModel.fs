// SPDX-License-Identifier: MPL-2.0
/// A model of imports on a dataset with a log (OB-KDR-005, decision 2, the OB-3c sketch's section 8), extending the model of `LogDatasetModel` with stage, adopt, publish, retire and imports in place, and a shrinker of our own.
///
/// The model holds, for each logical graph, the triples readers see, the imports open with what each has staged or written, the quads retired and not yet removed, and the head of the log. It reads the rules as sets, sharing no code with the store's. A command names its graph by index and its import by a slot among the imports begun so far, so removing commands from a sequence leaves every other command meaningful, which the shrinker relies on.
module internal Obrys.Store.Tests.ImportModel

open FsCheck
open FsCheck.FSharp
open Obrys.Store
open Obrys.Store.Imports
open Obrys.Store.Terms
open Obrys.Store.Tests.Datasets

/// The logical graphs the commands write, in example.org.
let graphs: string list = [ for n in 1..3 -> sprintf "https://example.org/obrys/import/g%d" n ]

let graphAt (index: int) : string = graphs[abs index % graphs.Length]

type Command =
    /// A change to a graph: triples to add, a share in percent of those readers see to remove, and whether a quad of the control graph is slipped in.
    | Edit of graph: int * added: Triple list * removeShare: int * intoControl: bool
    /// The first batch of a stage then publish, with the count stated as the batch's length plus the extra, not under 0, and the memory available none where tight.
    | StageBegin of graph: int * batch: Triple list * extra: int * tight: bool
    /// The first batch of an adoption, with the count stated as the batch's length plus the extra, not under 0.
    | AdoptBegin of graph: int * batch: Triple list * extra: int
    /// A further batch of a staged import or an adoption, the import picked by slot. An adoption's batch is sent by `adopt`, a staged import's by `stage`.
    | StagedNext of slot: int * batch: Triple list
    | Publish of slot: int
    | Retire of graph: int * limit: int
    /// The marker that opens an import in place, with a request that names stage then publish where `otherUnit` is set.
    | OpenInPlace of graph: int * otherUnit: bool
    | BatchInPlace of slot: int * added: Triple list * removeShare: int
    | CloseInPlace of slot: int
    | RollBack of slot: int
    /// A plan of a condition, refused while any import in place is open.
    | Plan
    /// The dataset is disposed and opened again from its log.
    | Reopen

type Scenario = { Commands: Command list }

type Kind =
    | Staging
    | Adopting
    | InPlaceKind

type ModelImport =
    { Id: int
      Kind: Kind
      Graph: string
      /// What a stage or adoption has staged.
      Staged: Set<Triple>
      /// The count a stage or adoption stated, which its staged triples may not exceed.
      Stated: int64
      /// The batches of an import in place, each its added and removed triples, the first first.
      Batches: (Set<Triple> * Set<Triple>) list
      Open: bool }

/// What the model expects of a command.
type Outcome =
    /// Entries written, this many.
    | Wrote of entries: int
    | PatchRefusedO
    /// An import's refusal, by the name of its case.
    | ImportRefusedO of string
    | PlanRefusedO of graph: string
    | PlanBuilt
    /// Nothing to compare, since the command picked no import or only reopened.
    | Done

type Model =
    { Visible: Map<string, Set<Triple>>
      /// Every import begun, open or not, by its id.
      Imports: Map<int, ModelImport>
      Retired: Map<string, int64>
      Head: int64 }

let initial: Model = { Visible = Map.empty; Imports = Map.empty; Retired = Map.empty; Head = 0L }

let visibleIn (model: Model) (graph: string) : Set<Triple> = model.Visible |> Map.tryFind graph |> Option.defaultValue Set.empty

/// The imports of the kinds given, open or not, in the order they were begun, so a slot picks the same import in the store and in the model.
let ofKinds (kinds: Kind list) (model: Model) : ModelImport list =
    model.Imports |> Map.toList |> List.map snd |> List.filter (fun i -> List.contains i.Kind kinds)

let pick (kinds: Kind list) (slot: int) (model: Model) : ModelImport option =
    match ofKinds kinds model with
    | [] -> None
    | found -> Some found[abs slot % found.Length]

let openOn (model: Model) (graph: string) : bool =
    model.Imports |> Map.exists (fun _ i -> i.Open && i.Graph = graph)

/// The settings the runner passes, the default ones.
let settings: ImportSettings = ImportSettings.Default

/// The memory the runner reports as available, plenty unless tight.
let available (tight: bool) : int64 = if tight then 0L else 1L <<< 40

/// The model's own reading of the estimate, the old and new held together against 60 percent of what is available, at 3,072 bytes a quad.
let fits (old: int64) (count: int64) (tight: bool) : bool = old = 0L || (old + count) * 3072L <= available tight * 60L / 100L

/// The count a first batch states, its length plus the extra, not under 0.
let stated (batch: Triple list) (extra: int) : int64 = int64 (max 0 (batch.Length + extra))

/// The triples readers see removed by a share, by index, as `LogDatasetModel.resolve` picks them.
let removedBy (share: int) (present: Set<Triple>) : Set<Triple> =
    present |> Set.toList |> List.indexed |> List.filter (fun (index, _) -> (index * 37 + 11) % 100 < share) |> List.map snd |> Set.ofList

let private setVisible (model: Model) (graph: string) (triples: Set<Triple>) = { model with Visible = Map.add graph triples model.Visible }

let private update (model: Model) (import: ModelImport) = { model with Imports = Map.add import.Id import model.Imports }

/// The model after a command, and what it expects of the store.
let step (model: Model) (command: Command) : Model * Outcome =
    let wrote (entries: int) (next: Model) = { next with Head = next.Head + int64 entries }, Wrote entries

    match command with
    | Reopen -> model, Done
    | Plan ->
        match model.Imports |> Map.toList |> List.map snd |> List.filter (fun i -> i.Open && i.Kind = InPlaceKind) |> List.map (fun i -> i.Graph) |> List.sort with
        | first :: _ -> model, PlanRefusedO first
        | [] -> model, PlanBuilt
    | Edit(index, added, share, intoControl) ->
        let graph = graphAt index
        let present = visibleIn model graph
        let removed = removedBy share present
        let adding = added |> List.distinct |> List.filter (present.Contains >> not) |> Set.ofList

        if intoControl || (Set.isEmpty removed && Set.isEmpty adding) then model, PatchRefusedO
        else setVisible model graph (Set.union (Set.difference present removed) adding) |> wrote 1
    | StageBegin(index, batch, extra, tight) ->
        let graph = graphAt index
        let batch = List.distinct batch
        let old = int64 (visibleIn model graph).Count
        let stated = stated batch extra

        if int64 batch.Length > stated then model, ImportRefusedO "MoreThanStated"
        elif openOn model graph then model, ImportRefusedO "ImportOpen"
        elif not (fits old stated tight) then model, ImportRefusedO "DoesNotFit"
        else update model { Id = model.Imports.Count; Kind = Staging; Graph = graph; Staged = Set.ofList batch; Stated = stated; Batches = []; Open = true } |> wrote 1
    | AdoptBegin(index, batch, extra) ->
        let graph = graphAt index
        let batch = List.distinct batch
        let stated = stated batch extra

        if int64 batch.Length > stated then model, ImportRefusedO "MoreThanStated"
        elif openOn model graph then model, ImportRefusedO "ImportOpen"
        elif not (Set.isEmpty (visibleIn model graph)) then model, ImportRefusedO "GraphShowsQuads"
        else update model { Id = model.Imports.Count; Kind = Adopting; Graph = graph; Staged = Set.ofList batch; Stated = stated; Batches = []; Open = true } |> wrote 1
    | StagedNext(slot, batch) ->
        match pick [ Staging; Adopting ] slot model with
        | None -> model, Done
        // An empty batch is refused at the door, before the control graph is read.
        | Some _ when List.isEmpty batch -> model, PatchRefusedO
        | Some import when not import.Open -> model, ImportRefusedO "NotOpen"
        | Some import ->
            let batch = List.distinct batch

            // The count is compared before the batch is applied, so a batch over it is refused even where it repeats a staged triple.
            if int64 (import.Staged.Count + batch.Length) > import.Stated then model, ImportRefusedO "MoreThanStated"
            elif List.exists import.Staged.Contains batch then model, PatchRefusedO
            else update model { import with Staged = Set.union import.Staged (Set.ofList batch) } |> wrote 1
    | Publish slot ->
        match pick [ Staging; Adopting ] slot model with
        | None -> model, Done
        | Some import when not import.Open -> model, ImportRefusedO "NotOpen"
        | Some import ->
            let old = int64 (visibleIn model import.Graph).Count
            let retired = model.Retired |> Map.tryFind import.Graph |> Option.defaultValue 0L
            let next = update (setVisible model import.Graph import.Staged) { import with Open = false }
            { next with Retired = Map.add import.Graph (retired + old) next.Retired } |> wrote 1
    | Retire(index, limit) ->
        let graph = graphAt index

        match model.Retired |> Map.tryFind graph |> Option.defaultValue 0L with
        | 0L -> model, ImportRefusedO "NothingRetired"
        | pending -> { model with Retired = Map.add graph (pending - min pending (int64 limit)) model.Retired } |> wrote 1
    | OpenInPlace(index, otherUnit) ->
        let graph = graphAt index

        if otherUnit then model, ImportRefusedO "UnitDiffers"
        elif openOn model graph then model, ImportRefusedO "ImportOpen"
        else update model { Id = model.Imports.Count; Kind = InPlaceKind; Graph = graph; Staged = Set.empty; Stated = 0L; Batches = []; Open = true } |> wrote 1
    | BatchInPlace(slot, added, share) ->
        match pick [ InPlaceKind ] slot model with
        | None -> model, Done
        | Some import when not import.Open -> model, ImportRefusedO "NotOpen"
        | Some import ->
            let present = visibleIn model import.Graph
            let removed = removedBy share present
            let adding = added |> List.distinct |> List.filter (present.Contains >> not) |> Set.ofList

            if Set.isEmpty removed && Set.isEmpty adding then model, PatchRefusedO
            else
                let next = setVisible model import.Graph (Set.union (Set.difference present removed) adding)
                update next { import with Batches = import.Batches @ [ adding, removed ] } |> wrote 1
    | CloseInPlace slot ->
        match pick [ InPlaceKind ] slot model with
        | None -> model, Done
        | Some import when not import.Open -> model, ImportRefusedO "NotOpen"
        | Some import -> update model { import with Open = false } |> wrote 1
    | RollBack slot ->
        match pick [ InPlaceKind ] slot model with
        | None -> model, Done
        | Some import when not import.Open -> model, ImportRefusedO "NotOpen"
        | Some import ->
            // Each inverse adds what its batch removed, which must be absent, and removes what it added, which must be present.
            let undone =
                import.Batches
                |> List.rev
                |> List.fold
                    (fun (state: Set<Triple> option) (adding, removed) ->
                        state
                        |> Option.bind (fun held ->
                            if Set.isSubset adding held && Set.isEmpty (Set.intersect removed held) then Some(Set.union (Set.difference held adding) removed) else None))
                    (Some(visibleIn model import.Graph))

            match undone with
            | None -> model, PatchRefusedO
            | Some restored -> update (setVisible model import.Graph restored) { import with Open = false } |> wrote (import.Batches.Length + 1)

/// The name of an import refusal's case, as the model names it.
let refusalName (refusal: ImportRefusal) : string =
    match refusal with
    | UnitDiffers _ -> "UnitDiffers"
    | DoesNotFit _ -> "DoesNotFit"
    | CountNotStated -> "CountNotStated"
    | MoreThanStated _ -> "MoreThanStated"
    | GraphShowsQuads _ -> "GraphShowsQuads"
    | ImportOpen _ -> "ImportOpen"
    | NotOpen _ -> "NotOpen"
    | NothingRetired _ -> "NothingRetired"
    | StagedDiffers _ -> "StagedDiffers"
    | RequestRefused _ -> "RequestRefused"

// ---------------------------------------------------------------------------------------------- generators and the shrinker

/// A sequence of commands over one vocabulary, sized as datasets are, so the large tier writes 1,000 to 4,000 quads.
let scenarioGen: Gen<Scenario> =
    gen {
        let! count = quadCount
        let! words = vocabularyFor count |> Gen.map Datasets.Log.vocabulary
        let! length = Gen.choose (1, 18)
        let perBatch = max 1 (count / 4)

        let triples =
            gen {
                let! size = Gen.choose (0, perBatch)
                let! quads = Gen.listOfLength size (Datasets.Log.quadOf words)
                return quads |> List.map (fun quad -> (Canonical.toQuad quad).Triple) |> List.distinct
            }

        let graph = Gen.choose (0, 2)
        let slot = Gen.choose (0, 3)
        let share = Gen.elements [ 0; 0; 10; 50; 100 ]

        let command =
            Gen.frequency
                [ 6,
                  gen {
                      let! g = graph
                      let! added = triples
                      let! s = share
                      let! control = Gen.frequency [ 12, Gen.constant false; 1, Gen.constant true ]
                      return Edit(g, added, s, control)
                  }
                  3,
                  gen {
                      let! g = graph
                      let! batch = triples
                      let! extra = Gen.choose (-2, 6)
                      let! tight = Gen.frequency [ 5, Gen.constant false; 1, Gen.constant true ]
                      return StageBegin(g, batch, extra, tight)
                  }
                  2, Gen.map3 (fun g batch extra -> AdoptBegin(g, batch, extra)) graph triples (Gen.choose (-2, 6))
                  4, Gen.map2 (fun s batch -> StagedNext(s, batch)) slot triples
                  3, Gen.map Publish slot
                  2, Gen.map2 (fun g limit -> Retire(g, limit)) graph (Gen.elements [ 1; 3; 50; 10_000 ])
                  2, Gen.map2 (fun g other -> OpenInPlace(g, other)) graph (Gen.frequency [ 6, Gen.constant false; 1, Gen.constant true ])
                  3, Gen.map3 (fun s added sh -> BatchInPlace(s, added, sh)) slot triples share
                  1, Gen.map CloseInPlace slot
                  1, Gen.map RollBack slot
                  1, Gen.constant Plan
                  2, Gen.constant Reopen ]

        let! commands = Gen.listOfLength length command
        return { Commands = commands }
    }

let private smallerTriples (triples: Triple list) : Triple list seq =
    Seq.append (dropRuns triples) (if triples.Length <= 8 then Seq.init triples.Length (fun index -> without index triples) else Seq.empty)

let private shrinkCommand (command: Command) : Command seq =
    match command with
    | Edit(g, added, share, control) ->
        seq {
            for smaller in smallerTriples added -> Edit(g, smaller, share, control)
            if share <> 0 then yield Edit(g, added, 0, control)
        }
    | StageBegin(g, batch, extra, tight) ->
        seq {
            for smaller in smallerTriples batch -> StageBegin(g, smaller, extra, tight)
            if extra <> 0 then yield StageBegin(g, batch, 0, tight)
        }
    | AdoptBegin(g, batch, extra) ->
        seq {
            for smaller in smallerTriples batch -> AdoptBegin(g, smaller, extra)
            if extra <> 0 then yield AdoptBegin(g, batch, 0)
        }
    | StagedNext(s, batch) -> smallerTriples batch |> Seq.map (fun smaller -> StagedNext(s, smaller))
    | BatchInPlace(s, added, share) ->
        seq {
            for smaller in smallerTriples added -> BatchInPlace(s, smaller, share)
            if share <> 0 then yield BatchInPlace(s, added, 0)
        }
    | _ -> Seq.empty

/// Removes commands first, a half, a quarter and so on, then single ones, then shrinks each command's triples, so a failure is reported as a short sequence of small batches.
let shrinkScenario (scenario: Scenario) : Scenario seq =
    seq {
        for commands in dropRuns scenario.Commands do
            yield { Commands = commands }

        for index in 0 .. List.length scenario.Commands - 1 do
            yield { Commands = without index scenario.Commands }

        for index in 0 .. List.length scenario.Commands - 1 do
            for smaller in shrinkCommand scenario.Commands[index] do
                yield { Commands = List.updateAt index smaller scenario.Commands }
    }
    |> Seq.filter (fun shrunk -> not (List.isEmpty shrunk.Commands))

let scenarioArb: Arbitrary<Scenario> = Arb.fromGenShrink (scenarioGen, shrinkScenario)
