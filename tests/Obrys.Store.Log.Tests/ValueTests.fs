// SPDX-License-Identifier: MPL-2.0
/// The log's values are parsed at the edge and trusted inside (PRI-75). Each law says exactly which inputs a value takes, so a database that receives one has already been given input of the shape it stores.
module Obrys.Store.Log.Tests.ValueTests

open System
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store.Log

let private config = { FsCheckConfig.defaultConfig with maxTest = 200 }

let private runes: Gen<string> =
    Gen.frequency
        [ 6, Gen.choose (0x20, 0x7E)
          1, Gen.choose (0, 0x1F)
          2, Gen.choose (0x80, 0xD7FF)
          1, Gen.choose (0xE000, 0xFFFD)
          2, Gen.choose (0x10000, 0x10FFFF) ]
    |> Gen.map (fun value -> Text.Rune(value).ToString())
    |> Gen.listOf
    |> Gen.map (String.concat "")

/// Text with now and then a lone surrogate put in, high or low.
let private textArb: Arbitrary<string> =
    Arb.fromGen (
        gen {
            let! text = runes
            let! lone = Gen.frequency [ 3, Gen.constant None; 1, Gen.choose (0xD800, 0xDFFF) |> Gen.map (char >> Some) ]
            let! at = Gen.choose (0, text.Length)

            return
                match lone with
                | Some c -> text.Insert(at, string c)
                | None -> text
        }
    )

let private hexLike: Arbitrary<string> =
    Arb.fromGen (
        gen {
            let! length = Gen.frequency [ 4, Gen.constant 64; 1, Gen.choose (0, 70) ]
            let! chars = Gen.arrayOfLength length (Gen.frequency [ 20, Gen.elements (List.ofSeq "0123456789abcdef"); 1, Gen.elements (List.ofSeq "ABCDEFg -xzé") ])
            return String chars
        }
    )

let private isWellFormed (text: string) : bool =
    let rec from (index: int) =
        index >= text.Length
        || (if Char.IsHighSurrogate text[index] then index + 1 < text.Length && Char.IsLowSurrogate text[index + 1] && from (index + 2)
            elif Char.IsLowSurrogate text[index] then false
            else from (index + 1))

    from 0

[<Tests>]
let tests =
    testList
        "The log's values"
        [ testPropertyWithConfig config "an epoch and a sequence are made from exactly the numbers 1 and over, and give them back" (fun (value: int64) ->
              let epoch = Epoch.create value |> Result.map (fun e -> e.Value)
              let sequence = Sequence.create value |> Result.map (fun s -> s.Value)
              let expected = if value >= 1L then Ok value else Error()
              (Result.mapError ignore epoch = expected) && (Result.mapError ignore sequence = expected))

          testPropertyWithConfig config "the sequence after one is one more" (fun (value: int64) ->
              value < 1L || value = Int64.MaxValue || (Sequence.create value |> Result.map (fun s -> s.Next.Value)) = Ok(value + 1L))

          testPropertyWithConfig config "a digest is made from exactly 64 characters of lower-case hex, and gives them back" (Prop.forAll hexLike (fun text ->
              let expected = text.Length = 64 && String.forall (fun c -> Char.IsAsciiHexDigitLower c || Char.IsAsciiDigit c) text

              match PatchDigest.create text with
              | Ok digest -> expected && digest.Hex = text
              | Error(Malformed("digest", _)) -> not expected
              | Error _ -> false))

          testPropertyWithConfig config "log text is made from exactly the text that is non-empty, well formed and free of NUL, and its size is its UTF-8 length" (Prop.forAll textArb (fun text ->
              let expected = text.Length > 0 && isWellFormed text && not (text.Contains '\000')

              match LogText.create "metadata" text with
              | Ok made -> expected && made.Text = text && made.Size = int64 (Text.Encoding.UTF8.GetByteCount text)
              | Error(Malformed("metadata", _)) -> not expected
              | Error _ -> false
              |> Prop.classify (text.Contains '\000') "with a NUL"
              |> Prop.classify (not (isWellFormed text)) "with a lone surrogate"))

          testPropertyWithConfig config "caps are made from exactly the values 1 to each ceiling, and the compressed cap is never under the text's" (fun (text: int) (metadata: int) ->
              let expected = text >= 1 && text <= Caps.PatchTextCeiling && metadata >= 1 && metadata <= Caps.MetadataCeiling

              match Caps.Create(text, metadata) with
              | Ok caps -> expected && caps.PatchText = text && caps.Metadata = metadata && caps.Patch > text
              | Error(Malformed("caps", _)) -> not expected
              | Error _ -> false)

          testCase "the ceilings and the default caps are those proposed, 16 MiB and 64 KiB, and 4 MiB and 16 KiB"
          <| fun () ->
              Expect.equal (Caps.PatchTextCeiling, Caps.MetadataCeiling) (16 * 1024 * 1024, 64 * 1024) "The ceilings."
              Expect.equal (Caps.Default.PatchText, Caps.Default.Metadata) (4 * 1024 * 1024, 16 * 1024) "The defaults."
              Expect.isOk (Caps.Create(Caps.PatchTextCeiling, Caps.MetadataCeiling)) "The ceilings themselves are caps."

          testPropertyWithConfig config "a patch copies the bytes it is made from, so changing them after changes nothing, and two patches of equal bytes are equal" (fun (bytes: byte array) (index: int) ->
              match CompressedPatch.Create(ReadOnlySpan bytes) with
              | Error(Malformed("patch", _)) -> bytes.Length = 0
              | Error _ -> false
              | Ok patch ->
                  let copy = Array.copy bytes
                  let twin = CompressedPatch.Create(ReadOnlySpan copy) |> Result.toOption
                  let at = abs (index % bytes.Length)
                  bytes[at] <- bytes[at] + 1uy
                  patch.Bytes.ToArray() = copy && twin = Some patch && patch.Length = copy.Length)

          testPropertyWithConfig config "an entry is refused by its caps exactly when its metadata or its patch is over its cap, the metadata named first" (fun (metadataLength: uint16) (patchLength: uint16) ->
              let caps = Caps.Create(1000, 300) |> Result.defaultWith (fun failure -> failtestf "%A" failure)
              let metadataSize = 1 + int metadataLength % 600
              let patchSize = 1 + int patchLength % 4000

              let entry =
                  { Metadata = LogText.create "metadata" (String('m', metadataSize)) |> Result.defaultWith (fun failure -> failtestf "%A" failure)
                    Patch = CompressedPatch.Create(ReadOnlySpan(Array.zeroCreate patchSize)) |> Result.defaultWith (fun failure -> failtestf "%A" failure)
                    Digest = PatchDigest.create (String('a', 64)) |> Result.defaultWith (fun failure -> failtestf "%A" failure) }

              let expected =
                  if metadataSize > caps.Metadata then Error(TooLarge(Field.Metadata, int64 metadataSize, int64 caps.Metadata))
                  elif patchSize > caps.Patch then Error(TooLarge(Field.Patch, int64 patchSize, int64 caps.Patch))
                  else Ok entry

              Entry.checkCaps caps entry = expected) ]
