// SPDX-License-Identifier: MPL-2.0
/// gzip of a patch's text, with its caps (OB-KDR-008, answers 29 and 30). The laws are a round trip within the cap, a refusal over it before anything is compressed, compressed bytes never over their cap, and a block that inflates beyond the text's cap refused with no more than the cap read.
module Obrys.Store.Tests.LogCompressionTests

open System
open System.IO
open System.IO.Compression
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store.Log
open Obrys.Store.LogCompression
open Obrys.Store.Tests.Generators

let private caps (text: int) : Caps =
    match Caps.Create(text, 1024) with
    | Ok made -> made
    | Error failure -> failtestf "The caps were refused: %A" failure

let private smallCaps = caps 4096

/// Well-formed text, with controls, characters between U+E000 and U+FFFF and astral ones, as a patch's text may hold.
let private textArb: Arbitrary<string> =
    Arb.fromGen (encodeInput |> Gen.filter (fun text -> text.Length > 0))

/// gzip of a stream of zeros, made a chunk at a time, so the test holds the compressed bytes and never the text.
let private bomb (bytes: int64) : CompressedPatch =
    use output = new MemoryStream()

    (use gzip = new GZipStream(output, CompressionLevel.Optimal, true)
     let zeros = Array.zeroCreate<byte> (1024 * 1024)
     let mutable left = bytes

     while left > 0L do
         let count = int (min left (int64 zeros.Length))
         gzip.Write(zeros, 0, count)
         left <- left - int64 count)

    match CompressedPatch.Create(ReadOnlySpan(output.ToArray())) with
    | Ok patch -> patch
    | Error failure -> failtestf "The bomb was refused as a patch: %A" failure

[<Tests>]
let tests =
    testList
        "gzip of a patch's text"
        [ testPropertyWithConfig propertyConfig "text within its cap reads back as itself, and its compressed bytes are within theirs" (Prop.forAll textArb (fun text ->
              let size = Text.Encoding.UTF8.GetByteCount text

              match compress smallCaps text with
              | Ok patch -> size <= smallCaps.PatchText && patch.Length <= smallCaps.Patch && decompress smallCaps patch = Ok text
              | Error(TooLarge(PatchText, found, cap)) -> size > smallCaps.PatchText && found = int64 size && cap = int64 smallCaps.PatchText
              | Error _ -> false
              |> Prop.classify (size > smallCaps.PatchText) "over the cap"))

          testPropertyWithConfig propertyConfig "text that does not compress stays within the compressed cap at any cap" (fun (seed: int) (capText: uint16) ->
              let cap = 1 + int capText
              let random = Random seed
              // Printable ASCII drawn at random compresses least of the text a patch holds.
              let text = String(Array.init cap (fun _ -> char (random.Next(0x21, 0x7F))))

              match compress (caps cap) text with
              | Ok patch -> patch.Length <= (caps cap).Patch
              | Error _ -> false)

          testCase "text one byte over its cap is refused before it is compressed, and text at its cap is not"
          <| fun () ->
              Expect.equal (compress smallCaps (String('a', 4097)) |> Result.map ignore) (Error(TooLarge(PatchText, 4097L, 4096L))) "Over."
              Expect.isOk (compress smallCaps (String('a', 4096))) "At."

          testCase "text with a lone surrogate, and empty text, are refused"
          <| fun () ->
              // Made from characters, since the compiler writes a lone surrogate in a literal as a replacement character.
              Expect.isError (compress smallCaps (String [| 'a'; char 0xD800; 'b' |])) "A lone surrogate."
              Expect.isError (compress smallCaps "") "Empty."

          // A law with one case that matters, a block far past the cap, so it is an example. It is the seeded fault "decompression with no cap" stated as a test.
          testCase "a block that inflates to 256 MiB is refused at a cap of 1 MiB, with no more than about the cap allocated"
          <| fun () ->
              let patch = bomb (256L * 1024L * 1024L)
              let cap = caps (1024 * 1024)
              Expect.isLessThan patch.Length cap.Patch "The bomb's compressed bytes are within their cap, so only the text's cap can stop it."
              let before = GC.GetAllocatedBytesForCurrentThread()
              let result = decompress cap patch
              let allocated = GC.GetAllocatedBytesForCurrentThread() - before
              Expect.equal result (Error(TooLarge(PatchText, int64 cap.PatchText + 1L, int64 cap.PatchText))) "Refused one byte past the cap."
              Expect.isLessThan allocated (16L * 1024L * 1024L) "Decompression allocated far more than the cap, so it read past it."

          testCase "compressed bytes over their cap are refused unread"
          <| fun () ->
              let large = caps (64 * 1024)
              let patch = compress large (String('x', 60 * 1024)) |> Result.defaultWith (fun failure -> failtestf "%A" failure)
              let random = Random 20261207
              let noise = Array.init (smallCaps.Patch + 1) (fun _ -> byte (random.Next 256))
              let over = CompressedPatch.Create(ReadOnlySpan noise) |> Result.defaultWith (fun failure -> failtestf "%A" failure)
              Expect.equal (decompress smallCaps over) (Error(TooLarge(Patch, int64 noise.Length, int64 smallCaps.Patch))) "Refused for the compressed size."
              Expect.isOk (decompress large patch) "The same caps read a block within them."

          testPropertyWithConfig propertyConfig "bytes that are not gzip, or gzip of bytes that are not UTF-8, are refused as a value and never raise" (fun (bytes: byte array) ->
              let asPatch (data: byte array) = CompressedPatch.Create(ReadOnlySpan data) |> Result.toOption

              let gzipOf (data: byte array) =
                  use output = new MemoryStream()

                  (use gzip = new GZipStream(output, CompressionLevel.Fastest, true)
                   gzip.Write(data, 0, data.Length))

                  output.ToArray()

              let refusedOrText (patch: CompressedPatch option) =
                  match patch |> Option.map (decompress smallCaps) with
                  | None
                  | Some(Ok _)
                  | Some(Error(Malformed _))
                  | Some(Error(TooLarge _)) -> true
                  | Some(Error _) -> false

              let invalid = Array.append bytes [| 0xC3uy |]
              refusedOrText (asPatch bytes) && refusedOrText (asPatch (gzipOf bytes)) && decompress smallCaps (gzipOf invalid |> asPatch |> Option.get) = Error(Malformed("patch", "its text is not UTF-8"))) ]
