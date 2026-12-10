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
        "Obrys.Store.SparqlEngine+Backing.Apart"
        "Obrys.Store.SparqlEngine+Backing.Apart@"
        "Obrys.Store.SparqlEngine+Backing.get_Apart"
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
        "Obrys.Store.SparqlEngine+LiveView.Add"
        "Obrys.Store.SparqlEngine+LiveView.Contains"
        "Obrys.Store.SparqlEngine+LiveView.GetEnumerator"
        "Obrys.Store.SparqlEngine+LiveView.GraphNames"
        "Obrys.Store.SparqlEngine+LiveView.Item"
        "Obrys.Store.SparqlEngine+LiveView.Named"
        "Obrys.Store.SparqlEngine+LiveView.Remove"
        "Obrys.Store.SparqlEngine+LiveView.Replace"
        "Obrys.Store.SparqlEngine+LiveView.entries"
        "Obrys.Store.SparqlEngine+LiveView.get_GraphNames"
        "Obrys.Store.SparqlEngine+LiveView.get_Item"
        "Obrys.Store.SparqlEngine+LiveView.get_Named"
        "Obrys.Store.SparqlEngine+LiveView.keyOf"
        "Obrys.Store.SparqlEngine+LiveView.nameOf"
        "Obrys.Store.SparqlEngine+NodeTable..ctor"
        "Obrys.Store.SparqlEngine+NodeTable.Find"
        "Obrys.Store.SparqlEngine+NodeTable.Graph"
        "Obrys.Store.SparqlEngine+NodeTable.Node"
        "Obrys.Store.SparqlEngine+NodeTable.make"
        "Obrys.Store.SparqlEngine+NodeTable.names"
        "Obrys.Store.SparqlEngine+NodeTable.nodes"
        "Obrys.Store.SparqlEngine+Rebuilt..ctor"
        "Obrys.Store.SparqlEngine+Rebuilt.RebuiltEngine"
        "Obrys.Store.SparqlEngine+Rebuilt.RebuiltEngine@"
        "Obrys.Store.SparqlEngine+Rebuilt.RebuiltStore"
        "Obrys.Store.SparqlEngine+Rebuilt.RebuiltStore@"
        "Obrys.Store.SparqlEngine+Rebuilt.get_RebuiltEngine"
        "Obrys.Store.SparqlEngine+Rebuilt.get_RebuiltStore"
        "Obrys.Store.SparqlEngine.applyQuads"
        "Obrys.Store.SparqlEngine.applyTo"
        "Obrys.Store.SparqlEngine.byReference"
        "Obrys.Store.SparqlEngine.commit"
        "Obrys.Store.SparqlEngine.controlFrom"
        "Obrys.Store.SparqlEngine.countIn"
        "Obrys.Store.SparqlEngine.emptyGraph"
        "Obrys.Store.SparqlEngine.engineTriple"
        "Obrys.Store.SparqlEngine.enter"
        "Obrys.Store.SparqlEngine.get_syntax"
        "Obrys.Store.SparqlEngine.graphIn"
        "Obrys.Store.SparqlEngine.graphNode"
        "Obrys.Store.SparqlEngine.graphs"
        "Obrys.Store.SparqlEngine.heldIn"
        "Obrys.Store.SparqlEngine.heldNodes"
        "Obrys.Store.SparqlEngine.holdingWriter"
        "Obrys.Store.SparqlEngine.holds"
        "Obrys.Store.SparqlEngine.holdsThrough"
        "Obrys.Store.SparqlEngine.logNode"
        "Obrys.Store.SparqlEngine.logQuadsOf"
        "Obrys.Store.SparqlEngine.merge"
        "Obrys.Store.SparqlEngine.named"
        "Obrys.Store.SparqlEngine.parseQuery"
        "Obrys.Store.SparqlEngine.parseUpdate"
        "Obrys.Store.SparqlEngine.parsing"
        "Obrys.Store.SparqlEngine.quadsOf"
        "Obrys.Store.SparqlEngine.read"
        "Obrys.Store.SparqlEngine.refresh"
        "Obrys.Store.SparqlEngine.refusedOr"
        "Obrys.Store.SparqlEngine.replaced"
        "Obrys.Store.SparqlEngine.stagedQuadsOf"
        "Obrys.Store.SparqlEngine.syntax"
        "Obrys.Store.SparqlEngine.toNode"
        "Obrys.Store.SparqlEngine.toRow"
        "Obrys.Store.SparqlEngine.toTerm"
        "Obrys.Store.SparqlEngine.toTriple"
        "Obrys.Store.SparqlEngine.tripleOf"
        "Obrys.Store.SparqlEngine.visibleIn"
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
        "Obrys.Store.Imports"
        "Obrys.Store.Imports+Import"
        "Obrys.Store.Imports+Import.Graph"
        "Obrys.Store.Imports+Import.ToString"
        "Obrys.Store.Imports+Import.Unit"
        "Obrys.Store.Imports+Import.get_Graph"
        "Obrys.Store.Imports+Import.get_Unit"
        "Obrys.Store.Imports+ImportBatch"
        "Obrys.Store.Imports+ImportBatch+Begin"
        "Obrys.Store.Imports+ImportBatch+Begin.available"
        "Obrys.Store.Imports+ImportBatch+Begin.get_available"
        "Obrys.Store.Imports+ImportBatch+Begin.get_request"
        "Obrys.Store.Imports+ImportBatch+Begin.get_settings"
        "Obrys.Store.Imports+ImportBatch+Begin.request"
        "Obrys.Store.Imports+ImportBatch+Begin.settings"
        "Obrys.Store.Imports+ImportBatch+Next"
        "Obrys.Store.Imports+ImportBatch+Next.Item"
        "Obrys.Store.Imports+ImportBatch+Next.get_Item"
        "Obrys.Store.Imports+ImportBatch+Tags"
        "Obrys.Store.Imports+ImportBatch+Tags.Begin"
        "Obrys.Store.Imports+ImportBatch+Tags.Next"
        "Obrys.Store.Imports+ImportBatch.Begin"
        "Obrys.Store.Imports+ImportBatch.Equals"
        "Obrys.Store.Imports+ImportBatch.GetHashCode"
        "Obrys.Store.Imports+ImportBatch.IsBegin"
        "Obrys.Store.Imports+ImportBatch.IsNext"
        "Obrys.Store.Imports+ImportBatch.NewBegin"
        "Obrys.Store.Imports+ImportBatch.NewNext"
        "Obrys.Store.Imports+ImportBatch.Next"
        "Obrys.Store.Imports+ImportBatch.Tag"
        "Obrys.Store.Imports+ImportBatch.Tags"
        "Obrys.Store.Imports+ImportBatch.ToString"
        "Obrys.Store.Imports+ImportBatch.get_IsBegin"
        "Obrys.Store.Imports+ImportBatch.get_IsNext"
        "Obrys.Store.Imports+ImportBatch.get_Tag"
        "Obrys.Store.Imports+ImportRefusal"
        "Obrys.Store.Imports+ImportRefusal+DoesNotFit"
        "Obrys.Store.Imports+ImportRefusal+DoesNotFit.allowed"
        "Obrys.Store.Imports+ImportRefusal+DoesNotFit.fits"
        "Obrys.Store.Imports+ImportRefusal+DoesNotFit.get_allowed"
        "Obrys.Store.Imports+ImportRefusal+DoesNotFit.get_fits"
        "Obrys.Store.Imports+ImportRefusal+DoesNotFit.get_needed"
        "Obrys.Store.Imports+ImportRefusal+DoesNotFit.needed"
        "Obrys.Store.Imports+ImportRefusal+GraphShowsQuads"
        "Obrys.Store.Imports+ImportRefusal+GraphShowsQuads.get_graph"
        "Obrys.Store.Imports+ImportRefusal+GraphShowsQuads.graph"
        "Obrys.Store.Imports+ImportRefusal+ImportOpen"
        "Obrys.Store.Imports+ImportRefusal+ImportOpen.get_graph"
        "Obrys.Store.Imports+ImportRefusal+ImportOpen.graph"
        "Obrys.Store.Imports+ImportRefusal+MoreThanStated"
        "Obrys.Store.Imports+ImportRefusal+MoreThanStated.get_staged"
        "Obrys.Store.Imports+ImportRefusal+MoreThanStated.get_stated"
        "Obrys.Store.Imports+ImportRefusal+MoreThanStated.staged"
        "Obrys.Store.Imports+ImportRefusal+MoreThanStated.stated"
        "Obrys.Store.Imports+ImportRefusal+NotOpen"
        "Obrys.Store.Imports+ImportRefusal+NotOpen.get_graph"
        "Obrys.Store.Imports+ImportRefusal+NotOpen.graph"
        "Obrys.Store.Imports+ImportRefusal+NothingRetired"
        "Obrys.Store.Imports+ImportRefusal+NothingRetired.get_graph"
        "Obrys.Store.Imports+ImportRefusal+NothingRetired.graph"
        "Obrys.Store.Imports+ImportRefusal+RequestRefused"
        "Obrys.Store.Imports+ImportRefusal+RequestRefused.get_reason"
        "Obrys.Store.Imports+ImportRefusal+RequestRefused.reason"
        "Obrys.Store.Imports+ImportRefusal+StagedDiffers"
        "Obrys.Store.Imports+ImportRefusal+StagedDiffers.get_reason"
        "Obrys.Store.Imports+ImportRefusal+StagedDiffers.reason"
        "Obrys.Store.Imports+ImportRefusal+Tags"
        "Obrys.Store.Imports+ImportRefusal+Tags.CountNotStated"
        "Obrys.Store.Imports+ImportRefusal+Tags.DoesNotFit"
        "Obrys.Store.Imports+ImportRefusal+Tags.GraphShowsQuads"
        "Obrys.Store.Imports+ImportRefusal+Tags.ImportOpen"
        "Obrys.Store.Imports+ImportRefusal+Tags.MoreThanStated"
        "Obrys.Store.Imports+ImportRefusal+Tags.NotOpen"
        "Obrys.Store.Imports+ImportRefusal+Tags.NothingRetired"
        "Obrys.Store.Imports+ImportRefusal+Tags.RequestRefused"
        "Obrys.Store.Imports+ImportRefusal+Tags.StagedDiffers"
        "Obrys.Store.Imports+ImportRefusal+Tags.UnitDiffers"
        "Obrys.Store.Imports+ImportRefusal+UnitDiffers"
        "Obrys.Store.Imports+ImportRefusal+UnitDiffers.get_unit"
        "Obrys.Store.Imports+ImportRefusal+UnitDiffers.unit"
        "Obrys.Store.Imports+ImportRefusal.CompareTo"
        "Obrys.Store.Imports+ImportRefusal.CountNotStated"
        "Obrys.Store.Imports+ImportRefusal.DoesNotFit"
        "Obrys.Store.Imports+ImportRefusal.Equals"
        "Obrys.Store.Imports+ImportRefusal.GetHashCode"
        "Obrys.Store.Imports+ImportRefusal.GraphShowsQuads"
        "Obrys.Store.Imports+ImportRefusal.ImportOpen"
        "Obrys.Store.Imports+ImportRefusal.IsCountNotStated"
        "Obrys.Store.Imports+ImportRefusal.IsDoesNotFit"
        "Obrys.Store.Imports+ImportRefusal.IsGraphShowsQuads"
        "Obrys.Store.Imports+ImportRefusal.IsImportOpen"
        "Obrys.Store.Imports+ImportRefusal.IsMoreThanStated"
        "Obrys.Store.Imports+ImportRefusal.IsNotOpen"
        "Obrys.Store.Imports+ImportRefusal.IsNothingRetired"
        "Obrys.Store.Imports+ImportRefusal.IsRequestRefused"
        "Obrys.Store.Imports+ImportRefusal.IsStagedDiffers"
        "Obrys.Store.Imports+ImportRefusal.IsUnitDiffers"
        "Obrys.Store.Imports+ImportRefusal.MoreThanStated"
        "Obrys.Store.Imports+ImportRefusal.NewDoesNotFit"
        "Obrys.Store.Imports+ImportRefusal.NewGraphShowsQuads"
        "Obrys.Store.Imports+ImportRefusal.NewImportOpen"
        "Obrys.Store.Imports+ImportRefusal.NewMoreThanStated"
        "Obrys.Store.Imports+ImportRefusal.NewNotOpen"
        "Obrys.Store.Imports+ImportRefusal.NewNothingRetired"
        "Obrys.Store.Imports+ImportRefusal.NewRequestRefused"
        "Obrys.Store.Imports+ImportRefusal.NewStagedDiffers"
        "Obrys.Store.Imports+ImportRefusal.NewUnitDiffers"
        "Obrys.Store.Imports+ImportRefusal.NotOpen"
        "Obrys.Store.Imports+ImportRefusal.NothingRetired"
        "Obrys.Store.Imports+ImportRefusal.RequestRefused"
        "Obrys.Store.Imports+ImportRefusal.StagedDiffers"
        "Obrys.Store.Imports+ImportRefusal.Tag"
        "Obrys.Store.Imports+ImportRefusal.Tags"
        "Obrys.Store.Imports+ImportRefusal.ToString"
        "Obrys.Store.Imports+ImportRefusal.UnitDiffers"
        "Obrys.Store.Imports+ImportRefusal.get_CountNotStated"
        "Obrys.Store.Imports+ImportRefusal.get_IsCountNotStated"
        "Obrys.Store.Imports+ImportRefusal.get_IsDoesNotFit"
        "Obrys.Store.Imports+ImportRefusal.get_IsGraphShowsQuads"
        "Obrys.Store.Imports+ImportRefusal.get_IsImportOpen"
        "Obrys.Store.Imports+ImportRefusal.get_IsMoreThanStated"
        "Obrys.Store.Imports+ImportRefusal.get_IsNotOpen"
        "Obrys.Store.Imports+ImportRefusal.get_IsNothingRetired"
        "Obrys.Store.Imports+ImportRefusal.get_IsRequestRefused"
        "Obrys.Store.Imports+ImportRefusal.get_IsStagedDiffers"
        "Obrys.Store.Imports+ImportRefusal.get_IsUnitDiffers"
        "Obrys.Store.Imports+ImportRefusal.get_Tag"
        "Obrys.Store.Imports+ImportRequest"
        "Obrys.Store.Imports+ImportRequest..ctor"
        "Obrys.Store.Imports+ImportRequest.CompareTo"
        "Obrys.Store.Imports+ImportRequest.Equals"
        "Obrys.Store.Imports+ImportRequest.GetHashCode"
        "Obrys.Store.Imports+ImportRequest.Graph"
        "Obrys.Store.Imports+ImportRequest.QuadCount"
        "Obrys.Store.Imports+ImportRequest.ToString"
        "Obrys.Store.Imports+ImportRequest.Unit"
        "Obrys.Store.Imports+ImportRequest.get_Graph"
        "Obrys.Store.Imports+ImportRequest.get_QuadCount"
        "Obrys.Store.Imports+ImportRequest.get_Unit"
        "Obrys.Store.Imports+ImportSettings"
        "Obrys.Store.Imports+ImportSettings.Create"
        "Obrys.Store.Imports+ImportSettings.Default"
        "Obrys.Store.Imports+ImportSettings.ToString"
        "Obrys.Store.Imports+ImportSettings.get_Default"
        "Obrys.Store.Imports+ImportUnit"
        "Obrys.Store.Imports+ImportUnit+Tags"
        "Obrys.Store.Imports+ImportUnit+Tags.BatchesInPlace"
        "Obrys.Store.Imports+ImportUnit+Tags.StageThenPublish"
        "Obrys.Store.Imports+ImportUnit.BatchesInPlace"
        "Obrys.Store.Imports+ImportUnit.CompareTo"
        "Obrys.Store.Imports+ImportUnit.Equals"
        "Obrys.Store.Imports+ImportUnit.GetHashCode"
        "Obrys.Store.Imports+ImportUnit.IsBatchesInPlace"
        "Obrys.Store.Imports+ImportUnit.IsStageThenPublish"
        "Obrys.Store.Imports+ImportUnit.StageThenPublish"
        "Obrys.Store.Imports+ImportUnit.Tag"
        "Obrys.Store.Imports+ImportUnit.Tags"
        "Obrys.Store.Imports+ImportUnit.ToString"
        "Obrys.Store.Imports+ImportUnit.get_BatchesInPlace"
        "Obrys.Store.Imports+ImportUnit.get_IsBatchesInPlace"
        "Obrys.Store.Imports+ImportUnit.get_IsStageThenPublish"
        "Obrys.Store.Imports+ImportUnit.get_StageThenPublish"
        "Obrys.Store.Imports+ImportUnit.get_Tag"
        "Obrys.Store.Imports.Import"
        "Obrys.Store.Imports.ImportBatch"
        "Obrys.Store.Imports.ImportRefusal"
        "Obrys.Store.Imports.ImportRequest"
        "Obrys.Store.Imports.ImportSettings"
        "Obrys.Store.Imports.ImportUnit"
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
        "Obrys.Store.SparqlEngine+DatasetFailure+BackupFailed"
        "Obrys.Store.SparqlEngine+DatasetFailure+BackupFailed.Item"
        "Obrys.Store.SparqlEngine+DatasetFailure+BackupFailed.get_Item"
        "Obrys.Store.SparqlEngine+DatasetFailure+Faulted"
        "Obrys.Store.SparqlEngine+DatasetFailure+Faulted.get_reason"
        "Obrys.Store.SparqlEngine+DatasetFailure+Faulted.reason"
        "Obrys.Store.SparqlEngine+DatasetFailure+ImportRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure+ImportRefused.Item"
        "Obrys.Store.SparqlEngine+DatasetFailure+ImportRefused.get_Item"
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
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.BackupFailed"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.Closed"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.Faulted"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.ImportRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.LogFault"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.LogRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.LostRace"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.MetadataRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.NotBackedByLog"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.PatchRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure+Tags.Stale"
        "Obrys.Store.SparqlEngine+DatasetFailure.BackupFailed"
        "Obrys.Store.SparqlEngine+DatasetFailure.Closed"
        "Obrys.Store.SparqlEngine+DatasetFailure.CompareTo"
        "Obrys.Store.SparqlEngine+DatasetFailure.Equals"
        "Obrys.Store.SparqlEngine+DatasetFailure.Faulted"
        "Obrys.Store.SparqlEngine+DatasetFailure.GetHashCode"
        "Obrys.Store.SparqlEngine+DatasetFailure.ImportRefused"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsBackupFailed"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsClosed"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsFaulted"
        "Obrys.Store.SparqlEngine+DatasetFailure.IsImportRefused"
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
        "Obrys.Store.SparqlEngine+DatasetFailure.NewBackupFailed"
        "Obrys.Store.SparqlEngine+DatasetFailure.NewFaulted"
        "Obrys.Store.SparqlEngine+DatasetFailure.NewImportRefused"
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
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsBackupFailed"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsClosed"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsFaulted"
        "Obrys.Store.SparqlEngine+DatasetFailure.get_IsImportRefused"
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
        "Obrys.Store.SparqlEngine+PlanFailure+ImportInPlaceOpen"
        "Obrys.Store.SparqlEngine+PlanFailure+ImportInPlaceOpen.get_graph"
        "Obrys.Store.SparqlEngine+PlanFailure+ImportInPlaceOpen.graph"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreFault.get_reason"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreFault.reason"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreRefused.get_reason"
        "Obrys.Store.SparqlEngine+PlanFailure+StoreRefused.reason"
        "Obrys.Store.SparqlEngine+PlanFailure+Tags"
        "Obrys.Store.SparqlEngine+PlanFailure+Tags.EligibilityRefused"
        "Obrys.Store.SparqlEngine+PlanFailure+Tags.ImportInPlaceOpen"
        "Obrys.Store.SparqlEngine+PlanFailure+Tags.StoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure+Tags.StoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.CompareTo"
        "Obrys.Store.SparqlEngine+PlanFailure.EligibilityRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.Equals"
        "Obrys.Store.SparqlEngine+PlanFailure.GetHashCode"
        "Obrys.Store.SparqlEngine+PlanFailure.ImportInPlaceOpen"
        "Obrys.Store.SparqlEngine+PlanFailure.IsEligibilityRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.IsImportInPlaceOpen"
        "Obrys.Store.SparqlEngine+PlanFailure.IsStoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure.IsStoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.NewEligibilityRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.NewImportInPlaceOpen"
        "Obrys.Store.SparqlEngine+PlanFailure.NewStoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure.NewStoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.StoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure.StoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.Tag"
        "Obrys.Store.SparqlEngine+PlanFailure.Tags"
        "Obrys.Store.SparqlEngine+PlanFailure.ToString"
        "Obrys.Store.SparqlEngine+PlanFailure.get_IsEligibilityRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.get_IsImportInPlaceOpen"
        "Obrys.Store.SparqlEngine+PlanFailure.get_IsStoreFault"
        "Obrys.Store.SparqlEngine+PlanFailure.get_IsStoreRefused"
        "Obrys.Store.SparqlEngine+PlanFailure.get_Tag"
        "Obrys.Store.SparqlEngine.Dataset"
        "Obrys.Store.SparqlEngine.DatasetFailure"
        "Obrys.Store.SparqlEngine.OpenFailure"
        "Obrys.Store.SparqlEngine.PlanFailure"
        "Obrys.Store.SparqlEngine.adopt"
        "Obrys.Store.SparqlEngine.backup"
        "Obrys.Store.SparqlEngine.batchInPlace"
        "Obrys.Store.SparqlEngine.change"
        "Obrys.Store.SparqlEngine.closeInPlace"
        "Obrys.Store.SparqlEngine.eligibilityPlan"
        "Obrys.Store.SparqlEngine.openDataset"
        "Obrys.Store.SparqlEngine.openImports"
        "Obrys.Store.SparqlEngine.openInPlace"
        "Obrys.Store.SparqlEngine.position"
        "Obrys.Store.SparqlEngine.publish"
        "Obrys.Store.SparqlEngine.retire"
        "Obrys.Store.SparqlEngine.rollBackInPlace"
        "Obrys.Store.SparqlEngine.stage"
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

/// A type the compiler made, for a closure or a state machine, by its marker or by a name no source can write. No caller names one, so it is no part of a surface. A Debug build keeps closures a Release build inlines away.
let private compilerMade (found: Type) : bool =
    found.IsDefined(typeof<System.Runtime.CompilerServices.CompilerGeneratedAttribute>, false) || found.Name.Contains "@" || found.Name.StartsWith "<"

/// The names the store's fault injectors are declared under (STD-2).
let private injectorNames: string list = [ "ApplySeam"; "applySeams"; "FailNext"; "ImportFault"; "importFaults"; "DropNext" ]

/// Every type and member of the assembly whose name holds a fault injector's, a record field's backing field among them.
let private injectors: Set<string> =
    let named (name: string) = injectorNames |> List.exists (fun injector -> name.Contains(injector, StringComparison.Ordinal))
    let flags = BindingFlags.Public ||| BindingFlags.NonPublic ||| BindingFlags.Instance ||| BindingFlags.Static ||| BindingFlags.DeclaredOnly

    allTypes
    |> List.collect (fun t -> (if named t.Name then [ typeName t ] else []) @ (t.GetMembers flags |> Array.filter (fun member' -> named member'.Name) |> Array.map describe |> List.ofArray))
    |> Set.ofList

[<Tests>]
let tests =
    testList
        "The store's surface"
        [ testCase "outside the module that owns the engine, no member names an object of the engine, the lock or a reader, and none takes a function beside a dataset"
          <| fun () ->
              let found =
                  allTypes
                  |> List.filter (fun t -> not (within owner t) && not (inParseLevel t) && not (compilerMade t))
                  |> List.collect (fun t -> reachable t)
                  |> List.filter (fun member' ->
                      let named = signature member'
                      List.exists protectedName named || (List.contains typeof<SparqlEngine.Dataset> named && List.exists isFunction named))
                  |> List.map describe
                  |> List.distinct

              Expect.isEmpty found (sprintf "These members let a caller reach what the store protects.\n%s" (lines (Set.ofList found)))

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
              Expect.equal (typeof<SparqlEngine.Dataset>.GetInterfaces() |> Array.map typeName |> Array.sort |> List.ofArray) [ "System.IDisposable" ] "The dataset is disposable and implements no other interface (OB-KDR-008, answer 12)."

#if OBRYS_FAULT_INJECTION
          // The Debug build's half of STD-2's check. It shows the search below finds each injector where one is compiled, so the Release half's empty answer means none is there.
          testCase "the Debug build holds the store's fault injectors, each found by the search the Release build's test makes (STD-2)"
          <| fun () ->
              for name in [ "FailNext"; "DropNext"; "ApplySeam"; "ImportFault"; "applySeams"; "importFaults" ] do
                  Expect.isTrue (injectors |> Set.exists (fun found -> found.EndsWith(name, StringComparison.Ordinal))) (sprintf "The search did not find %s in the Debug build.\n%s" name (lines injectors))
#else
          testCase "the Release build holds no fault injector, no type or member that fails an apply or drops a quad on request (STD-2)"
          <| fun () -> Expect.isEmpty injectors (sprintf "The Release build holds a fault injector.\n%s" (lines injectors))
#endif
          ]
