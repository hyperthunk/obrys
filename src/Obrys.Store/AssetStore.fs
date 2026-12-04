// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Store

open Obrys.Domain

/// Holds assets in memory, in the order they were added.
type InMemoryAssetStore() =
    let assets = ResizeArray<Asset>()
    let gate = obj ()

    member _.Add(asset: Asset) : unit = lock gate (fun () -> assets.Add asset)

    member _.All() : Asset list = lock gate (fun () -> List.ofSeq assets)
