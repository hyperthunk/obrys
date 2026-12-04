// SPDX-License-Identifier: MPL-2.0
/// Finds the repository's files for the checks that read them.
module Obrys.Application.Tests.Repository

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

/// The source projects' project files, as full paths.
let sourceProjectFiles: string list =
    let src = Path.Combine(root, "src")

    Directory.GetDirectories src
    |> Array.sort
    |> Array.collect (fun directory ->
        Directory.GetFiles(directory, "*.*", SearchOption.TopDirectoryOnly)
        |> Array.filter (fun file -> file.EndsWith(".fsproj") || file.EndsWith(".csproj")))
    |> List.ofArray
