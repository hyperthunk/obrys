// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Domain

/// A named asset. The name is never blank and carries no surrounding space.
type Asset = private { Name: string }

module Asset =

    /// Makes an asset from a name, trimmed. A blank name is refused with a reason.
    let create (name: string) : Result<Asset, string> =
        if System.String.IsNullOrWhiteSpace name then
            Error "An asset needs a name."
        else
            Ok { Name = name.Trim() }

    let name (asset: Asset) : string = asset.Name
