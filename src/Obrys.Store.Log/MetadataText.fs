// SPDX-License-Identifier: MPL-2.0
/// The rules of text that an entry's commit metadata and the record of an epoch share (OB-KDR-008, answers 17, 58, 63 and 64, item T13 of the review of 2026-12-08). The store writes the one and the restore command the other, and each database project sees neither, so the rules sit here, where both reach them, and each is written once.
///
/// A JSON string is written as RFC 8785 writes it. A time is written in XML Schema 1.1's canonical form of an `xsd:dateTime` with the offset the host gave, or, in the formats written before answer 64, in UTC to the tick. An opaque identifier, of a cause or a principal, holds 1 to 256 printable ASCII characters. An instant is one a stamp of the hybrid logical clock can hold, from 1970 to the last of thirteen digits of milliseconds.
module Obrys.Store.Log.MetadataText

open System
open System.Globalization
open System.Text
open System.Text.RegularExpressions

/// The most characters of an opaque identifier, a cause's or a principal's. A proposal for the maintainer.
[<Literal>]
let OpaqueLimit = 256

/// Why a value is not an opaque identifier, if it is not. An opaque identifier holds 1 to 256 printable ASCII characters and no space (a hypothesis to be confirmed with sign-in's record, the OB-3c sketch's section 2).
let opaqueRefusal (field: string) (value: string) : string option =
    if String.IsNullOrEmpty value then Some(sprintf "the %s is empty" field)
    elif value.Length > OpaqueLimit then Some(sprintf "the %s has %d characters, over the limit of %d" field value.Length OpaqueLimit)
    else
        match Seq.tryFindIndex (fun (c: char) -> c < '!' || c > '~') value with
        | Some index -> Some(sprintf "the %s holds U+%04X at %d, where only printable ASCII is taken" field (int value[index]) index)
        | None -> None

/// The largest physical time a stamp can hold, thirteen digits of milliseconds since 1970, which is in the year 2286.
[<Literal>]
let MaxPhysical = 9_999_999_999_999L

/// The milliseconds since 1970 of a time, refused outside what a stamp can hold.
let physicalOf (time: DateTimeOffset) : Result<int64, string> =
    let millis = time.ToUnixTimeMilliseconds()

    if millis < 0L then Error(sprintf "the time %O is before 1970, which a stamp cannot hold" time)
    elif millis > MaxPhysical then Error(sprintf "the time %O is after what thirteen digits of milliseconds hold" time)
    else Ok millis

/// The text of a time in the formats written before answer 64, UTC to the tick.
let format1TimeText (time: DateTimeOffset) : string =
    time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture)

/// Reads a time in the formats written before answer 64, UTC to the tick.
let parseFormat1Time (text: string) : Result<DateTimeOffset, string> =
    match DateTime.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal ||| DateTimeStyles.AssumeUniversal) with
    | true, parsed -> Ok(DateTimeOffset(parsed, TimeSpan.Zero))
    | _ -> Error(sprintf "the time %s is not of the form a format 1 text holds" text)

/// The text of a time in XML Schema 1.1's canonical form of an `xsd:dateTime` with the offset the host gave (answer 64). The clock time at that offset, the fraction of a second with no trailing zero and none where it is zero, to the tick, and the offset `Z` where it is zero and `+hh:mm` or `-hh:mm` otherwise.
let timeText (time: DateTimeOffset) : string =
    let clock = time.DateTime
    let ticks = clock.Ticks % TimeSpan.TicksPerSecond

    let fraction =
        if ticks = 0L then "" else "." + ticks.ToString("D7", CultureInfo.InvariantCulture).TrimEnd('0')

    let offset =
        if time.Offset = TimeSpan.Zero then
            "Z"
        else
            let size = time.Offset.Duration()
            (if time.Offset < TimeSpan.Zero then "-" else "+") + size.Hours.ToString("D2", CultureInfo.InvariantCulture) + ":" + size.Minutes.ToString("D2", CultureInfo.InvariantCulture)

    clock.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + fraction + offset

/// An `xsd:dateTime` with a fraction of up to seven digits and an offset, in ASCII digits.
let private timePattern =
    Regex(@"^([0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2})(?:\.([0-9]{1,7}))?(?:(Z)|([+-])([0-9]{2}):([0-9]{2}))$", RegexOptions.CultureInvariant)

/// Reads a time as a value, refused unless it is an `xsd:dateTime` with an offset from -14:00 to +14:00, to the tick, at an instant a stamp can hold. A text that is not canonical, such as `+00:00` for `Z`, reads to its value here and is refused where its record is written again and compared.
let parseTime (text: string) : Result<DateTimeOffset, string> =
    let refused = Error(sprintf "the time %s is not an xsd:dateTime with its offset" text)
    let found = timePattern.Match text

    if not found.Success then
        refused
    else
        match DateTime.TryParseExact(found.Groups[1].Value, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None) with
        // A year outside these could not be an instant a stamp holds at any offset, and keeping them out keeps the shift by the offset inside the framework's range.
        | true, clock when clock.Year >= 1969 && clock.Year <= 2286 ->
            let ticks =
                if found.Groups[2].Success then Int64.Parse(found.Groups[2].Value.PadRight(7, '0'), CultureInfo.InvariantCulture) else 0L

            let offset =
                if found.Groups[3].Success then
                    Some TimeSpan.Zero
                else
                    let hours = Int32.Parse(found.Groups[5].Value, CultureInfo.InvariantCulture)
                    let minutes = Int32.Parse(found.Groups[6].Value, CultureInfo.InvariantCulture)

                    if minutes > 59 || hours > 14 || (hours = 14 && minutes > 0) then None
                    else
                        let size = TimeSpan(hours, minutes, 0)
                        Some(if found.Groups[4].Value = "-" then size.Negate() else size)

            match offset with
            | None -> refused
            | Some offset ->
                let time = DateTimeOffset(clock.AddTicks ticks, offset)
                physicalOf time |> Result.map (fun _ -> time)
        | _ -> refused

/// Appends a JSON string as RFC 8785 writes it. Quote and backslash are escaped, the control characters with a short form take it, the others take `\u` with lower-case hex, and every other character is written as itself.
let appendString (builder: StringBuilder) (value: string) : unit =
    builder.Append '"' |> ignore

    for c in value do
        match c with
        | '"' -> builder.Append "\\\"" |> ignore
        | '\\' -> builder.Append "\\\\" |> ignore
        | '\b' -> builder.Append "\\b" |> ignore
        | '\f' -> builder.Append "\\f" |> ignore
        | '\n' -> builder.Append "\\n" |> ignore
        | '\r' -> builder.Append "\\r" |> ignore
        | '\t' -> builder.Append "\\t" |> ignore
        | other when other < ' ' -> builder.Append("\\u").Append((int other).ToString("x4", CultureInfo.InvariantCulture)) |> ignore
        | other -> builder.Append other |> ignore

    builder.Append '"' |> ignore

/// The largest whole number RFC 8785 writes exactly, 2^53 - 1, since it writes a number as an IEEE 754 double.
[<Literal>]
let MaxExactInteger = 9_007_199_254_740_991L

/// Appends a whole number from 0 to 2^53 - 1 as RFC 8785 writes it, its decimal digits. A caller checks the range first.
let appendInteger (builder: StringBuilder) (value: int64) : unit =
    builder.Append(value.ToString(CultureInfo.InvariantCulture)) |> ignore
