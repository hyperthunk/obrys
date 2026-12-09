// SPDX-License-Identifier: MPL-2.0
/// The commit metadata and its clock (OB-KDR-008, answers 46, 47 and 58). The clock's laws are that a stamp is strictly greater than the head's, that it is a pure function of the supplied time and the head's stamp, that it holds through a time that goes back, and that an exhausted counter borrows a millisecond from the physical part. The metadata's laws are that the reader reads back what the writer wrote and that it refuses each text that is not canonical or holds a malformed field.
module Obrys.Store.Tests.CommitTests

open System
open System.Text.Json
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store
open Obrys.Store.Commit
open Obrys.Store.Log.MetadataText
open Obrys.Store.Tests.Generators
open Obrys.Store.Tests.LogSupport

/// Milliseconds a stamp can hold, with the edges.
let private physical: Gen<int64> =
    Gen.oneof
        [ Gen.choose64 (0L, MaxPhysical)
          Gen.elements [ 0L; 1L; MaxPhysical - 1L; MaxPhysical ]
          Gen.choose64 (1_700_000_000_000L, 1_800_000_000_000L) ]

let private stampGen: Gen<Stamp> =
    gen {
        let! p = physical
        let! l = Gen.oneof [ Gen.choose (0, MaxLogical); Gen.elements [ 0; MaxLogical - 1; MaxLogical ] ]
        return { Physical = p; Logical = l; Node = node }
    }

let private timeOf (millis: int64) : DateTimeOffset = DateTimeOffset.FromUnixTimeMilliseconds millis

/// A head's stamp, or none, and a supplied time near it, before it, at it or after it, so a time that goes back is common.
let private clockCaseArb: Arbitrary<Stamp option * int64> =
    Arb.fromGen (
        gen {
            let! head = Gen.oneof [ Gen.constant None; stampGen |> Gen.map Some ]
            let near = head |> Option.map (fun s -> s.Physical) |> Option.defaultValue 1_765_000_000_000L
            let! offset = Gen.oneof [ Gen.choose (-5000, 5000) |> Gen.map int64; Gen.elements [ -1L; 0L; 1L ] ]
            let! time = Gen.oneof [ Gen.constant (near + offset); physical ]
            return head, Math.Clamp(time, 0L, MaxPhysical)
        }
    )

let private sortsAsText (one: Stamp) (two: Stamp) : bool =
    sign (String.CompareOrdinal(formatStamp one, formatStamp two)) = sign (compare (one.Physical, one.Logical) (two.Physical, two.Logical))

/// An opaque identifier that is malformed, and why.
let private malformedOpaque: string list =
    [ ""; " "; "a b"; "a\tb"; "é"; "a\u0000b"; "a\u007Fb"; String('x', OpaqueLimit + 1); "😀" ]

[<Tests>]
let clockTests =
    testList
        "The hybrid logical clock"
        [ testPropertyWithConfig propertyConfig "a stamp is strictly greater than the head's, sorts as text as it sorts as a value, and reads back from its text"
          <| Prop.forAll clockCaseArb (fun (head, millis) ->
              match nextStamp (timeOf millis) head with
              | Error reason -> head = Some { Physical = MaxPhysical; Logical = MaxLogical; Node = node } && reason.Contains "exhausted"
              | Ok stamp ->
                  (head |> Option.forall (fun before -> stamp > before && sortsAsText before stamp))
                  && parseStamp (formatStamp stamp) = Ok stamp
                  && (formatStamp stamp).Length = 13 + 1 + 4 + 1 + node.Length)

          testPropertyWithConfig propertyConfig "a stamp is a pure function of the time and the head's stamp, the same on a repeat"
          <| Prop.forAll clockCaseArb (fun (head, millis) -> nextStamp (timeOf millis) head = nextStamp (timeOf millis) head)

          testPropertyWithConfig propertyConfig "a time later than the head's takes its own milliseconds and a zero counter, and a time that goes back raises the head's counter"
          <| Prop.forAll clockCaseArb (fun (head, millis) ->
              match head, nextStamp (timeOf millis) head with
              | None, Ok stamp -> stamp = { Physical = millis; Logical = 0; Node = node }
              | Some before, Ok stamp when millis > before.Physical -> stamp = { Physical = millis; Logical = 0; Node = node }
              | Some before, Ok stamp when before.Logical < MaxLogical -> stamp = { before with Logical = before.Logical + 1; Node = node }
              | Some before, Ok stamp -> stamp = { Physical = before.Physical + 1L; Logical = 0; Node = node }
              | _, Error _ -> true)

          testCase "an exhausted counter borrows a millisecond from the physical part, and the last stamp refuses"
          <| fun () ->
              let head = { Physical = 1_765_000_000_000L; Logical = MaxLogical; Node = node }
              Expect.equal (nextStamp (timeOf 1_765_000_000_000L) (Some head)) (Ok { Physical = 1_765_000_000_001L; Logical = 0; Node = node }) "the borrow"
              Expect.equal (nextStamp (timeOf 1_700_000_000_000L) (Some head)) (Ok { Physical = 1_765_000_000_001L; Logical = 0; Node = node }) "the borrow from a time that went back"
              Expect.equal (formatStamp { Physical = 1_765_000_000_001L; Logical = 0; Node = node }) "1765000000001:0000:obst-single" "LATTICE's form"
              Expect.isError (nextStamp (timeOf MaxPhysical) (Some { Physical = MaxPhysical; Logical = MaxLogical; Node = node })) "the clock is exhausted"

          testCase "a sequence of times that goes back gives stamps that rise, as many writes in one millisecond do"
          <| fun () ->
              let times = [ 5000L; 4000L; 5000L; 5000L; 3000L; 6000L; 6000L ]
              let stamps = times |> List.scan (fun head millis -> nextStamp (at millis) head |> ok "a stamp" |> Some) None |> List.choose id
              Expect.isTrue (stamps |> List.pairwise |> List.forall (fun (a, b) -> a < b)) (sprintf "The stamps do not rise: %A" (stamps |> List.map formatStamp))

          testCase "a stamp's text is refused unless it is the form a stamp writes"
          <| fun () ->
              for text in [ ""; "1:2:3"; "176500000000:0000:obst-single"; "1765000000000:000:obst-single"; "1765000000000:0000:"; "1765000000000:0000:Obst"; "1765000000000:0000:a:b"; "-765000000000:0000:a"; "1765000000000:00x0:a" ] do
                  Expect.isError (parseStamp text) text ]

// ---------------------------------------------------------------------------------------------- generators of metadata

/// Offsets in minutes across the range a host can give, -14:00 to +14:00, with the edges, the zero and offsets that are not a whole hour.
let private offsetGen: Gen<TimeSpan> =
    Gen.oneof
        [ Gen.choose (-14 * 60, 14 * 60)
          Gen.elements [ -840; -839; -571; -570; -60; -1; 0; 1; 330; 345; 525; 765; 839; 840 ] ]
    |> Gen.map (fun minutes -> TimeSpan.FromMinutes(float minutes))

/// The ticks of an instant a stamp can hold, from 1970 to the last tick of the thirteenth digit of milliseconds, with the edges, whole seconds and single ticks.
let private instantGen: Gen<int64> =
    let first = DateTimeOffset.UnixEpoch.UtcTicks
    let last = first + MaxPhysical * TimeSpan.TicksPerMillisecond + (TimeSpan.TicksPerMillisecond - 1L)

    Gen.oneof
        [ Gen.choose64 (first, last)
          Gen.elements [ first; first + 1L; first + TimeSpan.TicksPerSecond; last - 1L; last ]
          Gen.choose64 (0L, MaxPhysical / 1000L) |> Gen.map (fun seconds -> first + seconds * TimeSpan.TicksPerSecond)
          Gen.choose64 (0L, MaxPhysical / 1000L) |> Gen.zip (Gen.elements [ 1L; 10L; 1_000_000L; 5_000_000L; 9_999_999L ]) |> Gen.map (fun (ticks, seconds) -> first + seconds * TimeSpan.TicksPerSecond + ticks) ]

/// A time a host can give, an instant a stamp holds at any offset.
let private hostTimeGen: Gen<DateTimeOffset> =
    Gen.zip instantGen offsetGen |> Gen.map (fun (ticks, offset) -> DateTimeOffset(ticks, TimeSpan.Zero).ToOffset offset)

let private sha256Gen: Gen<string> =
    Gen.arrayOfLength 32 (Gen.choose (0, 255) |> Gen.map byte) |> Gen.map (fun bytes -> Sha256Prefix + Convert.ToHexStringLower bytes)

let private provenanceGen: Gen<Provenance> =
    gen {
        let! authority = Gen.elements [ Authoritative; DerivedOperational ]
        let! source = Gen.oneof [ Gen.constant None; sha256Gen |> Gen.map (fun text -> SourceDigest.create text |> ok "a source" |> Some) ]
        return { Authority = authority; Source = source }
    }

/// Metadata as held, in either format, every field well formed. Format 1 times are in UTC, as that format holds them.
let private recordedGen: Gen<Recorded> =
    gen {
        let! form = Gen.oneof [ Gen.constant Format1; provenanceGen |> Gen.map Format2 ]
        let! kind = Gen.elements causeKinds
        let! cause = Gen.elements [ "request-1"; "a\"b"; "a\\b"; "~!#$%&'()*+,-./:;<=>?@[]^_`{|}"; String('c', OpaqueLimit) ]
        let! principal = Gen.elements [ "principal-1"; "p" ]
        let! profile = Gen.elements [ profileInForce; "https://example.org/profiles/one"; "http://example.org/p#two" ]
        let! pack = Gen.oneof [ Gen.constant packInForce; sha256Gen ]
        let! time = hostTimeGen
        let! stamp = stampGen

        return
            { Form = form
              Kind = kind
              Cause = cause
              Principal = principal
              Profile = profile
              PackDigest = pack
              RecordedAt = HostTime(if form = Format1 then time.ToUniversalTime() else time)
              Stamp = stamp }
    }

/// The JSON of a text written again with each object's keys in an order drawn from the seed and white space between tokens.
let private reordered (seed: int) (text: string) : string =
    let random = Random seed
    let space () = [| ""; " "; "\n"; "\t "; "  \r\n" |][random.Next 5]
    use document = JsonDocument.Parse(text: string)

    let rec emit (element: JsonElement) : string =
        match element.ValueKind with
        | JsonValueKind.Object ->
            let members =
                element.EnumerateObject()
                |> Seq.map (fun property -> JsonSerializer.Serialize(property.Name) + space () + ":" + space () + emit property.Value)
                |> Seq.sortBy (fun _ -> random.Next())
                |> List.ofSeq

            "{" + space () + String.Join("," + space (), members) + space () + "}"
        | _ -> element.GetRawText()

    space () + emit document.RootElement + space ()

[<Tests>]
let metadataTests =
    testList
        "Commit metadata"
        [ testCase "each malformed field is refused at the door"
          <| fun () ->
              for bad in malformedOpaque do
                  Expect.isError (CommitMetadata.create bad "principal" baseTime) (sprintf "the cause %A" bad)
                  Expect.isError (CommitMetadata.create "cause" bad baseTime) (sprintf "the principal %A" bad)

              Expect.isError (CommitMetadata.create "cause" "principal" (DateTimeOffset(1969, 12, 31, 23, 59, 59, TimeSpan.Zero))) "a time before 1970"
              Expect.isError (CommitMetadata.create "cause" "principal" (DateTimeOffset(2287, 1, 1, 0, 0, 0, TimeSpan.Zero))) "a time past thirteen digits"
              Expect.isOk (CommitMetadata.create "c" (String('p', OpaqueLimit)) baseTime) "the longest principal"

          testPropertyWithConfig propertyConfig "the reader reads back what the writer wrote, in both formats, every authority, with and without a source, and the text is RFC 8785's"
          <| Prop.forAll (Arb.fromGen recordedGen) (fun recorded ->
              let text = Commit.write recorded
              // The framework's own writer, given the parsed text, writes it again unchanged, an independent reading that no white space or escape differs from RFC 8785's for text of these characters. The order of keys is held by the reordering property below.
              use document = JsonDocument.Parse(text: string)
              let roundTrip = JsonSerializer.Serialize(document.RootElement, JsonSerializerOptions(Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping))
              Commit.read text = Ok recorded && roundTrip = text && (text.Contains "\"provenance\":") = (recorded.Form <> Format1))

          testPropertyWithConfig propertyConfig "the canonical text is the same whatever the order of keys and the white space of a text read, and only the canonical text is read"
          <| Prop.forAll (Arb.fromGen (Gen.zip recordedGen (Gen.choose (0, Int32.MaxValue)))) (fun (recorded, seed) ->
              let text = Commit.write recorded
              let variant = reordered seed text
              Commit.parse variant |> Result.map Commit.write = Ok text && (variant = text || Result.isError (Commit.read variant)))

          testPropertyWithConfig propertyConfig "one value has one text and the text reads back to the same value, the instant and the offset"
          <| Prop.forAll (Arb.fromGen (Gen.zip hostTimeGen hostTimeGen)) (fun (one, two) ->
              let back = parseTime (timeText one)
              let sameInstant = two.ToOffset one.Offset
              (match back with
               | Ok time -> time.EqualsExact one
               | Error _ -> false)
              && ((timeText one = timeText two) = one.EqualsExact two)
              && ((timeText one = timeText sameInstant) = (one.Offset = sameInstant.Offset && one.UtcTicks = sameInstant.UtcTicks)))

          testPropertyWithConfig propertyConfig "another spelling of a time, +00:00 or -00:00 for Z or a fraction with trailing zeros, reads to the same value and is refused as not canonical"
          <| Prop.forAll (Arb.fromGen (Gen.zip recordedGen (Gen.elements [ "+00:00"; "-00:00"; "zeros" ]))) (fun (recorded, spelling) ->
              match recorded.Form with
              | Format1 -> true
              | Format2 _ ->
                  let text = Commit.write recorded
                  let time = timeText recorded.RecordedAt.Value

                  let offsetAt = if time.EndsWith 'Z' then time.Length - 1 else time.Length - 6
                  let digits = if time.Contains '.' then offsetAt - time.IndexOf '.' - 1 else 0

                  let other =
                      match spelling with
                      | "zeros" when digits = 0 -> Some(time.Insert(offsetAt, ".0"))
                      | "zeros" when digits < 7 -> Some(time.Insert(offsetAt, "0"))
                      | "zeros" -> None
                      | zero when time.EndsWith 'Z' -> Some(time.Substring(0, offsetAt) + zero)
                      | _ -> None

                  match other with
                  | None -> true
                  | Some other ->
                      let variant = text.Replace("\"recordedAt\":\"" + time + "\"", "\"recordedAt\":\"" + other + "\"")

                      variant <> text
                      && (match parseTime other with
                          | Ok value -> value.EqualsExact recorded.RecordedAt.Value
                          | Error _ -> false)
                      && Result.isError (Commit.read variant))

          testCase "a time at the edges, and each text that is not an xsd:dateTime with its offset, at an instant a stamp holds"
          <| fun () ->
              let accepted =
                  [ "1970-01-01T00:00:00Z", DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero)
                    "1969-12-31T10:00:00-14:00", DateTimeOffset(1969, 12, 31, 10, 0, 0, TimeSpan.FromHours -14.0)
                    "1970-01-01T14:00:00+14:00", DateTimeOffset(1970, 1, 1, 14, 0, 0, TimeSpan.FromHours 14.0)
                    "2286-11-20T17:46:39.9999999Z", DateTimeOffset(2286, 11, 20, 17, 46, 39, TimeSpan.Zero).AddTicks 9_999_999L
                    "2286-11-21T07:46:39.999+14:00", DateTimeOffset(2286, 11, 21, 7, 46, 39, TimeSpan.FromHours 14.0).AddMilliseconds 999.0
                    "2026-12-08T14:35:00.5+05:30", DateTimeOffset(2026, 12, 8, 14, 35, 0, TimeSpan.FromMinutes 330.0).AddMilliseconds 500.0
                    "2026-12-08T01:00:00.0000001-09:30", DateTimeOffset(2026, 12, 8, 1, 0, 0, TimeSpan.FromMinutes -570.0).AddTicks 1L
                    "2024-02-29T23:59:59+05:45", DateTimeOffset(2024, 2, 29, 23, 59, 59, TimeSpan.FromMinutes 345.0) ]

              for text, value in accepted do
                  Expect.equal (timeText value) text (sprintf "the text of %O" value)

                  match parseTime text with
                  | Ok read -> Expect.isTrue (read.EqualsExact value) (sprintf "%s read as %O" text read)
                  | Error reason -> failtestf "%s was refused, %s" text reason

              let refused =
                  [ "1969-12-31T23:59:59.9999999Z"
                    "1969-12-31T09:59:59-14:00"
                    "2286-11-20T17:46:40Z"
                    "2026-12-08T14:35:00+14:01"
                    "2026-12-08T14:35:00-15:00"
                    "2026-12-08T14:35:00+05:60"
                    "2026-12-08T14:35:00+0530"
                    "2026-12-08T14:35:00+5:30"
                    "2026-12-08T14:35:00"
                    "2026-12-08T14:35:00z"
                    "2026-12-08 14:35:00Z"
                    "2026-12-08T14:35Z"
                    "2026-12-08T24:00:00Z"
                    "2026-02-30T00:00:00Z"
                    "2026-12-08T14:35:00.12345678Z"
                    "2026-12-08T14:35:00.Z"
                    "2026-12-08T14:35:0٠Z"
                    "+2026-12-08T14:35:00Z"
                    "12026-12-08T14:35:00Z"
                    "0001-01-01T00:00:00Z"
                    "9999-12-31T23:59:59-14:00"
                    "" ]

              for text in refused do
                  Expect.isError (parseTime text) text

          testCase "each authority is read and written by its LATTICE name, and an unknown one is refused"
          <| fun () ->
              for authority in [ Authoritative; DerivedOperational ] do
                  Expect.equal (parseAuthority (authorityText authority)) (Ok authority) (authorityText authority)

              Expect.equal (authorityText Authoritative, authorityText DerivedOperational) ("authoritative", "derived-operational") "ADR-A65's names"

              for text in [ "derived-cache"; "advisory"; "external-synchronised"; "Authoritative"; "authoritative "; "" ] do
                  Expect.isError (parseAuthority text) text

          testCase "a source names its algorithm and is SHA-256 in the store's form, and nothing else is a source"
          <| fun () ->
              let hex = String('a', 64)
              Expect.isOk (SourceDigest.create ("sha256:" + hex)) "the form"

              for text in [ hex; "sha256:" + String('A', 64); "SHA256:" + hex; "sha-256:" + hex; "sha512:" + hex; "sha256:" + String('a', 63); "sha256:" + String('a', 65); "sha256: " + hex; "sha256:"; "" ] do
                  Expect.isError (SourceDigest.create text) text

          testCase "a pack digest and a profile are well formed in the forms named, whatever the value in force, and nothing else is"
          <| fun () ->
              let hex = String('0', 64)

              for pack in [ packInForce; "sha256:" + hex ] do
                  Expect.isNone (packRefusal pack) pack

              for pack in [ hex; "sha256:" + String('F', 64); Obrys.Domain.Namespaces.NoProfileDeclared; Obrys.Domain.Namespaces.Store + "somePack"; "https://example.org/pack"; "" ] do
                  Expect.isSome (packRefusal pack) pack

              for profile in [ profileInForce; "https://example.org/profiles/one"; "http://example.org/p#two"; "https://example.org/" + String('p', ProfileLimit - 20) ] do
                  Expect.isNone (profileRefusal profile) profile

              for profile in
                  [ Obrys.Domain.Namespaces.NoPackPinned
                    Obrys.Domain.Namespaces.Store + "someProfile"
                    "urn:example:profile"
                    "https://EXAMPLE.org/profile"
                    "https://example.org/a b"
                    "https://example.org/" + String('p', ProfileLimit)
                    "example.org/profile"
                    "" ] do
                  Expect.isSome (profileRefusal profile) profile

          testCase "the door writes format 2 alone, with the pack digest and the profile in force, and refuses any other well-formed value"
          <| fun () ->
              let stamp = nextStamp baseTime None |> ok "a stamp"
              let recorded = Commit.record Obrys.Domain.Namespaces.ChangeCause (metadataAt 0L) stamp Authoritative
              Expect.equal (Commit.seal recorded) (Ok(Commit.write recorded)) "the door's own record"
              Expect.equal (recorded.Form, recorded.PackDigest, recorded.Profile) (Format2 { Authority = Authoritative; Source = None }, packInForce, profileInForce) "format 2 and the values in force"

              let others =
                  [ "format 1", { recorded with Form = Format1 }
                    "another pack", { recorded with PackDigest = "sha256:" + String('1', 64) }
                    "another profile", { recorded with Profile = "https://example.org/profiles/one" }
                    "a malformed profile", { recorded with Profile = "urn:x" } ]

              for name, other in others do
                  Expect.isError (Commit.seal other) name
                  Expect.isOk (Commit.check { other with Profile = (if other.Profile = "urn:x" then profileInForce else other.Profile) }) (sprintf "%s is well formed, so replay reads it" name)

          testCase "a time held equals another only where the instant and the offset both do, and the check refuses a time no entry holds"
          <| fun () ->
              let utc = HostTime baseTime
              let local = HostTime(baseTime.ToOffset(TimeSpan.FromMinutes 330.0))
              Expect.isTrue (baseTime.Equals(baseTime.ToOffset(TimeSpan.FromMinutes 330.0))) "The framework's equality compares the instant alone."
              Expect.notEqual utc local "One instant at two offsets is two times held."
              Expect.equal utc (HostTime(DateTimeOffset(baseTime.UtcTicks, TimeSpan.Zero))) "The same instant and offset are one time held."
              Expect.equal (utc.GetHashCode()) ((HostTime baseTime).GetHashCode()) "Equal times hash alike."
              Expect.isFalse (utc.Equals(box baseTime)) "A time held is not a framework time."
              let stamp = nextStamp baseTime None |> ok "a stamp"
              let recorded = Commit.record Obrys.Domain.Namespaces.ChangeCause (metadataAt 0L) stamp Authoritative
              Expect.isError (Commit.check { recorded with RecordedAt = HostTime(DateTimeOffset(1969, 12, 31, 0, 0, 0, TimeSpan.Zero)) }) "a time before 1970"
              Expect.isError (Commit.check { recorded with Form = Format1; RecordedAt = local }) "a format 1 time with an offset"
              Expect.isOk (Commit.check { recorded with Form = Format1 }) "a format 1 time in UTC"

          testCase "the authority a patch gives is derived-operational for the control graph alone and authoritative for any other quad"
          <| fun () ->
              let control = Imports.countQuad (Imports.coined (Obrys.Domain.Namespaces.StagedGraph + "1-0")) 1L
              Expect.equal (authorityOf (Patch.create [ control ] [] |> ok "patch")) DerivedOperational "the control graph alone"
              Expect.equal (authorityOf (Patch.create [ logQuad "a" "1" ] [] |> ok "patch")) Authoritative "content"
              Expect.equal (authorityOf (Patch.create [ control ] [ logQuad "a" "1" ] |> ok "patch")) Authoritative "content removed beside control"

          testCase "the reader refuses a text that is not canonical or holds a field out of its form"
          <| fun () ->
              let text, _ = metadataText 1000L None
              let swap (one: string) (two: string) = text.Replace(one, two)
              let older, _ = format1Text 1000L None
              let swapOld (one: string) (two: string) = older.Replace(one, two)

              let variants =
                  [ "white space", swap "," ", "
                    "a key out of order", swap "{\"identifier\":\"request-1\",\"kind\":\"" "{\"kind\":\"" |> fun t -> t.Replace("change\"}", "change\",\"identifier\":\"request-1\"}")
                    "a duplicate key", text.Replace("\"principal\":", "\"principal\":\"x\",\"principal\":")
                    "a missing field", text.Replace(",\"principal\":\"principal-1\"", "")
                    "format 1 with provenance", swap "\"format\":2" "\"format\":1"
                    "no format", swap "\"format\":2," ""
                    "format 3", swap "\"format\":2" "\"format\":3"
                    "format 2.0", swap "\"format\":2" "\"format\":2.0"
                    "format as text", swap "\"format\":2" "\"format\":\"2\""
                    "no provenance", text.Replace(",\"provenance\":{\"authority\":\"authoritative\"}", "")
                    "provenance not an object", swap "{\"authority\":\"authoritative\"}" "\"authoritative\""
                    "an unknown authority", swap "\"authoritative\"" "\"derived-cache\""
                    "a source with no algorithm", swap "\"authoritative\"}" ("\"authoritative\",\"source\":\"" + String('a', 64) + "\"}")
                    "a source that is not text", swap "\"authoritative\"}" "\"authoritative\",\"source\":1}"
                    "a source null", swap "\"authoritative\"}" "\"authoritative\",\"source\":null}"
                    "a field beside the provenance's", swap "\"authoritative\"}" "\"authoritative\",\"derivedFrom\":\"x\"}"
                    "a malformed profile", swap "noProfileDeclared" "someProfile"
                    "a malformed pack", swap "noPackPinned" "somePack"
                    "another kind", swap "#change" "#kindNotWritten"
                    "a malformed stamp", swap ":0000:obst-single" ":000:obst-single"
                    "a time with +00:00", swap "Z\"}" "+00:00\"}"
                    "a time with -00:00", swap "Z\"}" "-00:00\"}"
                    "a time with trailing zeros", swap ":01Z\"}" ":01.0000000Z\"}"
                    "a time with no offset", swap ":01Z\"}" ":01\"}"
                    "an escaped character that need not be", swap "request-1" "request\\u002d1"
                    "a principal with a space", swap "principal-1" "principal 1"
                    "format 1 with an offset", swapOld "Z\"}" "+01:00\"}"
                    "format 1 to the second", swapOld ".0000000Z" "Z"
                    "format 1 in format 2's form", swapOld ":01.0000000Z" ":01Z"
                    "not an object", "[]"
                    "not JSON", "{" ]

              Expect.isOk (Commit.read text) "The text the door wrote is read."
              Expect.isOk (Commit.read older) "A format 1 text is read."

              for name, variant in variants do
                  Expect.notEqual variant (if name.StartsWith "format 1 " && not (name.Contains "provenance") then older else text) (sprintf "%s changed nothing" name)
                  Expect.isError (Commit.read variant) (sprintf "%s: %s" name variant) ]
