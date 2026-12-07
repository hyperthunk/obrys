// SPDX-License-Identifier: MPL-2.0
/// OB-KDR-005, decision 6: a test package is referenced by test projects alone.
module Obrys.Application.Tests.PackageTests

open System
open System.IO
open System.Xml.Linq
open Expecto
open Obrys.Application.Tests.Repository

/// A package is a test package when its id is one of these, or starts with one of these prefixes.
let private testPackageIds = [ "Microsoft.NET.Test.Sdk"; "YoloDev.Expecto.TestSdk"; "NSubstitute"; "FsCheck"; "Expecto"; "MSTest"; "xunit"; "NUnit"; "coverlet" ]

let private isTestPackage (id: string) : bool =
    testPackageIds
    |> List.exists (fun prefix -> id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
    || id.StartsWith("Microsoft.Testing.", StringComparison.OrdinalIgnoreCase)
    || id.StartsWith("Microsoft.VisualStudio.TestPlatform", StringComparison.OrdinalIgnoreCase)

let private referencedPackages (projectFile: string) : string list =
    XDocument.Load(projectFile).Descendants()
    |> Seq.filter (fun e -> e.Name.LocalName = "PackageReference")
    |> Seq.choose (fun e ->
        match e.Attribute(XName.Get "Include") with
        | null -> None
        | attribute -> Some attribute.Value)
    |> List.ofSeq

/// The packages a project's lock file resolves, direct and transitive.
let private lockedPackages (projectFile: string) : string list =
    let lockFile = Path.Combine(Path.GetDirectoryName projectFile |> Option.ofObj |> Option.defaultValue "", "packages.lock.json")

    if File.Exists lockFile then
        use document = System.Text.Json.JsonDocument.Parse(File.ReadAllText lockFile)

        [ for framework in document.RootElement.GetProperty("dependencies").EnumerateObject() do
              for package in framework.Value.EnumerateObject() -> package.Name ]
    else
        []

/// Each finding is a source project and a test package it references or resolves.
let sourceProjectsReferencingTestPackages (projectFiles: string list) : string list =
    projectFiles
    |> List.collect (fun file ->
        let name = Path.GetFileName file

        [ for id in referencedPackages file do
              if isTestPackage id then
                  yield sprintf "%s references %s" name id
          for id in lockedPackages file |> List.distinct do
              if isTestPackage id then
                  yield sprintf "%s resolves %s" name id ])

[<Tests>]
let tests =
    testList
        "Packages"
        [ testCase "no source project references or resolves a test package"
          <| fun () ->
              let findings = sourceProjectsReferencingTestPackages sourceProjectFiles
              Expect.isEmpty findings (sprintf "A source project holds a test package:\n%s" (String.concat "\n" findings))

          testCase "the check finds the eight source projects"
          <| fun () ->
              let names = sourceProjectFiles |> List.map (fun file -> Path.GetFileNameWithoutExtension file)

              Expect.equal
                  names
                  [ "Obrys.Application"; "Obrys.Domain"; "Obrys.Eligibility"; "Obrys.Publication"; "Obrys.Store"; "Obrys.Store.Log"; "Obrys.Store.Sqlite"; "Obrys.Web" ]
                  "The source projects were not the eight expected." ]
