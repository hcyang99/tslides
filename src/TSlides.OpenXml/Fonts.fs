// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides.OpenXml

open System
open System.Buffers.Binary
open System.IO
open System.Text
open DocumentFormat.OpenXml.Packaging
open DocumentFormat.OpenXml.Presentation
open TSlides
open TSlides.OpenXml.Builder

module internal Fonts =
    // PowerPoint font-data parts contain EOT. An uncompressed v2.2 wrapper
    // keeps the complete, unmodified TrueType face and its font notices.
    let private embeddedOpenType path expectedFamily =
        let ttf = File.ReadAllBytes path
        let u16 offset = BinaryPrimitives.ReadUInt16BigEndian(ttf.AsSpan(offset, 2))
        let u32 offset = BinaryPrimitives.ReadUInt32BigEndian(ttf.AsSpan(offset, 4))
        let fail message = invalidOp $"Cannot embed '{path}': {message}"
        let font =
            try OpenType.read ttf
            with :? InvalidDataException as error -> fail error.Message
        let os2, os2Length = font.Os2, font.Os2Length
        if not font.TrueType then fail "expected TrueType outlines."
        if not font.Editable then fail $"font flags 0x{font.Rights:X4} do not permit editable embedding."
        if font.Family <> expectedFamily then fail $"expected family '{expectedFamily}', found '{font.Family}'."

        use output = new MemoryStream()
        use writer = new BinaryWriter(output)
        writer.Write(0u) // Total length, filled in after the names are written.
        writer.Write(uint32 ttf.Length)
        writer.Write(0x00020002u)
        writer.Write(0u) // Uncompressed full face.
        writer.Write(ttf, os2 + 32, 10) // PANOSE
        writer.Write(1uy) // DEFAULT_CHARSET
        writer.Write(byte (u16 (os2 + 62) &&& 1us))
        writer.Write(uint32 (u16 (os2 + 4))) // Weight
        writer.Write(font.Rights)
        writer.Write(0x504Cus)
        for offset in [ 42; 46; 50; 54 ] do writer.Write(u32 (os2 + offset))
        for offset in [ 78; 82 ] do
            writer.Write(if os2Length >= offset + 4 then u32 (os2 + offset) else 0u)
        writer.Write(u32 (font.Head + 8)) // Checksum adjustment
        for _ in 1 .. 4 do writer.Write(0u) // Reserved
        for id in [ 1us; 2us; 5us; 4us ] do
            let value = Encoding.Unicode.GetBytes(font.Name id)
            writer.Write(0us) // Padding
            writer.Write(uint16 value.Length)
            writer.Write(value)
        writer.Write(0us) // Padding
        writer.Write(0us) // Empty root string
        writer.Write(0x50475342u) // Empty root string checksum
        writer.Write(1252u) // EUDC code page
        writer.Write(0us) // Padding
        writer.Write(0us) // No signature
        writer.Write(0u) // EUDC flags
        writer.Write(0u) // No EUDC font
        writer.Write(ttf)
        output.Position <- 0L
        writer.Write(uint32 output.Length)
        output.ToArray()

    let write resources (deck: Deck) (part: PresentationPart) =
        let usedFaces =
            let textFonts (box: TextBox) =
                box.Lines |> Seq.collect _.Runs |> Seq.collect (function
                    | Glyphs text -> Seq.singleton text.Font
                    | InlineMath formula -> formula.Nodes |> Seq.collect MathNode.symbols |> Seq.map _.Font)
            seq {
                for slide in deck.Slides do
                    for element in slide.Elements do
                        match element.Paint with
                        | TextPaint text -> yield! textFonts text
                        | TablePaint table ->
                            for row in table.Rows do
                                for cell in row.Cells do yield! textFonts cell.Text
                        | _ -> ()
            } |> Set.ofSeq
        let fonts = deck.Fonts |> Seq.map (fun face -> face.Id, face) |> Map.ofSeq
        let roles = deck.FontRoles
        let sans = FontRoles.variants roles.Sans
        let mono = FontRoles.variants roles.Mono
        let named =
            roles.Families
            |> Map.toSeq
            |> Seq.map (fun (_, family) -> FontRoles.variants family)
            |> Seq.toList
        let families =
            // The master always uses sans. Include all variants of a used family for editing.
            [ yield! List.indexed sans
              if List.exists usedFaces.Contains mono then yield! List.indexed mono
              for family in named do
                  if List.exists usedFaces.Contains family then
                      yield! family |> List.indexed
              if usedFaces.Contains roles.InlineMathFallback then yield 0, roles.InlineMathFallback ]
            |> List.distinct
            |> List.groupBy (fun (_, id) -> fonts[id].Family)
        let list = EmbeddedFontList()
        let variants: (string -> EmbeddedFontDataIdType) array =
            [| (fun id -> RegularFont(Id = str id))
               (fun id -> BoldFont(Id = str id))
               (fun id -> ItalicFont(Id = str id))
               (fun id -> BoldItalicFont(Id = str id)) |]
        let mutable relationship = deck.Slides.Length + 2
        for family, faces in families do
            let embedded = EmbeddedFont()
            add embedded (Font(Typeface = str family))
            for variant, id in List.sortBy fst faces do
                let face = fonts[id]
                let bytes = embeddedOpenType (Path.Combine(resources, face.File)) family
                let partId = $"rId{relationship}"
                relationship <- relationship + 1
                let fontPart = part.AddFontPart(FontPartType.FontData, partId)
                use stream = new MemoryStream(bytes)
                fontPart.FeedData stream
                add embedded (variants[variant] partId)
            add list embedded
        part.Presentation.EmbedTrueTypeFonts <- boolValue true
        part.Presentation.SaveSubsetFonts <- boolValue false
        add part.Presentation list
