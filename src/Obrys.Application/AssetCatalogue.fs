// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Application

open System
open System.Collections.Generic
open System.Threading.Tasks
open Obrys.Domain
open Obrys.Store

/// An asset as a page or a document shows it. A record of plain types, so C# reads it directly.
[<CLIMutable>]
type AssetSummary = { Name: string }

/// The result of registering an asset. C# reads it with Match, which takes one function for each case.
type RegisterResult =
    /// The asset was registered, and this is how it is listed.
    | Registered of asset: AssetSummary
    /// The asset was refused, for this reason.
    | Refused of reason: string

    /// Reads the result by one function for each case.
    member this.Match<'R>(registered: Func<AssetSummary, 'R>, refused: Func<string, 'R>) : 'R =
        match this with
        | Registered asset -> registered.Invoke asset
        | Refused reason -> refused.Invoke reason

/// The use cases over assets. Methods take and return types C# reads directly.
type AssetCatalogue(store: InMemoryAssetStore) =

    /// A catalogue over a new, empty in-memory store.
    static member CreateInMemory() : AssetCatalogue = AssetCatalogue(InMemoryAssetStore())

    /// Registers an asset by name. A blank name is refused with a reason.
    member _.Register(name: string) : RegisterResult =
        match Asset.create name with
        | Ok asset ->
            store.Add asset
            Registered { Name = Asset.name asset }
        | Error reason -> Refused reason

    /// Lists the registered assets in the order they were registered.
    member _.ListAssets() : Task<IReadOnlyList<AssetSummary>> =
        let summaries =
            store.All() |> List.map (fun asset -> { Name = Asset.name asset }) |> List.toArray

        Task.FromResult<IReadOnlyList<AssetSummary>>(summaries)
