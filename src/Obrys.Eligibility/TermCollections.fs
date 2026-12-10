// SPDX-License-Identifier: MPL-2.0
namespace Obrys.Eligibility

open System
open System.Collections.Frozen
open System.Collections.Generic

/// The equality and hash of a term in the collections below, F#'s structural equality as the compiler generates it for `Term`, which compares the case and then each string ordinally. Two terms are equal by it exactly when `compare` gives zero, the equality `Set<Term>` and `Map<Term, _>` used, as a property in the tests shows.
module internal TermKey =

    let comparer: IEqualityComparer<Term> = EqualityComparer<Term>.Default

    /// A hash spread over its bits, so that a sum of hashes is unlikely to cancel. Fixed, so it depends on the term alone.
    let spread (hash: int) : int =
        let mixed = uint32 hash * 0x9E3779B1u
        int (mixed ^^^ (mixed >>> 15))

/// A set of terms built once from a sequence and never changed, for a plan's members. A lookup hashes the term once, where `Set<Term>` compares it at each level of a tree.
///
/// Equality and hash are by content, so a set equals a set of the same terms built in any order, with or without duplicates, and comparison orders sets as `Set<Term>` does. Every field is written by the constructor and never after, nothing is cached later, and a frozen set is safe for any number of concurrent readers, so any number of threads may read one at once.
[<Sealed>]
type internal TermSet private (items: FrozenSet<Term>, hash: int) =

    /// Whether the term is in the set.
    member _.Contains(term: Term) : bool = items.Contains term

    member _.Count: int = items.Count

    member private _.Items: FrozenSet<Term> = items

    member private _.Hash: int = hash

    /// The terms in the order of `compare`, for comparison and printing only, so neither is on a hot path.
    member private _.Sorted: Term array = Seq.toArray items.Items |> Array.sort

    /// A set of the terms, each once.
    static member Of(terms: Term seq) : TermSet =
        let items = terms.ToFrozenSet TermKey.comparer
        // Once a build over up to a million members, so the sum is a local accumulator.
        let mutable sum = 0

        for item in items.Items do
            sum <- sum + TermKey.spread (TermKey.comparer.GetHashCode item)

        TermSet(items, HashCode.Combine(sum, items.Count))

    override this.Equals(other: obj | null) =
        match other with
        | :? TermSet as set -> Object.ReferenceEquals(this, set) || (set.Count = items.Count && set.Hash = hash && items.Items |> Seq.forall set.Items.Contains)
        | _ -> false

    override _.GetHashCode() = hash

    override this.ToString() = sprintf "TermSet %A" (List.ofArray this.Sorted)

    interface IComparable with
        member this.CompareTo(other: obj | null) =
            match other with
            | :? TermSet as set -> Seq.compareWith compare this.Sorted set.Sorted
            | _ -> invalidArg "other" "A term set is compared only with a term set."

/// A map from terms to values built once from a sequence and never changed, for a plan's links. Where a key repeats, its last value wins, as in `Map.ofSeq`. A lookup gives a value option, so a hit allocates nothing.
///
/// Equality and hash are by content, keys by `TermKey` and values by F#'s structural equality as `Map` takes it, and comparison orders maps as `Map<Term, _>` does. It is safe for concurrent readers for the reasons `TermSet` gives.
[<Sealed>]
type internal TermMap<'V> private (entries: FrozenDictionary<Term, 'V>, hash: int) =

    /// The value of the key, if it has one.
    member _.TryFind(key: Term) : 'V voption =
        match entries.TryGetValue key with
        | true, value -> ValueSome value
        | _ -> ValueNone

    member _.Count: int = entries.Count

    member private _.Entries: FrozenDictionary<Term, 'V> = entries

    member private _.Hash: int = hash

    /// The entries in the order of their keys by `compare`, for comparison and printing only.
    member private _.Sorted: KeyValuePair<Term, 'V> array = Seq.toArray entries |> Array.sortWith (fun one other -> compare one.Key other.Key)

    /// A map of the pairs, the last value winning for a key that repeats.
    static member Of(pairs: (Term * 'V) seq) : TermMap<'V> =
        // A build over up to a million keys, so the dictionary is filled in place and frozen before anyone sees it.
        let last = Dictionary<Term, 'V>(TermKey.comparer)

        for key, value in pairs do
            last[key] <- value

        let entries = last.ToFrozenDictionary TermKey.comparer
        let mutable sum = 0

        for pair in entries do
            sum <- sum + TermKey.spread (HashCode.Combine(TermKey.comparer.GetHashCode pair.Key, Unchecked.hash pair.Value))

        TermMap(entries, HashCode.Combine(sum, entries.Count))

    override this.Equals(other: obj | null) =
        match other with
        | :? TermMap<'V> as map ->
            Object.ReferenceEquals(this, map)
            || (map.Count = entries.Count
                && map.Hash = hash
                && entries
                   |> Seq.forall (fun pair ->
                       match map.Entries.TryGetValue pair.Key with
                       | true, value -> Unchecked.equals pair.Value value
                       | _ -> false))
        | _ -> false

    override _.GetHashCode() = hash

    override this.ToString() = sprintf "TermMap %A" (this.Sorted |> Array.map (fun pair -> pair.Key, pair.Value) |> List.ofArray)

    interface IComparable with
        member this.CompareTo(other: obj | null) =
            match other with
            | :? TermMap<'V> as map ->
                Seq.compareWith
                    (fun (one: KeyValuePair<Term, 'V>) (two: KeyValuePair<Term, 'V>) ->
                        match compare one.Key two.Key with
                        | 0 -> Unchecked.compare one.Value two.Value
                        | order -> order)
                    this.Sorted
                    map.Sorted
            | _ -> invalidArg "other" "A term map is compared only with a term map."

[<RequireQualifiedAccess>]
module internal TermSet =

    let ofSeq (terms: Term seq) : TermSet = TermSet.Of terms

    let contains (term: Term) (set: TermSet) : bool = set.Contains term

    let count (set: TermSet) : int = set.Count

[<RequireQualifiedAccess>]
module internal TermMap =

    let ofSeq (pairs: (Term * 'V) seq) : TermMap<'V> = TermMap.Of pairs

    let tryFind (key: Term) (map: TermMap<'V>) : 'V voption = map.TryFind key

    let count (map: TermMap<'V>) : int = map.Count
