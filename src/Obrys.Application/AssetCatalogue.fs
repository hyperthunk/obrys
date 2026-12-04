// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Application

open System.Collections.Generic
open System.Threading.Tasks
open Obrys.Domain
open Obrys.Store

/// An asset as a page or a document shows it. A record of plain types, so C# reads it directly.
[<CLIMutable>]
type AssetSummary = { Name: string }

/// The outcome of registering an asset. C# reads Succeeded, and Error is null when it succeeded.
type RegisterOutcome = { Succeeded: bool; Error: string | null }

/// The use cases over assets. Methods take and return types C# reads directly.
type AssetCatalogue(store: InMemoryAssetStore) =

    /// A catalogue over a new, empty in-memory store.
    static member CreateInMemory() : AssetCatalogue = AssetCatalogue(InMemoryAssetStore())

    /// Registers an asset by name. A blank name is refused with a reason.
    member _.Register(name: string | null) : RegisterOutcome =
        match Asset.create name with
        | Ok asset ->
            store.Add asset
            { Succeeded = true; Error = null }
        | Error reason -> { Succeeded = false; Error = reason }

    /// Lists the registered assets in the order they were registered.
    member _.ListAssets() : Task<IReadOnlyList<AssetSummary>> =
        let summaries =
            store.All() |> List.map (fun asset -> { Name = Asset.name asset }) |> List.toArray

        Task.FromResult<IReadOnlyList<AssetSummary>>(summaries)
