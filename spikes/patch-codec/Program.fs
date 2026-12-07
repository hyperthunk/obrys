// SPDX-License-Identifier: MPL-2.0
/// What the log's patch costs to write and to read as built in OB-3c1, at 5,000 and 500,000 quads. For each size the program makes the quads, then times making the patch (acceptance of each quad and the sort), writing its text, taking its digest and reading the text back, and at 5,000 quads gzip and its reverse as an entry stores them. Every run checks its result, and a wrong one stops the program. Times are printed, never judged.
module internal PatchCodec.Program

open System
open System.Diagnostics
open System.Text
open Obrys.Store
open Obrys.Store.SparqlEngine
open Obrys.Store.Log

let ok (what: string) (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error failure -> failwithf "%s failed: %A" what failure

let ns = "https://example.org/obrys/spike/"
let xsd = "http://www.w3.org/2001/XMLSchema#"

/// Quads of the mix a vocabulary and its instruments hold, each different: an IRI object in a third, a plain literal, a tagged one with text outside ASCII, and a typed one, in twelve graphs.
let quads (count: int) : Quad list =
    [ for index in 0 .. count - 1 ->
          let object =
              match index % 6 with
              | 0
              | 1 -> Iri(sprintf "%sterm/%d" ns (index * 7919 % count))
              | 2 -> Literal(sprintf "Label %d, with a \"quote\" and a line\nbreak" index, None, None)
              | 3 -> Literal(sprintf "Étiquette %d 😀" index, Some "fr", None)
              | 4 -> Literal(string index, None, Some(xsd + "integer"))
              | _ -> Literal(sprintf "2026-12-%02dT00:00:00Z" (index % 28 + 1), None, Some(xsd + "dateTime"))

          { Graph = Some(sprintf "%sgraph/%d" ns (index % 12))
            Triple = { Subject = Iri(sprintf "%sasset/%d" ns (index / 4)); Predicate = Iri(sprintf "%sp/%d" ns (index % 23)); Object = object } } ]

let median (values: float list) : float = values |> List.sort |> fun sorted -> sorted[List.length sorted / 2]

/// Runs a step a number of times after one run to warm up, giving its result and the median of its times in milliseconds.
let timed (runs: int) (step: unit -> 'a) : 'a * float =
    let first = step ()

    let times =
        [ for _ in 1..runs ->
              GC.Collect()
              GC.WaitForPendingFinalizers()
              let clock = Stopwatch.StartNew()
              step () |> ignore
              clock.Elapsed.TotalMilliseconds ]

    first, median times

let measure (count: int) (runs: int) : unit =
    let input = quads count
    let added, removed = List.splitAt (count / 2) input
    let patch, made = timed runs (fun () -> Patch.ofQuads added removed |> ok "the patch")
    let bytes, written = timed runs (fun () -> Patch.encode patch)
    let text = Encoding.UTF8.GetString bytes
    let digest, digested = timed runs (fun () -> Patch.digestOfBytes bytes)
    let back, read = timed runs (fun () -> Patch.read text |> ok "the read")

    if back <> patch || Patch.text back <> text || digest <> Patch.digest back then
        failwith "The text read back is not the patch written."

    let perSecond (ms: float) = float count / (ms / 1000.0)
    let mib = float bytes.Length / 1024.0 / 1024.0
    printfn "%d quads, text %.2f MiB (%.1f bytes a quad), %d runs" count mib (float bytes.Length / float count) runs
    printfn "  make the patch, accept and sort   %10.2f ms  %12.0f quads/s" made (perSecond made)
    printfn "  write the text                    %10.2f ms  %12.0f quads/s  %8.1f MiB/s" written (perSecond written) (mib / (written / 1000.0))
    printfn "  digest the text                   %10.2f ms  %12.0f quads/s  %8.1f MiB/s" digested (perSecond digested) (mib / (digested / 1000.0))
    printfn "  read the text back                %10.2f ms  %12.0f quads/s  %8.1f MiB/s" read (perSecond read) (mib / (read / 1000.0))

    let caps = Caps.Create(Caps.PatchTextCeiling, Caps.MetadataCeiling) |> ok "the caps"

    if int64 bytes.Length <= int64 caps.PatchText then
        let (compressed, sealedDigest), sealedMs = timed runs (fun () -> Patch.seal caps patch |> ok "the seal")
        let unsealed, unsealedMs = timed runs (fun () -> Patch.unseal caps compressed sealedDigest |> ok "the unseal")

        if unsealed <> patch then
            failwith "The sealed patch read back differs."

        printfn "  seal, write, gzip and digest      %10.2f ms  %12.0f quads/s  compressed %d bytes" sealedMs (perSecond sealedMs) compressed.Length
        printfn "  unseal, gunzip, digest and read   %10.2f ms  %12.0f quads/s" unsealedMs (perSecond unsealedMs)
    else
        printfn "  not sealed, since the text is over the ceiling of %d bytes, so one entry cannot hold it" caps.PatchText

[<EntryPoint>]
let main _ =
    printfn ".NET %s, %d cores, %s" (string Environment.Version) Environment.ProcessorCount (if Runtime.GCSettings.IsServerGC then "server GC" else "workstation GC")
    measure 5000 21
    measure 500000 5
    0
