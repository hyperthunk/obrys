// SPDX-License-Identifier: MPL-2.0
/// OB-KDR-006, decision 1: the RDF library is referenced by Obrys.Store alone, and no other project names a type of it, so the engine can be replaced behind the store. OB-KDR-008, answer 42: the log's interface references nothing, a database project references the interface alone and never sees the engine, and the store references no database project.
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

/// The projects a project file references, by name.
let private projectsOf (file: string) : string list =
    XDocument.Load(file).Descendants()
    |> Seq.filter (fun element -> element.Name.LocalName = "ProjectReference")
    |> Seq.choose (fun element ->
        match element.Attribute(XName.Get "Include") with
        | null -> None
        | attribute -> Option.ofObj (Path.GetFileNameWithoutExtension(attribute.Value.Replace('\\', '/'))))
    |> List.ofSeq

/// The source projects that may reference Obrys.Eligibility (OB-KDR-002, addendum of 2026-12-05). It references none.
let private mayReferenceEligibility = [ "Obrys.Store"; "Obrys.Application" ]

/// Each break of the layer rule for Obrys.Eligibility among the source projects: a project it references, or a source project not allowed to reference it that does.
let eligibilityLayerFindings (files: string list) : string list =
    let sources = files |> List.filter (fun file -> file.StartsWith(Path.Combine(root, "src") + string Path.DirectorySeparatorChar, StringComparison.Ordinal))

    sources
    |> List.collect (fun file ->
        let name = Path.GetFileNameWithoutExtension file
        let referenced = projectsOf file

        if name = "Obrys.Eligibility" then
            referenced |> List.map (sprintf "Obrys.Eligibility references %s")
        elif List.contains "Obrys.Eligibility" referenced && not (List.contains name mayReferenceEligibility) then
            [ sprintf "%s references Obrys.Eligibility" name ]
        else
            [])

// ---------------------------------------------------------------------------------------------- the log's projects

/// The project of the log's interface.
let private logProject = "Obrys.Store.Log"

/// A database project is named for its database under the store, and is not the store or the interface.
let private isDatabaseProject (name: string) : bool =
    name.StartsWith("Obrys.Store.", StringComparison.Ordinal) && name <> logProject && not (name.EndsWith(".Tests", StringComparison.Ordinal))

/// The data namespaces a source file names when it uses a database driver. Each is built from parts so that this file does not hold it.
let private dataNamespaces = [ "Microsoft" + "." + "Data"; "System" + "." + "Data" + "." + "Common" ]

/// The folders whose files may name a database driver, a database project's and its tests'.
let private mayNameDriver (file: string) : bool =
    let relative = Path.GetRelativePath(root, file).Replace('\\', '/')
    let parts = relative.Split '/'
    parts.Length > 1 && isDatabaseProject (parts[1].Replace(".Tests", ""))

let private sourceProjects: string list =
    projectFiles |> List.filter (fun file -> file.StartsWith(Path.Combine(root, "src") + string Path.DirectorySeparatorChar, StringComparison.Ordinal))

/// Each break of the layer rules for the log's projects among the source projects.
let logLayerFindings (files: string list) : string list =
    files
    |> List.collect (fun file ->
        let name = Path.GetFileNameWithoutExtension file |> Option.ofObj |> Option.defaultValue ""
        let projects = projectsOf file
        let packages = packagesOf file

        [ if name = logProject then
              yield! projects |> List.map (sprintf "%s references the project %s" logProject)
              yield! packages |> List.map (sprintf "%s references the package %s" logProject)
          if isDatabaseProject name then
              if projects <> [ logProject ] then
                  yield sprintf "%s references the projects %A, where it may reference %s alone" name projects logProject
          if name = "Obrys.Store" then
              yield! projects |> List.filter isDatabaseProject |> List.map (sprintf "Obrys.Store references the database project %s")
          if not (isDatabaseProject name) then
              yield!
                  packages
                  |> List.filter (fun id -> id.StartsWith(dataNamespaces.Head + ".", StringComparison.OrdinalIgnoreCase) || id.StartsWith("Npgsql", StringComparison.OrdinalIgnoreCase))
                  |> List.map (sprintf "%s references the database package %s" name) ])

/// Each source file outside a database project and its tests that names a database driver's namespace.
let sourceFilesOutsideTheDatabaseProjectsThatNameADriver (files: string list) : string list =
    files
    |> List.filter (fun file -> not (mayNameDriver file))
    |> List.filter (fun file ->
        let text = File.ReadAllText file
        dataNamespaces |> List.exists (fun needle -> text.Contains(needle, StringComparison.Ordinal)))
    |> List.map (fun file -> Path.GetRelativePath(root, file))

[<Tests>]
let logTests =
    testList
        "The log's projects keep their layers"
        [ testCase "the interface references nothing, a database project references the interface alone, the store references no database project, and only a database project references a database package"
          <| fun () ->
              let findings = logLayerFindings sourceProjects
              Expect.isEmpty findings (sprintf "The layer rules for the log are broken:\n%s" (String.concat "\n" findings))
              let names = sourceProjects |> List.map (fun file -> Path.GetFileNameWithoutExtension file |> Option.ofObj |> Option.defaultValue "")
              Expect.contains names logProject "The interface's project was not found, so the check read the wrong files."
              Expect.contains names "Obrys.Store.Sqlite" "The SQLite project was not found, so the check read the wrong files."
              let sqlite = sourceProjects |> List.find (fun file -> Path.GetFileNameWithoutExtension file = "Obrys.Store.Sqlite")
              Expect.equal (packagesOf sqlite) [ dataNamespaces.Head + ".Sqlite" ] "The SQLite project references its driver and no other package."

          testCase "no source file outside a database project and its tests names a database driver's namespace"
          <| fun () ->
              let findings = sourceFilesOutsideTheDatabaseProjectsThatNameADriver sourceFiles
              Expect.isEmpty findings (sprintf "A source file outside the database projects names a driver:\n%s" (String.concat "\n" findings))
              Expect.isTrue (sourceFiles |> List.exists mayNameDriver) "No file of a database project was found, so the check exempted nothing it should."
              let schema = Path.Combine(root, "src", "Obrys.Store.Sqlite", "SqliteLog.fs")
              Expect.isTrue (File.ReadAllText(schema).Contains(dataNamespaces.Head, StringComparison.Ordinal)) "The SQLite project's own module does not name its driver, so the needle is wrong."

          testCase "the interface's lock file resolves FSharp.Core alone, and the SQLite project's resolves no package of the engine"
          <| fun () ->
              let lockedIn (project: string) =
                  use document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "src", project, "packages.lock.json")))
                  [ for package in document.RootElement.GetProperty("dependencies").GetProperty("net10.0").EnumerateObject() -> package.Name ]

              Expect.equal (lockedIn logProject) [ "FSharp.Core" ] "The interface resolves a package beyond FSharp.Core."

              Expect.isEmpty
                  (lockedIn "Obrys.Store.Sqlite" |> List.filter (fun id -> id.StartsWith(libraryPrefix, StringComparison.OrdinalIgnoreCase) || id.StartsWith("obrys.store", StringComparison.OrdinalIgnoreCase) && id <> "obrys.store.log"))
                  "The SQLite project sees the engine or the store." ]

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

          testCase "Obrys.Eligibility references no project, and of the source projects only Obrys.Store and Obrys.Application reference it"
          <| fun () ->
              let findings = eligibilityLayerFindings projectFiles
              Expect.isEmpty findings (sprintf "The layer rule for Obrys.Eligibility is broken:\n%s" (String.concat "\n" findings))
              let store = projectFiles |> List.find (fun file -> Path.GetFileNameWithoutExtension file = "Obrys.Store")
              Expect.contains (projectsOf store) "Obrys.Eligibility" "The store does not reference Obrys.Eligibility, so the check read the wrong files."

          testCase "Obrys.Store references dotNetRdf.Core and no other dotNetRdf package, and the check reads the files it should"
          <| fun () ->
              let store = projectFiles |> List.find (fun file -> Path.GetFileNameWithoutExtension file = "Obrys.Store")
              Expect.equal (packagesOf store |> List.filter (fun id -> id.StartsWith(libraryPrefix, StringComparison.OrdinalIgnoreCase))) [ "dotNetRdf.Core" ] "The store must reference dotNetRdf.Core and no other package of the library (OB-KDR-006, decision 3)."
              Expect.isGreaterThan projectFiles.Length 8 "Too few project files were found for the check to mean anything."
              Expect.isTrue (sourceFiles |> List.exists isInStore) "No source file of the store was found, so the check read nothing it should exempt."
              Expect.isTrue (File.ReadAllText(Path.Combine(root, "src", "Obrys.Store", "SparqlEngine.fs")).Contains(libraryNamespace, StringComparison.Ordinal)) "The store's own engine module does not name the library, so the needle is wrong." ]
