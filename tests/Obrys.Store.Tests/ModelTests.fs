// SPDX-License-Identifier: MPL-2.0
/// The store against a model of it (OB-KDR-005, decision 2). A sequence of commands runs on the store and on the model, and they are compared after each step.
module Obrys.Store.Tests.ModelTests

open Expecto
open FsCheck
open FsCheck.FSharp
open FsCheck.Experimental
open Obrys.Domain
open Obrys.Store
open Obrys.Store.Tests.Generators

/// The model is the names the store should hold, in order.
type Model = string list

type StoreOperation = Operation<InMemoryAssetStore, Model>

let private names (store: InMemoryAssetStore) : string list = store.All() |> List.map Asset.name

let private agree (store: InMemoryAssetStore) (model: Model) (step: string) : Property =
    (names store = model) |> Prop.label step

/// Adds an asset. The model appends the trimmed name.
type Add(candidate: string) =
    inherit StoreOperation()
    override _.Run(model) = model @ [ candidate.Trim() ]

    override _.Check(store, model) =
        store.Add(asset candidate)
        agree store model (sprintf "Add %A" candidate)

    override _.ToString() = sprintf "Add %A" candidate

/// Reads every asset. The model is unchanged.
type ReadAll() =
    inherit StoreOperation()
    override _.Run(model) = model
    override _.Check(store, model) = agree store model "ReadAll"
    override _.ToString() = "ReadAll"

let private machine =
    { new Machine<InMemoryAssetStore, Model>(30) with
        member _.Setup =
            Arb.fromGen (
                Gen.constant
                    { new Setup<InMemoryAssetStore, Model>() with
                        member _.Actual() = InMemoryAssetStore()
                        member _.Model() = [] }
            )

        member _.Next(model) =
            let addNew = nameText |> Gen.map (fun name -> Add name :> StoreOperation)

            let addAgain =
                match model with
                | [] -> addNew
                | existing -> Gen.elements existing |> Gen.map (fun name -> Add name :> StoreOperation)

            Gen.frequency
                [ 3, addNew
                  2, addAgain
                  2, Gen.constant (ReadAll() :> StoreOperation) ] }

[<Tests>]
let tests =
    testList
        "InMemoryAssetStore against its model"
        [ testPropertyWithConfig propertyConfig "any sequence of adds and reads leaves the store equal to the model"
          <| StateMachine.toProperty machine ]
