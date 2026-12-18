// SPDX-License-Identifier: MIT OR Apache-2.0

module TSlides.Tests.AuthoringTests

open System.IO
open TSlides
open Xunit
open TSlides.Tests.TestSupport

[<Theory>]
[<InlineData("syntax", "tab", "\\begin{table}[id=tab,cols=lc]{Caption}\\row{only one}\\end{table}")>]
[<InlineData("syntax", "tab", "\\begin{table}[id=tab,cols=|lr]\\row{Label}{Value}\\end{table}")>]
[<InlineData("syntax", "tab", "\\begin{table}[id=tab,cols=l||r]\\row{Label}{Value}\\end{table}")>]
[<InlineData("syntax", "only", "\\gap{small}\\para{Text}")>]
[<InlineData("syntax", "only", "\\para{Text}\\gap{medium}")>]
[<InlineData("syntax", "only", "\\para{Text}\\gap{huge}\\para{More text}")>]
[<InlineData("syntax", "only", "\\para{Text}\\gap{small}\\gap{medium}\\para{More text}")>]
[<InlineData("syntax", "txt", "\\textbox[id=txt,bad=42]{Text}")>]
[<InlineData("syntax", "box", "\\begin{panel}[id=box,kind=info,variant=mono]{Title}\\para{Text}\\end{panel}")>]
[<InlineData("syntax", "txt", "\\textbox[id=txt]{\\input{outside}}")>]
[<InlineData("syntax", "txt", "\\textbox[id=txt]{\\math{\\write18{arbitrary}}}")>]
[<InlineData("syntax", "txt", "\\textbox[id=txt]{\\math{\\frac{a}{b}}}")>]
[<InlineData("syntax", "txt", "\\textbox[id=txt]{\\math{\\left(x\\right)}}")>]
[<InlineData("syntax", "txt", "\\textbox[id=txt]{\\math{x^{y^2}}}")>]
[<InlineData("duplicate-id", "txt", "\\textbox[id=txt]{One}\\textbox[id=txt]{Two}")>]
[<InlineData("animation-target", "missing", "\\textbox[id=txt]{Text}\\appear[step=1]{missing}")>]
[<InlineData("animation-step", "txt", "\\textbox[id=txt]{Text}\\appear[step=2]{txt}")>]
[<InlineData("animation-order", "txt", "\\textbox[id=txt]{Text}\\disappear[step=1]{txt}\\appear[step=2]{txt}")>]
[<InlineData("asset", "img", "\\image[id=img]{no such file.tikz}{Caption}")>]
let ``invalid source reports the authored ID and location`` code id content =
    use dir = new Workspace()
    let file = dir.Write("bad.tslides.tex", source content)
    let diagnostic = caught (fun () -> Parser.read file)
    Assert.Equal(code, diagnostic.Code)
    Assert.Equal(id, diagnostic.ElementId)
    Assert.Equal(file, diagnostic.Location.File)
    Assert.Equal(3, diagnostic.Location.Line)

[<Fact>]
let ``manifest defaults resolve paths relative to the manifest`` () =
    use dir = new Workspace()
    dir.Write("talk.tslides.tex", source "\\textbox[id=body]{Text}") |> ignore
    let path = dir.Write("nested.json", """{"version":1,"decks":[{"name":"talk","source":"talk.tslides.tex"}]}""")
    let manifest = Manifest.load (Some path)
    Assert.Equal(dir.Path "build", manifest.OutDir)
    Assert.Equal(dir.Path "talk.tslides.tex", manifest.Decks[0].Source)
    Assert.Equal(Path.Combine(dir.Path "build", "talk"), Manifest.outputRoot manifest manifest.Decks[0])
    Assert.Equal<string option>(None, Manifest.templatePath manifest manifest.Decks[0])

[<Fact>]
let ``manifest rejects leading-dot names and duplicate outputs`` () =
    use dir = new Workspace()
    dir.Write("talk.tslides.tex", source "\\textbox[id=body]{Text}") |> ignore
    let manifest contents =
        let path = dir.Write("tslides.json", contents)
        caught (fun () -> Manifest.load (Some path))
    let hidden = manifest """{"version":1,"decks":[{"name":".talk","source":"talk.tslides.tex"}]}"""
    Assert.Equal("manifest", hidden.Code)
    Assert.Contains("Leading dots", hidden.Message)
    let duplicate = manifest """{"version":1,"outDir":"out","decks":[{"name":"talk","source":"talk.tslides.tex"},{"name":"talk","source":"talk.tslides.tex"}]}"""
    Assert.Equal("manifest", duplicate.Code)
    Assert.Contains("more than once", duplicate.Message)
    let missing = caught (fun () -> Manifest.load (Some(dir.Path "missing.json")))
    Assert.Equal("manifest", missing.Code)
    Assert.Contains("was not found", missing.Message)

[<Theory>]
[<InlineData("""{"canvas":{"widthMm":0}}""", "widthMm")>]
[<InlineData("""{"text":{"slideTitles":20}}""", "slideTitles")>]
[<InlineData("""{"colors":{"LabPurple":"#7040A0"}}""", "LabPurple")>]
[<InlineData("""{"figureColors":{"LabPurple":"#7040A0"}}""", "figureColors.LabPurple")>]
[<InlineData("""{"text":{"nonProseLeadingRatio":0}}""", "nonProseLeadingRatio")>]
[<InlineData("""{"fonts":{"sans":{"regular":"one.ttf"}}}""", "fonts.sans")>]
[<InlineData("""{"fonts":{"inlineMathFallback":"missing.ttf"}}""", "fonts.inlineMathFallback")>]
[<InlineData("""{"fonts":{"displayMath":null}}""", "fonts.displayMath")>]
[<InlineData("""{"layouts":{"title":{}}}""", "reserved")>]
[<InlineData("""{"backgrounds":{"none":{}}}""", "reserved")>]
[<InlineData("""{"backgrounds":{"cover":{"artwork":[{"src":"missing.svg"}]}}}""", "backgrounds.cover.artwork[0].src")>]
[<InlineData("""{"layouts":{"cover":{"background":"missing"}}}""", "unknown background")>]
[<InlineData("""{"layouts":{"cover":{"textBoxes":{"title":{"rectMm":[0,0,10],"sizePt":12}}}}}""", "rectMm")>]
[<InlineData("""{"layouts":{"cover":{"textBoxes":{"title":{"rectMm":[0,0,10,10],"sizePt":12,"font":"missing"}}}}}""", "unknown font")>]
[<InlineData("""{"layouts":{"cover":{"textBoxes":{"body":{"field":"content","rectMm":[0,0,10,10],"sizePt":12}}}}}""", "content")>]
[<InlineData("""{"footers":{"right":42}}""", "footers.right")>]
let ``invalid templates report the template file and setting`` contents setting =
    use dir = new Workspace()
    let file = dir.Write("broken.json", contents)
    let diagnostic = caught (fun () -> Templates.load (Some file))
    Assert.Equal("template", diagnostic.Code)
    Assert.Equal(file, diagnostic.Location.File)
    Assert.Contains(setting, diagnostic.Message)

[<Theory>]
[<InlineData(".tex")>]
[<InlineData(".tikz")>]
let ``template artwork must be rendered before use`` extension =
    use dir = new Workspace()
    let artwork = "cover" + extension
    dir.Write(artwork, "% TeX figure source") |> ignore
    let file =
        let template = sprintf """{"backgrounds":{"cover":{"artwork":[{"src":"%s"}]}}}""" artwork
        dir.Write("template.json", template)
    let diagnostic = caught (fun () -> Templates.load (Some file))
    Assert.Equal("template", diagnostic.Code)
    Assert.Contains("backgrounds.cover.artwork[0].src", diagnostic.Message)
    Assert.Contains("Render .tex or .tikz files", diagnostic.Message)

[<Fact>]
let ``math coverage is checked during measurement with the authored location`` () =
    use dir = new Workspace()
    let file = dir.Write("missing.tslides.tex", source "\\para[id=missing]{Before \\math{漢} after.}")
    let diagnostic = caught (fun () -> compile dir file)
    Assert.Equal("missing-glyph", diagnostic.Code)
    Assert.Equal("missing", diagnostic.ElementId)
    Assert.Equal(3, diagnostic.Location.Line)
    Assert.Contains("U+6F22", diagnostic.Message)

[<Fact>]
let ``an overflowing block and a missing glyph are diagnosed`` () =
    use dir = new Workspace()
    let overflow = dir.Write("overflow.tslides.tex", source ("\\textbox[id=long]{" + String.replicate 30 "One line.\\\\" + "}"))
    let diagnostic = caught (fun () -> compile dir overflow)
    Assert.Equal("layout-overflow", diagnostic.Code)
    Assert.Equal("long", diagnostic.ElementId)
    Assert.Contains("sp", diagnostic.Message)
    use missing = new Workspace()
    let file = missing.Write("missing.tslides.tex", source "\\textbox[id=unknown]{Unknown glyph 🦦}")
    let diagnostic = caught (fun () -> compile missing file)
    Assert.Equal("missing-glyph", diagnostic.Code)
    Assert.Equal("unknown", diagnostic.ElementId)

[<Fact>]
let ``invalid layout names and custom fields are source errors`` () =
    use dir = new Workspace()
    let badLayout =
        dir.Write("layout.tslides.tex", """\begin{deck}
\title{Deck}
\begin{customslide}[id=one,layout=Bad]{One}
\end{customslide}
\end{deck}""")
    let layoutError = caught (fun () -> Parser.read badLayout)
    Assert.Equal("syntax", layoutError.Code)
    Assert.Equal("one", layoutError.ElementId)
    Assert.Contains("Layout name 'Bad'", layoutError.Message)
    let badField =
        dir.Write("field.tslides.tex", """\begin{deck}
\title{Deck}
\field{Details}{Value}
\maketitleslide[id=one]
\end{deck}""")
    let fieldError = caught (fun () -> Parser.read badField)
    Assert.Equal("syntax", fieldError.Code)
    Assert.Contains("reserved", fieldError.Message)
    let repeatedField =
        dir.Write("repeat.tslides.tex", """\begin{deck}
\title{Deck}
\field{details}{One}
\field{details}{Two}
\maketitleslide[id=one]
\end{deck}""")
    let repeatedError = caught (fun () -> Parser.read repeatedField)
    Assert.Equal("syntax", repeatedError.Code)
    Assert.Contains("Repeated field", repeatedError.Message)
    let unknownLayout =
        dir.Write("unknown.tslides.tex", """\begin{deck}
\title{Deck}
\maketitleslide[id=one,layout=missing]
\end{deck}""")
    let template = Templates.load None
    let layoutError = caught (fun () -> Templates.validateDeck template (Parser.read unknownLayout))
    Assert.Equal("layout", layoutError.Code)
    Assert.Equal("one", layoutError.ElementId)
    Assert.Contains("Unknown layout 'missing'", layoutError.Message)

[<Fact>]
let ``managed and custom slides reject each other's layout features`` () =
    use dir = new Workspace()
    let parse name text = caught (fun () -> Parser.read (dir.Write(name, text)) |> ignore)
    let managedLayout =
        parse "managed-layout.tslides.tex" """\begin{deck}
\title{Deck}
\begin{slide}[id=one,layout=cover]{One}
\para{Text}
\end{slide}
\end{deck}"""
    Assert.Equal("syntax", managedLayout.Code)
    Assert.Equal("one", managedLayout.ElementId)
    Assert.Contains("Unknown option 'layout'", managedLayout.Message)
    let customBackground =
        parse "custom-background.tslides.tex" """\begin{deck}
\title{Deck}
\begin{customslide}[id=one,layout=cover,background=partner]{One}
\end{customslide}
\end{deck}"""
    Assert.Equal("syntax", customBackground.Code)
    Assert.Contains("Unknown option 'background'", customBackground.Message)
    let customBody =
        parse "custom-body.tslides.tex" """\begin{deck}
\title{Deck}
\begin{customslide}[id=one,layout=cover]{One}
\para{Not allowed}
\end{customslide}
\end{deck}"""
    Assert.Equal("syntax", customBody.Code)
    Assert.Equal("one", customBody.ElementId)
    Assert.Contains("Custom slides allow only", customBody.Message)
    let missingLayout =
        parse "no-layout.tslides.tex" """\begin{deck}
\title{Deck}
\begin{customslide}[id=one]{One}
\end{customslide}
\end{deck}"""
    Assert.Equal("syntax", missingLayout.Code)
    Assert.Contains("requires a layout option", missingLayout.Message)
    let coverBackground =
        parse "cover-background.tslides.tex" """\begin{deck}
\title{Deck}
\maketitleslide[id=one,layout=cover,background=partner]
\end{deck}"""
    Assert.Equal("syntax", coverBackground.Code)
    Assert.Contains("Custom slides use the background", coverBackground.Message)
    let template = Templates.load None
    let unknownBackground =
        dir.Write("unknown-background.tslides.tex", """\begin{deck}
\title{Deck}
\begin{slide}[id=one,background=missing]{One}
\para{Text}
\end{slide}
\end{deck}""")
        |> Parser.read
        |> fun read -> caught (fun () -> Templates.validateDeck template read)
    Assert.Equal("background", unknownBackground.Code)
    Assert.Equal("one", unknownBackground.ElementId)
    Assert.Contains("Unknown background 'missing'", unknownBackground.Message)

[<Fact>]
let ``deck and slide footers support both sides and explicit hiding`` () =
    use dir = new Workspace()
    let file =
        dir.Write("footers.tslides.tex", """\begin{deck}
\title{Deck}
\footer[numbers=off]{Left deck}
\footer[side=right]{Right deck}
\begin{slide}[id=inherit]{Inherit}
  \para{Body}
\end{slide}
\begin{slide}[id=override]{Override}
  \footer{}
  \footer[side=right]{Right slide\\second line}
  \para{Body}
\end{slide}
\begin{customslide}[id=part,layout=cover]{Part}
  \footer{Added left}
  \footer[side=right]{}
\end{customslide}
\end{deck}""")
    let parsed = Parser.read file
    Assert.False parsed.Numbers
    Assert.Equal(Some [ Text "Left deck" ], parsed.FooterLeft)
    Assert.Equal(Some [ Text "Right deck" ], parsed.FooterRight)
    let inheritSlide, overrideSlide, customSlide = parsed.Slides[0], parsed.Slides[1], parsed.Slides[2]
    Assert.True inheritSlide.FooterLeft.IsNone
    Assert.True inheritSlide.FooterRight.IsNone
    Assert.Equal<Inline list option>(Some [], overrideSlide.FooterLeft)
    Assert.Equal(Some [ Text "Right slide"; ForcedBreak; Text "second line" ], overrideSlide.FooterRight)
    Assert.Equal(Some [ Text "Added left" ], customSlide.FooterLeft)
    Assert.Equal(Some [], customSlide.FooterRight)
    let badSide =
        caught (fun () ->
            Parser.read (
                dir.Write("bad-side.tslides.tex", """\begin{deck}
\title{Deck}
\footer[side=middle]{Text}
\begin{slide}[id=one]{One}\para{Body}\end{slide}
\end{deck}""")))
    Assert.Equal("syntax", badSide.Code)
    Assert.Contains("Footer side", badSide.Message)
    let repeated =
        caught (fun () ->
            Parser.read (
                dir.Write("repeated.tslides.tex", """\begin{deck}
\title{Deck}
\begin{slide}[id=one]{One}
\footer{One}
\footer{Two}
\para{Body}
\end{slide}
\end{deck}""")))
    Assert.Equal("syntax", repeated.Code)
    Assert.Contains("Repeated footer", repeated.Message)

[<Fact>]
let ``custom covers use deck metadata and custom slides allow an omitted title`` () =
    use dir = new Workspace()
    let parsed =
        Parser.read (
            dir.Write("titles.tslides.tex", """\begin{deck}
\title{Deck cover}
\maketitleslide[id=cover,layout=cover]
\begin{customslide}[id=divider,layout=cover]
\end{customslide}
\end{deck}"""))
    let cover, divider = parsed.Slides[0], parsed.Slides[1]
    Assert.Equal(Custom, cover.Kind)
    Assert.Equal(Some "cover", cover.Layout)
    Assert.True(cover.Title.IsSome)
    Assert.Equal(Custom, divider.Kind)
    Assert.Equal(Some "cover", divider.Layout)
    Assert.True(divider.Title.IsNone)

[<Fact>]
let ``validation treats an image as a literal file and TeX failures identify the image`` () =
    use dir = new Workspace()
    dir.Write("a % b.tikz", "\\begin{tikzpicture}\\thisCommandDoesNotExist\\end{tikzpicture}") |> ignore
    let path = dir.Write("broken.tslides.tex", source "\\image[id=picture]{a % b.tikz}{Caption}")
    Assert.Single((Parser.read path).Slides) |> ignore
    let diagnostic = caught (fun () -> compile dir path)
    Assert.Equal("asset-job", diagnostic.Code)
    Assert.Equal("picture", diagnostic.ElementId)
