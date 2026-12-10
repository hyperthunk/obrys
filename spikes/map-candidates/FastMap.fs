// SPDX-License-Identifier: MPL-2.0
/// The one module of ours in front of a persistent hash map and set, as Obrys would hold one if it took the library on. Nothing outside it names a type or a function of the library, so the implementation behind it can change without touching a caller. A lookup gives a value option, so a hit allocates nothing.
namespace MapCandidates

open System.Collections.Generic
open FSharp.HashCollections

/// A persistent map hashed by the key's structural equality. `add` gives a new map and leaves the one given as it was, so a map can be read by many threads at once.
[<Struct>]
type FastMap<'K, 'V when 'K: equality> = private { Inner: HashMap<'K, 'V> }

/// A persistent set hashed by the element's structural equality.
[<Struct>]
type FastSet<'T when 'T: equality> = private { Items: HashSet<'T> }

[<RequireQualifiedAccess>]
module FastMap =
    let empty<'K, 'V when 'K: equality> : FastMap<'K, 'V> = { Inner = HashMap.empty }
    let add (key: 'K) (value: 'V) (map: FastMap<'K, 'V>) : FastMap<'K, 'V> = { Inner = HashMap.add key value map.Inner }
    let remove (key: 'K) (map: FastMap<'K, 'V>) : FastMap<'K, 'V> = { Inner = HashMap.remove key map.Inner }
    let tryFind (key: 'K) (map: FastMap<'K, 'V>) : 'V voption = HashMap.tryFind key map.Inner
    let containsKey (key: 'K) (map: FastMap<'K, 'V>) : bool = HashMap.containsKey key map.Inner
    let count (map: FastMap<'K, 'V>) : int = HashMap.count map.Inner
    let ofSeq (pairs: ('K * 'V) seq) : FastMap<'K, 'V> = { Inner = pairs |> Seq.map KeyValuePair.Create |> HashMap.ofSeq }
    let toSeq (map: FastMap<'K, 'V>) : ('K * 'V) seq = HashMap.toSeq map.Inner |> Seq.map (fun struct (key, value) -> key, value)

[<RequireQualifiedAccess>]
module FastSet =
    let empty<'T when 'T: equality> : FastSet<'T> = { Items = HashSet.empty }
    let add (item: 'T) (set: FastSet<'T>) : FastSet<'T> = { Items = HashSet.add item set.Items }
    let remove (item: 'T) (set: FastSet<'T>) : FastSet<'T> = { Items = HashSet.remove item set.Items }
    let contains (item: 'T) (set: FastSet<'T>) : bool = HashSet.contains item set.Items
    let count (set: FastSet<'T>) : int = HashSet.count set.Items
    let ofSeq (items: 'T seq) : FastSet<'T> = { Items = HashSet.ofSeq items }
