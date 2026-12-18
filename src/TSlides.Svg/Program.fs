// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides

open System
open System.IO
open System.Xml
open SkiaSharp
open Svg
open Svg.Model.Services
open Svg.Skia

module SvgConversion =
    let private gate = obj()
    let private cssDpi = 96f

    let private pixelsPerUnit em = function
        | SvgUnitType.Inch -> cssDpi
        | SvgUnitType.Centimeter -> cssDpi / 2.54f
        | SvgUnitType.Millimeter -> cssDpi / 25.4f
        | SvgUnitType.Point -> cssDpi / 72f
        | SvgUnitType.Pica -> cssDpi / 6f
        | SvgUnitType.Em -> em
        | SvgUnitType.Ex -> em / 2f
        | SvgUnitType.Percentage -> 0f
        | _ -> 1f

    let private openSvg (input: string) =
        SvgDocument.ResolveExternalElements <- ExternalType.None
        SvgDocument.ResolveExternalImages <- ExternalType.None
        use reader = XmlReader.Create(input, XmlReaderSettings(DtdProcessing = DtdProcessing.Ignore, XmlResolver = null))
        if reader.MoveToContent() <> XmlNodeType.Element || reader.LocalName <> "svg" then
            raise (InvalidDataException "Expected an SVG document.")
        let source =
            use document = reader.ReadSubtree()
            SvgService.Open document
        reader.Read() |> ignore
        if reader.MoveToContent() <> XmlNodeType.None then
            raise (InvalidDataException "Expected a single SVG document.")
        if isNull source then raise (InvalidDataException "Could not read the SVG document.")

        // Without an explicit viewport, percentages refer to the viewBox size,
        // excluding its origin. Normalize them before Svg.Skia records the picture.
        let viewBox = source.ViewBox
        if viewBox.Width > 0f && viewBox.Height > 0f then
            let viewportLength extent (value: SvgUnit) =
                if value.Type = SvgUnitType.Percentage then
                    SvgUnit(SvgUnitType.Pixel, extent * value.Value / 100f)
                else value
            source.Width <- viewportLength viewBox.Width source.Width
            source.Height <- viewportLength viewBox.Height source.Height

        let em = source.FontSize.Value * pixelsPerUnit 12f source.FontSize.Type
        let svgWidth = source.Width.Value * pixelsPerUnit em source.Width.Type
        let svgHeight = source.Height.Value * pixelsPerUnit em source.Height.Type
        let fractional =
            svgWidth > 0f && svgHeight > 0f && Single.IsFinite svgWidth && Single.IsFinite svgHeight
            && (svgWidth <> MathF.Round svgWidth || svgHeight <> MathF.Round svgHeight)
        if fractional then
            // Svg.Skia rounds the recording viewport to pixels. Enlarge the recording
            // while keeping its user coordinate system, then draw it at the original size.
            let fits density length =
                let pixels = MathF.Round(length * density)
                pixels >= 1f && abs (pixels / density - length) < 0.001f
            let density =
                [ 1f; 10f; 100f ] |> List.tryFind (fun density -> fits density svgWidth && fits density svgHeight)
                |> Option.defaultValue 1000f
            if viewBox.Width <= 0f || viewBox.Height <= 0f then
                source.ViewBox <- SvgViewBox(0f, 0f, svgWidth, svgHeight)
            source.Width <- SvgUnit(SvgUnitType.Pixel, max 1f (MathF.Round(svgWidth * density)))
            source.Height <- SvgUnit(SvgUnitType.Pixel, max 1f (MathF.Round(svgHeight * density)))

        let svg = new SKSvg()
        try
            let picture = svg.FromSvgDocument source
            if isNull picture || picture.CullRect.IsEmpty
               || not (Single.IsFinite picture.CullRect.Width && Single.IsFinite picture.CullRect.Height) then
                raise (InvalidDataException "The SVG does not have a positive viewport.")
            let bounds = picture.CullRect
            let viewportWidth, viewportHeight =
                if fractional then svgWidth, svgHeight else bounds.Width, bounds.Height
            svg, bounds, viewportWidth, viewportHeight
        with _ ->
            svg.Dispose()
            reraise()

    let load (input: string) =
        lock gate (fun () ->
            let svg, _, _, _ = openSvg input
            svg)

    let convert (input: string) (output: string) =
        lock gate (fun () ->
            let svg, bounds, viewportWidth, viewportHeight = openSvg input
            use svg = svg
            // SVG uses 96 CSS pixels per inch; PDF uses 72 points per inch.
            let scale = 72f / cssDpi
            let width, height = MathF.Ceiling viewportWidth, MathF.Ceiling viewportHeight
            // Skia rounds page dimensions to its raster grid. Pad to whole pixels
            // so it never clips fractional edges, and let the caller trim the padding.
            use stream = File.Create output
            use pdf = SKDocument.CreatePdf(stream, SKDocumentPdfMetadata(cssDpi))
            let canvas = pdf.BeginPage(width * scale, height * scale)
            canvas.Scale(scale * viewportWidth / bounds.Width, scale * viewportHeight / bounds.Height)
            canvas.Translate(-bounds.Left, -bounds.Top)
            canvas.DrawPicture svg.Picture
            pdf.EndPage()
            pdf.Close()
            float (width - viewportWidth) * float scale, float (height - viewportHeight) * float scale)
