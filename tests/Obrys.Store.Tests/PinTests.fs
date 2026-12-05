// SPDX-License-Identifier: MPL-2.0
/// Says when the central pin of AngleSharp can go (technical debt TD-03, OB-KDR-006, decision 4).
module Obrys.Store.Tests.PinTests

open System
open System.IO
open System.Text.Json
open Expecto
open Obrys.Store.Tests.Repository

/// The release of AngleSharp that fixes GHSA-pgww-w46g-26qg, which the audit reports against 1.4.0.
let private fixedIn = System.Version(1, 5, 0)

/// The minimum release of AngleSharp that dotNetRdf.Core asks for, as the store's lock file records it.
let private requestedMinimum () : System.Version =
    use document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "src", "Obrys.Store", "packages.lock.json")))

    let asked = document.RootElement.GetProperty("dependencies").GetProperty("net10.0").GetProperty("dotNetRdf.Core").GetProperty("dependencies").GetProperty("AngleSharp").GetString()

    let parsed =
        match asked with
        | null -> None
        | text ->
            match System.Version.TryParse text with
            | true, version -> Option.ofObj version
            | _ -> None

    match parsed with
    | Some version -> version
    | None -> failtest "The store's lock file does not say which AngleSharp dotNetRdf.Core asks for."

[<Tests>]
let tests =
    testList
        "The AngleSharp pin"
        [ // The test fails the day a dotNetRDF release raises its own minimum to a release that clears the advisory. The pin and CentralPackageTransitivePinningEnabled can then go, and so can the technical debt row TD-03.
          testCase "dotNetRdf.Core still asks for an AngleSharp older than the release that fixes the advisory, so the pin is still needed"
          <| fun () ->
              let asked = requestedMinimum ()

              Expect.isLessThan asked fixedIn (sprintf "dotNetRdf.Core now asks for AngleSharp %O, which is past the advisory. Remove the pin from Directory.Packages.props and TD-03 from the technical debt register." asked)

          testCase "the pin is in place and clears the advisory"
          <| fun () ->
              let props = File.ReadAllText(Path.Combine(root, "Directory.Packages.props"))
              Expect.stringContains props "<PackageVersion Include=\"AngleSharp\" Version=\"1.11.0\" />" "AngleSharp is not pinned to 1.11.0."
              Expect.stringContains props "<CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>" "Transitive pinning is not on, so the pin would not reach the transitive package." ]
