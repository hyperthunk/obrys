// SPDX-License-Identifier: MPL-2.0
/// The safeguards of OB-KDR-008, answer 29, that the package's own project can show. The native SQLite library's version is pinned and asserted, its packages are pinned centrally, the audit fails a restore on any advisory, and the package brings no engine with it.
module Obrys.Store.Sqlite.Tests.PinTests

open System
open System.IO
open System.Text.Json
open System.Xml.Linq
open Expecto
open Obrys.Store.Sqlite
open Obrys.Store.Sqlite.Tests.Support

/// The version of SQLite that SQLitePCLRaw.lib.e_sqlite3 2.1.13 carries for Linux and Windows, as SQLite reports it. A change of the pin, or a native library loaded from elsewhere, fails the test, and the settings' tests are then read again against the new version (the OB-3c sketch's section 7).
let private pinnedNativeVersion = "3.53.3"

/// The version the bindings are pinned at, centrally, in Directory.Packages.props.
let private pinnedBindings = "2.1.13"

let private root: string =
    let rec up (directory: DirectoryInfo | null) =
        match directory with
        | null -> failwith "The repository root was not found above the test output."
        | found when File.Exists(Path.Combine(found.FullName, "global.json")) -> found.FullName
        | found -> up found.Parent

    up (DirectoryInfo AppContext.BaseDirectory)

/// Each package of a project's lock file, with how it entered and the version resolved.
let private locked (project: string) : Map<string, string * string> =
    use document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "src", project, "packages.lock.json")))

    [ for package in document.RootElement.GetProperty("dependencies").GetProperty("net10.0").EnumerateObject() ->
          let kind = package.Value.GetProperty("type").GetString() |> Option.ofObj |> Option.defaultValue ""

          let resolved =
              match package.Value.TryGetProperty "resolved" with
              | true, value -> value.GetString() |> Option.ofObj |> Option.defaultValue ""
              | _ -> ""

          package.Name, (kind, resolved) ]
    |> Map.ofList

let private property (name: string) : string option =
    XDocument.Load(Path.Combine(root, "Directory.Build.props")).Descendants()
    |> Seq.tryFind (fun element -> element.Name.LocalName = name)
    |> Option.map (fun element -> element.Value)

[<Tests>]
let tests =
    testList
        "The package's safeguards"
        [ testCase "the native SQLite library the driver loads is the pinned version"
          <| fun () ->
              use folder = new TempFolder()
              let log, _ = createAndOpen folder "version.db" smallCaps
              use log = log
              Expect.equal (SqliteLog.nativeVersion log) (Ok pinnedNativeVersion) "The native SQLite library is not the version pinned. Read the settings' tests and SQLite's release notes before moving the pin."

          testCase "the native library and its bindings are pinned centrally, and resolve at the pin"
          <| fun () ->
              let packages = locked "Obrys.Store.Sqlite"

              for id in [ "SQLitePCLRaw.bundle_e_sqlite3"; "SQLitePCLRaw.core"; "SQLitePCLRaw.lib.e_sqlite3"; "SQLitePCLRaw.provider.e_sqlite3" ] do
                  Expect.equal (Map.tryFind id packages) (Some("CentralTransitive", pinnedBindings)) (sprintf "%s is not pinned centrally at %s." id pinnedBindings)

              Expect.equal (Map.tryFind "Microsoft.Data.Sqlite" packages) (Some("Direct", "10.0.15")) "The driver is not the version accepted."

          testCase "the database project's packages bring no engine and no other database"
          <| fun () ->
              let packages = locked "Obrys.Store.Sqlite" |> Map.keys |> List.ofSeq

              let unexpected =
                  packages
                  |> List.filter (fun id ->
                      not (id = "FSharp.Core" || id = "obrys.store.log" || id.StartsWith("Microsoft.Data.Sqlite", StringComparison.Ordinal) || id.StartsWith("SQLitePCLRaw.", StringComparison.Ordinal)))

              Expect.isEmpty unexpected "The database project resolves a package beyond the driver, its bindings and the log's interface."

          testCase "the build audits every package, direct and transitive, at every severity, and a finding fails it"
          <| fun () ->
              Expect.equal (property "NuGetAudit") (Some "true") "The audit is on."
              Expect.equal (property "NuGetAuditMode") (Some "all") "The audit reads transitive packages."
              Expect.equal (property "NuGetAuditLevel") (Some "low") "The audit reports every severity."
              Expect.equal (property "TreatWarningsAsErrors") (Some "true") "A finding fails the build."
              Expect.equal (property "RestorePackagesWithLockFile") (Some "true") "Restores are locked." ]
