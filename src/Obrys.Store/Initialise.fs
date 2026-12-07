// SPDX-License-Identifier: MPL-2.0
/// The named operation `initialise`, the first entries of a new deployment's log (OB-KDR-008, answer 1, the OB-3c sketch's sections 4 and 5). OB-3i gives it the shipped vocabularies, read from the static files, and until then its content is the caller's, a fixture in the tests.
///
/// It is written over `change`, each batch one entry whose cause is of the kind `obst:initialise` with the release as the cause's identifier. The batches are the content's quads in canonical order, each as many as fit the log's cap on a patch's text. The writer mutex is held across every batch, so no other write of this process comes between them. Readers see each batch as it is applied. When adoption exists (OB-3c4), `initialise` moves onto it, so readers see each graph whole at its publish.
module Obrys.Store.Initialise

open System
open System.Text
open Obrys.Store.Canonical
open Obrys.Store.Commit
open Obrys.Store.Log
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms

/// Why `initialise` wrote nothing, or stopped part way.
type InitialiseFailure =
    /// The log already holds an entry, so the deployment is not new. Nothing was written.
    | LogNotEmpty of head: Position
    /// The release, the principal, the time or the content is refused, for this reason. Nothing was written.
    | InputRefused of reason: string
    /// A batch was refused or failed, after the batches before it were written at the positions given, none where it was the first.
    | WriteFailed of written: Position list * failure: DatasetFailure

/// The bytes `enc` of the tuple encoding gives for one component of this length.
let private framed (length: int64) : int64 = int64 (string length).Length + 1L + length

/// The text of a patch that adds lines whose framed lengths sum to this, and removes nothing.
let private textOf (addedFramed: int64) : int64 = framed addedFramed + framed 0L

/// The content's quads, in order, cut into batches whose patch text is each within the cap. A quad whose patch alone is over the cap is refused.
let internal batches (cap: int) (quads: LogQuad list) : Result<LogQuad list list, string> =
    let rec cut (remaining: LogQuad list) (current: LogQuad list) (size: int64) (done': LogQuad list list) =
        match remaining with
        | [] -> Ok(List.rev (if List.isEmpty current then done' else List.rev current :: done'))
        | quad :: rest ->
            let line = framed (int64 (Encoding.UTF8.GetByteCount(line quad)))

            if textOf line > int64 cap then
                Error(sprintf "the quad %s alone makes a patch over the cap of %d bytes" (Canonical.line quad) cap)
            elif textOf (size + line) > int64 cap then
                cut rest [ quad ] line (List.rev current :: done')
            else
                cut rest (quad :: current) (size + line) done'

    cut quads [] 0L []

/// Writes the first entries of a new deployment, the content's quads added in batches within the log's caps, under the release given as the cause, the principal and the time the host supplied. Gives the position of each batch's entry in order, or a refusal. Refused on a log that holds an entry, on a dataset with no log, and for content the doors of `change` refuse, a quad twice included.
let initialise (dataset: Dataset) (release: string) (principal: string) (time: DateTimeOffset) (content: Quad list) : Result<Position list, InitialiseFailure> =
    match logCaps dataset with
    | None -> Error(WriteFailed([], NotBackedByLog))
    | Some caps ->
        match CommitMetadata.create release principal time with
        | Error reason -> Error(InputRefused reason)
        | Ok metadata ->
            match Patch.ofQuads content [] with
            | Error refusal -> Error(InputRefused(Patch.describe refusal))
            | Ok patch ->
                match batches caps.PatchText patch.Added with
                | Error reason -> Error(InputRefused reason)
                | Ok cut ->
                    holdingWriter dataset (fun () ->
                        match position dataset with
                        | Error failure -> Error(WriteFailed([], failure))
                        | Ok(Some head) -> Error(LogNotEmpty head)
                        | Ok None ->
                            let rec write (remaining: LogQuad list list) (written: Position list) =
                                match remaining with
                                | [] -> Ok(List.rev written)
                                | batch :: rest ->
                                    match changeOfKind Obrys.Domain.Namespaces.InitialiseCause dataset metadata (batch |> List.map toQuad) [] with
                                    | Ok position -> write rest (position :: written)
                                    | Error failure -> Error(WriteFailed(List.rev written, failure))

                            write cut [])
