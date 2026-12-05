// SPDX-License-Identifier: MPL-2.0
/// The base of Obrys's IRIs is stated once, in Directory.Build.props, and read from a generated module (OB-KDR-002, addendum of 2026-12-05).
module Obrys.Store.Tests.NamespaceTests

open System
open System.IO
open Expecto
open Obrys.Store.Tests.Repository

/// The host of the base, and so of every IRI Obrys coins. It is built from two parts so that this file does not hold it as one literal.
let private host = "www.nebularis" + ".org"

/// The prefix of LATTICE's own namespaces, which are LATTICE's names and not ours.
let private latticePrefix = "https://" + host + "/neuro-semantic/lattice/"

/// The lines of a text that name the host outside LATTICE's prefix, as line numbers and the line.
let hardCodedBaseLines (text: string) : (int * string) list =
    text.Split('\n')
    |> Array.mapi (fun index line -> index + 1, line)
    |> Array.filter (fun (_, line) -> line.Replace(latticePrefix, "").Contains(host, StringComparison.OrdinalIgnoreCase))
    |> List.ofArray

/// Each place in the source files that writes the host outside LATTICE's prefix, as file and line.
let hardCodedBaseFindings (files: string list) : string list =
    files
    |> List.collect (fun file ->
        hardCodedBaseLines (File.ReadAllText file)
        |> List.map (fun (line, _) -> sprintf "%s:%d" (Path.GetRelativePath(root, file)) line))

let private sourceFiles: string list = filesUnder (Path.Combine(root, "src")) [ ".fs"; ".fsi"; ".fsx"; ".cs"; ".cshtml"; ".razor" ]

[<Tests>]
let tests =
    testList
        "Obrys's namespaces"
        [ testCase "the function's IRI is the one the maintainer decided, so a change of base is seen"
          <| fun () ->
              // Pinned on purpose. It fails when ObrysBaseIri or the function's path changes, and the change is then a decision.
              Expect.equal Obrys.Domain.Namespaces.EncodeForUri "https://www.nebularis.org/obrys/fn#encode-for-uri" "The function's IRI is not the pinned one."
              Expect.equal Obrys.Store.EncodeForUri.FunctionIri Obrys.Domain.Namespaces.EncodeForUri "The store does not use the generated constant."

          testCase "the module namespaces and prefixes are built on the base"
          <| fun () ->
              Expect.equal Obrys.Domain.Namespaces.Governance (Obrys.Domain.Namespaces.Base + "governance#") "governance"
              Expect.equal Obrys.Domain.Namespaces.Estate (Obrys.Domain.Namespaces.Base + "it-asset-management#") "estate"
              Expect.equal (Obrys.Domain.Namespaces.GovernancePrefix, Obrys.Domain.Namespaces.EstatePrefix) ("govn", "itam") "prefixes"
              Expect.isTrue (Obrys.Domain.Namespaces.Base.EndsWith "/") "The base does not end in a slash."

          testCase "no source file writes the host of the base, outside LATTICE's namespaces"
          <| fun () ->
              Expect.isGreaterThan sourceFiles.Length 10 "Too few source files were found for the check to mean anything."
              let findings = hardCodedBaseFindings sourceFiles
              Expect.isEmpty findings (sprintf "An IRI of ours is written in code. State it in ObrysBaseIri and read it from Obrys.Domain.Namespaces:\n%s" (String.concat "\n" findings))

          testCase "the check sees a hard-coded base, and passes LATTICE's namespaces"
          <| fun () ->
              let ours = "let x = \"https://" + host + "/obrys/fn#f\""
              let lattice = "let y = \"" + latticePrefix + "eligibility#\""
              Expect.equal (hardCodedBaseLines (String.concat "\n" [ lattice; ours; lattice ]) |> List.map fst) [ 2 ] "Only the line that writes our base should be found."

          testCase "the check reads LATTICE's namespaces where they are written, so the exemption is exercised"
          <| fun () ->
              let terms = File.ReadAllText(Path.Combine(root, "src", "Obrys.Eligibility", "Terms.fs"))
              Expect.stringContains terms latticePrefix "Terms.fs no longer writes LATTICE's prefix, so the exemption is unused." ]
