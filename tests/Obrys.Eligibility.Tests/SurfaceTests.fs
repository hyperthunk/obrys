// SPDX-License-Identifier: MPL-2.0
/// The project depends on nothing but FSharp.Core (OB-KDR-002, addendum of 2026-12-05), its public surface is the one entry of OB-KDR-007 decision 4, and the function a page calls is the function an evaluation calls (decision 5).
module Obrys.Eligibility.Tests.SurfaceTests

open System
open System.IO
open System.Reflection
open System.Text.Json
open System.Xml.Linq
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Eligibility
open Obrys.Eligibility.Tests.Model
open Obrys.Eligibility.Tests.Generators

/// The repository root, found by walking up from the test output to the folder holding global.json.
let private root: string =
    let rec up (directory: DirectoryInfo | null) =
        match directory with
        | null -> failwith "The repository root was not found above the test output."
        | found when File.Exists(Path.Combine(found.FullName, "global.json")) -> found.FullName
        | found -> up found.Parent

    up (DirectoryInfo AppContext.BaseDirectory)

let private projectFile = Path.Combine(root, "src", "Obrys.Eligibility", "Obrys.Eligibility.fsproj")
let private lockFile = Path.Combine(root, "src", "Obrys.Eligibility", "packages.lock.json")

let private elements (name: string) : string list =
    XDocument.Load(projectFile).Descendants()
    |> Seq.filter (fun element -> element.Name.LocalName = name)
    |> Seq.map (fun element ->
        match element.Attribute(XName.Get "Include") with
        | null -> "(no Include)"
        | attribute -> attribute.Value)
    |> List.ofSeq

/// The packages the project's lock file resolves, direct and transitive.
let private locked () : string list =
    use document = JsonDocument.Parse(File.ReadAllText lockFile)

    [ for framework in document.RootElement.GetProperty("dependencies").EnumerateObject() do
          for package in framework.Value.EnumerateObject() -> package.Name ]

let private assembly: Assembly = typeof<Decision>.Assembly

/// An assembly of the platform, which every project references.
let private isPlatform (name: string) : bool =
    name = "netstandard" || name = "mscorlib" || name = "System" || name.StartsWith("System.", StringComparison.Ordinal)

let private mentionsDecision (t: Type) : bool =
    t = typeof<Decision> || (t.IsGenericType && t.GetGenericArguments() |> Array.contains typeof<Decision>)

[<Tests>]
let tests =
    testList
        "The surface of Obrys.Eligibility"
        [ testCase "the project file references no package and no project"
          <| fun () ->
              Expect.isEmpty (elements "PackageReference") "Obrys.Eligibility references a package."
              Expect.isEmpty (elements "ProjectReference") "Obrys.Eligibility references a project."
              Expect.isNonEmpty (elements "Compile") "The project file was read and holds no source file, so the check read the wrong file."

          testCase "the lock file resolves FSharp.Core alone"
          <| fun () -> Expect.equal (locked ()) [ "FSharp.Core" ] "The project resolves a package other than FSharp.Core."

          testCase "the assembly references FSharp.Core and the platform alone"
          <| fun () ->
              let referenced = assembly.GetReferencedAssemblies() |> Array.choose (fun name -> Option.ofObj name.Name) |> List.ofArray
              let others = referenced |> List.filter (fun name -> name <> "FSharp.Core" && not (isPlatform name))
              Expect.isEmpty others (sprintf "Obrys.Eligibility references %A." others)
              Expect.contains referenced "FSharp.Core" "The check read no reference to FSharp.Core, so it read nothing."

          testCase "the public types are the decision, its terms, the reader, the plan, its warnings and the one entry"
          <| fun () ->
              let names = assembly.GetExportedTypes() |> Array.filter (fun t -> not t.IsNested) |> Array.map (fun t -> t.Name) |> Array.sort |> List.ofArray
              Expect.equal names [ "Decision"; "Evaluation"; "Fact"; "IGraphReader"; "Plan"; "Reason"; "Refusal"; "ResolutionContext"; "Term"; "Warning" ] "The public surface changed."

          testCase "the entry's public functions are plan, decide, evaluate and warnings"
          <| fun () ->
              let entry = assembly.GetExportedTypes() |> Array.find (fun t -> t.Name = "Evaluation")
              let functions = entry.GetMethods(BindingFlags.Public ||| BindingFlags.Static ||| BindingFlags.DeclaredOnly) |> Array.map (fun m -> m.Name) |> Array.sort |> List.ofArray
              Expect.equal functions [ "decide"; "evaluate"; "plan"; "warnings" ] "The entry's surface changed."

          testCase "a plan shows nothing of how it decides"
          <| fun () ->
              let plan = typeof<Plan>
              let shown = plan.GetProperties(BindingFlags.Public ||| BindingFlags.Instance) |> Array.map (fun p -> p.Name)
              Expect.isEmpty shown "A plan has a public property."
              Expect.isEmpty (plan.GetFields(BindingFlags.Public ||| BindingFlags.Instance)) "A plan has a public field."

          testCase "the only public functions that give a decision are the entry's decide and evaluate"
          <| fun () ->
              let giving =
                  assembly.GetExportedTypes()
                  |> Array.filter (fun t -> not (typeof<Decision>.IsAssignableFrom t))
                  |> Array.collect (fun t ->
                      t.GetMethods(BindingFlags.Public ||| BindingFlags.Static ||| BindingFlags.Instance ||| BindingFlags.DeclaredOnly)
                      |> Array.filter (fun m -> mentionsDecision m.ReturnType)
                      |> Array.map (fun m -> t.Name + "." + m.Name))
                  |> Array.sort
                  |> List.ofArray

              Expect.equal giving [ "Evaluation.decide"; "Evaluation.evaluate" ] "Another public function gives a decision."

          testTiers "evaluate gives what plan then decide give, for the case's candidates and its first questions alone" caseArb (fun case ->
              let graph = reader (graphOf case)
              let resolution = contextOf case

              questions case
              |> List.truncate 8
              |> List.forall (fun values ->
                  let offered = candidateFacts values
                  Evaluation.evaluate graph resolution condition offered = (Evaluation.plan graph resolution condition |> Result.map (fun plan -> Evaluation.decide plan offered)))
              |> classified case) ]
