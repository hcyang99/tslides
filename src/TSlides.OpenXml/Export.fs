// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides.OpenXml

open System.Collections.Generic
open DocumentFormat.OpenXml
open DocumentFormat.OpenXml.Packaging
open TSlides
open TSlides.OpenXml.Builder

module Export =
    let write (path: string) (resources: string) (deck: Deck) =
        use document = PresentationDocument.Create(path, PresentationDocumentType.Presentation, true)
        let presentationPart = document.AddPresentationPart()
        let presentation = PPresentation()
        presentationPart.Presentation <- presentation
        add presentation (PSlideMasterIdList())
        add presentation (PSlideIdList())
        let width = int (Units.emu deck.Canvas.Width)
        let height = int (Units.emu deck.Canvas.Height)
        let ratio = deck.Template.Canvas.WidthMm / deck.Template.Canvas.HeightMm
        let sizeType = if abs (ratio - 16. / 9.) < 0.000001 then PSlideSizeValues.Screen16x9 else PSlideSizeValues.Custom
        add presentation
            (PSlideSize(Cx = i32 width, Cy = i32 height, Type = EnumValue<PSlideSizeValues>(sizeType)))
        add presentation
            (PNotesSize(
                Cx = i64 (Units.emu (Units.fromPoints 540.)),
                Cy = i64 (Units.emu (Units.fromPoints 720.))))

        let fonts = textFonts deck
        let media = Media.create deck resources
        let parts = Design.createParts fonts presentationPart deck media
        let slides =
            deck.Slides
            |> Array.map (fun source ->
                let layoutIndex = Array.findIndex (fun (layout: Layout) -> layout.Id = source.Layout) deck.Layouts
                let slidePart = presentationPart.AddNewPart<SlidePart>($"rId{source.Number + 1}")
                slidePart.AddPart(parts.Layouts[layoutIndex], "rId1") |> ignore
                Content.slide fonts deck source slidePart media
                slidePart)

        let masterId = PSlideMasterId(Id = u32 2147483648u)
        add presentation.SlideMasterIdList masterId
        masterId.RelationshipId <- str (presentationPart.GetIdOfPart parts.Master)
        slides
        |> Array.iteri (fun i slidePart ->
            let slideId = PSlideId(Id = u32 (256u + uint32 i))
            add presentation.SlideIdList slideId
            slideId.RelationshipId <- str (presentationPart.GetIdOfPart slidePart))

        Fonts.write resources deck presentationPart
        presentation.Save()
        document.Save()
