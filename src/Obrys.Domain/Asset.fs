// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Domain

/// A named asset. The name is never blank and carries no surrounding space.
type Asset = private { Name: string }

module Asset =

    let create (name: string | null) : Result<Asset, string> =
        match name with
        | null -> Error "An asset needs a name."
        | text when System.String.IsNullOrWhiteSpace text -> Error "An asset needs a name."
        | text -> Ok { Name = text.Trim() }

    let name (asset: Asset) : string = asset.Name
