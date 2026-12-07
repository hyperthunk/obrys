// SPDX-License-Identifier: MPL-2.0
/// gzip of a patch's text for the log, with its caps (OB-KDR-008, answers 29 and 30, the OB-3c sketch's section 2). The store compresses, so each database stores the same bytes and none needs a codec. The text is checked against its cap before it is compressed, the compressed bytes before they are read, and decompression stops once the text would pass its cap, so a block that inflates beyond it is refused and never read whole.
module internal Obrys.Store.LogCompression

open System
open System.IO
open System.IO.Compression
open System.Runtime.InteropServices
open System.Text
open Obrys.Store.Log

/// UTF-8 that refuses a byte sequence with no text, so damaged bytes are never read as replacement characters.
let private strictUtf8 = UTF8Encoding(false, true)

/// The size of each read while decompressing.
let private chunk = 64 * 1024

/// Compresses a patch's text, refused when it is not well formed or over its cap.
let compress (caps: Caps) (text: string) : Result<CompressedPatch, LogFailure> =
    if String.IsNullOrEmpty text then
        Error(Malformed("patch text", "it is empty"))
    elif not (Utf8Text.wellFormed text) then
        Error(Malformed("patch text", "it holds a lone surrogate, so it has no UTF-8 form"))
    else
        let size = Utf8Text.length text

        if size > int64 caps.PatchText then
            Error(TooLarge(PatchText, size, int64 caps.PatchText))
        else
            // A stream of the framework's compression API, imperative by design, kept inside this function.
            use output = new MemoryStream()

            (use gzip = new GZipStream(output, CompressionLevel.Optimal, true)
             gzip.Write(ReadOnlySpan(Encoding.UTF8.GetBytes text)))

            let bytes = output.ToArray()

            if bytes.Length > caps.Patch then
                Error(TooLarge(Patch, int64 bytes.Length, int64 caps.Patch))
            else
                CompressedPatch.Create(ReadOnlySpan bytes)

/// Decompresses a patch to its text. Compressed bytes over their cap are refused unread, and decompression stops one byte past the text's cap, so a block that inflates beyond it is refused with no more than the cap read.
let decompress (caps: Caps) (patch: CompressedPatch) : Result<string, LogFailure> =
    if patch.Length > caps.Patch then
        Error(TooLarge(Patch, int64 patch.Length, int64 caps.Patch))
    else
        let source =
            match MemoryMarshal.TryGetArray patch.Bytes with
            | true, segment ->
                match segment.Array with
                | null -> patch.Bytes.ToArray()
                | array when segment.Offset = 0 && segment.Count = array.Length -> array
                | _ -> patch.Bytes.ToArray()
            | _ -> patch.Bytes.ToArray()

        try
            // Streams and a buffer of the framework's API, imperative by design, kept inside this function.
            use input = new MemoryStream(source, false)
            use gzip = new GZipStream(input, CompressionMode.Decompress)
            use text = new MemoryStream()
            let buffer = Array.zeroCreate<byte> chunk
            let limit = int64 caps.PatchText

            let rec pump () =
                if text.Length > limit then
                    Error(TooLarge(PatchText, text.Length, limit))
                else
                    // Never asks for more than one byte past the cap.
                    let wanted = int (min (int64 chunk) (limit + 1L - text.Length))
                    let read = gzip.Read(buffer, 0, wanted)

                    if read = 0 then
                        Ok()
                    else
                        text.Write(buffer, 0, read)
                        pump ()

            pump ()
            |> Result.bind (fun () ->
                if text.Length = 0L then
                    Error(Malformed("patch", "it holds no text"))
                else
                    Ok(strictUtf8.GetString(text.GetBuffer(), 0, int text.Length)))
        with
        | :? InvalidDataException -> Error(Malformed("patch", "it is not gzip"))
        | :? DecoderFallbackException -> Error(Malformed("patch", "its text is not UTF-8"))
