// SPDX-License-Identifier: MPL-2.0
/// The record of an epoch in `log_epoch` (OB-KDR-008, answers 9, 54 and 64, item T13 of the review of 2026-12-08). Its laws are that the reader reads back what the writer wrote in both formats, that one value has one text whatever the order it was built in, that the text a record of format 1 was written in before T13 still reads, with no principal stated, and that only the canonical text of a record whose every field passes its check is read. The commands write format 2, with the operator's principal, and refuse a principal or a time the metadata refuses before anything changes.
module Obrys.Store.Sqlite.Tests.EpochMetadataTests

open System
open System.Globalization
open System.IO
open System.Text.Json
open Expecto
open FsCheck
open FsCheck.FSharp
open Obrys.Store.Log
open Obrys.Store.Log.MetadataText
open Obrys.Store.Sqlite
open Obrys.Store.Sqlite.EpochMetadata
open Obrys.Store.Sqlite.Restore
open Obrys.Store.Sqlite.Tests.Generators
open Obrys.Store.Sqlite.Tests.Support

/// The record's module, by a name of its own, since the record's type shares the module's name and `Restore` has a `create` too.
module Record = Obrys.Store.Sqlite.EpochMetadata

/// A fixed instant, so no test reads the clock.
let private baseTime = DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero)

// ---------------------------------------------------------------------------------------------- generators

/// Offsets in minutes across the range a host can give, -14:00 to +14:00, with the edges, the zero and offsets that are not a whole hour.
let private offsetGen: Gen<TimeSpan> =
    Gen.oneof [ Gen.choose (-14 * 60, 14 * 60); Gen.elements [ -840; -570; -1; 0; 1; 330; 345; 840 ] ]
    |> Gen.map (fun minutes -> TimeSpan.FromMinutes(float minutes))

/// The ticks of an instant a stamp can hold, with the edges, whole seconds and single ticks.
let private instantGen: Gen<int64> =
    let first = DateTimeOffset.UnixEpoch.UtcTicks
    let last = first + MaxPhysical * TimeSpan.TicksPerMillisecond + (TimeSpan.TicksPerMillisecond - 1L)

    Gen.oneof
        [ Gen.choose64 (first, last)
          Gen.elements [ first; first + 1L; last - 1L; last ]
          Gen.choose64 (0L, MaxPhysical / 1000L) |> Gen.map (fun seconds -> first + seconds * TimeSpan.TicksPerSecond) ]

let private hostTimeGen: Gen<DateTimeOffset> =
    Gen.zip instantGen offsetGen |> Gen.map (fun (ticks, offset) -> DateTimeOffset(ticks, TimeSpan.Zero).ToOffset offset)

/// An opaque identifier, with the characters RFC 8785 escapes and the longest.
let private principalGen: Gen<string> =
    Gen.elements [ "operator-1"; "p"; "a\"b"; "a\\b"; "~!#$%&'()*+,-./:;<=>?@[]^_`{|}"; String('o', OpaqueLimit) ]

/// A whole number of 1 to the largest RFC 8785 writes exactly, with the edges.
let private wholeGen: Gen<int64> =
    Gen.oneof [ Gen.choose64 (1L, MaxExactInteger); Gen.elements [ 1L; 2L; MaxExactInteger - 1L; MaxExactInteger ]; Gen.choose64 (1L, 1000L) ]

let private beginningGen: Gen<Beginning> =
    gen {
        let! epoch = wholeGen
        let! head = Gen.oneof [ Gen.constant None; wholeGen |> Gen.map Some ]
        let at = Epoch.create epoch |> ok "an epoch"
        let sequence = head |> Option.map (fun value -> Sequence.create value |> ok "a sequence")
        return! Gen.elements [ Creation; Restoration(at, sequence) ]
    }

/// A record as held, in either format, every field well formed. A format 1 time is in UTC, as that format holds it.
let private recordGen: Gen<EpochMetadata> =
    gen {
        let! form = Gen.oneof [ Gen.constant Format1; principalGen |> Gen.map Format2 ]
        let! beginning = beginningGen
        let! time = hostTimeGen
        return { Form = form; Beginning = beginning; Time = (if form = Format1 then time.ToUniversalTime() else time) }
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

/// The text the commands wrote before T13, by the very `sprintf` they used, for a creation and for a restoration with its backup's head or 0.
let private writtenBeforeT13 (beginning: Beginning) (time: DateTimeOffset) : string =
    let timeText = time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture)

    match beginning with
    | Creation -> sprintf "{\"createdAt\":\"%s\",\"kind\":\"create\"}" timeText
    | Restoration(epoch, head) ->
        sprintf
            "{\"backup\":{\"epoch\":%d,\"head\":%d},\"kind\":\"restore\",\"restoredAt\":\"%s\"}"
            epoch.Value
            (head |> Option.map (fun sequence -> sequence.Value) |> Option.defaultValue 0L)
            timeText

/// Every record of a closed log's file, by epoch.
let private recordsOf (path: string) : (int64 * string) list =
    let joined = scalar path "SELECT group_concat(epoch || char(31) || record, char(30)) FROM (SELECT epoch, record FROM log_epoch ORDER BY epoch)"

    joined.Split '\030'
    |> Array.map (fun row ->
        match row.Split '\031' with
        | [| epoch; record |] -> Int64.Parse(epoch, CultureInfo.InvariantCulture), record
        | _ -> failtestf "a row of log_epoch is not an epoch and a record: %s" row)
    |> List.ofArray

[<Tests>]
let tests =
    testList
        "The record of an epoch"
        [ testPropertyWithConfig propertyConfig "the reader reads back what the writer wrote, in both formats, and the text is RFC 8785's"
          <| Prop.forAll (Arb.fromGen recordGen) (fun record ->
              let text = Record.write record
              // The framework's own writer, given the parsed text, writes it again unchanged, an independent reading that no white space or escape differs from RFC 8785's for text of these characters.
              use document = JsonDocument.Parse(text: string)
              let again = JsonSerializer.Serialize(document.RootElement, JsonSerializerOptions(Encoder = Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping))
              Record.read text = Ok record && again = text && principal record = (match record.Form with Format1 -> None | Format2 p -> Some p))

          testPropertyWithConfig propertyConfig "the canonical text is the same whatever the order of keys and the white space of a text read, and only the canonical text is read"
          <| Prop.forAll (Arb.fromGen (Gen.zip recordGen (Gen.choose (0, Int32.MaxValue)))) (fun (record, seed) ->
              let text = Record.write record
              let variant = reordered seed text
              Record.parse variant |> Result.map Record.write = Ok text && (variant = text || Result.isError (Record.read variant)))

          testPropertyWithConfig propertyConfig "a record is the same bytes for equal inputs, whatever the order it was built in, on a repeat and under a permutation"
          <| Prop.forAll (Arb.fromGen (Gen.zip3 (Gen.listOf (Gen.zip3 beginningGen principalGen hostTimeGen)) (Gen.choose (0, Int32.MaxValue)) (Gen.elements [ true; false ]))) (fun (inputs, seed, viaUtc) ->
              let sealedText (beginning, principal, time: DateTimeOffset) =
                  // The same instant and offset, built from its UTC ticks and shifted, or from its clock time at its offset.
                  let rebuilt = if viaUtc then DateTimeOffset(time.UtcTicks, TimeSpan.Zero).ToOffset time.Offset else DateTimeOffset(time.DateTime, time.Offset)
                  Record.create beginning principal rebuilt |> Result.bind Record.seal |> Result.map (fun text -> text.Text)

              let texts = inputs |> List.map sealedText
              let random = Random seed
              let permutation = inputs |> List.indexed |> List.sortBy (fun _ -> random.Next())

              texts = (inputs |> List.map sealedText)
              && (permutation |> List.map (snd >> sealedText)) = (permutation |> List.map (fun (i, _) -> texts[i]))
              && texts |> List.forall (fun text -> text |> Result.bind (fun t -> Record.read t |> Result.map (fun r -> Record.write r = t)) = Ok true))

          testPropertyWithConfig propertyConfig "a record written before T13 reads, in format 1, with no principal stated, and writes back to the same text"
          <| Prop.forAll (Arb.fromGen (Gen.zip beginningGen hostTimeGen)) (fun (beginning, time) ->
              let text = writtenBeforeT13 beginning time

              match Record.read text with
              | Ok record -> record.Form = Format1 && principal record = None && record.Beginning = beginning && record.Time.EqualsExact(time.ToUniversalTime()) && Record.write record = text
              | Error _ -> false)

          testCase "the records the commands wrote before T13 read, as the tests of OB-3c5 pinned them"
          <| fun () ->
              let restore = "{\"backup\":{\"epoch\":1,\"head\":4},\"kind\":\"restore\",\"restoredAt\":\"2026-12-07T09:00:00.0000000Z\"}"
              let create = "{\"createdAt\":\"2026-12-07T09:00:00.0000000Z\",\"kind\":\"create\"}"
              let empty = "{\"backup\":{\"epoch\":2,\"head\":0},\"kind\":\"restore\",\"restoredAt\":\"2026-12-07T09:00:00.0000000Z\"}"
              let at = DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero)
              let epoch n = Epoch.create n |> ok "an epoch"
              Expect.equal (Record.read restore) (Ok { Form = Format1; Beginning = Restoration(epoch 1L, Some(Sequence.create 4L |> ok "4")); Time = at }) "A restore's record."
              Expect.equal (Record.read create) (Ok { Form = Format1; Beginning = Creation; Time = at }) "A create's record."
              Expect.equal (Record.read empty) (Ok { Form = Format1; Beginning = Restoration(epoch 2L, None); Time = at }) "A restore of a backup with no entry, its head 0."

          testCase "a format 2 record is written as these texts"
          <| fun () ->
              let at = DateTimeOffset(2026, 12, 9, 14, 35, 0, 500, TimeSpan.FromMinutes 330.0)
              let epoch = Epoch.create 1L |> ok "an epoch"
              let write beginning = Record.create beginning "operator-1" at |> Result.bind Record.seal |> Result.map (fun text -> text.Text)
              Expect.equal (write Creation) (Ok "{\"createdAt\":\"2026-12-09T14:35:00.5+05:30\",\"format\":2,\"kind\":\"create\",\"principal\":\"operator-1\"}") "A create's record."
              Expect.equal (write (Restoration(epoch, Some(Sequence.create 4L |> ok "4")))) (Ok "{\"backup\":{\"epoch\":1,\"head\":4},\"format\":2,\"kind\":\"restore\",\"principal\":\"operator-1\",\"restoredAt\":\"2026-12-09T14:35:00.5+05:30\"}") "A restore's record."
              Expect.equal (write (Restoration(epoch, None))) (Ok "{\"backup\":{\"epoch\":1},\"format\":2,\"kind\":\"restore\",\"principal\":\"operator-1\",\"restoredAt\":\"2026-12-09T14:35:00.5+05:30\"}") "A restore of a backup with no entry has no head."
              Expect.isError (Record.seal { Form = Format1; Beginning = Creation; Time = baseTime }) "The commands write format 2 alone."

          testCase "a principal or a time the metadata refuses is refused, and so is a number RFC 8785 cannot write exactly"
          <| fun () ->
              for bad in [ ""; " "; "a b"; "a\tb"; "é"; "a\u0000b"; String('x', OpaqueLimit + 1) ] do
                  Expect.isError (Record.create Creation bad baseTime) (sprintf "the principal %A" bad)

              Expect.isError (Record.create Creation "p" (DateTimeOffset(1969, 12, 31, 23, 59, 59, TimeSpan.Zero))) "a time before 1970"
              Expect.isError (Record.create Creation "p" (DateTimeOffset(2287, 1, 1, 0, 0, 0, TimeSpan.Zero))) "a time past thirteen digits of milliseconds"
              Expect.isError (Record.create (Restoration(Epoch.create (MaxExactInteger + 1L) |> ok "an epoch", None)) "p" baseTime) "an epoch past 2^53 - 1"
              Expect.isError (Record.create (Restoration(Epoch.first, Some(Sequence.create (MaxExactInteger + 1L) |> ok "a sequence"))) "p" baseTime) "a head past 2^53 - 1"

          testCase "each text that is not a record's canonical text is refused"
          <| fun () ->
              let good = "{\"createdAt\":\"2026-12-09T09:00:00Z\",\"format\":2,\"kind\":\"create\",\"principal\":\"operator-1\"}"
              Expect.isOk (Record.read good) "the text itself"

              for text in
                  [ ""
                    "[]"
                    "{}"
                    "not json"
                    // Format 1 never had a format field.
                    "{\"createdAt\":\"2026-12-07T09:00:00.0000000Z\",\"format\":1,\"kind\":\"create\"}"
                    "{\"createdAt\":\"2026-12-09T09:00:00Z\",\"format\":3,\"kind\":\"create\",\"principal\":\"operator-1\"}"
                    "{\"createdAt\":\"2026-12-09T09:00:00Z\",\"format\":\"2\",\"kind\":\"create\",\"principal\":\"operator-1\"}"
                    // Format 2 with no principal, and format 1 with one.
                    "{\"createdAt\":\"2026-12-09T09:00:00Z\",\"format\":2,\"kind\":\"create\"}"
                    "{\"createdAt\":\"2026-12-07T09:00:00.0000000Z\",\"kind\":\"create\",\"principal\":\"operator-1\"}"
                    "{\"createdAt\":\"2026-12-09T09:00:00Z\",\"format\":2,\"kind\":\"create\",\"principal\":\"an operator\"}"
                    "{\"createdAt\":\"2026-12-09T09:00:00Z\",\"format\":2,\"kind\":\"create\",\"principal\":7}"
                    // A time in the other format's form, one not canonical, and one with no offset.
                    "{\"createdAt\":\"2026-12-09T09:00:00Z\",\"kind\":\"create\"}"
                    "{\"createdAt\":\"2026-12-07T09:00:00.0000000Z\",\"format\":2,\"kind\":\"create\",\"principal\":\"operator-1\"}"
                    "{\"createdAt\":\"2026-12-09T09:00:00+00:00\",\"format\":2,\"kind\":\"create\",\"principal\":\"operator-1\"}"
                    "{\"createdAt\":\"2026-12-09T09:00:00\",\"format\":2,\"kind\":\"create\",\"principal\":\"operator-1\"}"
                    // A kind this build does not read, and the time under the other kind's name.
                    "{\"createdAt\":\"2026-12-09T09:00:00Z\",\"format\":2,\"kind\":\"migrate\",\"principal\":\"operator-1\"}"
                    "{\"format\":2,\"kind\":\"create\",\"principal\":\"operator-1\",\"restoredAt\":\"2026-12-09T09:00:00Z\"}"
                    // A field this build does not write.
                    "{\"createdAt\":\"2026-12-09T09:00:00Z\",\"format\":2,\"kind\":\"create\",\"note\":\"x\",\"principal\":\"operator-1\"}"
                    // A restore with no backup, with a head of 0 in format 2, with a negative or fractional epoch, and with a head missing in format 1.
                    "{\"format\":2,\"kind\":\"restore\",\"principal\":\"operator-1\",\"restoredAt\":\"2026-12-09T09:00:00Z\"}"
                    "{\"backup\":{\"epoch\":1,\"head\":0},\"format\":2,\"kind\":\"restore\",\"principal\":\"operator-1\",\"restoredAt\":\"2026-12-09T09:00:00Z\"}"
                    "{\"backup\":{\"epoch\":-1,\"head\":4},\"format\":2,\"kind\":\"restore\",\"principal\":\"operator-1\",\"restoredAt\":\"2026-12-09T09:00:00Z\"}"
                    "{\"backup\":{\"epoch\":1.5,\"head\":4},\"format\":2,\"kind\":\"restore\",\"principal\":\"operator-1\",\"restoredAt\":\"2026-12-09T09:00:00Z\"}"
                    "{\"backup\":{\"epoch\":1e0,\"head\":4},\"format\":2,\"kind\":\"restore\",\"principal\":\"operator-1\",\"restoredAt\":\"2026-12-09T09:00:00Z\"}"
                    "{\"backup\":{\"epoch\":9007199254740992},\"format\":2,\"kind\":\"restore\",\"principal\":\"operator-1\",\"restoredAt\":\"2026-12-09T09:00:00Z\"}"
                    "{\"backup\":{\"epoch\":1},\"kind\":\"restore\",\"restoredAt\":\"2026-12-07T09:00:00.0000000Z\"}"
                    // White space and the keys out of order.
                    " " + good
                    "{\"format\":2,\"createdAt\":\"2026-12-09T09:00:00Z\",\"kind\":\"create\",\"principal\":\"operator-1\"}" ] do
                  Expect.isError (Record.read text) (sprintf "the text %s" text)

          testCase "create and restore write format 2 with the operator's principal, and the backup's format 1 records still read after a restore"
          <| fun () ->
              use folder = new TempFolder()
              let path = folder.File "log.db"
              let recordPath = folder.File "log.epochs"
              let backupPath = folder.File "backup.db"
              // A log as the commands made it before T13, its epoch 1 recorded in format 1, and its epoch record beside it.
              let before = DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero)
              SqliteLog.create (options path smallCaps) (text "record" (writtenBeforeT13 Creation before)) |> ok "the old create"
              EpochFile.write recordPath false { Epoch = Epoch.first; State = EpochFile.Begun } |> ok "the epoch record"

              (use log = SqliteLog.openFile (options path smallCaps) |> ok "open"
               log.Append(expectAt log, entry 1L) |> ok "an append" |> ignore
               Restore.backup log backupPath |> ok "the backup" |> ignore)

              let at = DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.FromHours 1.0)
              Restore.restore (options path smallCaps) recordPath backupPath "operator-2" at |> ok "the restore" |> ignore

              let records = recordsOf path |> List.map (fun (epoch, text) -> epoch, Record.read text |> ok (sprintf "the record of epoch %d" epoch))
              Expect.equal (records |> List.map fst) [ 1L; 2L ] "The log holds the backup's epoch and the restore's."
              Expect.equal (records |> List.map (snd >> principal)) [ None; Some "operator-2" ] "Epoch 1 states no principal, and epoch 2 names the operator's."
              Expect.equal (snd records[1]) { Form = Format2 "operator-2"; Beginning = Restoration(Epoch.first, Some Sequence.first); Time = at } "The restore's record, its time at the offset the host gave."

          testCase "create and restore refuse a principal or a time the metadata refuses, before anything is made or held"
          <| fun () ->
              use folder = new TempFolder()
              let path = folder.File "log.db"
              let recordPath = folder.File "log.epochs"

              match Restore.create (options path smallCaps) recordPath "an operator" baseTime with
              | Error(MetadataRefused _) -> ()
              | other -> failtestf "A principal with a space should be refused, and gave %A." other

              match Restore.create (options path smallCaps) recordPath "operator-1" (DateTimeOffset(1969, 1, 1, 0, 0, 0, TimeSpan.Zero)) with
              | Error(MetadataRefused _) -> ()
              | other -> failtestf "A time before 1970 should be refused, and gave %A." other

              Expect.isFalse (File.Exists path || File.Exists recordPath) "Nothing is made."
              Restore.create (options path smallCaps) recordPath "operator-1" baseTime |> ok "create"
              let backupPath = folder.File "backup.db"

              (use log = SqliteLog.openFile (options path smallCaps) |> ok "open"
               Restore.backup log backupPath |> ok "the backup" |> ignore)

              let held = File.ReadAllText recordPath

              match Restore.restore (options path smallCaps) recordPath backupPath "" baseTime with
              | Error(MetadataRefused _) -> ()
              | other -> failtestf "An empty principal should be refused, and gave %A." other

              Expect.equal (File.ReadAllText recordPath) held "The epoch record is unchanged."
              Expect.isFalse (File.Exists(path + ".restoring")) "Nothing was staged."
              Expect.equal (recordsOf path |> List.map fst) [ 1L ] "The log is unchanged."

              // The refusal comes before the log is claimed, so a log another holder has open gives the refusal of the principal and not LogInUse.
              (use _holder = SqliteLog.openFile (options path smallCaps) |> ok "a holder of the log"

               match Restore.restore (options path smallCaps) recordPath backupPath "" baseTime with
               | Error(MetadataRefused _) -> ()
               | other -> failtestf "An empty principal should be refused before the log is claimed, and gave %A." other) ]
