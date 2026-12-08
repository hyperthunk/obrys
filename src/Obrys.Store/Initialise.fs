// SPDX-License-Identifier: MPL-2.0
/// The named operation `initialise`, the first entries of a new deployment's log (OB-KDR-008, answer 1, the OB-3c sketch's sections 4 and 5). OB-3i gives it the shipped vocabularies, read from the static files, and until then its content is the caller's, a fixture in the tests.
///
/// Each graph of the content is one adoption (answer 31), its batches then its publish, so readers see each graph whole at its publish and nothing of it before. Every entry's cause is of the kind `obst:initialise`, with the release as the cause's identifier, and every entry's provenance names as its source the digest of the whole content written as one patch, which depends on the content alone and not on its order or its batches (answer 63). The graphs are written in the order of their IRIs, and each graph's quads in canonical order, cut into batches whose patch text, with the control quads an adoption's batch carries, fits the log's cap. The writer mutex is held across every entry, so no other write of this process comes between them.
module Obrys.Store.Initialise

open System
open System.Text
open Obrys.Store.Canonical
open Obrys.Store.Commit
open Obrys.Store.Imports
open Obrys.Store.Log
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms

/// Why `initialise` wrote nothing, or stopped part way.
type InitialiseFailure =
    /// The log already holds an entry, so the deployment is not new. Nothing was written.
    | LogNotEmpty of head: Position
    /// The release, the principal, the time or the content is refused, for this reason. Nothing was written.
    | InputRefused of reason: string
    /// A batch or a publish was refused or failed, after the entries before it were written at the positions given, none where it was the first.
    | WriteFailed of written: Position list * failure: DatasetFailure

/// The bytes `enc` of the tuple encoding gives for one component of this length.
let private framed (length: int64) : int64 = int64 (string length).Length + 1L + length

/// The framed bytes of one quad's line.
let private framedLine (quad: LogQuad) : int64 = framed (int64 (Encoding.UTF8.GetByteCount(line quad)))

/// The framed bytes of the control quads an adoption's batch of a graph carries beside its content, at their longest: added, the staged graph's logical name, its stated count, its count and its digest, and removed, the count and digest a later batch replaces. The staged graph is named from the largest sequence and the count is the largest value, so no batch's control quads are longer.
let private overhead (graph: LogIri) : int64 * int64 =
    let staged = stagedName graph Int64.MaxValue
    let count = countQuad staged Int64.MaxValue
    let digest = digestQuad staged (String('f', 64))
    framedLine (stagedForQuad staged graph) + framedLine (statedQuad staged Int64.MaxValue) + framedLine count + framedLine digest, framedLine count + framedLine digest

/// The text of a patch whose added lines' framed lengths sum to the first figure and whose removed lines' to the second.
let private textOf (added: int64) (removed: int64) : int64 = framed added + framed removed

/// One graph's quads, in order, cut into batches whose patch text, with the control quads of an adoption's batch at their longest, is each within the cap. A quad whose batch alone is over the cap is refused.
let internal batches (cap: int) (graph: LogIri) (quads: LogQuad list) : Result<LogQuad list list, string> =
    let addedOverhead, removedOverhead = overhead graph
    let within (size: int64) = textOf (addedOverhead + size) removedOverhead <= int64 cap

    let rec cut (remaining: LogQuad list) (current: LogQuad list) (size: int64) (done': LogQuad list list) =
        match remaining with
        | [] -> Ok(List.rev (if List.isEmpty current then done' else List.rev current :: done'))
        | quad :: rest ->
            let line = framedLine quad

            if not (within line) then
                Error(sprintf "the quad %s alone makes a batch over the cap of %d bytes" (Canonical.line quad) cap)
            elif not (within (size + line)) then
                cut rest [ quad ] line (List.rev current :: done')
            else
                cut rest (quad :: current) (size + line) done'

    cut quads [] 0L []

/// The content's quads by graph, the graphs in the order of their IRIs, each graph's quads in the canonical order the patch holds them in. Each graph's IRI was accepted with its quads.
let private byGraph (quads: LogQuad list) : (LogIri * LogQuad list) list =
    quads
    |> List.groupBy (fun quad -> quad.Graph.Text)
    |> List.sortWith (fun (one, _) (two, _) -> String.CompareOrdinal(one, two))
    |> List.map (fun (graph, held) -> coined graph, held)

/// Writes the first entries of a new deployment, each graph of the content adopted in batches within the log's caps and then published, under the release given as the cause, the principal and the time the host supplied. Gives the position of each entry in order, or a refusal. Refused on a log that holds an entry, on a dataset with no log, and for content the doors of `change` refuse, a quad twice included.
let initialise (dataset: Dataset) (release: string) (principal: string) (time: DateTimeOffset) (content: Quad list) : Result<Position list, InitialiseFailure> =
    let kind = Obrys.Domain.Namespaces.InitialiseCause

    match logCaps dataset with
    | None -> Error(WriteFailed([], NotBackedByLog))
    | Some caps ->
        match CommitMetadata.create release principal time with
        | Error reason -> Error(InputRefused reason)
        | Ok given ->
            match Patch.ofQuads content [] with
            | Error refusal -> Error(InputRefused(Patch.describe refusal))
            | Ok patch ->
                // Every entry records the digest of the whole content as its source, the content written as one patch that adds it (TD-25).
                let metadata = CommitMetadata.withSource (SourceDigest.ofContent patch) given

                match patch.Added |> List.tryFind (fun quad -> ownIri quad.Graph.Text) with
                | Some quad -> Error(InputRefused(sprintf "the graph <%s> is the store's own, which no caller writes" quad.Graph.Text))
                | None ->
                    let cut =
                        byGraph patch.Added
                        |> List.fold
                            (fun state (graph, quads) -> state |> Result.bind (fun found -> batches caps.PatchText graph quads |> Result.map (fun made -> (graph, quads, made) :: found)))
                            (Ok [])
                        |> Result.map List.rev

                    match cut with
                    | Error reason -> Error(InputRefused reason)
                    | Ok graphs ->
                        holdingWriter dataset (fun () ->
                            match position dataset with
                            | Error failure -> Error(WriteFailed([], failure))
                            | Ok(Some head) -> Error(LogNotEmpty head)
                            | Ok None ->
                                let triplesOf (batch: LogQuad list) = batch |> List.map (fun quad -> (toQuad quad).Triple)

                                // One graph's adoption, its batches then its publish. The positions are gathered last first, and a failure gives them in order.
                                let adoptGraph (written: Position list) (graph: LogIri, quads: LogQuad list, cut: LogQuad list list) =
                                    let request = { Graph = graph.Text; QuadCount = Some(int64 quads.Length); Unit = Some StageThenPublish }

                                    let rec next (import: Import option) (remaining: LogQuad list list) (written: Position list) =
                                        match remaining, import with
                                        | [], Some import ->
                                            match publishOfKind kind dataset metadata import with
                                            | Ok position -> Ok(position :: written)
                                            | Error failure -> Error(WriteFailed(List.rev written, failure))
                                        | [], None -> Ok written
                                        | batch :: rest, _ ->
                                            // The memory available is not read for an adoption, which never holds an old graph beside the new.
                                            let which =
                                                match import with
                                                | Some found -> Next found
                                                | None -> Begin(ImportSettings.Default, request, 0L)

                                            match adoptOfKind kind dataset metadata which (triplesOf batch) with
                                            | Ok(found, position) -> next (Some found) rest (position :: written)
                                            | Error failure -> Error(WriteFailed(List.rev written, failure))

                                    next None cut written

                                graphs
                                |> List.fold (fun state graph -> state |> Result.bind (fun written -> adoptGraph written graph)) (Ok [])
                                |> Result.map List.rev)
