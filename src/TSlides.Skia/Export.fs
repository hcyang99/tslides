// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides.Skia

open System
open System.IO
open System.Collections.Generic
open SkiaSharp
open Svg.Skia
open TSlides

module Export =
    let private pt value = float32 (Units.points value)
    let private rect (b: Bounds) = SKRect.Create(pt b.X, pt b.Y, pt b.Width, pt b.Height)
    let private color (value: string) = SKColor.Parse("#" + value)

    type private Renderer(deck: Deck, resources: string) =
        let faces = Dictionary<string, SKTypeface>()
        let images = Dictionary<string, SKSvg>()
        let fontFiles = deck.Fonts |> Array.map (fun f -> f.Id, f) |> Map.ofArray
        let assets = deck.Assets |> Array.map (fun a -> a.Id, a) |> Map.ofArray
        let font id =
            match faces.TryGetValue id with
            | true, face -> face
            | _ ->
                let resource = fontFiles[id]
                let face = SKTypeface.FromFile(Path.Combine(resources, resource.File), resource.FaceIndex)
                if isNull face then invalidOp $"Skia could not load '{resource.File}'."
                faces.Add(id, face)
                face
        let picture (canvas: SKCanvas) (picture: Picture) =
            let svg =
                match images.TryGetValue picture.AssetId with
                | true, image -> image
                | _ ->
                    let resource = assets[picture.AssetId]
                    let image =
                        try SvgConversion.load (Path.Combine(resources, resource.Svg))
                        with error -> invalidOp $"Skia could not load '{resource.Svg}': {error.Message}"
                    images.Add(picture.AssetId, image)
                    image
            let view = svg.Picture.CullRect
            if view.IsEmpty then invalidOp $"Empty SVG viewport for '{picture.AssetId}'."
            let area = rect picture.Bounds
            let clipArea = match picture.Clip with Some value -> rect value | None -> area
            canvas.Save() |> ignore
            canvas.ClipRect clipArea
            canvas.Translate(area.Left, area.Top)
            canvas.Scale(area.Width / view.Width, area.Height / view.Height)
            canvas.Translate(-view.Left, -view.Top)
            canvas.DrawPicture svg.Picture
            canvas.Restore()
        let text (canvas: SKCanvas) (text: TextBox) =
            use ink = new SKPaint(Color = color text.Color, IsAntialias = true)
            let draw (run: TextFragment) =
                if run.Glyphs.Length > 0 then
                    let face = font run.Font
                    use font = new SKFont(face, pt run.Size)
                    font.Subpixel <- true
                    font.Hinting <- SKFontHinting.None
                    use builder = new SKTextBlobBuilder()
                    let buffer = builder.AllocatePositionedRun(font, run.Glyphs.Length)
                    let ids = buffer.Glyphs
                    let positions = buffer.Positions
                    for i in 0 .. run.Glyphs.Length - 1 do
                        let glyph = run.Glyphs[i]
                        if glyph.GlyphId >= face.GlyphCount then invalidOp $"Invalid glyph ID in '{run.Font}'."
                        ids[i] <- uint16 glyph.GlyphId
                        positions[i] <- SKPoint(pt glyph.X, pt glyph.Y)
                    use blob = builder.Build()
                    canvas.DrawText(blob, 0f, 0f, ink)
            for line in text.Lines do
                for segment in line.Runs do
                    match segment with
                    | InlineMath formula -> formula.Nodes |> Seq.collect MathNode.symbols |> Seq.iter draw
                    | Glyphs run -> draw run
        let shape (canvas: SKCanvas) (shape: Shape) =
            let area = rect shape.Bounds
            let radius = pt shape.Corner
            use paint = new SKPaint(Color = color shape.Fill, IsAntialias = true)
            match shape.Role with
            | "bullet-right" ->
                use builder = new SKPathBuilder()
                builder.MoveTo(area.Left, area.Top) |> ignore
                builder.LineTo(area.Right, area.MidY) |> ignore
                builder.LineTo(area.Left, area.Bottom) |> ignore
                builder.Close() |> ignore
                use path = builder.Detach()
                canvas.DrawPath(path, paint)
            | "panel-strip" ->
                use rounded = new SKRoundRect()
                rounded.SetRectRadii(area, [| SKPoint(radius, radius); SKPoint(radius, radius); SKPoint.Empty; SKPoint.Empty |])
                canvas.DrawRoundRect(rounded, paint)
            | _ -> canvas.DrawRoundRect(area, radius, radius, paint)
        let table (canvas: SKCanvas) (grid: TableGrid) =
            let area = rect grid.Bounds
            let style = deck.Template.Table
            use paint = new SKPaint(IsAntialias = true, Color = color deck.Template.Colors["ink"])
            let line width x1 y1 x2 y2 =
                if width > 0 then
                    paint.StrokeWidth <- pt width
                    canvas.DrawLine(x1, y1, x2, y2, paint)
            let horizontal boundary y =
                line (TableRules.horizontal style grid boundary) area.Left y area.Right y
            let mutable y = grid.Bounds.Y
            horizontal 0 area.Top
            for index, row in Array.indexed grid.Rows do
                y <- y + row.Height
                horizontal (index + 1) (pt y)
                for cell in row.Cells do
                    text canvas cell.Text
            let mutable x = grid.Bounds.X
            for index, column in Array.indexed grid.Columns do
                x <- x + column.Width
                let boundary = pt x
                line (TableRules.vertical style grid (index + 1)) boundary area.Top boundary area.Bottom
        member _.Draw(canvas: SKCanvas, layoutId: string, elements: Element array) =
            let layout =
                match deck.Layouts |> Array.tryFind (fun layout -> layout.Id = layoutId) with
                | Some layout -> layout
                | None -> invalidOp $"Unknown layout '{layoutId}'."
            use background = new SKPaint(Color = color layout.BackgroundColor, IsAntialias = false)
            canvas.DrawRect(rect deck.Canvas, background)
            for element in Array.append layout.Elements elements do
                match element.Paint with
                | TextPaint box -> text canvas box
                | ShapePaint decorations -> shape canvas decorations
                | TablePaint grid -> table canvas grid
                | PicturePaint image -> picture canvas image
        interface IDisposable with
            member _.Dispose() =
                for image in images.Values do image.Dispose()
                for face in faces.Values do face.Dispose()

    let private frames expandClicks (slides: Slide array) =
        seq {
            for slide in slides do
                let name = $"slide-{slide.Number:D3}"
                if not expandClicks || Array.isEmpty slide.Clicks then
                    yield name, slide.Layout, slide.Elements
                else
                    let entrances =
                        slide.Clicks
                        |> Seq.collect _.Actions
                        |> Seq.choose (fun action -> if action.Kind = Appear then Some action.Target else None)
                    let hidden = HashSet<string>(entrances)
                    let frame step =
                        let visible = slide.Elements |> Array.filter (fun element -> not (hidden.Contains element.BlockId))
                        $"{name}-step-{step:D3}", slide.Layout, visible
                    yield frame 0
                    for click in slide.Clicks do
                        for action in click.Actions do
                            match action.Kind with
                            | Appear -> hidden.Remove action.Target |> ignore
                            | Disappear -> hidden.Add action.Target |> ignore
                        yield frame click.Step
        }

    let private writeFrames expandClicks (deck: Deck) resources (pdf: string option) (pngDirectory: string option) =
        use renderer = new Renderer(deck, resources)
        let slideFrames = frames expandClicks deck.Slides
        let previewWidth = 1920
        let scaleX = float32 previewWidth / pt deck.Canvas.Width
        match pdf with
        | Some filename ->
            use stream = File.Create filename
            // Skia snaps PDF pages to its raster grid. At preview resolution
            // the 160 × 90 mm canvas lands on exactly 1920 × 1080 grid points.
            use pdf = SKDocument.CreatePdf(stream, SKDocumentPdfMetadata(72f * scaleX))
            if isNull pdf then invalidOp "Skia could not create a PDF document."
            for _, layout, elements in slideFrames do
                let canvas = pdf.BeginPage(pt deck.Canvas.Width, pt deck.Canvas.Height)
                renderer.Draw(canvas, layout, elements)
                pdf.EndPage()
            pdf.Close()
        | None -> ()
        match pngDirectory with
        | Some directory ->
            Directory.CreateDirectory directory |> ignore
            let height = int (Math.Round(float previewWidth * float deck.Canvas.Height / float deck.Canvas.Width))
            let scaleY = float32 height / pt deck.Canvas.Height
            for name, layout, elements in slideFrames do
                use surface = SKSurface.Create(SKImageInfo(previewWidth, height))
                surface.Canvas.Scale(scaleX, scaleY)
                renderer.Draw(surface.Canvas, layout, elements)
                use image = surface.Snapshot()
                use data = image.Encode(SKEncodedImageFormat.Png, 100)
                use file = File.Create(Path.Combine(directory, name + ".png"))
                data.SaveTo file
        | None -> ()

    let write deck resources pdf png = writeFrames true deck resources pdf png

    let writeNoAnimation deck resources pdf png = writeFrames false deck resources pdf png
