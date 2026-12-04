// SPDX-License-Identifier: MPL-2.0
using System.Text;
using Obrys.Application;

namespace Obrys.Publication;

/// <summary>Writes the asset list as a plain document.</summary>
public static class AssetListDocument
{
    public static string Write(IReadOnlyList<AssetSummary> assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        var builder = new StringBuilder();
        builder.Append("Assets\n");
        foreach (var asset in assets)
        {
            builder.Append("- ").Append(asset.Name).Append('\n');
        }
        return builder.ToString();
    }
}
