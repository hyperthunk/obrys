// SPDX-License-Identifier: MPL-2.0
/// The walk of a relation over asserted links, breadth first with a visited set. No reasoner is involved (OB-KDR-007, decision 7).
module internal Obrys.Eligibility.Walk

open System.Collections.Generic

let private isIri (term: Term) : bool =
    match term with
    | Iri _ -> true
    | _ -> false

/// Every node reached from the start by the step, the start included, each with the node it was first reached from. An object that is not an IRI is ignored. The next nodes are taken in sorted order, so the result depends on the links and never on the order a reader gives them in. It ends on a cycle.
let reach (step: Term -> Term list) (start: Term) : Map<Term, Term option> =
    // A hot path over hierarchies of real size, so the visited set and the queue are mutable and local, and only the map is returned.
    let reached = Dictionary<Term, Term option>()
    let pending = Queue<Term>()
    reached[start] <- None
    pending.Enqueue start

    while pending.Count > 0 do
        let current = pending.Dequeue()

        for next in step current |> List.filter isIri |> List.distinct |> List.sort do
            if not (reached.ContainsKey next) then
                reached[next] <- Some current
                pending.Enqueue next

    reached |> Seq.map (fun pair -> pair.Key, pair.Value) |> Map.ofSeq

/// The links on the path the walk took from its start to a node it reached, as pairs of a node and the next one, in order from the start. Empty for the start itself or a node not reached.
let path (reached: Map<Term, Term option>) (target: Term) : (Term * Term) list =
    let rec back (node: Term) (links: (Term * Term) list) =
        match Map.tryFind node reached with
        | Some(Some previous) -> back previous ((previous, node) :: links)
        | _ -> links

    back target []
