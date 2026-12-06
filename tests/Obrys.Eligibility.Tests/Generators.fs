// SPDX-License-Identifier: MPL-2.0
/// Generators of schemes, conditions, bindings and candidates over a sized domain, with a shrinker of our own (OB-KDR-005, decision 3).
///
/// A scheme has from none to a thousand members, drawn from FsCheck's size so that small schemes stay common and the large tier reaches 500 to 1,000. Its links are a random DAG. The members are shuffled and split into components, and each takes a number of parents from a distribution with a long tail among the members before it in its component, chosen uniformly, from the few just before it (long chains) or from the first few (wide, shallow fans). Some schemes then gain back links that close cycles of any length, a link to itself included, or join any two members. Outsiders, stray links through them and noise of the other relation are added in proportion to the scheme. Nothing here names a shape, and the shape a case has is computed from it (`Classes`).
module Obrys.Eligibility.Tests.Generators

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Eligibility
open Obrys.Eligibility.Tests.Model

// ---------------------------------------------------------------------------------------------- the run budget

/// A scheduled run multiplies every property's case count by the whole number in OBRYS_PROPERTY_SCALE, 1 when it is unset (OB-KDR-005).
let scale: int =
    match Environment.GetEnvironmentVariable "OBRYS_PROPERTY_SCALE" |> Option.ofObj |> Option.map Int32.TryParse with
    | Some(true, value) when value >= 1 -> value
    | _ -> 1

/// The tier of small to medium schemes: many cases, the size growing to 40, so a scheme has up to 400 members.
let propertyConfig = { FsCheckConfig.defaultConfig with maxTest = 200 * scale; startSize = 1; endSize = 40 }

/// The tier of large schemes: 16 cases at size 100, so a scheme has 500 to 1,000 members.
let largeConfig = { FsCheckConfig.defaultConfig with maxTest = 16 * scale; startSize = 100; endSize = 100 }

/// The size the large tier runs at.
let largeSize = 100

/// A property run in both tiers, as two tests of one list.
let testTiers (name: string) (arbitrary: Arbitrary<'a>) (property: 'a -> 'p) : Test =
    testList
        name
        [ testPropertyWithConfig propertyConfig "small to medium schemes" (Prop.forAll arbitrary property)
          testPropertyWithConfig largeConfig "large schemes" (Prop.forAll arbitrary property) ]

// ---------------------------------------------------------------------------------------------- counts

/// A whole number between two bounds, each order of magnitude about as likely as another.
let private logUniform (low: int) (high: int) : Gen<int> =
    if high <= low then
        Gen.constant low
    else
        Gen.choose (0, 10000)
        |> Gen.map (fun step -> int (Math.Round(float low * Math.Pow(float high / float low, float step / 10000.0))) |> max low |> min high)

/// The number of members, from FsCheck's size. Below size 100 it is log-uniform up to ten times the size, with a quarter of cases in the top half and a few empty schemes. At size 100, the large tier, it is 500 to 1,000.
let memberCount: Gen<int> =
    Gen.sized (fun size ->
        let ceiling = Math.Clamp(size * 10, 4, 1000)

        if size >= largeSize then
            Gen.choose (ceiling / 2, ceiling)
        else
            Gen.frequency [ 1, Gen.constant 0; 30, logUniform 1 ceiling; 9, Gen.choose (max 1 (ceiling / 2), ceiling) ])

/// A count with a long tail, mostly none or one.
let private longTail (most: int) : Gen<int> =
    Gen.frequency [ 3, Gen.constant 0; 5, Gen.constant 1; 3, Gen.choose (2, 3); 1, Gen.choose (4, max 4 most) ]

// ---------------------------------------------------------------------------------------------- the scheme

/// How a member chooses its parents among the members before it in its component.
type private Reach =
    | Uniform
    | Deep
    | Wide of width: int

/// How many parents a member takes.
type private Density =
    | Flat
    | Sparse
    | TreeLike
    | Multi
    | Dense

let private parentCount (density: Density) : Gen<int> =
    match density with
    | Flat -> Gen.constant 0
    | Sparse -> Gen.frequency [ 3, Gen.constant 0; 1, Gen.constant 1 ]
    | TreeLike -> Gen.frequency [ 1, Gen.constant 0; 12, Gen.constant 1; 1, Gen.constant 2 ]
    | Multi -> Gen.frequency [ 1, Gen.constant 0; 4, Gen.constant 1; 4, Gen.choose (2, 3); 1, Gen.choose (4, 8) ]
    | Dense -> Gen.frequency [ 2, Gen.choose (1, 4); 2, Gen.choose (5, 10); 1, Gen.choose (11, 30) ]

let private parentAt (reach: Reach) (position: int) : Gen<int> =
    match reach with
    | Uniform -> Gen.choose (0, position - 1)
    | Deep -> Gen.frequency [ 6, Gen.constant (position - 1); 3, Gen.choose (max 0 (position - 4), position - 1); 1, Gen.choose (0, position - 1) ]
    | Wide width -> Gen.choose (0, min (position - 1) (width - 1))

/// Links from each member to parents before it in its component, so they hold no cycle.
let private acyclicLinks (members: string list) : Gen<(string * string) list> =
    gen {
        let! order = Gen.shuffle members
        let count = Array.length order
        let! components = Gen.frequency [ 6, Gen.constant 1; 3, Gen.choose (2, max 2 (count / 16)); 1, Gen.choose (2, max 2 count) ]
        let! assigned = Gen.listOfLength count (Gen.choose (1, max 1 components))
        let! reach = Gen.frequency [ 2, Gen.constant Uniform; 1, Gen.constant Deep; 1, Gen.choose (1, 5) |> Gen.map Wide ]
        let! density = Gen.frequency [ 1, Gen.constant Flat; 2, Gen.constant Sparse; 4, Gen.constant TreeLike; 3, Gen.constant Multi; 1, Gen.constant Dense ]
        let! rootPercent = Gen.elements [ 0; 0; 3; 15; 40 ]

        let groups =
            Array.zip order (Array.ofList assigned) |> Array.groupBy snd |> Array.map (snd >> Array.map fst)

        let parentsOf (group: string array) (position: int) =
            gen {
                let! root = Gen.choose (1, 100)

                if root <= rootPercent then
                    return []
                else
                    let! wanted = parentCount density
                    let! picked = Gen.listOfLength (min wanted position) (parentAt reach position)
                    return picked |> List.distinct |> List.map (fun parent -> group[position], group[parent])
            }

        let! links =
            groups
            |> Array.toList
            |> List.collect (fun group -> [ for position in 1 .. group.Length - 1 -> parentsOf group position ])
            |> Gen.sequenceToList

        return List.concat links
    }

/// Links between members that may close cycles: a link from a concept at or above a member down to it, which puts each concept on the way on a cycle and is a link to itself where the two are one, or a link between any two members.
let private backLinks (members: string list) (links: (string * string) list) : Gen<(string * string) list> =
    match members with
    | [] -> Gen.constant []
    | _ ->
        let above = aboveOver links

        let closing =
            gen {
                let! lower = Gen.elements members
                let! upper = Gen.elements (Set.toList (above lower))
                return upper, lower
            }

        let selfLink = Gen.elements members |> Gen.map (fun concept -> concept, concept)
        let any = Gen.zip (Gen.elements members) (Gen.elements members)

        gen {
            let! count = Gen.frequency [ 4, Gen.constant 1; 2, Gen.choose (2, 4); 1, Gen.choose (5, max 5 (List.length members / 20)) ]
            let! made = Gen.listOfLength count (Gen.frequency [ 3, closing; 1, selfLink; 1, any ])
            return List.distinct made
        }

/// Links of the walked relation with an end outside the scheme: single links in each direction, links between two outsiders, routes from a member through one to four outsiders to a member, and routes from a member through outsiders down to a member beneath it, which close a cycle through them.
let private strayLinks (members: string list) (outsiders: string list) (above: string -> Set<string>) : Gen<(string * string) list> =
    match members, outsiders with
    | _, [] -> Gen.constant []
    | [], _ -> Gen.zip (Gen.elements outsiders) (Gen.elements outsiders) |> Gen.map List.singleton |> Gen.listOf |> Gen.map List.concat
    | _ ->
        let aMember = Gen.elements members
        let anOutsider = Gen.elements outsiders

        let route (first: string) (last: string) =
            gen {
                let! length = Gen.choose (1, 4)
                let! through = Gen.listOfLength length anOutsider
                return List.pairwise (first :: through @ [ last ])
            }

        let kinds =
            Gen.frequency
                [ 2, Gen.zip aMember anOutsider |> Gen.map List.singleton
                  2, Gen.zip anOutsider aMember |> Gen.map List.singleton
                  1, Gen.zip anOutsider anOutsider |> Gen.map List.singleton
                  2, gen {
                      let! first = aMember
                      let! last = aMember
                      return! route first last
                     }
                  1, gen {
                      let! lower = aMember
                      let! upper = Gen.elements (Set.toList (above lower))
                      return! route upper lower
                     } ]

        gen {
            let! count = Gen.frequency [ 3, Gen.constant 0; 3, Gen.choose (1, 4); 2, logUniform 1 (max 1 ((List.length members + List.length outsiders) / 2)) ]
            let! made = Gen.listOfLength count kinds
            return made |> List.concat |> List.distinct
        }

// ---------------------------------------------------------------------------------------------- the condition and the contract

let private scopePool = [ "s0"; "s1"; "s2"; "s3" ]

let private scopeSet: Gen<string list> = Gen.subListOf scopePool |> Gen.map List.ofSeq

/// A binding's scopes, small sets more often than large, so several bindings apply in one context and some tie.
let private bindingScopes: Gen<string list> =
    Gen.frequency [ 2, Gen.constant []; 3, Gen.elements scopePool |> Gen.map List.singleton; 2, scopeSet ]

let private bindingGen (index: int) : Gen<BindingCase> =
    gen {
        let! binds = Gen.frequency [ 8, Gen.constant (Some Ours); 4, Gen.constant (Some Theirs); 1, Gen.constant None ]
        let! from = Gen.choose (0, 60)
        let! until = Gen.frequency [ 1, Gen.constant None; 2, Gen.choose (1, 40) |> Gen.map (fun length -> Some(from + length)) ]
        let! period = Gen.frequency [ 9, Gen.constant (Some(from, until)); 1, Gen.constant None ]
        let! closures = Gen.frequency [ 4, Gen.constant 0; 1, Gen.constant 1; 1, Gen.constant 2 ] |> Gen.bind (fun count -> Gen.listOfLength count (Gen.choose (0, 90)))
        let! scopes = bindingScopes
        let! zone = Gen.elements [ 0; 120; -300; 330 ]

        return
            { Name = sprintf "b%d" index
              Binds = binds
              Period = period
              Closures = closures
              Scopes = scopes
              Zone = zone }
    }

/// The kinds of contract a case may have.
type ResolutionKind =
    /// No binding, and our scheme bound as the fallback.
    | Plain
    /// A binding that does not apply and no fallback.
    | Unresolvable
    /// Bindings with scopes, periods and closures, a fallback or none, and a context.
    | Bound

let private boundResolution: Gen<Resolution> =
    gen {
        let! count = Gen.frequency [ 1, Gen.constant 0; 4, Gen.choose (1, 2); 3, Gen.choose (3, 5); 1, Gen.choose (6, 9) ]
        let! bindings = List.init count bindingGen |> Gen.sequenceToList
        let! fallback = Gen.frequency [ 2, Gen.constant None; 3, Gen.constant (Some Ours); 1, Gen.constant (Some Theirs) ]
        let! day = Gen.choose (0, 90)
        let! scopes = Gen.frequency [ 1, scopeSet; 1, Gen.constant scopePool ]

        return
            { Bindings = bindings
              Fallback = fallback
              At = day
              Scopes = scopes }
    }

/// What a property needs of its cases, generated rather than filtered.
type Wanted =
    { Matchings: Matching list
      Walks: Walked list
      Negation: bool option
      Resolutions: ResolutionKind list
      /// The plan builds: no defect, a concept named, no cycle among the members where the condition walks, and a contract that refuses nothing.
      Builds: bool
      /// No back link, so the walked relation holds no cycle among our members.
      Acyclic: bool
      /// Some true for no link of the walked relation between two of our members, Some false for at least one.
      Flat: bool option
      RequiredMember: bool
      ExcludedMember: bool
      /// Some true for exclusions only, Some false for at least one required concept.
      ExclusionsOnly: bool option
      MinMembers: int }

/// Every case the generators make.
let anyCase: Wanted =
    { Matchings = [ ByEquality; ByMembership; ByHierarchy ]
      Walks = [ Broader; KindOf ]
      Negation = None
      Resolutions = [ Plain; Unresolvable; Bound ]
      Builds = false
      Acyclic = false
      Flat = None
      RequiredMember = false
      ExcludedMember = false
      ExclusionsOnly = None
      MinMembers = 0 }

/// Cases the plan builds.
let building: Wanted = { anyCase with Builds = true }

let private weighted (weights: ('a * int) list) (allowed: 'a list) : Gen<'a> =
    weights |> List.filter (fun (value, _) -> List.contains value allowed) |> List.map (fun (value, weight) -> weight, Gen.constant value) |> Gen.frequency

/// A case that has what the wanted record asks for.
let caseWhere (wanted: Wanted) : Gen<Case> =
    gen {
        let! drawn = memberCount
        let flat = wanted.Flat = Some true
        let least = max wanted.MinMembers (if wanted.Flat = Some false then 2 elif wanted.RequiredMember || wanted.ExcludedMember then 1 else 0)
        let count = max least drawn
        let members = List.init count (sprintf "c%d")
        let! matching = weighted [ ByEquality, 2; ByMembership, 1; ByHierarchy, 4 ] wanted.Matchings
        let! walked = weighted [ Broader, 1; KindOf, 1 ] wanted.Walks
        let! dag = if flat then Gen.constant [] else acyclicLinks members

        let dag =
            match wanted.Flat, dag, members with
            | Some false, [], first :: second :: _ -> [ second, first ]
            | _ -> dag

        let noCycle = flat || wanted.Acyclic || (wanted.Builds && matching = ByHierarchy)
        let! cyclic = if noCycle then Gen.constant false else Gen.frequency [ 3, Gen.constant false; 1, Gen.constant true ]
        let! back = if cyclic then backLinks members dag else Gen.constant []
        let links = List.distinct (dag @ back)
        let above = aboveOver links
        let below = aboveOver (links |> List.map (fun (lower, upper) -> upper, lower))

        let! outsiderCount = Gen.frequency [ 2, Gen.constant 0; 3, Gen.choose (1, 3); 2, Gen.choose (1, max 1 (count / 2)) ]
        let outsiders = List.init outsiderCount (sprintf "o%d")
        let named = members @ outsiders
        let! stray = strayLinks members outsiders above

        let! noiseCount = Gen.frequency [ 3, Gen.constant 0; 3, Gen.choose (1, 5); 2, logUniform 1 (max 1 (2 * count)) ]

        let! noise =
            match named with
            | [] -> Gen.constant []
            | _ -> Gen.listOfLength noiseCount (Gen.zip (Gen.elements named) (Gen.elements named)) |> Gen.map List.distinct

        // A concept related to an anchor in every way the hierarchy allows: the same, a parent, a child, any concept above or beneath it.
        let related (anchors: string list) =
            gen {
                let! anchor = Gen.elements anchors

                let near (found: Set<string>) =
                    match Set.toList (Set.remove anchor found) with
                    | [] -> Gen.constant anchor
                    | others -> Gen.elements others

                let parents = links |> List.filter (fun (lower, _) -> lower = anchor) |> List.map snd |> Set.ofList
                let children = links |> List.filter (fun (_, upper) -> upper = anchor) |> List.map fst |> Set.ofList

                return!
                    Gen.frequency
                        [ 1, Gen.constant anchor
                          2, near parents
                          2, near children
                          1, near (above anchor)
                          1, near (below anchor) ]
            }

        let pick (anchors: string list) =
            Gen.frequency
                [ if not (List.isEmpty members) then 6, Gen.elements members
                  if not (List.isEmpty outsiders) then 1, Gen.elements outsiders
                  if not (List.isEmpty anchors) then 3, related anchors
                  if List.isEmpty named then 1, Gen.constant "nowhere" ]

        let rec picks (left: int) (anchors: string list) (found: string list) =
            if left <= 0 then
                Gen.constant (List.distinct (List.rev found))
            else
                pick (anchors @ found) |> Gen.bind (fun next -> picks (left - 1) anchors (next :: found))

        let! requiredCount = if wanted.ExclusionsOnly = Some true then Gen.constant 0 else longTail 12
        let! required = picks requiredCount [] []
        let! excludedCount = longTail 12
        let! excluded = picks excludedCount required []

        let memberPick = if List.isEmpty members then pick [] else Gen.elements members

        let! required =
            if (wanted.RequiredMember && not (required |> List.exists (fun name -> List.contains name members))) || (wanted.ExclusionsOnly = Some false && List.isEmpty required) then
                memberPick |> Gen.map (fun added -> required @ [ added ] |> List.distinct)
            else
                Gen.constant required

        let! excluded =
            if (wanted.ExcludedMember && not (excluded |> List.exists (fun name -> List.contains name members))) || (wanted.ExclusionsOnly = Some true && List.isEmpty excluded) then
                memberPick |> Gen.map (fun added -> excluded @ [ added ] |> List.distinct)
            else
                Gen.constant excluded

        let! leaveEmpty = if wanted.Builds then Gen.constant false else Gen.frequency [ 4, Gen.constant false; 1, Gen.constant true ]

        let! required =
            if List.isEmpty required && List.isEmpty excluded && not leaveEmpty then memberPick |> Gen.map List.singleton else Gen.constant required

        let ofLinks (pairs: (string * string) list) = pairs |> List.collect (fun (lower, upper) -> [ lower; upper ])
        let namedByCondition = required @ excluded

        let candidate =
            Gen.frequency
                [ if not (List.isEmpty named) then 3, Gen.elements named
                  if not (List.isEmpty namedByCondition) then 2, Gen.elements namedByCondition
                  if not (List.isEmpty namedByCondition) then 2, related namedByCondition
                  if not (List.isEmpty back) then 1, Gen.elements (ofLinks back)
                  if not (List.isEmpty stray) then 1, Gen.elements (ofLinks stray)
                  if List.isEmpty named then 1, Gen.constant "nowhere" ]

        let! candidateCount = Gen.frequency [ 1, Gen.constant 0; 8, Gen.constant 1; 2, Gen.choose (2, 4) ]
        let! candidates = Gen.listOfLength candidateCount candidate
        let! repeated = Gen.frequency [ 6, Gen.constant false; 1, Gen.constant true ]
        let candidates = if repeated then candidates @ List.truncate 1 candidates else candidates

        let! negated =
            match wanted.Negation with
            | Some value -> Gen.constant value
            | None -> Gen.frequency [ 4, Gen.constant false; 1, Gen.constant true ]

        let! kind = weighted [ Plain, 5; Unresolvable, 1; Bound, 3 ] wanted.Resolutions

        let! resolution =
            match kind with
            | Plain -> Gen.choose (0, 90) |> Gen.map (fun day -> { plain with At = day })
            | Unresolvable -> Gen.constant unresolved
            | Bound when wanted.Builds ->
                // A cheap filter on the contract alone, which keeps about 93 in 100 of the contracts it is given.
                boundResolution |> Gen.filter (fun bound -> Result.isOk (resolveWith bound None))
            | Bound -> boundResolution

        let namesTheirs =
            resolution.Fallback = Some Theirs || resolution.Bindings |> List.exists (fun binding -> binding.Binds = Some Theirs)

        let! keptPercent = Gen.elements [ 0; 25; 50; 90; 100 ]
        let! kept = if namesTheirs then Gen.listOfLength count (Gen.choose (1, 100)) else Gen.constant []
        let theirs = List.zip (List.truncate (List.length kept) members) kept |> List.filter (fun (_, draw) -> draw <= keptPercent) |> List.map fst

        let! defect =
            if wanted.Builds then
                Gen.constant None
            else
                Gen.frequency
                    [ 10, Gen.constant None
                      1, Gen.elements [ NoStrategy; OtherStrategy; TwoStrategies; OtherWildcard; UndeclaredRelation; NoContractNamed; UnreadableNegation; UnzonedBinding ] |> Gen.map Some ]

        return
            { Members = members
              TheirMembers = theirs
              Outsiders = outsiders
              Links = links
              Stray = stray
              Noise = noise
              Matching = matching
              Walked = walked
              Required = required
              Excluded = excluded
              Candidates = candidates
              Negated = negated
              Resolution = resolution
              Defect = defect }
    }

/// Every case.
let caseGen: Gen<Case> = caseWhere anyCase

// ---------------------------------------------------------------------------------------------- the shrinker

let private without (index: int) (items: 'a list) : 'a list =
    items |> List.indexed |> List.filter (fun (at, _) -> at <> index) |> List.map snd

/// A list cut into a number of runs of about equal length, in order.
let private runs (parts: int) (items: 'a list) : 'a list list =
    let length = List.length items
    let size = max 1 ((length + parts - 1) / parts)
    items |> List.chunkBySize size

/// The case with these concepts removed from everything that names them.
let removeConcepts (case: Case) (names: Set<string>) : Case =
    let keep (items: string list) = items |> List.filter (names.Contains >> not)
    let keepLinks (items: (string * string) list) = items |> List.filter (fun (lower, upper) -> not (names.Contains lower || names.Contains upper))

    { case with
        Members = keep case.Members
        TheirMembers = keep case.TheirMembers
        Outsiders = keep case.Outsiders
        Links = keepLinks case.Links
        Stray = keepLinks case.Stray
        Noise = keepLinks case.Noise
        Required = keep case.Required
        Excluded = keep case.Excluded
        Candidates = keep case.Candidates }

/// The connected components of our members by the walked relation's links among them, largest first.
let components (case: Case) : Set<string> list =
    let neighbours =
        case.Links
        |> List.collect (fun (lower, upper) -> [ lower, upper; upper, lower ])
        |> List.groupBy fst
        |> List.map (fun (concept, group) -> concept, group |> List.map snd)
        |> Map.ofList

    let rec spread (found: Set<string>) (frontier: string list) =
        match frontier with
        | [] -> found
        | next :: rest ->
            let fresh = Map.tryFind next neighbours |> Option.defaultValue [] |> List.filter (found.Contains >> not) |> List.distinct
            spread (Set.union found (Set.ofList fresh)) (fresh @ rest)

    case.Members
    |> List.fold
        (fun (seen: Set<string>, found: Set<string> list) concept ->
            if seen.Contains concept then
                seen, found
            else
                let reached = spread (Set.singleton concept) [ concept ]
                Set.union seen reached, reached :: found)
        (Set.empty, [])
    |> snd
    |> List.sortByDescending Set.count

/// The case with these members contracted. Each leaves everything that names it, as `removeConcepts` has it, and each link of the walked relation into one of them is joined to every concept outside them that the links reach through them, so what lies above each concept that remains is unchanged. A cycle through them stays a cycle, a link to itself where it closed through them alone. Stray and noise links that touch them are dropped.
let contractConcepts (case: Case) (names: Set<string>) : Case =
    let upward = case.Links |> List.groupBy fst |> Map.ofList |> Map.map (fun _ links -> links |> List.map snd)

    let beyond (start: string) : string list =
        let rec spread (seen: Set<string>) (frontier: string list) (found: string list) =
            match frontier with
            | [] -> found
            | next :: rest ->
                let uppers = Map.tryFind next upward |> Option.defaultValue []
                let inside = uppers |> List.filter (fun upper -> names.Contains upper && not (seen.Contains upper))
                let outside = uppers |> List.filter (names.Contains >> not)
                spread (Set.union seen (Set.ofList inside)) (inside @ rest) (outside @ found)

        spread (Set.singleton start) [ start ] [] |> List.distinct

    let joined =
        case.Links
        |> List.filter (fun (lower, upper) -> not (names.Contains lower) && names.Contains upper)
        |> List.collect (fun (lower, upper) -> beyond upper |> List.map (fun top -> lower, top))

    let removed = removeConcepts case names
    { removed with Links = List.distinct (removed.Links @ joined) }

/// The members the condition and the question name nowhere with a link of the walked relation to a member and one from a member, neither to itself, in the order of the members. Contracting one joins each concept beneath it to each above it.
let contractible (case: Case) : string list =
    let named = case.Required @ case.Excluded @ case.Candidates |> Set.ofList
    let proper = case.Links |> List.filter (fun (lower, upper) -> lower <> upper)
    let lowers = proper |> List.map fst |> Set.ofList
    let uppers = proper |> List.map snd |> Set.ofList
    case.Members |> List.filter (fun concept -> not (named.Contains concept) && lowers.Contains concept && uppers.Contains concept)

/// The runs of a chain among our members, each a list of members from the lowest up, longest first. A member is in a run when the condition and the question name it nowhere and it has exactly one link of the walked relation to a member and exactly one from a member, neither to itself, so contracting it joins its neighbours and changes nothing else.
let chainRuns (case: Case) : string list list =
    let named = case.Required @ case.Excluded @ case.Candidates |> Set.ofList
    let proper = case.Links |> List.filter (fun (lower, upper) -> lower <> upper)
    let parents = proper |> List.groupBy fst |> Map.ofList |> Map.map (fun _ links -> links |> List.map snd)
    let children = proper |> List.groupBy snd |> Map.ofList |> Map.map (fun _ links -> links |> List.map fst)
    let one (table: Map<string, string list>) (concept: string) = match Map.tryFind concept table with Some [ single ] -> Some single | _ -> None

    let interior =
        case.Members
        |> List.filter (fun concept -> not (named.Contains concept) && Option.isSome (one parents concept) && Option.isSome (one children concept))
        |> Set.ofList

    let rec climb (concept: string) (run: string list) =
        match one parents concept with
        | Some upper when interior.Contains upper && not (List.contains upper run) -> climb upper (upper :: run)
        | _ -> List.rev run

    interior
    |> Set.toList
    |> List.filter (fun concept -> one children concept |> Option.forall (interior.Contains >> not))
    |> List.map (fun lowest -> climb lowest [ lowest ])
    |> List.sortByDescending List.length

/// The shrinker removes candidates first, then concepts, then links, then the rest, so a failure is reported as a short case. In each group it first drops a large part at once, a half, a quarter, an eighth or a sixteenth of the members, a whole component, every outsider, every noise or stray link, half the links, and only then single items, so a failure on a scheme of a thousand members shrinks in tens of steps. Between the large drops and the single removals it contracts chains, a half of the middle of a run, then a quarter and on down to one member, joining the neighbours, so a failure that needs a long chain keeps the chain and loses its length (TD-12). A concept is not removed where that would leave a condition that named a concept with none. With `contracting` false it leaves out the contraction, so a test can show what the contraction adds.
let shrinkCaseWith (contracting: bool) (case: Case) : Case seq =
    let named (found: Case) = not (List.isEmpty found.Required && List.isEmpty found.Excluded)
    let keeps (smaller: Case) = named smaller || not (named case)
    let dropping (names: string list) = removeConcepts case (Set.ofList names)

    seq {
        if List.length case.Candidates > 1 then
            yield { case with Candidates = List.truncate 1 case.Candidates }

        for index in 0 .. case.Candidates.Length - 1 do
            yield { case with Candidates = without index case.Candidates }

        let large =
            seq {
                for parts in [ 2; 4; 8; 16 ] do
                    if List.length case.Members >= 2 * parts then
                        yield! runs parts case.Members

                let parts = components case

                if List.length parts > 1 then
                    // Every member linked to no other at once, and then all but one component, since a single removal moves the even sample of members a large case is asked about.
                    let unlinked = parts |> List.filter (fun part -> part.Count = 1) |> List.collect Set.toList

                    if not (List.isEmpty unlinked) then
                        yield unlinked

                    for kept in parts |> List.truncate 8 do
                        yield case.Members |> List.filter (kept.Contains >> not)

                    yield! parts |> List.truncate 8 |> List.map Set.toList

                if not (List.isEmpty case.Outsiders) then
                    yield case.Outsiders

                    if List.length case.Outsiders >= 4 then
                        yield! runs 2 case.Outsiders
            }

        for names in large do
            let smaller = dropping names

            if keeps smaller then
                yield smaller

        for run in (if contracting then chainRuns case |> List.truncate 8 else []) do
            let length = List.length run
            let counts = List.unfold (fun count -> if count >= 1 then Some(count, count / 2) else None) (max 1 (length / 2))

            for count in counts do
                yield contractConcepts case (run |> List.skip ((length - count) / 2) |> List.truncate count |> Set.ofList)

        for name in (if contracting then contractible case |> List.rev else []) do
            yield contractConcepts case (Set.singleton name)

        for name in case.Outsiders @ List.rev case.Members do
            let smaller = dropping [ name ]

            if keeps smaller then
                yield smaller

        if not (List.isEmpty case.Noise) then
            yield { case with Noise = [] }

        if not (List.isEmpty case.Stray) then
            yield { case with Stray = [] }

        for parts in [ 2; 4; 8 ] do
            if List.length case.Links >= 2 * parts then
                for part in runs parts case.Links do
                    yield { case with Links = case.Links |> List.except part }

        if List.length case.Stray >= 4 then
            for part in runs 2 case.Stray do
                yield { case with Stray = case.Stray |> List.except part }

        if List.length case.Noise >= 4 then
            for part in runs 2 case.Noise do
                yield { case with Noise = case.Noise |> List.except part }

        for index in 0 .. case.Links.Length - 1 do
            yield { case with Links = without index case.Links }

        for index in 0 .. case.Stray.Length - 1 do
            yield { case with Stray = without index case.Stray }

        for index in 0 .. case.Noise.Length - 1 do
            yield { case with Noise = without index case.Noise }

        if Option.isSome case.Defect then
            yield { case with Defect = None }

        if not (List.isEmpty case.Resolution.Bindings) then
            yield { case with Resolution = { case.Resolution with Bindings = [] } }

            for index in 0 .. case.Resolution.Bindings.Length - 1 do
                yield { case with Resolution = { case.Resolution with Bindings = without index case.Resolution.Bindings } }

        for index in 0 .. case.Resolution.Scopes.Length - 1 do
            yield { case with Resolution = { case.Resolution with Scopes = without index case.Resolution.Scopes } }

        if not (List.isEmpty case.TheirMembers) then
            yield { case with TheirMembers = [] }

        for index in 0 .. case.Required.Length - 1 do
            let smaller = { case with Required = without index case.Required }

            if keeps smaller then
                yield smaller

        for index in 0 .. case.Excluded.Length - 1 do
            let smaller = { case with Excluded = without index case.Excluded }

            if keeps smaller then
                yield smaller

        if case.Negated then
            yield { case with Negated = false }
    }

/// The shrinker, contracting chains.
let shrinkCase (case: Case) : Case seq = shrinkCaseWith true case

/// Cases that have what the wanted record asks for, shrunk by our own shrinker.
let caseArbWhere (wanted: Wanted) : Arbitrary<Case> = Arb.fromGenShrink (caseWhere wanted, shrinkCase)

/// Every case, shrunk by our own shrinker.
let caseArb: Arbitrary<Case> = caseArbWhere anyCase

/// A case, a permutation of its graph's facts with some of them repeated, and a permutation of its candidates. It shrinks by the case, keeping the order of the facts that remain and putting any new fact last.
let permutedArb: Arbitrary<Case * Fact list * string list> =
    let shrink (case: Case, permuted: Fact list, candidates: string list) =
        shrinkCase case
        |> Seq.map (fun smaller ->
            let facts = graphOf smaller
            let kept = Set.ofList facts
            let placed = permuted |> List.filter kept.Contains
            let added = facts |> List.filter (fun found -> not (List.contains found placed))
            let offered = candidates |> List.filter (fun value -> List.contains value smaller.Candidates)
            smaller, placed @ added, offered @ (smaller.Candidates |> List.filter (fun value -> not (List.contains value offered))))

    Arb.fromGenShrink (
        gen {
            let! case = caseGen
            let facts = graphOf case
            let! repeated = Gen.subListOf facts
            let! shuffled = Gen.shuffle (facts @ List.ofSeq repeated)
            let! candidates = Gen.shuffle case.Candidates
            return case, List.ofArray shuffled, List.ofArray candidates
        },
        shrink
    )

/// A case and the same case with one link of the walked relation added between two members, from a concept at or above a member down to it, so the second holds a cycle among the members and the first need not. It shrinks by the first case, keeping the link where both its ends remain.
let cycleAddedArb (cases: Gen<Case>) : Arbitrary<Case * Case> =
    let shrink (acyclic: Case, cyclic: Case) =
        match List.tryLast cyclic.Links with
        | None -> Seq.empty
        | Some(upper, lower) ->
            shrinkCase acyclic
            |> Seq.filter (fun smaller -> List.contains upper smaller.Members && List.contains lower smaller.Members)
            |> Seq.map (fun smaller -> smaller, { smaller with Links = smaller.Links @ [ upper, lower ] })

    Arb.fromGenShrink (
        gen {
            let! case = cases
            let! lower = Gen.elements case.Members
            let! upper = Gen.elements (Set.toList (up case lower))
            return case, { case with Links = case.Links @ [ upper, lower ] }
        },
        shrink
    )

/// Shrinks a case and the same case with a component added. The component shrinks first, by halves and then by single concepts, and then the case, keeping the component whole.
let private shrinkWithComponent (case: Case, larger: Case) : (Case * Case) seq =
    let fresh = (larger.Members @ larger.Outsiders) |> List.filter (fun name -> not (List.contains name (case.Members @ case.Outsiders)))
    let freshMembers = larger.Members |> List.filter (fun name -> List.contains name fresh)
    let freshOutsiders = larger.Outsiders |> List.filter (fun name -> List.contains name fresh)
    let added (from: (string * string) list) (base': (string * string) list) = from |> List.filter (fun link -> not (List.contains link base'))

    let rebuilt (smaller: Case) =
        { smaller with
            Members = smaller.Members @ freshMembers
            Outsiders = smaller.Outsiders @ freshOutsiders
            Links = smaller.Links @ added larger.Links case.Links
            Stray = smaller.Stray @ added larger.Stray case.Stray
            Noise = smaller.Noise @ added larger.Noise case.Noise }

    seq {
        if List.length fresh >= 2 then
            for part in runs 2 fresh do
                if List.length part < List.length fresh then
                    yield case, removeConcepts larger (Set.ofList part)

        if List.length fresh > 1 then
            for name in fresh do
                yield case, removeConcepts larger (Set.singleton name)

        for smaller in shrinkCase case do
            yield smaller, rebuilt smaller
    }

/// A case the plan builds over our scheme, and the same case with a component added that is unrelated to it, of new members joined to each other and to nothing of the case, with stray links and noise among themselves and new outsiders. Under hierarchical match over a scheme with no link among its members the new component has none either, since a first link would change L14's answer for the whole scheme.
let unrelatedComponentArb: Arbitrary<Case * Case> =
    Arb.fromGenShrink (
        gen {
            let! case = caseWhere { building with Resolutions = [ Plain ] }
            let! size = memberCount |> Gen.map (max 1)
            let fresh = List.init size (sprintf "x%d")
            let! extraOutsiders = Gen.choose (0, 3) |> Gen.map (fun count -> List.init count (sprintf "y%d"))
            let flat = case.Matching = ByHierarchy && List.isEmpty (within case)
            let! links = if flat then Gen.constant [] else acyclicLinks fresh
            let! stray = strayLinks fresh extraOutsiders (aboveOver links)
            let named = fresh @ extraOutsiders
            let! noiseCount = Gen.choose (0, 6)
            let! noise = Gen.listOfLength noiseCount (Gen.zip (Gen.elements named) (Gen.elements named))

            let larger =
                { case with
                    Members = case.Members @ fresh
                    Outsiders = case.Outsiders @ extraOutsiders
                    Links = case.Links @ links
                    Stray = case.Stray @ stray
                    Noise = case.Noise @ List.distinct noise }

            return case, larger
        },
        shrinkWithComponent
    )

// ---------------------------------------------------------------------------------------------- classes

/// The classes a case falls into, computed from the case and never from how it was generated: the size band of our scheme, its structure by the walked relation among our members, its depth band, and whether it has stray routes, several components, outsiders and noise.
module Classes =

    let sizeBand (count: int) : string =
        if count <= 1 then "members 0-1"
        elif count <= 7 then "members 2-7"
        elif count <= 31 then "members 8-31"
        elif count <= 127 then "members 32-127"
        elif count <= 499 then "members 128-499"
        else "members 500-1000"

    let sizeBands = [ "members 0-1"; "members 2-7"; "members 8-31"; "members 32-127"; "members 128-499"; "members 500-1000" ]

    /// The links of the walked relation between two of our members.
    let ours (case: Case) : (string * string) list =
        let members = Set.ofList case.Members
        case.Links @ case.Stray |> List.filter (fun (lower, upper) -> members.Contains lower && members.Contains upper)

    let structure (case: Case) : string =
        let links = ours case

        match List.length (cyclicComponents links) with
        | 0 when List.isEmpty links -> "flat"
        | 0 when links |> List.countBy fst |> List.forall (fun (_, parents) -> parents <= 1) -> "forest"
        | 0 -> "DAG with several parents"
        | 1 -> "cyclic, one cyclic component"
        | _ -> "cyclic, several cyclic components"

    let structures = [ "flat"; "forest"; "DAG with several parents"; "cyclic, one cyclic component"; "cyclic, several cyclic components" ]

    /// The most links on a path upward from a member, cutting each link that closes a cycle on the way.
    let depth (case: Case) : int =
        let parents = ours case |> List.groupBy fst |> List.map (fun (lower, group) -> lower, group |> List.map snd) |> Map.ofList
        // A memo of each member's depth over up to a thousand members, local to this function.
        let known = Collections.Generic.Dictionary<string, int>()

        let rec height (onPath: Set<string>) (concept: string) : int =
            match known.TryGetValue concept with
            | true, found -> found
            | _ ->
                let path = Set.add concept onPath

                let found =
                    Map.tryFind concept parents
                    |> Option.defaultValue []
                    |> List.filter (path.Contains >> not)
                    |> List.map (fun parent -> 1 + height path parent)
                    |> List.fold max 0

                known[concept] <- found
                found

        case.Members |> List.map (height Set.empty) |> List.fold max 0

    let depthBand (found: int) : string =
        if found = 0 then "depth 0"
        elif found <= 2 then "depth 1-2"
        elif found <= 9 then "depth 3-9"
        elif found <= 49 then "depth 10-49"
        else "depth 50 or more"

    let depthBands = [ "depth 0"; "depth 1-2"; "depth 3-9"; "depth 10-49"; "depth 50 or more" ]

    /// Whether a stray route leads from one member through one or more outsiders to a member.
    let strayRoute (case: Case) : bool =
        let members = Set.ofList case.Members
        let outsiders = Set.ofList case.Outsiders
        let throughOutsiders = case.Stray |> List.filter (fun (lower, upper) -> outsiders.Contains lower && outsiders.Contains upper)
        let reach = aboveOver throughOutsiders
        let entries = case.Stray |> List.filter (fun (lower, upper) -> members.Contains lower && outsiders.Contains upper) |> List.map snd
        let exits = case.Stray |> List.filter (fun (lower, upper) -> outsiders.Contains lower && members.Contains upper) |> List.map fst |> Set.ofList
        entries |> List.exists (fun entry -> not (Set.isEmpty (Set.intersect (reach entry) exits)))

    /// The classes of a case, each a label.
    let labels (case: Case) : string list =
        [ sizeBand (List.length case.Members)
          structure case
          depthBand (depth case)
          if strayRoute case then "a route through outsiders"
          if not (List.isEmpty case.Stray) then "stray links"
          if components case |> List.filter (fun found -> found.Count > 1) |> List.length > 1 then "several linked components"
          if not (List.isEmpty case.Noise) then "noise"
          sprintf "strategy %s" (strategyName case.Matching)
          if case.Negated then "negated"
          if not (List.isEmpty case.Resolution.Bindings) then "bindings" ]

/// Labels a property with the classes of its case, so each property reports the distribution it ran over.
let classified (case: Case) (property: 'p) : Property =
    Classes.labels case |> List.fold (fun found label -> Prop.classify true label found) (Prop.ofTestable property)
