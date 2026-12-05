// SPDX-License-Identifier: MPL-2.0
/// Finds the repository's files for the checks that read them.
module Obrys.Store.Tests.Repository

open System
open System.IO

/// The repository root, found by walking up from the test output to the folder holding global.json.
let root: string =
    let rec up (directory: DirectoryInfo | null) =
        match directory with
        | null -> failwith "The repository root was not found above the test output."
        | found when File.Exists(Path.Combine(found.FullName, "global.json")) -> found.FullName
        | found -> up found.Parent

    up (DirectoryInfo AppContext.BaseDirectory)

/// A file under a folder, found at any depth, leaving out the build output.
let filesUnder (folder: string) (extensions: string list) : string list =
    let isBuildOutput (path: string) =
        path.Split([| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |]) |> Array.exists (fun part -> part = "bin" || part = "obj")

    Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
    |> Seq.filter (fun path -> extensions |> List.exists (fun extension -> path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
    |> Seq.filter (fun path -> not (isBuildOutput (Path.GetRelativePath(folder, path))))
    |> Seq.sort
    |> List.ofSeq
