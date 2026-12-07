// SPDX-License-Identifier: MPL-2.0
/// The store's surface is named operations, and nothing it protects escapes (OB-KDR-006, addendum of 2026-12-06). The test reads the compiled `Obrys.Store` assembly by reflection. F# compiles a private member to an internal one, so the rule is held by where a member is declared and by the names pinned here, and never by its accessibility alone.
module Obrys.Store.Tests.SurfaceTests

open System
open System.Reflection
open Expecto
open Obrys.Store

let private assembly: Assembly = typeof<SparqlEngine.Dataset>.Assembly

/// The module that owns the engine's objects and the lock.
let private owner: Type = typeof<SparqlEngine.Dataset>.DeclaringType |> nonNull

/// The modules that parse and check text with the engine's parser, before any dataset is involved. They name the parser's types and never a store, a graph, a dataset or the lock.
let private parseLevel: string list = [ "Obrys.Store.EncodeForUri"; "Obrys.Store.Replacement"; "Obrys.Store.Check" ]

let rec private within (outer: Type) (found: Type) : bool =
    found = outer
    || (match Option.ofObj found.DeclaringType with
        | Some declaring -> within outer declaring
        | None -> false)

let private inParseLevel (found: Type) : bool =
    parseLevel |> List.exists (fun name -> assembly.GetType name |> Option.ofObj |> Option.exists (fun outer -> within outer found))

/// Every type a type is made of, itself, its element type and its generic arguments.
let rec private parts (found: Type) : Type list =
    let element = if found.HasElementType then found.GetElementType() |> Option.ofObj |> Option.toList else []
    let arguments = if found.IsGenericType then found.GetGenericArguments() |> List.ofArray else []
    found :: (element @ arguments |> List.collect parts)

/// The types a member's signature names, its result and each parameter.
let private signature (member': MemberInfo) : Type list =
    let parameters (method: MethodBase) = method.GetParameters() |> Array.map (fun parameter -> parameter.ParameterType) |> List.ofArray

    match member' with
    | :? MethodInfo as method -> method.ReturnType :: parameters method
    | :? ConstructorInfo as constructor -> parameters constructor
    | :? PropertyInfo as property -> [ property.PropertyType ]
    | :? FieldInfo as field -> [ field.FieldType ]
    | _ -> []
    |> List.collect parts

let private isEngine (found: Type) : bool =
    (Option.ofObj found.Namespace |> Option.defaultValue "").StartsWith "VDS."

let private isFunction (found: Type) : bool =
    found.IsGenericType && found.GetGenericTypeDefinition() = typedefof<FSharpFunc<int, int>>

/// What a caller must never be handed: an object of the engine, the lock, a reader, or a function to run under the lock.
let private protectedName (found: Type) : bool =
    isEngine found || found = typeof<System.Threading.ReaderWriterLockSlim> || found = typeof<Obrys.Eligibility.IGraphReader>

/// The engine's objects that hold data, which no parse-level module may name. A node may be named, since it holds no data and has no callable API on a graph.
let private storeKinds: string list = [ "IGraph"; "Graph"; "ITripleStore"; "TripleStore"; "ISparqlDataset"; "InMemoryDataset" ]

/// Every member a type declares that another type of the assembly or a test could reach, which F#'s private, internal and public all compile to.
let private reachable (found: Type) : MemberInfo list =
    found.GetMembers(BindingFlags.Public ||| BindingFlags.NonPublic ||| BindingFlags.Instance ||| BindingFlags.Static ||| BindingFlags.DeclaredOnly)
    |> Array.filter (fun member' ->
        match member' with
        | :? MethodBase as method -> not method.IsPrivate
        | :? FieldInfo as field -> not field.IsPrivate
        | _ -> true)
    |> List.ofArray

let private typeName (found: Type) : string = found.FullName |> Option.ofObj |> Option.defaultValue found.Name

let private describe (member': MemberInfo) : string =
    sprintf "%s.%s" (Option.ofObj member'.DeclaringType |> Option.map typeName |> Option.defaultValue "?") member'.Name

let private allTypes: Type list = assembly.GetTypes() |> List.ofArray

/// The members the owner declares itself, outside its compiler closures, that name a protected type or take a function. Each is private in F#, and each is listed here so a new one is seen and judged.
let private ownerAllowed: Set<string> =
    set
        [
        "Obrys.Store.SparqlEngine+Dataset..ctor"
        "Obrys.Store.SparqlEngine+Dataset.Engine"
        "Obrys.Store.SparqlEngine+Dataset.Engine@"
        "Obrys.Store.SparqlEngine+Dataset.Gate"
        "Obrys.Store.SparqlEngine+Dataset.Gate@"
        "Obrys.Store.SparqlEngine+Dataset.Over"
        "Obrys.Store.SparqlEngine+Dataset.Store"
        "Obrys.Store.SparqlEngine+Dataset.Store@"
        "Obrys.Store.SparqlEngine+Dataset.WithLog"
        "Obrys.Store.SparqlEngine+Dataset.get_Engine"
        "Obrys.Store.SparqlEngine+Dataset.get_Gate"
        "Obrys.Store.SparqlEngine+Dataset.get_Store"
        "Obrys.Store.SparqlEngine+IndexReader..ctor"
        "Obrys.Store.SparqlEngine+IndexReader.convert"
        "Obrys.Store.SparqlEngine+IndexReader.find"
        "Obrys.Store.SparqlEngine+IndexReader.graphs"
        "Obrys.Store.SparqlEngine+Rebuilt..ctor"
        "Obrys.Store.SparqlEngine+Rebuilt.RebuiltEngine"
        "Obrys.Store.SparqlEngine+Rebuilt.RebuiltEngine@"
        "Obrys.Store.SparqlEngine+Rebuilt.RebuiltStore"
        "Obrys.Store.SparqlEngine+Rebuilt.RebuiltStore@"
        "Obrys.Store.SparqlEngine+Rebuilt.get_RebuiltEngine"
        "Obrys.Store.SparqlEngine+Rebuilt.get_RebuiltStore"
        "Obrys.Store.SparqlEngine.applyTo"
        "Obrys.Store.SparqlEngine.emptyGraph"
        "Obrys.Store.SparqlEngine.engineTriple"
        "Obrys.Store.SparqlEngine.enter"
        "Obrys.Store.SparqlEngine.get_syntax"
        "Obrys.Store.SparqlEngine.graphNode"
        "Obrys.Store.SparqlEngine.graphs"
        "Obrys.Store.SparqlEngine.holdingWriter"
        "Obrys.Store.SparqlEngine.holds"
        "Obrys.Store.SparqlEngine.logNode"
        "Obrys.Store.SparqlEngine.merge"
        "Obrys.Store.SparqlEngine.parseQuery"
        "Obrys.Store.SparqlEngine.parseUpdate"
        "Obrys.Store.SparqlEngine.parsing"
        "Obrys.Store.SparqlEngine.quadsOf"
        "Obrys.Store.SparqlEngine.read"
        "Obrys.Store.SparqlEngine.replaced"
        "Obrys.Store.SparqlEngine.syntax"
        "Obrys.Store.SparqlEngine.toNode"
        "Obrys.Store.SparqlEngine.toRow"
        "Obrys.Store.SparqlEngine.toTerm"
        "Obrys.Store.SparqlEngine.toTriple"
        "Obrys.Store.SparqlEngine.write" ]

/// The assembly's surface in IL, every public type and every public member of each, as the compiler gives it.
let private publicSurface: Set<string> =
    set
        [
        "Obrys.Store.Commit"
        "Obrys.Store.Commit+CommitMetadata"
        "Obrys.Store.Commit+CommitMetadata.ToString"
        "Obrys.Store.Commit+CommitMetadataModule"
        "Obrys.Store.Commit+CommitMetadataModule.create"
        "Obrys.Store.Commit+HostEnvironment"
        "Obrys.Store.Commit+HostEnvironment+Tags"
        "Obrys.Store.Commit+HostEnvironment+Tags.Development"
        "Obrys.Store.Commit+HostEnvironment+Tags.OutsideDevelopment"
        "Obrys.Store.Commit+HostEnvironment.CompareTo"
        "Obrys.Store.Commit+HostEnvironment.Development"
        "Obrys.Store.Commit+HostEnvironment.Equals"
        "Obrys.Store.Commit+HostEnvironment.GetHashCode"
        "Obrys.Store.Commit+HostEnvironment.IsDevelopment"
        "Obrys.Store.Commit+HostEnvironment.IsOutsideDevelopment"
        "Obrys.Store.Commit+HostEnvironment.OutsideDevelopment"
        "Obrys.Store.Commit+HostEnvironment.Tag"
        "Obrys.Store.Commit+HostEnvironment.Tags"
        "Obrys.Store.Commit+HostEnvironment.ToString"
        "Obrys.Store.Commit+HostEnvironment.get_Development"
        "Obrys.Store.Commit+HostEnvironment.get_IsDevelopment"
        "Obrys.Store.Commit+HostEnvironment.get_IsOutsideDevelopment"
        "Obrys.Store.Commit+HostEnvironment.get_OutsideDevelopment"
        "Obrys.Store.Commit+HostEnvironment.get_Tag"
        "Obrys.Store.Commit.CommitMetadata"
        "Obrys.Store.Commit.CommitMetadataModule"
        "Obrys.Store.Commit.HostEnvironment"
        "Obrys.Store.InMemoryAssetStore"
        "Obrys.Store.InMemoryAssetStore..ctor"
        "Obrys.Store.InMemoryAssetStore.Add"
        "Obrys.Store.InMemoryAssetStore.All"
        "Obrys.Store.Initialise"
        "Obrys.Store.Initialise+InitialiseFailure"
        "Obrys.Store.Initialise+InitialiseFailure+InputRefused"
        "Obrys.Store.Initialise+InitialiseFailure+InputRefused.get_reason"
        "Obrys.Store.Initialise+InitialiseFailure+InputRefused.reason"
        "Obrys.Store.Initialise+InitialiseFailure+LogNotEmpty"
        "Obrys.Store.Initialise+InitialiseFailure+LogNotEmpty.get_head"
        "Obrys.Store.Initialise+InitialiseFailure+LogNotEmpty.head"
        "Obrys.Store.Initialise+InitialiseFailure+Tags"
        "Obrys.Store.Initialise+InitialiseFailure+Tags.InputRefused"
        "Obrys.Store.Initialise+InitialiseFailure+Tags.LogNotEmpty"
        "Obrys.Store.Initialise+InitialiseFailure+Tags.WriteFailed"
        "Obrys.Store.Initialise+InitialiseFailure+WriteFailed"
        "Obrys.Store.Initialise+InitialiseFailure+WriteFailed.failure"
        "Obrys.Store.Initialise+InitialiseFailure+WriteFailed.get_failure"
        "Obrys.Store.Initialise+InitialiseFailure+WriteFailed.get_written"
        "Obrys.Store.Initialise+InitialiseFailure+WriteFailed.written"
        "Obrys.Store.Initialise+InitialiseFailure.CompareTo"
        "Obrys.Store.Initialise+InitialiseFailure.Equals"
        "Obrys.Store.Initialise+InitialiseFailure.GetHashCode"
        "Obrys.Store.Initialise+InitialiseFailure.InputRefused"
        "Obrys.Store.Initialise+InitialiseFailure.IsInputRefused"
        "Obrys.Store.Initialise+InitialiseFailure.IsLogNotEmpty"
        "Obrys.Store.Initialise+InitialiseFailure.IsWriteFailed"
        "Obrys.Store.Initialise+InitialiseFailure.LogNotEmpty"
        "Obrys.Store.Initialise+InitialiseFailure.NewInputRefused"
        "Obrys.Store.Initialise+InitialiseFailure.NewLogNotEmpty"
        "Obrys.Store.Initialise+InitialiseFailure.NewWriteFailed"
        "Obrys.Store.Initialise+InitialiseFailure.Tag"
        "Obrys.Store.Initialise+InitialiseFailure.Tags"
        "Obrys.Store.Initialise+InitialiseFailure.ToString"
        "Obrys.Store.Initialise+InitialiseFailure.WriteFailed"
        "Obrys.Store.Initialise+InitialiseFailure.get_IsInputRefused"
        "Obrys.Store.Initialise+InitialiseFailure.get_IsLogNotEmpty"
        "Obrys.Store.Initialise+InitialiseFailure.get_IsWriteFailed"
        "Obrys.Store.Initialise+InitialiseFailure.get_Tag"
        "Obrys.Store.Initialise.InitialiseFailure"
        "Obrys.Store.Initialise.initialise"
        "Obrys.Store.SparqlEngine"
        "Obrys.Store.SparqlEngine+Dataset"
        "Obrys.Store.SparqlEngine+Dataset.Create"
        "Obrys.Store.SparqlEngine+Dataset.ToString"
        "Obrys.Store.SparqlEngine+DatasetFailure"
        "Obrys.Store.SparqlEngine+DatasetFailure+Faulted"
        "Obrys.Store.SparqlEngine+DatasetFailure+Faulted.get_reason"
        "Obrys.Store.SparqlEngine+DatasetFailure+Faulted.reason"
        "Obrys.Store.SparqlEngine+DatasetFailure+LogFault"
        "Obrys.Store.SparqlEngine+DatasetFailure+LogFault.get_reason"
        "Obrys.Store.SparqlEngine+DatasetFailure+LogFault.reason"
        "Obrys.Store.SparqlEngine+DatasetFailure+LogRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure+LogRefused.Item"
        "Obrys.Store.SparqlEngine+DatasetFailure+LogRefused.get_Item"
        "Obrys.Store.SparqlEngine+DatasetFailure+LostRace"
        "Obrys.Store.SparqlEngine+DatasetFailure+LostRace.Item"
        "Obrys.Store.SparqlEngine+DatasetFailure+LostRace.get_Item"
        "Obrys.Store.SparqlEngine+DatasetFailure+MetadataRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure+MetadataRefused.get_reason"
        "Obrys.Store.SparqlEngine+DatasetFailure+MetadataRefused.reason"
        "Obrys.Store.SparqlEngine+DatasetFailure+PatchRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure+PatchRefused.get_reason"
        "Obrys.Store.SparqlEngine+DatasetFailure+PatchRefused.reason"
        "Obrys.Store.SparqlEngine+DatasetFailure+Stale"
        "Obrys.Store.SparqlEngine+DatasetFailure+Stale.Item"
        "Obrys.Store.SparqlEngine+DatasetFailure+Stale.get_Item"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.Closed"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.Faulted"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.LogFault"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.LogRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.LostRace"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.MetadataRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.NotBackedByLog"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.PatchRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.Stale"
        "Obrys.Store.SparqlEngine+DatasetFailure.Closed"
        "Obrys.Store.SparqlEngine+DatasetFailure.CompareTo"
        "Obrys.Store.SparqlEngine+DatasetFailure.Equals"
        "Obrys.Store.SparqlEngine+DatasetFailure.Faulted"
        "Obrys.Store.SparqlEngine+DatasetFailure.GetHashCode"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsClosed"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsFaulted"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsLogFault"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsLogRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsLostRace"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsMetadataRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsNotBackedByLog"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsPatchRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsStale"
        "Obrys.Store.SparqlEngine+DatasetFailure.LogFault"
        "Obrys.Store.SparqlEngine+DatasetFailure.LogRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.LostRace"
        "Obrys.Store.SparqlEngine+DatasetFailure.MetadataRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.NewFaulted"
        "Obrys.Store.SparqlEngine+DatasetFailure.NewLogFault"
        "Obrys.Store.SparqlEngine+DatasetFailure.NewLogRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.NewLostRace"
        "Obrys.Store.SparqlEngine+DatasetFailure.NewMetadataRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.NewPatchRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.NewStale"
        "Obrys.Store.SparqlEngine+DatasetFailure.NotBackedByLog"
        "Obrys.Store.SparqlEngine+DatasetFailure.PatchRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.Stale"
        "Obrys.Store.SparqlEngine+DatasetFailure.Tag"
        "Obrys.Store.SparqlEngine+DatasetFailure.Tags"
        "Obrys.Store.SparqlEngine+DatasetFailure.ToString"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_Closed"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsClosed"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsFaulted"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsLogFault"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsLogRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsLostRace"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsMetadataRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsNotBackedByLog"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsPatchRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsStale"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_NotBackedByLog"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_Tag"
        "Obrys.Store.SparqlEngine+OpenFailure"
        "Obrys.Store.SparqlEngine+OpenFailure+Damaged"
        "Obrys.Store.SparqlEngine+OpenFailure+Damaged.get_reason"
        "Obrys.Store.SparqlEngine+OpenFailure+Damaged.get_sequence"
        "Obrys.Store.SparqlEngine+OpenFailure+Damaged.reason"
        "Obrys.Store.SparqlEngine+OpenFailure+Damaged.sequence"
        "Obrys.Store.SparqlEngine+OpenFailure+LogUnreadable"
        "Obrys.Store.SparqlEngine+OpenFailure+LogUnreadable.Item"
        "Obrys.Store.SparqlEngine+OpenFailure+LogUnreadable.get_Item"
        "Obrys.Store.SparqlEngine+OpenFailure+Tags"
        "Obrys.Store.SparqlEngine+OpenFailure+Tags.Damaged"
        "Obrys.Store.SparqlEngine+OpenFailure+Tags.LogUnreadable"
        "Obrys.Store.SparqlEngine+OpenFailure+Tags.PackNotPinned"
        "Obrys.Store.SparqlEngine+OpenFailure.CompareTo"
        "Obrys.Store.SparqlEngine+OpenFailure.Damaged"
        "Obrys.Store.SparqlEngine+OpenFailure.Equals"
        "Obrys.Store.SparqlEngine+OpenFailure.GetHashCode"
        "Obrys.Store.SparqlEngine+OpenFailure.IsDamaged"
        "Obrys.Store.SparqlEngine+OpenFailure.IsLogUnreadable"
        "Obrys.Store.SparqlEngine+OpenFailure.IsPackNotPinned"
        "Obrys.Store.SparqlEngine+OpenFailure.LogUnreadable"
        "Obrys.Store.SparqlEngine+OpenFailure.NewDamaged"
        "Obrys.Store.SparqlEngine+OpenFailure.NewLogUnreadable"
        "Obrys.Store.SparqlEngine+OpenFailure.PackNotPinned"
        "Obrys.Store.SparqlEngine+OpenFailure.Tag"
        "Obrys.Store.SparqlEngine+OpenFailure.Tags"
        "Obrys.Store.SparqlEngine+OpenFailure.ToString"
        "Obrys.Store.SparqlEngine+OpenFailure.get_IsDamaged"
        "Obrys.Store.SparqlEngine+OpenFailure.get_IsLogUnreadable"
        "Obrys.Store.SparqlEngine+OpenFailure.get_IsPackNotPinned"
        "Obrys.Store.SparqlEngine+OpenFailure.get_PackNotPinned"
        "Obrys.Store.SparqlEngine+OpenFailure.get_Tag"
        "Obrys.Store.SparqlEngine+PlanFailure"
        "Obrys.Store.SparqlEngine+PlanFailure+EligibilityRefused"
        "Obrys.Store.SparqlEngine+PlanFailure+EligibilityRefused.Item"
        "Obrys.Store.SparqlEngine+PlanFailure+EligibilityRefused.get_Item"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreFault.get_reason"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreFault.reason"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreRefused.get_reason"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreRefused.reason"
        "Obrys.Store.SparqlEngine+PlanFailure+Tags"
        "Obrys.Store.SparqlEngine+PlanFailure+Tags.EligibilityRefused"
        "Obrys.Store.SparqlEngine+PlanFailure+Tags.StoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure+Tags.StoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.CompareTo"
        "Obrys.Store.SparqlEngine+PlanFailure.EligibilityRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.Equals"
        "Obrys.Store.SparqlEngine+PlanFailure.GetHashCode"
        "Obrys.Store.SparqlEngine+PlanFailure.IsEligibilityRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.IsStoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure.IsStoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.NewEligibilityRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.NewStoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure.NewStoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.StoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure.StoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.Tag"
        "Obrys.Store.SparqlEngine+PlanFailure.Tags"
        "Obrys.Store.SparqlEngine+PlanFailure.ToString"
        "Obrys.Store.SparqlEngine+PlanFailure.get_IsEligibilityRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.get_IsStoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure.get_IsStoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.get_Tag"
        "Obrys.Store.SparqlEngine.Dataset"
        "Obrys.Store.SparqlEngine.DatasetFailure"
        "Obrys.Store.SparqlEngine.OpenFailure"
        "Obrys.Store.SparqlEngine.PlanFailure"
        "Obrys.Store.SparqlEngine.change"
        "Obrys.Store.SparqlEngine.eligibilityPlan"
        "Obrys.Store.SparqlEngine.openDataset"
        "Obrys.Store.SparqlEngine.position"
        "Obrys.Store.Terms"
        "Obrys.Store.Terms+Quad"
        "Obrys.Store.Terms+Quad..ctor"
        "Obrys.Store.Terms+Quad.CompareTo"
        "Obrys.Store.Terms+Quad.Equals"
        "Obrys.Store.Terms+Quad.GetHashCode"
        "Obrys.Store.Terms+Quad.Graph"
        "Obrys.Store.Terms+Quad.ToString"
        "Obrys.Store.Terms+Quad.Triple"
        "Obrys.Store.Terms+Quad.get_Graph"
        "Obrys.Store.Terms+Quad.get_Triple"
        "Obrys.Store.Terms+Term"
        "Obrys.Store.Terms+Term+Blank"
        "Obrys.Store.Terms+Term+Blank.Item"
        "Obrys.Store.Terms+Term+Blank.get_Item"
        "Obrys.Store.Terms+Term+Iri"
        "Obrys.Store.Terms+Term+Iri.Item"
        "Obrys.Store.Terms+Term+Iri.get_Item"
        "Obrys.Store.Terms+Term+Literal"
        "Obrys.Store.Terms+Term+Literal.datatype"
        "Obrys.Store.Terms+Term+Literal.get_datatype"
        "Obrys.Store.Terms+Term+Literal.get_language"
        "Obrys.Store.Terms+Term+Literal.get_lexical"
        "Obrys.Store.Terms+Term+Literal.language"
        "Obrys.Store.Terms+Term+Literal.lexical"
        "Obrys.Store.Terms+Term+Tags"
        "Obrys.Store.Terms+Term+Tags.Blank"
        "Obrys.Store.Terms+Term+Tags.Iri"
        "Obrys.Store.Terms+Term+Tags.Literal"
        "Obrys.Store.Terms+Term.Blank"
        "Obrys.Store.Terms+Term.CompareTo"
        "Obrys.Store.Terms+Term.Equals"
        "Obrys.Store.Terms+Term.GetHashCode"
        "Obrys.Store.Terms+Term.Iri"
        "Obrys.Store.Terms+Term.IsBlank"
        "Obrys.Store.Terms+Term.IsIri"
        "Obrys.Store.Terms+Term.IsLiteral"
        "Obrys.Store.Terms+Term.Literal"
        "Obrys.Store.Terms+Term.NewBlank"
        "Obrys.Store.Terms+Term.NewIri"
        "Obrys.Store.Terms+Term.NewLiteral"
        "Obrys.Store.Terms+Term.Tag"
        "Obrys.Store.Terms+Term.Tags"
        "Obrys.Store.Terms+Term.ToString"
        "Obrys.Store.Terms+Term.get_IsBlank"
        "Obrys.Store.Terms+Term.get_IsIri"
        "Obrys.Store.Terms+Term.get_IsLiteral"
        "Obrys.Store.Terms+Term.get_Tag"
        "Obrys.Store.Terms+Triple"
        "Obrys.Store.Terms+Triple..ctor"
        "Obrys.Store.Terms+Triple.CompareTo"
        "Obrys.Store.Terms+Triple.Equals"
        "Obrys.Store.Terms+Triple.GetHashCode"
        "Obrys.Store.Terms+Triple.Object"
        "Obrys.Store.Terms+Triple.Predicate"
        "Obrys.Store.Terms+Triple.Subject"
        "Obrys.Store.Terms+Triple.ToString"
        "Obrys.Store.Terms+Triple.get_Object"
        "Obrys.Store.Terms+Triple.get_Predicate"
        "Obrys.Store.Terms+Triple.get_Subject"
        "Obrys.Store.Terms.Quad"
        "Obrys.Store.Terms.Term"
        "Obrys.Store.Terms.Triple" ]

/// Every member the dataset declares, of any accessibility.
let private datasetMembers: Set<string> =
    set
        [
        "Obrys.Store.SparqlEngine+Dataset..ctor"
        "Obrys.Store.SparqlEngine+Dataset.Backing"
        "Obrys.Store.SparqlEngine+Dataset.Backing@"
        "Obrys.Store.SparqlEngine+Dataset.Closed"
        "Obrys.Store.SparqlEngine+Dataset.Closed@"
        "Obrys.Store.SparqlEngine+Dataset.Create"
        "Obrys.Store.SparqlEngine+Dataset.Engine"
        "Obrys.Store.SparqlEngine+Dataset.Engine@"
        "Obrys.Store.SparqlEngine+Dataset.Gate"
        "Obrys.Store.SparqlEngine+Dataset.Gate@"
        "Obrys.Store.SparqlEngine+Dataset.Over"
        "Obrys.Store.SparqlEngine+Dataset.Store"
        "Obrys.Store.SparqlEngine+Dataset.Store@"
        "Obrys.Store.SparqlEngine+Dataset.System.IDisposable.Dispose"
        "Obrys.Store.SparqlEngine+Dataset.ToString"
        "Obrys.Store.SparqlEngine+Dataset.WithLog"
        "Obrys.Store.SparqlEngine+Dataset.Writer"
        "Obrys.Store.SparqlEngine+Dataset.Writer@"
        "Obrys.Store.SparqlEngine+Dataset.get_Backing"
        "Obrys.Store.SparqlEngine+Dataset.get_Closed"
        "Obrys.Store.SparqlEngine+Dataset.get_Engine"
        "Obrys.Store.SparqlEngine+Dataset.get_Gate"
        "Obrys.Store.SparqlEngine+Dataset.get_Store"
        "Obrys.Store.SparqlEngine+Dataset.get_Writer"
        "Obrys.Store.SparqlEngine+Dataset.set_Closed" ]

let private lines (names: Set<string>) : string = names |> Set.toList |> List.map (sprintf "    \"%s\"") |> String.concat "\n"

/// A method the compiler made for a closure or a continuation and named by its line, which moves with every edit. What it names is named by the function it was made for.
let private numbered (name: string) : bool = System.Text.RegularExpressions.Regex.IsMatch(name, @"(@\d+|\$cont)")

let private compilerMade (found: Type) : bool = found.Name.Contains "@" || found.Name.StartsWith "<"

[<Tests>]
let tests =
    testList
        "The store's surface"
        [ testCase "outside the module that owns the engine, no member names an object of the engine, the lock or a reader, and none takes a function beside a dataset"
          <| fun () ->
              let found =
                  allTypes
                  |> List.filter (fun t -> not (within owner t) && not (inParseLevel t))
                  |> List.collect (fun t -> reachable t)
                  |> List.filter (fun member' ->
                      let named = signature member'
                      List.exists protectedName named || (List.contains typeof<SparqlEngine.Dataset> named && List.exists isFunction named))
                  |> List.map describe
                  |> List.distinct

              Expect.isEmpty found "These members let a caller reach what the store protects."

          testCase "a parse-level module names no store, graph, dataset, lock or reader"
          <| fun () ->
              let found =
                  allTypes
                  |> List.filter inParseLevel
                  |> List.collect reachable
                  |> List.filter (fun member' ->
                      signature member'
                      |> List.exists (fun t ->
                          (isEngine t && List.contains t.Name storeKinds)
                          || t = typeof<SparqlEngine.Dataset>
                          || t = typeof<System.Threading.ReaderWriterLockSlim>
                          || t = typeof<Obrys.Eligibility.IGraphReader>))
                  |> List.map describe
                  |> List.distinct

              Expect.isEmpty found (sprintf "A parse-level module names what only the owner may hold.\n%s" (lines (Set.ofList found)))

          testCase "inside the owner, the members that name a protected type or take a function are the private ones listed"
          <| fun () ->
              let found =
                  allTypes
                  |> List.filter (fun t -> within owner t && not (compilerMade t))
                  |> List.collect reachable
                  |> List.filter (fun member' -> not (numbered member'.Name))
                  |> List.filter (fun member' -> signature member' |> List.exists (fun t -> protectedName t || isFunction t))
                  |> List.map describe
                  |> Set.ofList

              Expect.equal found ownerAllowed (sprintf "Added\n%s\ngone\n%s" (lines (Set.difference found ownerAllowed)) (lines (Set.difference ownerAllowed found)))

          testCase "the assembly's public surface is the one listed, and names nothing the store protects"
          <| fun () ->
              let surface =
                  allTypes
                  |> List.filter (fun t -> t.IsVisible)
                  |> List.collect (fun t ->
                      typeName t
                      :: (t.GetMembers(BindingFlags.Public ||| BindingFlags.Instance ||| BindingFlags.Static ||| BindingFlags.DeclaredOnly)
                          |> List.ofArray
                          |> List.map describe))
                  |> Set.ofList

              Expect.equal surface publicSurface (sprintf "Added\n%s\ngone\n%s" (lines (Set.difference surface publicSurface)) (lines (Set.difference publicSurface surface)))

              let named =
                  allTypes
                  |> List.filter (fun t -> t.IsVisible)
                  |> List.collect (fun t -> t.GetMembers(BindingFlags.Public ||| BindingFlags.Instance ||| BindingFlags.Static ||| BindingFlags.DeclaredOnly) |> List.ofArray)
                  |> List.filter (fun member' -> signature member' |> List.exists (fun t -> protectedName t || isFunction t))
                  |> List.map describe

              Expect.isEmpty named "A public member names what the store protects."

          testCase "the dataset declares the members listed, no public one but the function that makes one and its text, and is disposable"
          <| fun () ->
              let members = typeof<SparqlEngine.Dataset>.GetMembers(BindingFlags.Public ||| BindingFlags.NonPublic ||| BindingFlags.Instance ||| BindingFlags.Static ||| BindingFlags.DeclaredOnly) |> List.ofArray
              Expect.equal (members |> List.map describe |> Set.ofList) datasetMembers (lines (members |> List.map describe |> Set.ofList))

              let visible = members |> List.filter (fun member' -> match member' with :? MethodBase as method -> method.IsPublic | :? PropertyInfo as property -> (property.GetGetMethod() |> isNull |> not) | :? FieldInfo as field -> field.IsPublic | _ -> false) |> List.map describe
              Expect.equal (List.sort visible) [ "Obrys.Store.SparqlEngine+Dataset.Create"; "Obrys.Store.SparqlEngine+Dataset.ToString" ] "Only Create and ToString are public."
              Expect.equal (typeof<SparqlEngine.Dataset>.GetInterfaces() |> Array.map typeName |> Array.sort |> List.ofArray) [ "System.IDisposable" ] "The dataset is disposable and implements no other interface (OB-KDR-008, answer 12)." ]
