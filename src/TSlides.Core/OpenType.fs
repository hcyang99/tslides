// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides

open System
open System.Buffers.Binary
open System.IO
open System.Text

module OpenType =
    let read (bytes: byte array) =
        let fail message = raise (InvalidDataException message)
        let u16 offset = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(offset, 2))
        let u32 offset = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset, 4))
        if bytes.Length < 12 then fail "Expected a static OpenType font."
        let trueType = u32 0 = 0x00010000u
        if not trueType && u32 0 <> 0x4F54544Fu then fail "Expected a static OpenType font."
        let count = int (u16 4)
        if 12 + 16 * count > bytes.Length then fail "Invalid font table directory."
        let tables =
            [ for index in 0 .. count - 1 do
                let entry = 12 + 16 * index
                let offset, length = int64 (u32 (entry + 8)), int64 (u32 (entry + 12))
                if offset + length > int64 bytes.Length then fail "A font table extends beyond the file."
                yield Encoding.ASCII.GetString(bytes, entry, 4), (int offset, int length) ]
            |> Map.ofList
        if tables.ContainsKey "fvar" then fail "Variable fonts are not supported."
        let table tag minimum =
            match tables.TryFind tag with
            | Some (offset, length) when length >= minimum -> offset, length
            | _ -> fail $"Missing or truncated '{tag}' table."
        let head, _ = table "head" 46
        let hhea, _ = table "hhea" 6
        let os2, os2Length = table "OS/2" 64
        let name, nameLength = table "name" 6
        let nameCount, stringStart = int (u16 (name + 2)), int (u16 (name + 4))
        if 6 + 12 * nameCount > nameLength || stringStart > nameLength then fail "Invalid font name table."
        let nameString id =
            [ 0 .. nameCount - 1 ]
            |> List.choose (fun index ->
                let entry = name + 6 + index * 12
                let platform, language = u16 entry, u16 (entry + 4)
                if (platform = 0us || platform = 3us) && u16 (entry + 6) = id then
                    let offset, size = stringStart + int (u16 (entry + 10)), int (u16 (entry + 8))
                    if offset + size > nameLength || size % 2 <> 0 then fail "Invalid font name record."
                    let value = Encoding.BigEndianUnicode.GetString(bytes, name + offset, size)
                    if String.IsNullOrWhiteSpace value then None
                    else Some((if platform = 3us && language = 0x0409us then 0 elif platform = 3us then 1 else 2), value)
                else None)
            |> List.sortBy fst
            |> List.tryHead
            |> Option.map snd
            |> Option.defaultWith (fun () -> fail $"Missing font name record {id}.")
        let unitsPerEm = int (u16 (head + 18))
        let ascent = int (int16 (u16 (hhea + 4)))
        if unitsPerEm < 16 || unitsPerEm > 16384 || ascent <= 0 then fail "Invalid font metrics."
        let style = u16 (head + 44)
        let rights = u16 (os2 + 8)
        {| TrueType = trueType
           Family = nameString 1us
           Name = nameString
           Bold = style &&& 1us <> 0us
           Italic = style &&& 2us <> 0us
           AscentRatio = float ascent / float unitsPerEm
           HasMath = tables.ContainsKey "MATH"
           Rights = rights
           Editable = rights = 0us || rights = 8us || rights = 0x108us || rights = 0x100us
           Os2 = os2
           Os2Length = os2Length
           Head = head |}
