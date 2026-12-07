// SPDX-License-Identifier: MPL-2.0
/// OB-KDR-003, addendum, decision 4: no public signature of Obrys.Domain, Obrys.Eligibility, Obrys.Store or Obrys.Application admits null, nor of the log's projects, Obrys.Store.Log and Obrys.Store.Sqlite, which are the store's.
///
/// What the check sees. F# with nullness checking on writes the same nullable metadata as C#, so NullabilityInfoContext reads a parameter, a return value, a property, a field or an event type that is annotated nullable, at any depth of generic arguments and array elements. It also sees a Nullable<T> value type and a type declared with AllowNullLiteral.
///
/// What it exempts. An F# option itself, since None is null at run time and F# marks the option nullable, while its payload is read as any other type. A parameter of type object on Equals and CompareTo, which the base class library fixes.
///
/// What it cannot see. A value that is null at run time through Unchecked.defaultof, a cast or an unannotated C# library is invisible. A type from another assembly is read only as a signature type, so its own members are not checked. Members that are not public or protected are not read.
module Obrys.Application.Tests.NullabilityTests

open System
open System.Reflection
open Expecto
open Obrys.Application
open Obrys.Domain
open Obrys.Eligibility
open Obrys.Store
open Obrys.Store.Log
open Obrys.Store.Sqlite

let private assemblies: Assembly list =
    [ typeof<Asset>.Assembly; typeof<Decision>.Assembly; typeof<InMemoryAssetStore>.Assembly; typeof<AssetCatalogue>.Assembly; typeof<ILog>.Assembly; typeof<SqliteLog.Options>.Assembly ]

let private context = NullabilityInfoContext()

let private isFSharpOption (t: Type) : bool =
    t.IsGenericType && t.GetGenericTypeDefinition() = typedefof<option<_>>

/// Equals(obj) and CompareTo(obj) are fixed by the base class library, so F# generates them with a nullable parameter for every record and union. They are exempt, and only for a parameter of type object.
let private isFixedByTheBaseClassLibrary (m: MethodBase) (p: ParameterInfo) : bool =
    p.ParameterType = typeof<obj> && (m.Name = "Equals" || m.Name = "CompareTo")

let rec private admitsNull (info: NullabilityInfo) : bool =
    let inner =
        (match info.ElementType with
         | null -> false
         | element -> admitsNull element)
        || (info.GenericTypeArguments |> Array.exists admitsNull)

    // An option is how an absent value crosses (OB-KDR-003, addendum), and F# marks the option itself nullable because None is null at run time. Its payload is read as any other type.
    if isFSharpOption info.Type then
        inner
    else
        info.ReadState = NullabilityState.Nullable
        || info.WriteState = NullabilityState.Nullable
        || not (isNull (Nullable.GetUnderlyingType info.Type))
        || inner

let private bindings =
    BindingFlags.Public
    ||| BindingFlags.NonPublic
    ||| BindingFlags.Instance
    ||| BindingFlags.Static
    ||| BindingFlags.DeclaredOnly

let private isVisible (m: MethodBase | null) : bool =
    match m with
    | null -> false
    | found -> found.IsPublic || found.IsFamily || found.IsFamilyOrAssembly

let private describe (t: Type) (member': string) (what: string) : string =
    sprintf "%s.%s (%s)" t.FullName member' what

/// Every place a public or protected member of a type states a type, with the finding when it admits null.
let private findingsFor (t: Type) : string list =
    let methods =
        t.GetMembers bindings
        |> Array.choose (function
            | :? MethodBase as m when isVisible m -> Some m
            | _ -> None)
        |> Array.collect (fun m ->
            let parameters =
                m.GetParameters()
                |> Array.filter (fun p -> not (isFixedByTheBaseClassLibrary m p) && admitsNull (context.Create p))
                |> Array.map (fun p -> describe t m.Name (sprintf "parameter %s" p.Name))

            let result =
                match m with
                | :? MethodInfo as info when admitsNull (context.Create info.ReturnParameter) -> [| describe t m.Name "return value" |]
                | _ -> [||]

            Array.append parameters result)

    let properties =
        t.GetProperties bindings
        |> Array.filter (fun p -> isVisible p.GetMethod || isVisible p.SetMethod)
        |> Array.filter (fun p -> admitsNull (context.Create p))
        |> Array.map (fun p -> describe t p.Name "property")

    let fields =
        t.GetFields bindings
        |> Array.filter (fun f -> f.IsPublic || f.IsFamily)
        |> Array.filter (fun f -> admitsNull (context.Create f))
        |> Array.map (fun f -> describe t f.Name "field")

    let events =
        t.GetEvents bindings
        |> Array.filter (fun e -> admitsNull (context.Create e))
        |> Array.map (fun e -> describe t e.Name "event")

    let literal =
        if t.IsDefined(typeof<AllowNullLiteralAttribute>, false) then
            [| describe t "" "the type allows the null literal" |]
        else
            [||]

    Array.concat [ methods; properties; fields; events; literal ] |> List.ofArray

/// Every finding in the assemblies.
let publicSignaturesThatAdmitNull (candidates: Assembly list) : string list =
    candidates
    |> List.collect (fun assembly -> assembly.GetExportedTypes() |> List.ofArray)
    |> List.collect findingsFor

[<Tests>]
let tests =
    testList
        "Public signatures"
        [ testCase "none of Obrys.Domain, Obrys.Eligibility, Obrys.Store, Obrys.Store.Log, Obrys.Store.Sqlite or Obrys.Application admits null"
          <| fun () ->
              let findings = publicSignaturesThatAdmitNull assemblies

              Expect.isEmpty findings (sprintf "These public signatures admit null:\n%s" (String.concat "\n" findings))

          testCase "the check reads the six assemblies and finds members to read"
          <| fun () ->
              // Guards the check against silently reading nothing.
              let types = assemblies |> List.collect (fun a -> List.ofArray (a.GetExportedTypes()))
              Expect.isGreaterThan types.Length 5 "Too few public types were found for the check to mean anything."
              Expect.containsAll (types |> List.map (fun t -> t.Name)) [ "Asset"; "Decision"; "Evaluation"; "InMemoryAssetStore"; "AssetCatalogue"; "RegisterResult"; "OptionExtensions"; "ILog"; "Caps"; "Options" ] "A known public type was not found." ]
