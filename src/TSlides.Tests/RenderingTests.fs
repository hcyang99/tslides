// SPDX-License-Identifier: MIT OR Apache-2.0

module TSlides.Tests.RenderingTests

open System
open System.Buffers.Binary
open System.IO
open System.IO.Compression
open System.Security.Cryptography
open System.Xml.Linq
open TSlides
open SkiaSharp
open Xunit
open TSlides.Tests.TestSupport

[<Fact>]
let ``tables use sparse rules and explicit gaps replace the surrounding block spacing`` () =
    use dir = new Workspace()
    let file = dir.Write("table.tslides.tex", source """
\begin{table}[id=timings,cols=l|r]{GPU time}
  \head{Workload}{Time\\\textbf{Scaled}}
  \row{Small}{192.90}
  \row{Large}{344.00}
\end{table}
\gap{small}
\para[id=table-note]{Times are in microseconds.}
\gap{medium}
\begin{columns}
  \begin{column}
    \para[id=left-a]{First paragraph.}
    \gap{large}
    \para[id=left-b]{Second paragraph.}
  \end{column}
  \begin{column}
    \begin{table}[id=untitled,cols=r]
      \row{10}
      \row{}
    \end{table}
  \end{column}
\end{columns}
\gap{small}
\begin{panel}[id=spaced-panel,kind=info]{Panel}
  \para[id=panel-a]{First paragraph.}
  \gap{medium}
  \para[id=panel-b]{Second paragraph.}
\end{panel}
\appear[step=1]{timings}""")
    let deck = compile dir file
    let elements = deck.Slides[0].Elements
    let element id = elements |> Array.find (fun e -> e.Id = id)
    let table id = match (element id).Paint with TablePaint grid -> grid | _ -> failwith "Expected a table."
    let text id = match (element id).Paint with TextPaint box -> box | _ -> failwith "Expected text."
    let grid, untitled = table "timings", table "untitled"
    let caption = element grid.CaptionId.Value
    Assert.Equal("timings", caption.BlockId)
    Assert.True(untitled.CaptionId.IsNone)
    Assert.DoesNotContain(elements, fun e -> e.Id = "untitled/caption")
    Assert.Equal<int>([| 1 |], grid.ColumnDividers)
    Assert.Equal(Right, grid.Rows[0].Cells[1].Text.Alignment)
    let bold (line: Line) =
        match Assert.Single(line.Runs) with Glyphs run -> run.Style.Bold | _ -> failwith "Expected text."
    Assert.False(bold ((text caption.Id).Lines[0]))
    Assert.False(bold grid.Rows[0].Cells[1].Text.Lines[0])
    Assert.True(bold grid.Rows[0].Cells[1].Text.Lines[1])
    let bottom (bounds: Bounds) = bounds.Y + bounds.Height
    let expectSpace expected top lower =
        Assert.InRange(Units.points (lower - top), expected - 0.01, expected + 0.01)
    expectSpace 3. (bottom grid.Bounds) (text "table-note").Bounds.Y
    expectSpace 6. (bottom (text "table-note").Bounds) (text "left-a").Bounds.Y
    expectSpace 12. (bottom (text "left-a").Bounds) (text "left-b").Bounds.Y
    let panel = match (element "spaced-panel").Paint with ShapePaint shape -> shape | _ -> failwith "Expected a panel."
    expectSpace 3. (max (bottom (text "left-b").Bounds) (bottom untitled.Bounds)) panel.Bounds.Y
    expectSpace 6. (bottom (text "panel-a").Bounds) (text "panel-b").Bounds.Y

    let pptx = dir.Path "table.pptx"
    OpenXml.Export.write pptx (dir.Path "assets") deck
    validatePptx pptx
    use zip = ZipFile.OpenRead pptx
    let page = xml zip "ppt/slides/slide1.xml"
    let tables = page.Descendants(a + "tbl") |> Seq.toArray
    Assert.Equal(2, tables.Length)
    let cellProps (table: XElement) row col =
        let row = table.Elements(a + "tr") |> Seq.item row
        (row.Elements(a + "tc") |> Seq.item col).Element(a + "tcPr")
    let assertBorder table row col side width =
        let line = (cellProps table row col).Element(a + side)
        if width = 0. then Assert.NotNull(line.Element(a + "noFill"))
        else Assert.Equal(Units.emu (Units.fromPoints width), int64 (attr "w" line))
    for table in tables do
        for cell in table.Descendants(a + "tcPr") do Assert.NotNull(cell.Element(a + "noFill"))
    assertBorder tables[0] 0 0 "lnT" 0.75
    assertBorder tables[0] 0 0 "lnB" 0.4
    assertBorder tables[0] 1 0 "lnT" 0.4
    assertBorder tables[0] 1 0 "lnB" 0.
    assertBorder tables[0] 2 1 "lnB" 0.75
    assertBorder tables[0] 0 0 "lnL" 0.
    assertBorder tables[0] 1 0 "lnR" 0.4
    assertBorder tables[0] 1 1 "lnL" 0.4
    assertBorder tables[0] 1 1 "lnR" 0.
    assertBorder tables[1] 0 0 "lnB" 0.
    let shapeNames =
        page.Descendants(p + "cNvPr") |> Seq.map (fun node -> attr "id" node, attr "name" node) |> Map.ofSeq
    let targets = page.Descendants(p + "spTgt") |> Seq.map (fun node -> shapeNames[attr "spid" node]) |> Set.ofSeq
    Assert.Equal<Set<string>>(set [ "timings"; "timings/caption" ], targets)

    let png = dir.Path "png"
    Skia.Export.write deck (dir.Path "assets") None (Some png)
    use image = SKBitmap.Decode(Path.Combine(png, "slide-001-step-001.png"))
    let red x y =
        let column = int (float x * float image.Width / float deck.Canvas.Width)
        let row = int (float y * float image.Height / float deck.Canvas.Height)
        image.GetPixel(column, row).Red
    let x, y = grid.Bounds.X, grid.Bounds.Y
    let gutter = x + Units.fromPoints 1.
    let afterHeader = y + grid.Rows[0].Height
    let afterFirstRow = afterHeader + grid.Rows[1].Height
    let rowMiddle = (afterHeader + afterFirstRow) / 2
    Assert.True(red gutter y < 150uy)
    Assert.True(red gutter afterHeader < 150uy)
    Assert.Equal(255uy, red gutter ((y + afterHeader) / 2))
    Assert.Equal(255uy, red gutter afterFirstRow)
    Assert.True(red gutter (bottom grid.Bounds) < 150uy)
    Assert.True(red (x + grid.Columns[0].Width) rowMiddle < 150uy)
    Assert.Equal(255uy, red x rowMiddle)

[<Fact>]
let ``a template overrides canvas typography and colors in all outputs`` () =
    use dir = new Workspace()
    let template = dir.Write("lab.json", """{
        "name": "Lab slides",
        "canvas": { "widthMm": 120 },
        "colors": { "slideTitle": "7040a0", "background": "f5f2fa", "LabGreen": "102030", "Green": "011223", "coral": "d86d56" },
        "figureColors": { "LabGreen": "16845D", "Green": "3a704b" },
        "spacing": { "slideTitleInset": 14 },
        "text": { "slideTitle": 16, "nonProseLeadingRatio": 1.5 }
    }""")
    dir.Write("swatch.tikz", """\begin{tikzpicture}
  \fill[LabGreen] (0,0) rectangle (1,1);
  \fill[Green] (1,0) rectangle (2,1);
  \fill[Amethyst] (2,0) rectangle (3,1);
  \fill[Coral] (3,0) rectangle (4,1);
  \fill[coral] (4,0) rectangle (5,1);
\end{tikzpicture}""") |> ignore
    let file = dir.Write("talk.tslides.tex", source "\\image[id=swatch,width=12]{swatch.tikz}{Template color}")
    writeManifest dir "output" (Some "lab.json") [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliValidate dir [||])
    Assert.Equal(0, cliBuild dir [| "--emit-ir" |])

    let pdf = poppler "pdfinfo" [ dir.Path "output/talk/talk.pdf" ]
    Assert.Matches(@"Page size:\s+340\.15\d*\s+x\s+255\.11\d*\s+pts", pdf)
    use png = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-001.png")
    Assert.Equal(1920, png.Width)
    Assert.Equal(1440, png.Height)
    Assert.Equal(SKColor.Parse("#F5F2FA"), png.GetPixel(0, 0))
    let pixels = png.Pixels
    for swatch in [ "#16845D"; "#3A704B"; "#8840A4"; "#D86D56" ] do
        let color = SKColor.Parse swatch
        Assert.Contains(pixels, fun pixel -> pixel = color)

    let pptx = dir.Path "output/talk/talk.pptx"
    validatePptx pptx
    use zip = ZipFile.OpenRead pptx
    let size = (xml zip "ppt/presentation.xml").Root.Element(p + "sldSz")
    Assert.Equal("4320000", attr "cx" size)
    Assert.Equal("3240000", attr "cy" size)
    Assert.Equal("custom", attr "type" size)
    let theme = (xml zip "ppt/theme/theme1.xml").Root
    Assert.Equal("Lab slides", attr "name" theme)
    for name, color in [ "accent1", "7040A0"; "accent2", "3A704B"; "accent6", "D86D56" ] do
        let accent = theme.Descendants(a + name) |> Seq.exactlyOne
        Assert.Equal(color, attr "val" (accent.Element(a + "srgbClr")))
    let slide = xml zip "ppt/slides/slide1.xml"
    let title = slide.Descendants(p + "sp")
                |> Seq.find (fun shape -> attr "name" (shape.Descendants(p + "cNvPr") |> Seq.exactlyOne) = "only/title")
    let run = title.Descendants(a + "rPr") |> Seq.exactlyOne
    Assert.Equal("1600", attr "sz" run)
    Assert.Equal("7040A0", attr "val" (run.Element(a + "solidFill").Element(a + "srgbClr")))
    // The deck has no opening slide, so this placeholder uses the template estimate.
    let openingLayout = xml zip "ppt/slideLayouts/slideLayout1.xml"
    let openingTitle = openingLayout.Descendants(p + "sp") |> Seq.head
    let extent = openingTitle.Descendants(a + "ext") |> Seq.exactlyOne
    Assert.Equal(string (Units.emu (Units.fromPoints (23.6 * 1.5))), attr "cy" extent)
    use ir = System.Text.Json.JsonDocument.Parse(File.ReadAllText(dir.Path "output/talk/.tslides/talk.ir.json"))
    let slides = ir.RootElement.GetProperty("slides")
    let elements = slides[0].GetProperty("elements")
    let title = elements.EnumerateArray() |> Seq.find (fun el -> el.GetProperty("id").GetString() = "only/title")
    let x = title.GetProperty("paint").GetProperty("value").GetProperty("bounds").GetProperty("x").GetInt32()
    Assert.InRange(Units.points x, 13.99, 14.01)

[<Fact>]
let ``named backgrounds and custom layouts place artwork and text in every output and share media`` () =
    use dir = new Workspace()
    let fontDir = "layout fonts"
    Directory.CreateDirectory(dir.Path fontDir) |> ignore
    Directory.CreateDirectory(dir.Path "art") |> ignore
    for source, target in
        [ "cmuntt.ttf", "regular.ttf"; "cmuntb.ttf", "bold.ttf"; "cmunit.ttf", "italic.ttf"; "cmuntx.ttf", "boldItalic.ttf" ] do
        File.Copy(bundledFont source, dir.Path $"{fontDir}/{target}", true)
    dir.Write("art/background.svg", """<svg xmlns="http://www.w3.org/2000/svg" width="320" height="90" viewBox="0 0 320 90"><rect width="320" height="90" fill="#C0392B"/><rect x="80" width="160" height="90" fill="#E0F2F1"/></svg>""") |> ignore
    dir.Write("art/logo.svg", """<svg xmlns="http://www.w3.org/2000/svg" width="20" height="20" viewBox="0 0 20 20"><rect width="20" height="20" fill="#27AE60"/></svg>""") |> ignore
    dir.Write("art/accent.svg", """<svg xmlns="http://www.w3.org/2000/svg" width="20" height="20"><rect width="20" height="20" fill="#3D8E20"/></svg>""") |> ignore
    dir.Write("layout.json", """{
        "name": "Layout test",
        "fonts": {
          "heading": {
            "regular": "layout fonts/regular.ttf",
            "bold": "layout fonts/bold.ttf",
            "italic": "layout fonts/italic.ttf",
            "boldItalic": "layout fonts/boldItalic.ttf"
          }
        },
        "backgrounds": {
          "cover-bg": {
            "backgroundColor": "E0F2F1",
            "artwork": [
              { "src": "art/background.svg" },
              { "src": "art/logo.svg", "rectMm": [10, 10, 30, 10], "fit": "contain" },
              { "src": "art/logo.svg", "rectMm": [120, 10, 30, 10], "fit": "contain" }
            ]
          },
          "section-bg": {
            "backgroundColor": "3333B3",
            "artwork": [
              { "src": "art/accent.svg", "rectMm": [140, 0, 20, 20], "fit": "contain" }
            ]
          },
          "partner": {
            "backgroundColor": "F4F8F7",
            "artwork": [
              { "src": "art/background.svg" }
            ]
          }
        },
        "layouts": {
          "lab-cover": {
            "background": "cover-bg",
            "textBoxes": {
              "title": { "field": "title", "rectMm": [10, 45, 140, 16], "font": "heading", "sizePt": 18, "align": "center", "color": "1A1A1A" },
              "details": { "field": "details", "rectMm": [10, 65, 140, 10], "font": "mono", "sizePt": 8, "align": "left", "color": "1A1A1A" },
              "footer": { "field": "footer", "rectMm": [10, 83, 140, 5], "sizePt": 5, "align": "left", "color": "6E6E6E" }
            }
          },
          "lab-section": {
            "background": "section-bg",
            "textBoxes": {
              "title": { "field": "title", "rectMm": [10, 30, 140, 20], "sizePt": 22, "align": "left", "color": "FFFFFF" },
              "footer": { "field": "footer", "rectMm": [10, 75, 120, 6], "sizePt": 7, "align": "left", "color": "FFFFFF" },
              "number": { "field": "slideNumber", "rectMm": [140, 75, 10, 6], "sizePt": 7, "align": "right", "color": "FFFFFF" }
            }
          }
        }
    }""") |> ignore
    let file = dir.Write("talk.tslides.tex", """\begin{deck}
\title{Lab cover}
\author{Ada Example}
\field{details}{Custom field details}
\footer{Lab footer}
\maketitleslide[id=cover,layout=lab-cover]
\begin{customslide}[id=part,layout=lab-section]{Part One}
\end{customslide}
\begin{slide}[id=plain]{Plain slide}
  \image[id=logo,width=15]{art/logo.svg}{Shared logo}
\end{slide}
\begin{slide}[id=partner,background=partner]{Partner slide}
  \para{Managed body on a partner background.}
\end{slide}
\begin{slide}[id=partner-two,background=partner]{Partner slide two}
  \para{Second managed body.}
\end{slide}
\begin{slide}[id=none,background=none]{No artwork}
  \para{Managed body without background artwork.}
\end{slide}
\end{deck}""")
    writeManifest dir "output" (Some "layout.json") [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliValidate dir [||])
    Assert.Equal(0, cliBuild dir [||])

    let pdfText = poppler "pdftotext" [ "-layout"; dir.Path "output/talk/talk.pdf"; "-" ]
    for text in [ "Lab cover"; "Custom field details"; "Lab footer"; "Part One"; "Plain slide";
                  "Shared logo"; "Partner slide"; "Managed body on a partner background.";
                  "Partner slide two"; "No artwork"; "Managed body without background artwork." ] do
        Assert.Contains(text, pdfText)
    for expected in [ "Part One"; "Lab footer" ] do Assert.Contains(expected, pdfText)
    let pages = pdfText.Split('\f')
    Assert.Contains("Part One", pages[1])
    Assert.Matches(@"(?m)Lab footer\s+2", pages[1])
    use cover = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-001.png")
    let pixel (image: SKBitmap) millimetresX millimetresY =
        image.GetPixel(int (millimetresX / 160. * float image.Width), int (millimetresY / 90. * float image.Height))
    Assert.Equal(SKColor.Parse "#E0F2F1", pixel cover 1. 1.)
    Assert.Equal(SKColor.Parse "#E0F2F1", pixel cover 159. 89.)
    Assert.Equal(SKColor.Parse "#27AE60", pixel cover 25. 15.)
    Assert.Equal(SKColor.Parse "#E0F2F1", pixel cover 12. 12.)
    Assert.Equal(SKColor.Parse "#27AE60", pixel cover 135. 15.)
    use section = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-002.png")
    Assert.Equal(SKColor.Parse "#3333B3", pixel section 80. 80.)
    Assert.Equal(SKColor.Parse "#3D8E20", pixel section 150. 10.)
    use plain = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-003.png")
    Assert.Equal(SKColor.Parse "#FFFFFF", pixel plain 1. 1.)
    use partner = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-004.png")
    Assert.Equal(SKColor.Parse "#E0F2F1", pixel partner 1. 1.)
    use partnerTwo = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-005.png")
    Assert.Equal(SKColor.Parse "#E0F2F1", pixel partnerTwo 1. 1.)
    use none = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-006.png")
    Assert.Equal(SKColor.Parse "#FFFFFF", pixel none 1. 1.)

    let pptx = dir.Path "output/talk/talk.pptx"
    validatePptx pptx
    use zip = ZipFile.OpenRead pptx
    let media = zip.Entries |> Seq.map _.FullName |> Seq.filter (fun name -> name.StartsWith("ppt/media/", StringComparison.Ordinal)) |> Seq.sort |> Seq.toArray
    Assert.Equal(6, media.Length)
    let layoutNames =
        zip.Entries
        |> Seq.map _.FullName
        |> Seq.filter (fun name -> name.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.Ordinal) && name.EndsWith(".xml", StringComparison.Ordinal))
        |> Seq.sort |> Seq.toArray
    Assert.Equal(6, layoutNames.Length)
    let layoutByName (name: string) =
        layoutNames |> Array.find (fun file ->
            (xml zip file).Root.Element(p + "cSld").Attribute(XName.Get "name").Value = name)
    let coverLayout = layoutByName "lab-cover"
    let sectionLayout = layoutByName "lab-section"
    let partnerLayout = layoutByName "content@partner"
    let noneLayout = layoutByName "content@none"
    let coverXml = xml zip coverLayout
    let backgroundColor (layout: XDocument) =
        attr "val" (layout.Descendants(p + "bg").Elements(p + "bgPr").Elements(a + "solidFill").Elements(a + "srgbClr") |> Seq.exactlyOne)
    Assert.Equal("E0F2F1", backgroundColor coverXml)
    Assert.Equal(3, coverXml.Descendants(p + "pic") |> Seq.length)
    let sectionXml = xml zip sectionLayout
    Assert.Equal("3333B3", backgroundColor sectionXml)
    Assert.Single(sectionXml.Descendants(p + "pic")) |> ignore
    Assert.Equal("F4F8F7", backgroundColor (xml zip partnerLayout))
    Assert.Single((xml zip partnerLayout).Descendants(p + "pic")) |> ignore
    Assert.Equal("FFFFFF", backgroundColor (xml zip noneLayout))
    Assert.Empty((xml zip noneLayout).Descendants(p + "pic"))
    let imageNames (file: string) =
        relationships zip ("ppt/slideLayouts/_rels/" + Path.GetFileName file + ".rels")
        |> List.filter (fun (_, relationship, _) -> kind relationship = "image")
        |> List.map (fun (_, _, target) -> targetName target) |> Set.ofList
    let coverImages = imageNames coverLayout
    let sectionImages = imageNames sectionLayout
    let partnerImages = imageNames partnerLayout
    Assert.Equal(4, coverImages.Count)
    Assert.Equal(2, sectionImages.Count)
    Assert.Equal(2, partnerImages.Count)
    Assert.True(Set.isSubset partnerImages coverImages)
    Assert.Empty(Set.intersect sectionImages coverImages)
    let slide1 = xml zip "ppt/slides/slide1.xml"
    Assert.Empty(slide1.Descendants(p + "pic"))
    Assert.Empty(slide1.Descendants(p + "ph"))
    let titleShape =
        slide1.Descendants(p + "sp")
        |> Seq.find (fun shape -> attr "name" (shape.Descendants(p + "cNvPr") |> Seq.exactlyOne) = "cover/title")
    let titleLatin = titleShape.Descendants(a + "rPr").Elements(a + "latin") |> Seq.exactlyOne
    Assert.Equal("CMU Typewriter Text", attr "typeface" titleLatin)
    let slide2 = xml zip "ppt/slides/slide2.xml"
    Assert.Empty(slide2.Descendants(p + "pic"))
    Assert.Empty(slide2.Descendants(p + "ph"))
    Assert.Equal("2", (Assert.Single(slide2.Descendants(a + "fld"))).Element(a + "t").Value)
    let slide2Names = slide2.Descendants(p + "cNvPr") |> Seq.map (fun node -> attr "name" node) |> Set.ofSeq
    Assert.Contains("part/title", slide2Names)
    Assert.Contains("part/footer", slide2Names)
    Assert.Contains("part/number", slide2Names)
    let slide3 = xml zip "ppt/slides/slide3.xml"
    Assert.Single(slide3.Descendants(p + "pic")) |> ignore
    let slide3Rels = relationships zip "ppt/slides/_rels/slide3.xml.rels"
    let slide3Images =
        slide3Rels |> List.filter (fun (_, relationship, _) -> kind relationship = "image") |> List.map (fun (_, _, target) -> targetName target) |> Set.ofList
    Assert.Equal(2, slide3Images.Count)
    Assert.True(Set.isSubset slide3Images coverImages)
    let slide4 = xml zip "ppt/slides/slide4.xml"
    Assert.Empty(slide4.Descendants(p + "pic"))
    let slide4Layout =
        relationships zip "ppt/slides/_rels/slide4.xml.rels"
        |> List.pick (fun (_, relationship, target) -> if kind relationship = "slideLayout" then Some(targetName target) else None)
    Assert.Equal(Path.GetFileName partnerLayout, slide4Layout)

[<Fact>]
let ``managed background overrides leave geometry unchanged and share layouts and media`` () =
    use dir = new Workspace()
    Directory.CreateDirectory(dir.Path "art") |> ignore
    dir.Write("art/banner.svg", """<svg xmlns="http://www.w3.org/2000/svg" width="160" height="12" viewBox="0 0 160 12"><rect width="160" height="12" fill="#2C3E50"/></svg>""") |> ignore
    dir.Write("art/logo.svg", """<svg xmlns="http://www.w3.org/2000/svg" width="20" height="20" viewBox="0 0 20 20"><rect width="20" height="20" fill="#27AE60"/></svg>""") |> ignore
    dir.Write("backgrounds.json", """{
      "name": "Managed backgrounds",
      "colors": { "background": "FFFDF5" },
      "backgrounds": {
        "default": {
          "backgroundColor": "FFFDF5",
          "artwork": [
            { "src": "art/banner.svg", "rectMm": [0, 0, 160, 12], "fit": "cover" }
          ]
        },
        "partner": {
          "backgroundColor": "F4F8F7",
          "artwork": [
            { "src": "art/banner.svg", "rectMm": [0, 0, 160, 12], "fit": "cover" },
            { "src": "art/logo.svg", "rectMm": [130, 4, 20, 20], "fit": "contain" }
          ]
        }
      }
    }""") |> ignore
    dir.Write("talk.tslides.tex", """\begin{deck}
\title{Managed backgrounds}
\subtitle{Cover subtitle}
\author{Cover author}
\footer{Footer}
\begin{slide}[id=plain]{Same title}
  \para[id=body-1]{Same body text.}
\end{slide}
\begin{slide}[id=partner,background=partner]{Same title}
  \para[id=body-2]{Same body text.}
\end{slide}
\begin{slide}[id=partner-two,background=partner]{Same title}
  \para[id=body-3]{Same body text.}
\end{slide}
\begin{slide}[id=none,background=none]{Same title}
  \para[id=body-4]{Same body text.}
\end{slide}
\maketitleslide[id=cover-default]
\maketitleslide[id=cover-partner,background=partner]
\end{deck}""") |> ignore
    writeManifest dir "output" (Some "backgrounds.json") [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliValidate dir [||])
    Assert.Equal(0, cliBuild dir [| "--emit-ir" |])

    let deck = Json.read<Deck> (dir.Path "output/talk/.tslides/talk.ir.json")
    Assert.Equal<string>(
        [| "content"; "content@partner"; "content@partner"; "content@none"; "title"; "title@partner" |],
        deck.Slides |> Array.map _.Layout)
    Assert.Contains("Cover subtitle", poppler "pdftotext" [ "-layout"; dir.Path "output/talk/talk.pdf"; "-" ])
    let textBounds _ elementId =
        let element =
            deck.Slides |> Seq.collect _.Elements
            |> Seq.find (fun element -> element.Id = elementId)
        match element.Paint with
        | TextPaint text -> text.Bounds
        | _ -> failwith "Expected a text element."
    let slide (id: string) n =
        textBounds id $"{id}/title",
        textBounds id $"{id}/footer",
        textBounds id $"{id}/number",
        textBounds id $"body-{n}"
    let reference = slide "plain" 1
    Assert.Equal<Bounds * Bounds * Bounds * Bounds>(reference, slide "partner" 2)
    Assert.Equal<Bounds * Bounds * Bounds * Bounds>(reference, slide "partner-two" 3)
    Assert.Equal<Bounds * Bounds * Bounds * Bounds>(reference, slide "none" 4)

    let pixel (image: SKBitmap) x y =
        image.GetPixel(int (float x * float image.Width / 160.), int (float y * float image.Height / 90.))
    use plain = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-001.png")
    Assert.Equal(SKColor.Parse "#2C3E50", pixel plain 80. 5.)
    Assert.Equal(SKColor.Parse "#FFFDF5", pixel plain 80. 50.)
    Assert.Equal(SKColor.Parse "#FFFDF5", pixel plain 140. 14.)
    use partner = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-002.png")
    Assert.Equal(SKColor.Parse "#2C3E50", pixel partner 80. 5.)
    Assert.Equal(SKColor.Parse "#F4F8F7", pixel partner 80. 50.)
    Assert.Equal(SKColor.Parse "#27AE60", pixel partner 140. 14.)
    use none = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-004.png")
    Assert.Equal(SKColor.Parse "#FFFDF5", pixel none 80. 5.)
    Assert.Equal(SKColor.Parse "#FFFDF5", pixel none 80. 50.)
    use coverDefault = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-005.png")
    Assert.Equal(SKColor.Parse "#2C3E50", pixel coverDefault 80. 5.)
    Assert.Equal(SKColor.Parse "#FFFDF5", pixel coverDefault 80. 50.)
    use coverPartner = SKBitmap.Decode(dir.Path "output/talk/.tslides/png/slide-006.png")
    Assert.Equal(SKColor.Parse "#2C3E50", pixel coverPartner 80. 5.)
    Assert.Equal(SKColor.Parse "#F4F8F7", pixel coverPartner 80. 50.)
    Assert.Equal(SKColor.Parse "#27AE60", pixel coverPartner 140. 14.)

    let pptx = dir.Path "output/talk/talk.pptx"
    validatePptx pptx
    use zip = ZipFile.OpenRead pptx
    let media =
        zip.Entries |> Seq.map _.FullName
        |> Seq.filter (fun name -> name.StartsWith("ppt/media/", StringComparison.Ordinal))
        |> Seq.sort |> Seq.toArray
    Assert.Equal(4, media.Length)
    let layoutNames =
        zip.Entries |> Seq.map _.FullName
        |> Seq.filter (fun name -> name.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.Ordinal)
                                   && name.EndsWith(".xml", StringComparison.Ordinal))
        |> Seq.sort |> Seq.toArray
    Assert.Equal(5, layoutNames.Length)
    let layoutByName (name: string) =
        layoutNames |> Array.find (fun file ->
            (xml zip file).Root.Element(p + "cSld").Attribute(XName.Get "name").Value = name)
    let defaultLayout = layoutByName "content"
    let partnerLayout = layoutByName "content@partner"
    let noneLayout = layoutByName "content@none"
    let titleLayout = layoutByName "title"
    let titlePartnerLayout = layoutByName "title@partner"
    let backgroundValue file =
        let page = xml zip file
        attr "val" (page.Descendants(p + "bg").Elements(p + "bgPr").Elements(a + "solidFill").Elements(a + "srgbClr") |> Seq.exactlyOne)
    Assert.Equal("FFFDF5", backgroundValue defaultLayout)
    Assert.Equal("F4F8F7", backgroundValue partnerLayout)
    Assert.Equal("FFFDF5", backgroundValue noneLayout)
    Assert.Equal("FFFDF5", backgroundValue titleLayout)
    Assert.Equal("F4F8F7", backgroundValue titlePartnerLayout)
    Assert.Single((xml zip defaultLayout).Descendants(p + "pic")) |> ignore
    Assert.Equal(2, (xml zip partnerLayout).Descendants(p + "pic") |> Seq.length)
    Assert.Empty((xml zip noneLayout).Descendants(p + "pic"))
    Assert.Single((xml zip titleLayout).Descendants(p + "pic")) |> ignore
    Assert.Equal(2, (xml zip titlePartnerLayout).Descendants(p + "pic") |> Seq.length)
    let imageNames (file: string) =
        relationships zip ("ppt/slideLayouts/_rels/" + Path.GetFileName file + ".rels")
        |> List.filter (fun (_, relationship, _) -> kind relationship = "image")
        |> List.map (fun (_, _, target) -> targetName target) |> Set.ofList
    let defaultImages = imageNames defaultLayout
    let partnerImages = imageNames partnerLayout
    Assert.Equal(2, defaultImages.Count)
    Assert.Equal(4, partnerImages.Count)
    Assert.True(Set.isSubset defaultImages partnerImages)

    let slideLayout slideNumber =
        relationships zip $"ppt/slides/_rels/slide{slideNumber}.xml.rels"
        |> List.pick (fun (_, relationship, target) ->
            if kind relationship = "slideLayout" then Some(targetName target) else None)
    Assert.Equal(Path.GetFileName partnerLayout, slideLayout 2)
    Assert.Equal(Path.GetFileName partnerLayout, slideLayout 3)
    Assert.Equal(Path.GetFileName noneLayout, slideLayout 4)
    Assert.Equal(Path.GetFileName titleLayout, slideLayout 5)
    Assert.Equal(Path.GetFileName titlePartnerLayout, slideLayout 6)
    let transform slideNumber name =
        let page = xml zip $"ppt/slides/slide{slideNumber}.xml"
        let shape =
            page.Descendants(p + "sp")
            |> Seq.find (fun shape -> attr "name" (shape.Descendants(p + "cNvPr") |> Seq.exactlyOne) = name)
        let xfrm = shape.Element(p + "spPr").Element(a + "xfrm")
        let offset, extent = xfrm.Element(a + "off"), xfrm.Element(a + "ext")
        attr "x" offset, attr "y" offset, attr "cx" extent, attr "cy" extent
    let transforms id n =
        [ transform n $"{id}/title"; transform n $"{id}/footer"; transform n $"{id}/number"; transform n $"body-{n}" ]
    let first = transforms "plain" 1
    Assert.Equal<(string * string * string * string) list>(first, transforms "partner" 2)
    Assert.Equal<(string * string * string * string) list>(first, transforms "partner-two" 3)
    Assert.Equal<(string * string * string * string) list>(first, transforms "none" 4)

[<Fact>]
let ``left and right footers inherit per side and grow upward across outputs`` () =
    use dir = new Workspace()
    dir.Write("footer.json", """{
      "footers": { "left": "Template left", "right": "Template right" }
    }""") |> ignore
    dir.Write("talk.tslides.tex", """\begin{deck}
\title{Footers}
\author{Ada Example}
\begin{slide}[id=plain]{Plain}
  \para{Body.}
\end{slide}
\begin{slide}[id=add-right]{Add right}
  \footer[side=right]{Added right\\second line}
  \para{Body.}
\end{slide}
\begin{slide}[id=replace]{Replace}
  \footer{Slide left}
  \footer[side=right]{Right override}
  \para{Body.}
\end{slide}
\begin{slide}[id=hide]{Hide}
  \footer{}
  \footer[side=right]{}
  \para{Body.}
\end{slide}
\begin{slide}[id=long]{Long}
  \footer{This left footer is deliberately long enough to wrap across several lines near the bottom of the slide, so it keeps growing upward without crossing the bottom edge of the slide.}
  \footer[side=right]{This right footer is also deliberately long enough to wrap across several lines and grow upward instead of leaving the bottom of the slide.}
  \para{Body.}
\end{slide}
\end{deck}""") |> ignore
    writeManifest dir "output" (Some "footer.json") [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliValidate dir [||])
    Assert.Equal(0, cliBuild dir [| "--emit-ir" |])

    let deck = Json.read<Deck> (dir.Path "output/talk/.tslides/talk.ir.json")
    let textBox slideId suffix =
        let elementId = slideId + "/" + suffix
        deck.Slides |> Seq.collect _.Elements
        |> Seq.tryFind (fun element -> element.Id = elementId)
        |> Option.bind (fun element ->
            match element.Paint with TextPaint text -> Some text | _ -> None)
    let expectedBottom = float (deck.Canvas.Height - Units.fromPoints 3.)
    let bottom (text: TextBox) = float (text.Bounds.Y + text.Bounds.Height)
    let assertBottom (text: TextBox) = Assert.InRange(bottom text, expectedBottom - 3., expectedBottom + 3.)

    let plainLeft = textBox "plain" "footer" |> Option.get
    let plainRight = textBox "plain" "footer-right" |> Option.get
    Assert.Equal("Template left", plainLeft.LogicalText)
    Assert.Equal("Template right", plainRight.LogicalText)
    Assert.Equal(plainLeft.Bounds.Y, plainRight.Bounds.Y)
    assertBottom plainLeft
    assertBottom plainRight

    let addRightLeft = textBox "add-right" "footer" |> Option.get
    let addRightRight = textBox "add-right" "footer-right" |> Option.get
    Assert.Equal("Template left", addRightLeft.LogicalText)
    Assert.Equal(2, addRightRight.Lines.Length)
    Assert.True(addRightRight.Bounds.Height > plainRight.Bounds.Height)
    Assert.True(addRightRight.Bounds.Y < plainRight.Bounds.Y)
    assertBottom addRightLeft
    assertBottom addRightRight

    let replaceLeft = textBox "replace" "footer" |> Option.get
    let replaceRight = textBox "replace" "footer-right" |> Option.get
    Assert.Equal("Slide left", replaceLeft.LogicalText)
    Assert.Equal("Right override", replaceRight.LogicalText)
    Assert.True((textBox "hide" "footer").IsNone)
    Assert.True((textBox "hide" "footer-right").IsNone)

    let longLeft = textBox "long" "footer" |> Option.get
    let longRight = textBox "long" "footer-right" |> Option.get
    Assert.True(longLeft.Lines.Length > 1)
    Assert.True(longRight.Lines.Length > 1)
    Assert.True(longLeft.Bounds.Height > plainLeft.Bounds.Height)
    Assert.True(longRight.Bounds.Height > plainRight.Bounds.Height)
    assertBottom longLeft
    assertBottom longRight

    let pdf = dir.Path "output/talk/talk.pdf"
    let pages = (poppler "pdftotext" [ "-layout"; pdf; "-" ]).Split('\f')
    Assert.Contains("Template left", pages[0])
    Assert.Contains("Template right", pages[0])
    Assert.Contains("Added right", pages[1])
    Assert.Contains("second line", pages[1])
    Assert.DoesNotContain("Right override", pages[1])
    Assert.Contains("Slide left", pages[2])
    Assert.Contains("Right override", pages[2])
    Assert.DoesNotContain("Template left", pages[3])
    Assert.DoesNotContain("Template right", pages[3])

    let darkPixels (path: string) =
        use image = SKBitmap.Decode path
        let mutable count = 0
        let x0, x1 = int (85. / 160. * float image.Width), int (145. / 160. * float image.Width)
        let y0, y1 = int (80. / 90. * float image.Height), int (89. / 90. * float image.Height)
        for x in x0 .. x1 - 1 do
            for y in y0 .. y1 - 1 do
                let pixel = image.GetPixel(x, y)
                if pixel.Red < 240uy || pixel.Green < 240uy || pixel.Blue < 240uy then
                    count <- count + 1
        count
    Assert.Equal(0, darkPixels (dir.Path "output/talk/.tslides/png/slide-004.png"))
    Assert.True(darkPixels (dir.Path "output/talk/.tslides/png/slide-002.png") > 5)

    let pptx = dir.Path "output/talk/talk.pptx"
    validatePptx pptx
    use zip = ZipFile.OpenRead pptx
    let shape slideNumber name =
        (xml zip $"ppt/slides/slide{slideNumber}.xml").Descendants(p + "sp")
        |> Seq.tryFind (fun shape ->
            attr "name" (shape.Descendants(p + "cNvPr") |> Seq.exactlyOne) = name)
    let shapeText (shape: XElement) =
        let runs = shape.Descendants(a + "t") |> Seq.map _.Value |> Seq.toList
        Assert.NotEmpty runs
        String.concat "" runs
    let plainLeftShape = shape 1 "plain/footer" |> Option.get
    let plainRightShape = shape 1 "plain/footer-right" |> Option.get
    Assert.Equal("ftr", (plainLeftShape.Descendants(p + "ph") |> Seq.exactlyOne) |> attr "type")
    Assert.Empty(plainRightShape.Descendants(p + "ph"))
    Assert.Equal("Template left", shapeText plainLeftShape)
    Assert.Equal("Template right", shapeText plainRightShape)
    let rightBody = plainRightShape.Element(p + "txBody").Element(a + "bodyPr")
    Assert.Equal("b", attr "anchor" rightBody)
    Assert.NotNull(rightBody.Element(a + "spAutoFit"))
    let addRightShape = shape 2 "add-right/footer-right" |> Option.get
    Assert.Single(addRightShape.Descendants(a + "br")) |> ignore
    Assert.Equal(2, addRightShape.Descendants(a + "t") |> Seq.length)
    let hide = xml zip "ppt/slides/slide4.xml"
    Assert.Empty(hide.Descendants(p + "ph") |> Seq.filter (fun ph -> attr "type" ph = "ftr"))
    Assert.DoesNotContain(hide.Descendants(p + "cNvPr"), fun node -> attr "name" node = "hide/footer-right")
    let transform (shape: XElement) =
        let xfrm = shape.Element(p + "spPr").Element(a + "xfrm")
        let offset, extent = xfrm.Element(a + "off"), xfrm.Element(a + "ext")
        let number (name: string) (element: XElement) = Int64.Parse(attr name element)
        number "y" offset, number "cy" extent
    let leftY, leftHeight = transform plainLeftShape
    let rightY, rightHeight = transform plainRightShape
    Assert.Equal(leftY + leftHeight, rightY + rightHeight)
    let addY, addHeight = transform addRightShape
    Assert.True(addHeight > rightHeight)
    Assert.Equal(rightY + rightHeight, addY + addHeight)
    let leftAddY, leftAddHeight = transform (shape 2 "add-right/footer" |> Option.get)
    Assert.Equal(leftAddY + leftAddHeight, addY + addHeight)

[<Fact>]
let ``custom layouts support footer anchors and explicit footer fallback`` () =
    use dir = new Workspace()
    dir.Write("layout.json", """{
      "name": "Footer layouts",
      "layouts": {
        "anchors": {
          "background": "default",
          "textBoxes": {
            "title": { "field": "title", "rectMm": [10, 30, 140, 15], "sizePt": 20 },
            "footer-left": { "field": "footer-left", "rectMm": [10, 80, 65, 5], "sizePt": 5 },
            "footer-right": { "field": "footer-right", "rectMm": [85, 80, 65, 5], "sizePt": 5, "align": "right" }
          }
        },
        "fallback": {
          "background": "default",
          "textBoxes": {
            "title": { "field": "title", "rectMm": [10, 30, 140, 15], "sizePt": 20 }
          }
        }
      }
    }""") |> ignore
    dir.Write("talk.tslides.tex", """\begin{deck}
\title{Custom footers}
\footer{Deck left}
\footer[side=right]{Deck right}
\begin{customslide}[id=anchored,layout=anchors]{Anchored}
  \footer[side=right]{First right\\second right}
\end{customslide}
\begin{customslide}[id=fallback,layout=fallback]{Fallback}
  \footer[side=right]{Fallback right}
\end{customslide}
\end{deck}""") |> ignore
    writeManifest dir "output" (Some "layout.json") [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliValidate dir [||])
    Assert.Equal(0, cliBuild dir [| "--emit-ir" |])

    let deck = Json.read<Deck> (dir.Path "output/talk/.tslides/talk.ir.json")
    let textBox slideId suffix =
        let elementId = slideId + "/" + suffix
        deck.Slides |> Seq.collect _.Elements
        |> Seq.tryFind (fun element -> element.Id = elementId)
        |> Option.bind (fun element ->
            match element.Paint with TextPaint text -> Some text | _ -> None)
    let anchoredLeft = textBox "anchored" "footer-left" |> Option.get
    let anchoredRight = textBox "anchored" "footer-right" |> Option.get
    let rectBottom = float (Units.fromPoints (85. * 72. / 25.4))
    Assert.Equal("Deck left", anchoredLeft.LogicalText)
    Assert.Equal(2, anchoredRight.Lines.Length)
    for footer in [ anchoredLeft; anchoredRight ] do
        Assert.InRange(float (footer.Bounds.Y + footer.Bounds.Height), rectBottom - 3., rectBottom + 3.)
    Assert.True(anchoredRight.Bounds.Y < anchoredLeft.Bounds.Y)
    let fallbackRight = textBox "fallback" "footer-right" |> Option.get
    Assert.Equal("Fallback right", fallbackRight.LogicalText)
    Assert.True((textBox "fallback" "footer").IsNone)
    let expectedBottom = float (deck.Canvas.Height - Units.fromPoints 3.)
    Assert.InRange(float (fallbackRight.Bounds.Y + fallbackRight.Bounds.Height), expectedBottom - 3., expectedBottom + 3.)

    let text = poppler "pdftotext" [ "-layout"; dir.Path "output/talk/talk.pdf"; "-" ]
    for expected in [ "Deck left"; "First right"; "second right"; "Fallback right" ] do
        Assert.Contains(expected, text)

    let pptx = dir.Path "output/talk/talk.pptx"
    validatePptx pptx
    use zip = ZipFile.OpenRead pptx
    let shape slideNumber name =
        (xml zip $"ppt/slides/slide{slideNumber}.xml").Descendants(p + "sp")
        |> Seq.find (fun shape ->
            attr "name" (shape.Descendants(p + "cNvPr") |> Seq.exactlyOne) = name)
    for slideNumber, name in [ 1, "anchored/footer-left"; 1, "anchored/footer-right"; 2, "fallback/footer-right" ] do
        let footer = shape slideNumber name
        Assert.Empty(footer.Descendants(p + "ph"))
        let body = footer.Element(p + "txBody").Element(a + "bodyPr")
        Assert.Equal("b", attr "anchor" body)
        Assert.NotNull(body.Element(a + "spAutoFit"))

[<Fact>]
let ``custom footer fallback reports a collision with layout text`` () =
    use dir = new Workspace()
    dir.Write("layout.json", """{
      "layouts": {
        "blocked": {
          "background": "default",
          "textBoxes": {
            "title": { "field": "title", "rectMm": [10, 30, 140, 15], "sizePt": 20 },
            "details": { "field": "details", "rectMm": [10, 84, 140, 5], "sizePt": 7 }
          }
        }
      }
    }""") |> ignore
    dir.Write("talk.tslides.tex", """\begin{deck}
\title{Custom footers}
\field{details}{Blocking details}
\begin{customslide}[id=blocked,layout=blocked]{Blocked}
  \footer[side=right]{Right footer}
\end{customslide}
\end{deck}""") |> ignore
    writeManifest dir "output" (Some "layout.json") [ "talk", "talk.tslides.tex" ]
    let template = Templates.load (Some (dir.Path "layout.json"))
    let parsed = Parser.read (dir.Path "talk.tslides.tex")
    let diagnostic =
        caught (fun () ->
            Build.compileWithCache template (dir.Path "scratch") (dir.Path "assets") (dir.Path "cache")
                (Some sharedFontCache) false parsed)
    Assert.Equal("layout-overflow", diagnostic.Code)
    Assert.Equal("blocked", diagnostic.ElementId)
    Assert.Contains("overlap layout text", diagnostic.Message)

[<Fact>]
let ``template font files drive exports and changing their bytes invalidates the build`` () =
    use dir = new Workspace()
    let fontDir = "styles/font files"
    Directory.CreateDirectory(dir.Path fontDir) |> ignore
    let installFamily sourceFiles =
        for file, variant in List.zip sourceFiles [ "regular"; "bold"; "italic"; "boldItalic" ] do
            File.Copy(bundledFont file, dir.Path $"{fontDir}/{variant}.ttf", true)
    installFamily [ "cmuntt.ttf"; "cmuntb.ttf"; "cmunit.ttf"; "cmuntx.ttf" ]
    dir.Write("styles/lab.json", """{
        "fonts": {
          "sans": {
            "regular": "font files/regular.ttf",
            "bold": "font files/bold.ttf",
            "italic": "font files/italic.ttf",
            "boldItalic": "font files/boldItalic.ttf"
          }
        }
    }""") |> ignore
    dir.Write("talk.tslides.tex", source """\para[id=prose]{Before \textbf{bold} and \math{x_i \leq 10} after.}
\begin{table}[id=tab,cols=l]{}
  \row{\math{x \leq 10}}
\end{table}
\begin{equation}[id=display] x + y = 10 \end{equation}""") |> ignore
    writeManifest dir "output" (Some "styles/lab.json") [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliValidate dir [||])
    let build () = Assert.Equal(0, cliBuild dir [| "--emit-ir" |])
    let png = dir.Path "output/talk/.tslides/png/slide-001.png"
    let pdf = dir.Path "output/talk/talk.pdf"
    let pptx = dir.Path "output/talk/talk.pptx"
    let verify family postScript =
        Assert.Contains(postScript, poppler "pdffonts" [ pdf ])
        let ir = Json.read<Deck> (dir.Path "output/talk/.tslides/talk.ir.json")
        let font = ir.Fonts |> Array.find (fun f -> f.Id = ir.FontRoles.Sans.Regular)
        Assert.Equal(family, font.Family)
        Assert.True(File.Exists(dir.Path ("output/talk/.tslides/" + font.File)))
        validatePptx pptx
        use zip = ZipFile.OpenRead pptx
        let theme = xml zip "ppt/theme/theme1.xml"
        for latin in theme.Descendants(a + "latin") do Assert.Equal(family, attr "typeface" latin)
        let presentation = xml zip "ppt/presentation.xml"
        let embedded = presentation.Descendants(p + "embeddedFont")
                       |> Seq.filter (fun node -> attr "typeface" (node.Element(p + "font")) = family)
                       |> Assert.Single
        Assert.Equal(4, embedded.Elements() |> Seq.filter (fun el -> el.Name <> p + "font") |> Seq.length)
        let slide = xml zip "ppt/slides/slide1.xml"
        let text = slide.Descendants(a + "r") |> Seq.find (fun run -> run.Value = "Before ")
        Assert.Equal(family, attr "typeface" (text.Element(a + "rPr").Element(a + "latin")))
        Assert.Contains(slide.Descendants(a + "tc"), fun cell -> not (Seq.isEmpty (cell.Descendants(m + "oMath"))))
        font.Sha256

    build ()
    let firstFont = verify "CMU Typewriter Text" "CMUTypewriter-Regular"
    let firstPng = Cache.hashFile png
    installFamily [ "cmunss.ttf"; "cmunsx.ttf"; "cmunsi.ttf"; "cmunso.ttf" ]
    build ()
    let secondFont = verify "CMU Sans Serif" "CMUSansSerif"
    let secondPng = Cache.hashFile png
    Assert.True((firstFont <> secondFont), "Expected the font identity to change.")
    Assert.True((firstPng <> secondPng), "Expected the exported preview to change.")
    let state = dir.Path "output/talk/.tslides/build.json"
    let time = File.GetLastWriteTimeUtc state
    build ()
    Assert.Equal(time, File.GetLastWriteTimeUtc state)
    Assert.Equal<string>(secondPng, Cache.hashFile png)

[<Fact>]
let ``installed and copied fonts use the same PowerPoint text positioning`` () =
    use dir = new Workspace()
    let workspace = dir.Path "initialized"
    Assert.Equal(0, TSlides.Cli.main [| "init"; workspace |])
    let local = Manifest.load (Some(Path.Combine(workspace, "tslides.json")))
    dir.Write("talk.tslides.tex", source """\para[id=regular]{Regular text.}
\begin{table}[id=table,cols=l]{}
  \row{First cell}
\end{table}""") |> ignore

    let build output template =
        writeManifest dir output template [ "talk", "talk.tslides.tex" ]
        Assert.Equal(0, cliBuild dir [| "--format"; "pptx"; "--emit-ir" |])
        let folder = dir.Path (output + "/talk")
        let ir = Json.read<Deck> (Path.Combine(folder, ".tslides", "talk.ir.json"))
        let paragraph =
            ir.Slides[0].Elements
            |> Array.pick (fun el ->
                match el.Paint with
                | TextPaint text when el.Id = "regular" -> Some text
                | _ -> None)
        use zip = ZipFile.OpenRead(Path.Combine(folder, "talk.pptx"))
        let slide = xml zip "ppt/slides/slide1.xml"
        let shape =
            slide.Descendants(p + "sp")
            |> Seq.find (fun node -> node.Descendants(a + "t") |> Seq.exists (fun text -> text.Value = "Regular text."))
        let top = shape.Element(p + "spPr").Element(a + "xfrm").Element(a + "off") |> attr "y" |> int64
        // The installed CMU Sans Regular face has a 900/1000 ascent.
        let ascent = int (Math.Round(float (Units.fromPoints 9.) * 0.90))
        Assert.Equal(Units.emu (paragraph.Lines[0].Baseline - ascent), top)
        let cell = Assert.Single(slide.Descendants(a + "tcPr"))
        top, attr "marT" cell

    let installed = build "installed" None
    let copied = build "copied" (local.Template |> Option.map (fun file -> Path.GetRelativePath(dir.Path "", file)))
    Assert.Equal<(int64 * string)>(installed, copied)

[<Fact>]
let ``the compiler tour preserves measured lines ligatures assets and native elements`` () =
    use dir = new Workspace()
    let result = compile dir compilerTourSource
    Assert.Equal(12, result.Slides.Length)
    let elements = result.Slides[1].Elements
    Assert.Equal(2, result.Slides[1].Number)
    let overview = elements |> Array.find (fun el -> el.Id = "overview")
    let text = match overview.Paint with TextPaint t -> t | _ -> failwith "Missing overview"
    Assert.Equal(2, text.Lines.Length)
    Assert.InRange(Units.points (text.Lines[1].Baseline - text.Lines[0].Baseline), 10.99, 11.01)
    let contentCell =
        result.Slides[2].Elements
        |> Array.pick (fun el ->
            match el.Paint with TablePaint grid when el.Id = "authoring-blocks" -> Some grid.Rows[3].Cells[1].Text | _ -> None)
    Assert.Equal(3, contentCell.Lines.Length)
    for first, next in Array.pairwise contentCell.Lines do
        Assert.InRange(Units.points (next.Baseline - first.Baseline), 10.62, 10.63)
    let accent = text.LogicalText.IndexOf("é", StringComparison.Ordinal)
    let glyphs =
        text.Lines |> Array.collect (fun l -> l.Runs)
        |> Array.collect (function Glyphs r -> r.Glyphs | _ -> [||])
    let ffi = glyphs |> Array.find (fun g -> g.SourceLength = 3)
    Assert.Equal("ffi", text.LogicalText.Substring(ffi.SourceStart, ffi.SourceLength))
    Assert.Equal(1907, ffi.GlyphId)
    Assert.Contains(glyphs, fun glyph -> glyph.SourceStart = accent && glyph.GlyphId > 0)
    Assert.Contains(text.Lines[0].Runs, function Glyphs r -> r.Style.Bold && r.Font = result.FontRoles.Sans.Bold | _ -> false)
    Assert.Contains(text.Lines[1].Runs, function Glyphs r -> r.Style.Italic && r.Font = result.FontRoles.Sans.Italic | _ -> false)
    let code =
        elements |> Array.pick (fun el ->
            match el.Paint with TextPaint box when el.Id = "snippet" -> Some box | _ -> None)
    Assert.Equal(2, code.Lines.Length)
    for line in code.Lines do
        Assert.All(line.Runs, function
            | Glyphs run ->
                Assert.Equal(result.FontRoles.Mono.Regular, run.Font)
                Assert.InRange(Units.points run.Size, 7.99, 8.01)
            | _ -> failwith "Expected code text.")
    for slide, listId in [ result.Slides[1], "method"; result.Slides[3], "validation-checks" ] do
        let items =
            slide.Elements
            |> Array.choose (fun element ->
                match element.Paint with
                | TextPaint item when element.Id.StartsWith(listId + "/item-") && not (element.Id.EndsWith("/marker")) ->
                    Some item.Lines
                | _ -> None)
        Assert.True(items.Length > 1)
        Assert.Contains(items, fun lines -> lines.Length > 1)
        for lines in items do
            for first, next in Array.pairwise lines do
                Assert.InRange(Units.points (next.Baseline - first.Baseline), 10.99, 11.01)
        for previous, next in Array.pairwise items do
            Assert.InRange(Units.points (next[0].Baseline - (Array.last previous).Baseline), 15.49, 15.51)
    let validation = result.Slides[3].Elements
    let paragraph id =
        validation |> Array.pick (fun element ->
            match element.Paint with
            | TextPaint text when id (element.Id: string) -> Some text
            | _ -> None)
    let named = paragraph ((=) "validation-location")
    let anonymous = paragraph (fun id -> id.StartsWith("@para-", StringComparison.Ordinal))
    Assert.InRange(Units.points (anonymous.Lines[0].Baseline - named.Lines[0].Baseline), 15.49, 15.51)
    for listId in [ "validation-checks"; "validation-layout-checks" ] do
        let itemId = listId + "/item-1"
        let item = paragraph ((=) itemId)
        let element = validation |> Array.find (fun element -> element.Id = itemId + "/marker")
        let marker = match element.Paint with ShapePaint marker -> marker | _ -> failwith "Missing bullet triangle"
        Assert.Equal("bullet-right", marker.Role)
        Assert.Equal(Units.fromPoints 5., marker.Bounds.Width)
        Assert.Equal(Units.fromPoints 5., marker.Bounds.Height)
        let center = marker.Bounds.Y + marker.Bounds.Height / 2
        Assert.InRange(Units.points (item.Lines[0].Baseline - center), 2.06, 2.08)
    let reference = dir.Path "scratch/deck/job.pdf"
    let pdf = dir.Path "render.pdf"
    Skia.Export.write result (dir.Path "assets") (Some pdf) (Some(dir.Path "png"))
    poppler "pdftoppm"
        [ "-f"; "2"; "-l"; "2"; "-scale-to-x"; "1920"; "-scale-to-y"; "1080"
          "-singlefile"; "-png"; reference; dir.Path "tex" ] |> ignore
    let titleInk path =
        use image = SKBitmap.Decode(path: string)
        let ink =
            [ for y in 0 .. 110 do
                for x in 0 .. 680 do
                    let pixel = image.GetPixel(x, y)
                    if pixel.Red < 100uy && pixel.Green < 100uy then yield x, y ]
        List.minBy fst ink |> fst, List.minBy snd ink |> snd, List.maxBy snd ink |> snd
    let texX, texY, texBottom = titleInk (dir.Path "tex.png")
    let pngX, pngY, pngBottom = titleInk (dir.Path "png/slide-002.png")
    // The visible ink positions are comparable even when PDF text extraction
    // estimates different font ascenders for the two PDF backends.
    Assert.InRange(abs(texX - pngX), 0, 2)
    Assert.InRange(abs(texY - pngY), 0, 2)
    Assert.InRange(abs(texBottom - pngBottom), 0, 2)
    let pptx = dir.Path "compiler-tour.pptx"
    OpenXml.Export.write pptx (dir.Path "assets") result
    validatePptx pptx
    use zip = ZipFile.OpenRead pptx
    assertPowerPointCompatibility zip 12 3
    let cover = xml zip "ppt/slides/slide1.xml"
    Assert.Empty(cover.Descendants(p + "ph"))
    Assert.Contains(cover.Descendants(p + "cNvPr"), fun node -> attr "name" node = "opening/title")
    let presentation = xml zip "ppt/presentation.xml"
    let slideSize = presentation.Root.Element(p + "sldSz")
    Assert.Equal("5760000", attr "cx" slideSize)
    Assert.Equal("3240000", attr "cy" slideSize)
    let page = xml zip "ppt/slides/slide2.xml"
    let shape name =
        page.Descendants(p + "sp")
        |> Seq.find (fun shape -> attr "name" (shape.Element(p + "nvSpPr").Element(p + "cNvPr")) = name)
    for name, size, color in
        [ "architecture/title", "1430", "4C49E6"; "architecture/footer", "500", "6E6E6E"
          "architecture/number", "500", "000000"; "overview", "900", "1A1A1A"
          "playback/title", "1200", "FFFFFF"; "visibility", "900", "000000"
          "commands/title", "1200", "FFFFFF"; "snippet", "800", "000000" ] do
        let runs = (shape name).Descendants(a + "rPr")
        Assert.NotEmpty(runs)
        for run in runs do
            Assert.Equal(size, attr "sz" run)
            Assert.Equal(color, attr "val" (run.Element(a + "solidFill").Element(a + "srgbClr")))
    for name, family in [ "commands/title", "CMU Sans Serif"; "snippet", "CMU Typewriter Text" ] do
        for face in (shape name).Descendants(a + "latin") do
            Assert.Equal(family, attr "typeface" face)
    for name, fill in [ "commands", "F4F9F4"; "commands/strip", "34791B" ] do
        let color = (shape name).Element(p + "spPr").Element(a + "solidFill").Element(a + "srgbClr")
        Assert.Equal(fill, attr "val" color)
    let table = Assert.Single(page.Descendants(a + "tbl"))
    let methodCell = table.Descendants(a + "tr") |> Seq.item 1
    let methodCell = methodCell.Elements(a + "tc") |> Seq.item 2
    let methodText = methodCell.Descendants(a + "t") |> Seq.map (fun t -> t.Value) |> String.concat " "
    Assert.Equal("Positioned glyphs and vector assets", methodText)
    Assert.Equal(2, page.Descendants(p + "pic") |> Seq.length)
    Assert.DoesNotContain(presentation.Descendants(p + "font"), fun face -> (attr "typeface" face).Contains("DejaVu"))
    Assert.NotEmpty(page.Descendants(a + "br"))
    let number = Assert.Single(page.Descendants(a + "fld"))
    Assert.Equal("slidenum", attr "type" number)
    Assert.Equal("2", number.Element(a + "t").Value)
    let lastPage = xml zip "ppt/slides/slide12.xml"
    Assert.Equal("12", (Assert.Single(lastPage.Descendants(a + "fld"))).Element(a + "t").Value)
    for picture in result.Assets do
        let svg = XDocument.Load(dir.Path(Path.Combine("assets", picture.Svg)))
        Assert.DoesNotContain(svg.Descendants(), fun node -> node.Name.LocalName = "text")
        Assert.All(svg.Descendants().Attributes() |> Seq.filter (fun node -> node.Name.LocalName = "href"), fun node ->
            Assert.True(node.Value.StartsWith("#") || node.Value.StartsWith("data:image/")))
    let repeated = dir.Path "compiler-tour-second.pptx"
    OpenXml.Export.write repeated (dir.Path "assets") result
    use repeatedZip = ZipFile.OpenRead repeated
    for i in 1 .. 12 do
        Assert.Equal((xml zip $"ppt/slides/slide{i}.xml").ToString(),
                     (xml repeatedZip $"ppt/slides/slide{i}.xml").ToString())

[<Fact>]
let ``inline equations share their paragraph and embed only the fallback face they use`` () =
    use dir = new Workspace()
    let result = compile dir (fixture "inline-math.tslides.tex")
    Assert.Single(result.Assets) |> ignore
    let mixed =
        result.Slides[0].Elements |> Array.pick (fun element ->
            match element.Paint with TextPaint text when element.Id = "mixed" -> Some text | _ -> None)
    Assert.Equal(2, mixed.Lines.Length)
    Assert.InRange(Units.points (mixed.Lines[1].Baseline - mixed.Lines[0].Baseline), 10.99, 11.01)
    let glyphs =
        mixed.Lines[0].Runs |> Seq.collect (function
            | InlineMath formula -> formula.Nodes |> Seq.collect MathNode.symbols
            | Glyphs _ -> Seq.empty) |> Seq.toArray
    Assert.Contains(glyphs, fun run -> run.Text = "x" && run.Font = result.FontRoles.Sans.Italic)
    Assert.Contains(glyphs, fun run -> run.Text = "≤" && run.Font = result.FontRoles.InlineMathFallback)
    let file = dir.Path "inline-math.pptx"
    OpenXml.Export.write file (dir.Path "assets") result
    validatePptx file
    use zip = ZipFile.OpenRead file
    assertPowerPointCompatibility zip 1 2
    let slide = xml zip "ppt/slides/slide1.xml"
    let paragraph =
        slide.Descendants(m + "sSubSup") |> Seq.exactlyOne |> fun script -> script.Ancestors(a + "p") |> Seq.exactlyOne
    Assert.Equal(2, paragraph.Descendants(m + "oMath") |> Seq.length)
    Assert.Contains(paragraph.Elements(a + "r"), fun run -> run.Value = "Before ")
    Assert.Contains(paragraph.Elements(a + "r"), fun run -> run.Value = " after.")
    Assert.Single(paragraph.Elements(a + "br")) |> ignore
    let symbol = paragraph.Descendants(m + "r") |> Seq.find (fun run -> run.Value = "≤")
    Assert.Equal("DejaVu Sans", attr "typeface" (symbol.Element(a + "rPr").Element(a + "latin")))
    let fallback = paragraph.Ancestors(mc + "AlternateContent") |> Seq.exactlyOne |> fun wrapper -> wrapper.Element(mc + "Fallback")
    Assert.Contains("Before ", fallback.Value)
    Assert.Contains("≤", fallback.Value)
    Assert.Contains(slide.Descendants(a + "tc"), fun cell -> cell.Descendants(m + "oMath") |> Seq.isEmpty |> not)
    let presentation = xml zip "ppt/presentation.xml"
    let fonts = presentation.Descendants(p + "embeddedFont") |> Seq.toArray
    Assert.Equal<string>([| "CMU Sans Serif"; "DejaVu Sans" |], fonts |> Array.map (fun f -> attr "typeface" (f.Element(p + "font"))))
    Assert.Equal(4, fonts[0].Elements() |> Seq.filter (fun el -> el.Name <> p + "font") |> Seq.length)
    let embed = fonts[1].Element(p + "regular").Attribute(r + "id").Value
    let target =
        relationships zip "ppt/_rels/presentation.xml.rels"
        |> List.pick (fun (id, relationship, target) -> if id = embed && kind relationship = "font" then Some target else None)
    let part = if target.StartsWith "/" then target.TrimStart('/') else "ppt/" + target
    Assert.EndsWith(".fntdata", part)
    use stream = zip.GetEntry(part).Open()
    use buffer = new MemoryStream()
    stream.CopyTo buffer
    let data = buffer.ToArray()
    let original = File.ReadAllBytes(bundledFont "DejaVuSans.ttf")
    Assert.Equal(uint32 data.Length, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, 4)))
    Assert.Equal(uint32 original.Length, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4, 4)))
    Assert.Equal(0x504Cus, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(34, 2)))
    Assert.True(data.AsSpan(data.Length - original.Length).SequenceEqual(original))

[<Fact>]
let ``animation groups target all the shapes and preserve authored geometry`` () =
    use dir = new Workspace()
    let result = compile dir (fixture "animated.tslides.tex")
    let file = dir.Path "animated.pptx"
    OpenXml.Export.write file (dir.Path "assets") result
    validatePptx file
    use zip = ZipFile.OpenRead file
    assertPowerPointCompatibility zip 3 2
    let page = xml zip "ppt/slides/slide2.xml"
    let groups =
        page.Descendants(p + "cTn") |> Seq.find (fun n ->
            let nodeType = n.Attribute(XName.Get "nodeType")
            not (isNull nodeType) && nodeType.Value = "mainSeq")
    let clicks = groups.Element(p + "childTnLst").Elements() |> Seq.toArray
    Assert.Equal(2, clicks.Length)
    let shapeNames =
        page.Descendants(p + "cNvPr") |> Seq.map (fun n -> attr "id" n, attr "name" n) |> Map.ofSeq
    let changes index =
        clicks[index].Descendants(p + "set")
        |> Seq.map (fun set ->
            let target = set.Descendants(p + "spTgt") |> Seq.exactlyOne
            let value = set.Descendants(p + "strVal") |> Seq.exactlyOne
            shapeNames[attr "spid" target], attr "val" value)
        |> Map.ofSeq
    let first, second = changes 0, changes 1
    Assert.Equal("visible", first["same-click"])
    Assert.Equal("hidden", second["exit-only"])
    let panel =
        result.Slides[1].Elements |> Array.filter (fun e -> e.BlockId = "reveal")
    Assert.True(panel.Length >= 5)
    for element in panel do
        Assert.Equal("visible", first[element.Id])
        Assert.Equal("hidden", second[element.Id])
    Assert.DoesNotContain("exit-only", first.Keys)
    Assert.DoesNotContain("same-click", second.Keys)
    Assert.DoesNotContain("persistent", first.Keys)
    Assert.DoesNotContain("persistent", second.Keys)
    let title = xml zip "ppt/slides/slide1.xml"
    Assert.Empty(title.Descendants(a + "fld"))
    let closing = xml zip "ppt/slides/slide3.xml"
    Assert.Equal("3", (Assert.Single(closing.Descendants(a + "fld"))).Element(a + "t").Value)

[<Fact>]
let ``PDF and PNG export the click frames and can also show all blocks on one frame`` () =
    use dir = new Workspace()
    dir.Write("animated.tslides.tex", File.ReadAllText(fixture "animated.tslides.tex")) |> ignore
    writeManifest dir "output" None [ "animated", "animated.tslides.tex" ]
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf"; "--format"; "pdf-no-animation" |])
    let pages file =
        let text = poppler "pdftotext" [ "-layout"; dir.Path("output/animated/" + file); "-" ]
        text.Normalize(System.Text.NormalizationForm.FormKC).TrimEnd().Split('\f')
    let animated = pages "animated.pdf"
    let allVisible = pages "animated.NoAnimation.pdf"
    Assert.Equal(5, animated.Length)
    Assert.Equal(3, allVisible.Length)
    Assert.Equal(allVisible[0], animated[0])
    Assert.Equal(allVisible[1], animated[2])
    Assert.Equal(allVisible[2], animated[4])
    Assert.Matches(@"Animation fixture\s+3\s*$", animated[4])

    let reveals = [ "Revealed panel"; "Appears with the panel."; "Their layout stays fixed." ]
    let exitOnly = "Visible until the second click."
    for page in animated[1..3] do
        Assert.Contains("This text remains visible.", page)
        Assert.Matches(@"Animation fixture\s+2\s*$", page)
    for text in reveals do Assert.DoesNotContain(text, animated[1])
    Assert.Contains(exitOnly, animated[1])
    for text in exitOnly :: reveals do Assert.Contains(text, animated[2])
    Assert.DoesNotContain("Revealed panel", animated[3])
    Assert.DoesNotContain("Their layout stays fixed.", animated[3])
    Assert.DoesNotContain(exitOnly, animated[3])
    Assert.Contains("Appears with the panel.", animated[3])

    let pngFiles =
        Directory.GetFiles(dir.Path "output/animated/.tslides/png", "*.png")
        |> Array.map Path.GetFileName
        |> Array.sort
    Assert.Equal<string>(
        [| "slide-001.png"; "slide-002-step-000.png"; "slide-002-step-001.png"; "slide-002-step-002.png"; "slide-003.png" |],
        pngFiles)
    let pngHash file =
        use png = File.OpenRead(dir.Path($"output/animated/.tslides/png/{file}"))
        SHA256.HashData png |> Convert.ToHexString
    let frameHashes =
        [| for step in 0 .. 2 -> pngHash $"slide-002-step-{step:D3}.png" |]
    Assert.Equal(3, frameHashes |> Array.distinct |> Array.length)

[<Theory>]
[<InlineData("width='96' height='48'")>]
[<InlineData("")>]
let ``SVG figures preserve their viewport and transparency`` size =
    use dir = new Workspace()
    dir.Write("figure.svg", $"""<!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd">
<svg xmlns="http://www.w3.org/2000/svg" {size} viewBox="10 20 96 48">
  <rect x="22" y="30" width="30" height="20" fill="#be3426" opacity="0.5"/>
  <text x="62" y="45" font-size="12" fill="#111111">SVG</text>
</svg>""") |> ignore
    let path = dir.Write("talk.tslides.tex", source "\\image[id=art,width=45]{figure.svg}{Figure}")
    let deck = compile dir path
    let asset = Assert.Single deck.Assets
    Assert.InRange(Units.points asset.Crop.Width, 71.99, 72.01)
    Assert.InRange(Units.points asset.Crop.Height, 35.99, 36.01)
    Assert.Contains("SVG", poppler "pdftotext" [ dir.Path("assets/" + asset.Pdf); "-" ])

    let vector = XDocument.Load(dir.Path("assets/" + asset.Svg))
    Assert.DoesNotContain(vector.Descendants(), fun node -> node.Name.LocalName = "text")
    use bitmap = SKBitmap.Decode(dir.Path("assets/" + asset.Png))
    Assert.Equal(0uy, bitmap.GetPixel(5, 5).Alpha)
    let painted = bitmap.GetPixel(60, 45)
    Assert.InRange(int painted.Alpha, 125, 130)
    Assert.True(painted.Red > painted.Green && painted.Red > painted.Blue)

[<Fact>]
let ``fractional SVG viewports keep their physical dimensions and painted edges`` () =
    use dir = new Workspace()
    dir.Write("figure.svg", """<svg xmlns="http://www.w3.org/2000/svg" width="10.4" height="10.6">
        <rect width="10.4" height="10.6" fill="#be3426"/>
    </svg>""") |> ignore
    let path = dir.Write("talk.tslides.tex", source @"\image[id=art,width=25]{figure.svg}{Figure}")
    let deck = compile dir path
    let asset = Assert.Single deck.Assets
    Assert.InRange(Units.points asset.Crop.Width, 7.799, 7.801)
    Assert.InRange(Units.points asset.Crop.Height, 7.949, 7.951)
    use bitmap = SKBitmap.Decode(dir.Path("assets/" + asset.Png))
    Assert.Equal(SKColor.Parse "#be3426", bitmap.GetPixel(bitmap.Width - 2, bitmap.Height - 2))

[<Fact>]
let ``invalid SVG figures report a source-located error`` () =
    use dir = new Workspace()
    dir.Write("figure.svg", """<svg xmlns="http://www.w3.org/2000/svg"></svg><svg/>""") |> ignore
    let path = dir.Write("talk.tslides.tex", source "\\image[id=art,width=45]{figure.svg}{Figure}")
    let diagnostic = caught (fun () -> compile dir path)
    Assert.Equal("asset-job", diagnostic.Code)
    Assert.Equal("art", diagnostic.ElementId)
    Assert.Equal(path, diagnostic.Location.File)
    Assert.Equal(3, diagnostic.Location.Line)
    Assert.Contains("SVG", diagnostic.Message)

[<Fact>]
let ``images accept PGFPlots and complete LaTeX documents and math accepts aligned matrices`` () =
    use dir = new Workspace()
    let chart = File.ReadAllText(fixture "chart.tikz")
    dir.Write("chart.tikz", "\\tikzset{every axis/.append style={font=\\small}}\n" + chart) |> ignore
    dir.Write("marks.tex", @"\newcommand\markpoint[1]{\draw[thick] (0,0) circle[radius=#1];}") |> ignore
    dir.Write("standalone.tex", """
\documentclass{article}
\input{fonts.tex}
\usepackage{tikz}
\input{./marks.tex}
\begin{document}
\setbox0=\hbox{%
\begin{tikzpicture}
  \markpoint{4mm}
\end{tikzpicture}%
\begin{tikzpicture}
  \markpoint{4mm}
\end{tikzpicture}}
\pagewidth=\wd0
\pageheight=\dimexpr\ht0+\dp0\relax
\pdfvariable horigin=0pt
\pdfvariable vorigin=0pt
\shipout\vbox{\box0}
\end{document}""") |> ignore
    let path = dir.Write("images.tslides.tex", source """
\begin{columns}
  \begin{column}
    \image[id=plot,width=70]{chart.tikz}{PGFPlots}
  \end{column}
  \begin{column}
    \image[id=standalone,width=35]{standalone.tex}{Two pictures in one image}
    \begin{equation}[id=matrix]
      \begin{aligned}
        \alpha_i &= \sqrt[3]{x_i} \\
        B &= \left(\begin{matrix}1 & 0 \\ 0 & 1\end{matrix}\right)
      \end{aligned}
    \end{equation}
  \end{column}
\end{columns}""")
    let deck = compile dir path
    Assert.Equal(3, deck.Assets.Length)
    Assert.Equal(4, Directory.GetFiles(dir.Path "").Length)
    let png = dir.Path "png"
    Skia.Export.write deck (dir.Path "assets") None (Some png)
    use image = SKBitmap.Decode(Path.Combine(png, "slide-001.png"))
    Assert.Equal(1920, image.Width)
    Assert.Equal(1080, image.Height)
    let pictures =
        deck.Slides[0].Elements |> Array.choose (fun el -> match el.Paint with PicturePaint img -> Some img | _ -> None)
    for image in pictures do
        let asset = deck.Assets |> Array.find (fun a -> a.Id = image.AssetId)
        let ratio (b: Bounds) = float b.Width / float b.Height
        Assert.InRange(abs(ratio image.Bounds - ratio asset.Crop), 0., 0.001)
    use embedded = new Workspace()
    File.Copy(dir.Path(Path.Combine("assets", deck.Assets[0].Pdf)), embedded.Path "chart.pdf")
    let path = embedded.Write("prebuilt.tslides.tex", source "\\image[id=prebuilt,width=40]{chart.pdf}{Prebuilt chart}")
    let deck = compile embedded path
    Assert.Single(deck.Assets) |> ignore
    let zip = embedded.Path "prebuilt.pptx"
    OpenXml.Export.write zip (embedded.Path "assets") deck
    validatePptx zip
