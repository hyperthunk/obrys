// SPDX-License-Identifier: MPL-2.0
/// The store's eligibility plan is the public way the application gets a plan (OB-KDR-006, addendum of 2026-12-06), and so is reachable from here.
module Obrys.Application.Tests.EligibilityPlanTests

open System
open Expecto
open Obrys.Eligibility
open Obrys.Store

[<Tests>]
let tests =
    testList
        "The eligibility plan from the application"
        [ testCase "an empty dataset holds no strategy for a condition, so the plan is refused for it"
          <| fun () ->
              let condition = Iri "https://example.org/obrys/application/condition"
              let context = { At = DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero); Scopes = Set.empty }

              Expect.equal
                  (SparqlEngine.eligibilityPlan (SparqlEngine.Dataset.Create()) context condition)
                  (Error(SparqlEngine.EligibilityRefused(NoMatchStrategy condition)))
                  "The refusal for a condition with no strategy." ]
