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

          testPropertyWithConfig propertyConfig "the reader reads back what the writer wrote, in any offset of the time given, and the text is RFC 8785's"
          <| Prop.forAll
              (Arb.fromGen (
                  gen {
                      let! cause = Gen.elements [ "request-1"; "a\"b"; "a\\b"; "~!#$%&'()*+,-./:;<=>?@[]^_`{|}" ]
                      let! millis = Gen.choose64 (0L, 10_000_000L)
                      let! offset = Gen.choose (-14 * 60, 14 * 60)
                      let! head = Gen.oneof [ Gen.constant None; stampGen |> Gen.map Some ]
                      return cause, millis, offset, head
                  }
              ))
              (fun (cause, millis, offset, head) ->
                  let time = (at millis).ToOffset(TimeSpan.FromMinutes(float offset))
                  let metadata = CommitMetadata.create cause "principal-1" time |> ok "metadata"

                  match nextStamp time head with
                  | Error _ -> true
                  | Ok stamp ->
                      let recorded = Commit.record Obrys.Domain.Namespaces.ChangeCause metadata stamp
                      let text = Commit.write recorded
                      // The framework's own writer, given the parsed text, writes it again unchanged, an independent reading that no white space or escape differs from RFC 8785's for text of these characters. The order of keys is held by the refusals below.
                      use document = JsonDocument.Parse(text: string)
                      let roundTrip = JsonSerializer.Serialize(document.RootElement, JsonSerializerOptions(Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping))
                      Commit.read text = Ok recorded && roundTrip = text && recorded.RecordedAt = timeText (at millis))

          testCase "the reader refuses a text that is not canonical or holds a field out of its form"
          <| fun () ->
              let text, _ = metadataText 1000L None
              let swap (one: string) (two: string) = text.Replace(one, two)

              let variants =
                  [ "white space", swap "," ", "
                    "a key out of order", swap "{\"identifier\":\"request-1\",\"kind\":\"" "{\"kind\":\"" |> fun t -> t.Replace("change\"}", "change\",\"identifier\":\"request-1\"}")
                    "a duplicate key", text.Replace("\"principal\":", "\"principal\":\"x\",\"principal\":")
                    "a missing field", text.Replace(",\"principal\":\"principal-1\"", "")
                    "format 2", swap "\"format\":1" "\"format\":2"
                    "format as text", swap "\"format\":1" "\"format\":\"1\""
                    "another profile", swap "noProfileDeclared" "someProfile"
                    "another pack", swap "noPackPinned" "somePack"
                    "another kind", swap "#change" "#kindNotWritten"
                    "a malformed stamp", swap ":0000:obst-single" ":000:obst-single"
                    "a time with an offset", swap "Z\"}" "+00:00\"}"
                    "a time to the second", swap ".0000000Z" "Z"
                    "an escaped character that need not be", swap "request-1" "request\\u002d1"
                    "a principal with a space", swap "principal-1" "principal 1"
                    "not an object", "[]"
                    "not JSON", "{" ]

              Expect.isOk (Commit.read text) "The text the writer wrote is read."

              for name, variant in variants do
                  Expect.isError (Commit.read variant) (sprintf "%s: %s" name variant) ]
