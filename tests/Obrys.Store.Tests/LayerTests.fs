// SPDX-License-Identifier: MPL-2.0
/// OB-KDR-006, decision 1: the RDF library is referenced by Obrys.Store alone, and no other project names a type of it, so the engine can be replaced behind the store.
module Obrys.Store.Tests.LayerTests

open System
open System.IO
open System.Xml.Linq
open Expecto
open Obrys.Store.Tests.Repository

/// The package id of the RDF library and of its siblings, such as dotNetRdf, dotNetRdf.Core and dotNetRdf.Data.Sql.
let private libraryPrefix = "dotNetRdf"

/// What a source file names when it uses the library. It is built from two parts so that this file does not hold it.
let private libraryNamespace = "VDS" + "." + "RDF"

let private projectFiles: string list =
    [ "src"; "tests" ] |> List.collect (fun folder -> filesUnder (Path.Combine(root, folder)) [ ".fsproj"; ".csproj" ])

let private sourceFiles: string list =
    [ "src"; "tests" ] |> List.collect (fun folder -> filesUnder (Path.Combine(root, folder)) [ ".fs"; ".fsi"; ".fsx"; ".cs"; ".cshtml"; ".razor"; ".vb" ])

let private isInStore (file: string) : bool =
    let store = Path.Combine(root, "src", "Obrys.Store") + string Path.DirectorySeparatorChar
    file.StartsWith(store, StringComparison.Ordinal)

/// The packages a project file references, by id.
let private packagesOf (file: string) : string list =
    XDocument.Load(file).Descendants()
    |> Seq.filter (fun element -> element.Name.LocalName = "PackageReference")
    |> Seq.choose (fun element ->
        match element.Attribute(XName.Get "Include") with
        | null -> None
        | attribute -> Some attribute.Value)
    |> List.ofSeq

/// Each project file outside Obrys.Store that references the library.
let projectsOutsideTheStoreThatReferenceTheLibrary (files: string list) : string list =
    files
    |> List.filter (fun file -> Path.GetFileNameWithoutExtension file <> "Obrys.Store")
    |> List.collect (fun file ->
        packagesOf file
        |> List.filter (fun id -> id.StartsWith(libraryPrefix, StringComparison.OrdinalIgnoreCase))
        |> List.map (fun id -> sprintf "%s references %s" (Path.GetFileName file) id))

/// Each source file outside Obrys.Store that names the library's namespace.
let sourceFilesOutsideTheStoreThatNameTheLibrary (files: string list) : string list =
    files
    |> List.filter (fun file -> not (isInStore file))
    |> List.filter (fun file -> File.ReadAllText(file).Contains(libraryNamespace, StringComparison.Ordinal))
    |> List.map (fun file -> Path.GetRelativePath(root, file))

[<Tests>]
let tests =
    testList
        "The RDF library stays behind the store"
        [ testCase "no project but Obrys.Store references the library"
          <| fun () ->
              let findings = projectsOutsideTheStoreThatReferenceTheLibrary projectFiles
              Expect.isEmpty findings (sprintf "A project outside the store references the RDF library:\n%s" (String.concat "\n" findings))

          testCase "no source file outside src/Obrys.Store names the library's namespace"
          <| fun () ->
              let findings = sourceFilesOutsideTheStoreThatNameTheLibrary sourceFiles
              Expect.isEmpty findings (sprintf "A source file outside the store names the RDF library's namespace:\n%s" (String.concat "\n" findings))

          testCase "Obrys.Store references dotNetRdf.Core and no other dotNetRdf package, and the check reads the files it should"
          <| fun () ->
              let store = projectFiles |> List.find (fun file -> Path.GetFileNameWithoutExtension file = "Obrys.Store")
              Expect.equal (packagesOf store |> List.filter (fun id -> id.StartsWith(libraryPrefix, StringComparison.OrdinalIgnoreCase))) [ "dotNetRdf.Core" ] "The store must reference dotNetRdf.Core and no other package of the library (OB-KDR-006, decision 3)."
              Expect.isGreaterThan projectFiles.Length 8 "Too few project files were found for the check to mean anything."
              Expect.isTrue (sourceFiles |> List.exists isInStore) "No source file of the store was found, so the check read nothing it should exempt."
              Expect.isTrue (File.ReadAllText(Path.Combine(root, "src", "Obrys.Store", "SparqlEngine.fs")).Contains(libraryNamespace, StringComparison.Ordinal)) "The store's own engine module does not name the library, so the needle is wrong." ]
