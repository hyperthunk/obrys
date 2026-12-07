// SPDX-License-Identifier: MPL-2.0
/// Fixtures for eligibility, written by hand as Turtle in LATTICE's terms, with example.org IRIs for everything invented. They are loaded through the store, each part into a graph of its own, so a plan reads the union.
module internal Obrys.Store.Tests.EligibilityFixtures

open FsCheck
open FsCheck.FSharp
open Obrys.Store.SparqlEngine
open Obrys.Store.Terms

[<Literal>]
let prefixes =
    """@prefix elg:  <https://www.nebularis.org/neuro-semantic/lattice/eligibility#> .
@prefix voc:  <https://www.nebularis.org/neuro-semantic/lattice/vocabulary#> .
@prefix fnd:  <https://www.nebularis.org/neuro-semantic/lattice/foundation#> .
@prefix skos: <http://www.w3.org/2004/02/skos/core#> .
@prefix xsd:  <http://www.w3.org/2001/XMLSchema#> .
@prefix tech: <https://example.org/obrys/technology/> .
@prefix ex:   <https://example.org/obrys/fixture/> .
@prefix cyc:  <https://example.org/obrys/cycle/> .
"""

/// A small scheme of technology types, which we would ship.
[<Literal>]
let vocabulary =
    """
tech:technology-types a voc:ConceptScheme .
tech:database a skos:Concept ; skos:inScheme tech:technology-types .
tech:relational-database a skos:Concept ; skos:inScheme tech:technology-types ; skos:broader tech:database .
tech:document-database a skos:Concept ; skos:inScheme tech:technology-types ; skos:broader tech:database .
tech:open-relational a skos:Concept ; skos:inScheme tech:technology-types ; skos:broader tech:relational-database .
tech:unsupported-relational a skos:Concept ; skos:inScheme tech:technology-types ; skos:broader tech:relational-database .
tech:unsupported-relational-v1 a skos:Concept ; skos:inScheme tech:technology-types ; skos:broader tech:unsupported-relational .
tech:message-queue a skos:Concept ; skos:inScheme tech:technology-types .

tech:hosting-models a voc:ConceptScheme .
tech:on-premises a skos:Concept ; skos:inScheme tech:hosting-models .
tech:cloud a skos:Concept ; skos:inScheme tech:hosting-models .
tech:hybrid a skos:Concept ; skos:inScheme tech:hosting-models .

tech:mainframe-file a skos:Concept .
"""

/// A concept only the fixture's deployment adds, beneath one of ours. Its link is also stated in the vocabulary's graph's terms, so one fact sits in two graphs.
[<Literal>]
let deployment =
    """
tech:in-house-relational a skos:Concept ; skos:inScheme tech:technology-types ; skos:broader tech:open-relational .
tech:open-relational skos:broader tech:relational-database .
"""

/// The contracts and the conditions, one for each strategy.
[<Literal>]
let criteria =
    """
ex:technology-contract a voc:SchemeContract ; voc:boundScheme tech:technology-types .
ex:hosting-contract a voc:SchemeContract ; voc:boundScheme tech:hosting-models .

ex:relational a elg:Condition ;
    elg:matchStrategy elg:HierarchicalMatch ; elg:wildcardSemantics elg:NoWildcard ;
    elg:constrainedByContract ex:technology-contract ;
    elg:requiredConcept tech:relational-database ;
    elg:excludedConcept tech:unsupported-relational .

ex:open-relational-exactly a elg:ExactCondition ;
    elg:matchStrategy elg:ExactMatch ; elg:wildcardSemantics elg:NoWildcard ;
    elg:constrainedByContract ex:technology-contract ;
    elg:requiredConcept tech:open-relational .

ex:open-or-in-house a elg:SetMembershipCondition ;
    elg:matchStrategy elg:SetMembership ; elg:wildcardSemantics elg:NoWildcard ;
    elg:constrainedByContract ex:technology-contract ;
    elg:requiredConcept tech:open-relational , tech:in-house-relational .

ex:not-unsupported a elg:Condition ;
    elg:matchStrategy elg:HierarchicalMatch ; elg:wildcardSemantics elg:NoWildcard ;
    elg:constrainedByContract ex:technology-contract ;
    elg:excludedConcept tech:unsupported-relational .

ex:not-relational a elg:Condition ;
    elg:matchStrategy elg:HierarchicalMatch ; elg:wildcardSemantics elg:NoWildcard ;
    elg:constrainedByContract ex:technology-contract ;
    elg:requiredConcept tech:relational-database ;
    elg:negated true .

ex:cloud-hosted a elg:Condition ;
    elg:matchStrategy elg:HierarchicalMatch ; elg:wildcardSemantics elg:NoWildcard ;
    elg:constrainedByContract ex:hosting-contract ;
    elg:requiredConcept tech:cloud .
"""

/// Invented assets, each typed by the property ex:runsOn or ex:hostedAs.
[<Literal>]
let assets =
    """
ex:asset-open ex:runsOn tech:open-relational .
ex:asset-in-house ex:runsOn tech:in-house-relational .
ex:asset-relational ex:runsOn tech:relational-database .
ex:asset-unsupported ex:runsOn tech:unsupported-relational .
ex:asset-unsupported-v1 ex:runsOn tech:unsupported-relational-v1 .
ex:asset-document ex:runsOn tech:document-database .
ex:asset-database ex:runsOn tech:database .
ex:asset-queue ex:runsOn tech:message-queue .
ex:asset-mainframe ex:runsOn tech:mainframe-file .
ex:asset-two ex:runsOn tech:open-relational , tech:document-database .
ex:asset-none ex:hostedAs tech:cloud .
ex:asset-hybrid ex:hostedAs tech:hybrid .
"""

/// Bindings of one contract by scope and time, and a contract whose one binding never applies.
[<Literal>]
let bindings =
    """
tech:scheme-a a voc:ConceptScheme . tech:scheme-b a voc:ConceptScheme .
tech:scheme-c a voc:ConceptScheme . tech:scheme-fallback a voc:ConceptScheme .
tech:shared a skos:Concept ; skos:inScheme tech:scheme-a , tech:scheme-b , tech:scheme-c , tech:scheme-fallback .

ex:emea a voc:BindingScope . ex:uk a voc:BindingScope . ex:apac a voc:BindingScope .

ex:regional-contract a voc:SchemeContract ; voc:boundScheme tech:scheme-fallback .

ex:binding-emea a voc:SchemeBinding ; voc:forContract ex:regional-contract ; voc:bindsScheme tech:scheme-a ;
    voc:bindingScope ex:emea ;
    fnd:hasTemporalScope [ a fnd:TemporalScope ; fnd:validFrom "2026-01-01T00:00:00Z"^^xsd:dateTime ] .

ex:binding-emea-uk a voc:SchemeBinding ; voc:forContract ex:regional-contract ; voc:bindsScheme tech:scheme-b ;
    voc:bindingScope ex:emea , ex:uk ;
    fnd:hasTemporalScope [ a fnd:TemporalScope ; fnd:validFrom "2026-01-01T00:00:00Z"^^xsd:dateTime ; fnd:validTo "2026-05-01T00:00:00Z"^^xsd:dateTime ] .

ex:binding-emea-later a voc:SchemeBinding ; voc:forContract ex:regional-contract ; voc:bindsScheme tech:scheme-c ;
    voc:bindingScope ex:emea ;
    fnd:hasTemporalScope [ a fnd:TemporalScope ; fnd:validFrom "2026-06-01T00:00:00Z"^^xsd:dateTime ] .

ex:binding-apac a voc:SchemeBinding ; voc:forContract ex:regional-contract ; voc:bindsScheme tech:scheme-a ;
    voc:bindingScope ex:apac ;
    fnd:hasTemporalScope [ a fnd:TemporalScope ; fnd:validFrom "2026-01-01T00:00:00Z"^^xsd:dateTime ] .

ex:apac-closed a voc:BindingClosure ; voc:closesBinding ex:binding-apac ; voc:closedAt "2026-04-01T00:00:00Z"^^xsd:dateTime .

ex:regional a elg:Condition ;
    elg:matchStrategy elg:HierarchicalMatch ;
    elg:constrainedByContract ex:regional-contract ;
    elg:requiredConcept tech:shared .

ex:unbound-contract a voc:SchemeContract .
ex:binding-future a voc:SchemeBinding ; voc:forContract ex:unbound-contract ; voc:bindsScheme tech:scheme-a ;
    fnd:hasTemporalScope [ a fnd:TemporalScope ; fnd:validFrom "2030-01-01T00:00:00Z"^^xsd:dateTime ] .

ex:unbound a elg:Condition ;
    elg:matchStrategy elg:HierarchicalMatch ;
    elg:constrainedByContract ex:unbound-contract ;
    elg:requiredConcept tech:shared .
"""

/// Links of skos:broader with one end outside a scheme, in a graph of their own. The plan ignores each and lists it (OB-KDR-007, addendum of 2026-12-06), so no decision above changes. The hosting models' only link is one of them, so that scheme is still read as flat.
[<Literal>]
let stray =
    """
tech:hybrid skos:broader tech:database .
tech:mainframe-file skos:broader tech:database .
tech:message-queue skos:broader tech:cloud .
"""

/// A scheme of its own whose members hold a cycle, c0 above c2 above c1 above c0, with c3 beneath c1 off the cycle. Its contract, conditions and assets are its own, so no decision above reads it. The hierarchical condition walks the links and is refused. The exact and the set condition have exclusions only, so they read the scheme and warn of the cycle.
[<Literal>]
let cyclic =
    """
cyc:cyclic-types a voc:ConceptScheme .
cyc:c0 a skos:Concept ; skos:inScheme cyc:cyclic-types ; skos:broader cyc:c2 .
cyc:c1 a skos:Concept ; skos:inScheme cyc:cyclic-types ; skos:broader cyc:c0 .
cyc:c2 a skos:Concept ; skos:inScheme cyc:cyclic-types ; skos:broader cyc:c1 .
cyc:c3 a skos:Concept ; skos:inScheme cyc:cyclic-types ; skos:broader cyc:c1 .
cyc:outside a skos:Concept .

ex:cyclic-contract a voc:SchemeContract ; voc:boundScheme cyc:cyclic-types .

ex:cyclic-hierarchical a elg:Condition ;
    elg:matchStrategy elg:HierarchicalMatch ; elg:wildcardSemantics elg:NoWildcard ;
    elg:constrainedByContract ex:cyclic-contract ;
    elg:excludedConcept cyc:c3 .

ex:cyclic-exact a elg:ExactCondition ;
    elg:matchStrategy elg:ExactMatch ; elg:wildcardSemantics elg:NoWildcard ;
    elg:constrainedByContract ex:cyclic-contract ;
    elg:excludedConcept cyc:c3 .

ex:cyclic-set a elg:SetMembershipCondition ;
    elg:matchStrategy elg:SetMembership ; elg:wildcardSemantics elg:NoWildcard ;
    elg:constrainedByContract ex:cyclic-contract ;
    elg:excludedConcept cyc:c3 .

ex:cyclic-on-cycle ex:cyclicAs cyc:c1 .
ex:cyclic-excluded ex:cyclicAs cyc:c3 .
ex:cyclic-outside ex:cyclicAs cyc:outside .
"""

/// Each part and the graph it is loaded into. The default graph holds the criteria.
let parts: (string option * string) list =
    [ Some "https://example.org/obrys/fixture/graph/vocabulary", vocabulary
      Some "https://example.org/obrys/fixture/graph/deployment", deployment
      None, criteria
      Some "https://example.org/obrys/fixture/graph/assets", assets
      Some "https://example.org/obrys/fixture/graph/bindings", bindings
      Some "https://example.org/obrys/fixture/graph/stray", stray
      Some "https://example.org/obrys/fixture/graph/cyclic", cyclic ]

/// A dataset holding every part.
let load () : Dataset =
    let dataset = Dataset.Create()

    for graph, text in parts do
        match loadTurtle dataset graph (prefixes + text) with
        | Ok() -> ()
        | Error failure -> failwithf "A fixture was refused: %A" failure

    dataset

// ---------------------------------------------------------------------------------------------- generated datasets

let private generated = "https://example.org/obrys/generated/"
let private elg = "https://www.nebularis.org/neuro-semantic/lattice/eligibility#"
let private voc = "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#"
let private fnd = "https://www.nebularis.org/neuro-semantic/lattice/foundation#"
let private skos = "http://www.w3.org/2004/02/skos/core#"
let private xsd = "http://www.w3.org/2001/XMLSchema#"

/// The condition every generated dataset is asked about.
let generatedCondition: Term = Iri(generated + "k0")

/// The scopes and the time a generated dataset's contract is resolved for.
let generatedScope: Term = Iri(generated + "e0")

/// A name in three spellings the engine may treat as one where our terms do not: as written, with the host in capitals, and with its first letter percent-encoded.
let private spelled (local: string) : Gen<Term> =
    Gen.frequency
        [ 6, Gen.constant (Iri(generated + local))
          1, Gen.constant (Iri("https://EXAMPLE.org/obrys/generated/" + local))
          1, Gen.constant (Iri(sprintf "%s%%%02x%s" generated (int local[0]) (local.Substring 1))) ]

/// A literal of a kind a reader converts, in spellings that differ in our terms and may not in the engine's.
let private literal: Gen<Term> =
    Gen.elements
        [ Literal("x", None, None)
          Literal("x", None, Some(xsd + "string"))
          Literal("x", Some "en", None)
          Literal("x", Some "EN", None)
          Literal("1", None, Some(xsd + "integer"))
          Literal("01", None, Some(xsd + "integer"))
          Literal("true", None, Some(xsd + "boolean")) ]

let private concept: Gen<Term> =
    Gen.frequency [ 8, Gen.elements [ "c0"; "c1"; "c2"; "c3"; "c4"; "c5" ] |> Gen.bind spelled; 1, Gen.elements [ Blank "n0"; Blank "n1" ]; 1, literal ]

let private scheme: Gen<Term> = Gen.frequency [ 8, Gen.elements [ "s0"; "s1" ] |> Gen.bind spelled; 1, literal ]
let private contract: Gen<Term> = Gen.elements [ "t0"; "t1" ] |> Gen.bind spelled

let private some (most: int) (values: Gen<'a>) : Gen<'a list> =
    gen {
        let! count = Gen.choose (0, most)
        return! Gen.listOfLength count values
    }

let private triple (subject: Term) (predicate: string) (object: Term) : Triple = { Subject = subject; Predicate = Iri predicate; Object = object }

/// The relation a generated condition may name instead of skos:broader. It is declared a sub-property of skos:broader in some datasets and not in others.
let private kind = generated + "kind"

/// The condition, in every strategy and defect a plan reads: no strategy or two, another wildcard policy, a missing contract, any number of concepts, a relation named or two, and a negation in several spellings.
let private conditionTriples: Gen<Triple list> =
    gen {
        let! strategies =
            Gen.frequency
                [ 8, Gen.elements [ "HierarchicalMatch"; "ExactMatch"; "SetMembership" ] |> Gen.map List.singleton
                  1, Gen.constant []
                  1, Gen.constant [ "HierarchicalMatch"; "SetMembership" ] ]

        let! wildcard = Gen.frequency [ 8, Gen.constant [ "NoWildcard" ]; 1, Gen.constant []; 1, Gen.constant [ "SingleDimensionWildcard" ] ]
        let! contracts = Gen.frequency [ 8, contract |> Gen.map List.singleton; 1, Gen.constant [] ]
        let! required = some 2 concept
        let! excluded = some 2 concept
        let! negated = Gen.frequency [ 4, Gen.constant []; 1, Gen.elements [ Literal("true", None, Some(xsd + "boolean")); Literal("false", None, Some(xsd + "boolean")); Literal("yes", None, None) ] |> Gen.map List.singleton ]
        let! relations = Gen.frequency [ 4, Gen.constant []; 3, Gen.constant [ Iri kind ]; 1, Gen.constant [ Iri(skos + "broader") ]; 1, Gen.constant [ Iri kind; Iri(skos + "broader") ] ]
        let! declared = Gen.elements [ true; true; false ]

        return
            [ yield! strategies |> List.map (fun name -> triple generatedCondition (elg + "matchStrategy") (Iri(elg + name)))
              yield! wildcard |> List.map (fun name -> triple generatedCondition (elg + "wildcardSemantics") (Iri(elg + name)))
              yield! contracts |> List.map (triple generatedCondition (elg + "constrainedByContract"))
              yield! required |> List.map (triple generatedCondition (elg + "requiredConcept"))
              yield! excluded |> List.map (triple generatedCondition (elg + "excludedConcept"))
              yield! negated |> List.map (triple generatedCondition (elg + "negated"))
              yield! relations |> List.map (triple generatedCondition (elg + "hierarchyRelation"))
              if declared then
                  triple (Iri kind) "http://www.w3.org/2000/01/rdf-schema#subPropertyOf" (Iri(skos + "broader")) ]
    }

/// A binding of a contract to a scheme, for a scope, from a day, and perhaps closed.
let private bindingTriples (index: int) : Gen<Triple list> =
    gen {
        let binding = Iri(sprintf "%sb%d" generated index)
        let period = Blank(sprintf "p%d" index)
        let! forContract = contract
        let! binds = scheme
        let! scope = Gen.elements [ generatedScope; Iri(generated + "e1") ]
        let! from = Gen.elements [ "2026-01-01T00:00:00Z"; "2026-06-01T00:00:00Z" ]
        let! closed = Gen.elements [ false; false; true ]

        return
            [ triple binding (voc + "forContract") forContract
              triple binding (voc + "bindsScheme") binds
              triple binding (voc + "bindingScope") scope
              triple binding (fnd + "hasTemporalScope") period
              triple period (fnd + "validFrom") (Literal(from, None, Some(xsd + "dateTime")))
              if closed then
                  triple (Iri(sprintf "%sclosure%d" generated index)) (voc + "closesBinding") binding
                  triple (Iri(sprintf "%sclosure%d" generated index)) (voc + "closedAt") (Literal("2026-02-01T00:00:00Z", None, Some(xsd + "dateTime"))) ]
    }

/// A dataset shaped as eligibility reads it, with every kind of term and spelling, each triple put in the default graph or one of three named ones, so one triple may sit in several: a condition, contracts with bound schemes and bindings, members, links of skos:broader or the named relation to any term, and noise.
let eligibilityShaped: Gen<(string option * Triple) list> =
    gen {
        let! condition = conditionTriples
        let! bound = some 2 (Gen.zip contract scheme |> Gen.map (fun (named, bound) -> triple named (voc + "boundScheme") bound))
        let! bindingCount = Gen.choose (0, 2)
        let! bound' = [ 0 .. bindingCount - 1 ] |> List.map bindingTriples |> Gen.sequenceToList
        let! members = some 10 (Gen.zip concept scheme |> Gen.map (fun (member', inScheme) -> triple member' (skos + "inScheme") inScheme))
        let! links = some 12 (Gen.zip3 concept (Gen.frequency [ 6, concept; 1, literal ]) (Gen.elements [ skos + "broader"; skos + "broader"; kind ]) |> Gen.map (fun (lower, upper, relation) -> triple lower relation upper))
        let! noise = some 4 (Gen.zip3 concept (Gen.elements [ skos + "inScheme"; skos + "broader"; elg + "requiredConcept"; generated + "p" ]) concept |> Gen.map (fun (s, p, o) -> triple s p o))
        let triples = condition @ bound @ List.concat bound' @ members @ links @ noise
        let! graphs = Gen.listOfLength (List.length triples) (Gen.elements [ None; Some(generated + "g1"); Some(generated + "g2"); Some(generated + "g3") ])
        let! twice = Gen.listOfLength (List.length triples) (Gen.elements [ None; None; None; Some(generated + "g1") ])

        return
            List.zip graphs triples
            @ (List.zip twice triples |> List.choose (fun (graph, again) -> graph |> Option.map (fun named -> Some named, again)))
    }

/// The seam of a dataset's plans, registered on first use, which counts them and never pauses one.
let countingSeam (dataset: Dataset) : PlanSeam =
    planSeams.GetValue(
        dataset,
        fun _ ->
            { Copied = new System.Threading.ManualResetEventSlim(false)
              Resume = new System.Threading.ManualResetEventSlim(true)
              LockHeldAtPause = false
              FromCopy = 0
              WithinHold = 0
              Rebuilt = 0 }
    )

/// A dataset holding triples, each in its graph.
let datasetOf (placed: (string option * Triple) list) : Dataset =
    let dataset = Dataset.Create()

    for graph, triples in placed |> List.groupBy fst do
        match addTriples dataset graph (triples |> List.map snd) with
        | Ok() -> ()
        | Error reason -> failwithf "The triples were refused: %s" reason

    dataset
