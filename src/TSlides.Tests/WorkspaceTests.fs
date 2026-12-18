// SPDX-License-Identifier: MIT OR Apache-2.0

module TSlides.Tests.WorkspaceTests

open System
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text.Json
open TSlides
open Xunit
open TSlides.Tests.TestSupport

[<Fact>]
let ``init installs a buildable starter with the complete active template`` () =
    use dir = new Workspace()
    let output = dir.Path "my talk"
    let init () = TSlides.Cli.main [| "init"; output |]
    Assert.Equal(0, init ())

    let manifestPath = Path.Combine(output, "tslides.json")
    let manifest = Manifest.load (Some manifestPath)
    let template = Path.Combine(output, "templates", "default")
    Assert.Equal<string option>(Some(Path.Combine(template, "template.json")), manifest.Template)
    Assert.Equal("talk", (Assert.Single manifest.Decks).Name)
    use manifestJson = JsonDocument.Parse(File.ReadAllText manifestPath)
    let schema = manifestJson.RootElement.GetProperty("$schema").GetString()
    Assert.True(File.Exists(Path.Combine(output, schema)))

    let packagedTemplate = Path.Combine(AppContext.BaseDirectory, "templates", "default")
    for file in Directory.EnumerateFiles(packagedTemplate, "*", SearchOption.AllDirectories) do
        let copy = Path.Combine(template, Path.GetRelativePath(packagedTemplate, file))
        Assert.Equal(Cache.hashFile file, Cache.hashFile copy)
    for file in [ ".gitignore"; "README.md"; "docs/authoring.md"; "docs/setup.md"; ".tslides/schemas/tslides-template-v1.schema.json" ] do
        Assert.True(File.Exists(Path.Combine(output, file)), $"Missing {file}")

    let source = (Assert.Single manifest.Decks).Source
    File.AppendAllText(source, "\n")
    let edited = File.ReadAllText source
    Assert.Equal(1, init ())
    Assert.Equal(edited, File.ReadAllText source)
    Assert.Equal(0, TSlides.Cli.main [| "validate"; "--manifest"; manifestPath |])
    Assert.Equal(0, TSlides.Cli.main [| "build"; "--manifest"; manifestPath |])
    for file in [ "talk.pptx"; "talk.pdf"; "talk.NoAnimation.pdf"; ".tslides/png/slide-001.png" ] do
        Assert.True(File.Exists(Path.Combine(output, "build", "talk", file)), $"Missing {file}")
    Assert.True(File.Exists(Path.Combine(template, "artwork", "madrid-cover.svg")))
    let coverText = poppler "pdftotext" [ "-f"; "1"; "-l"; "1"; "-layout"; Path.Combine(output, "build", "talk", "talk.pdf"); "-" ]
    for text in [ "A starter presentation"; "Your name"; "Example Institute"; "Your event" ] do
        Assert.Contains(text, coverText)

[<Fact>]
let ``init leaves an unrelated nonempty directory untouched`` () =
    use dir = new Workspace()
    let note = dir.Write(".keep", "existing file")
    let root = dir.Path ""
    Assert.Equal(1, TSlides.Cli.main [| "init"; root |])
    Assert.Equal(note, Assert.Single(Directory.EnumerateFileSystemEntries root))
    Assert.Equal("existing file", File.ReadAllText note)

[<Fact>]
let ``a workspace builds every deck and format and reuses unchanged outputs`` () =
    use dir = new Workspace()
    dir.Write("talk.tslides.tex", """\begin{deck}
\title{Incremental}
\begin{slide}[id=one]{One}
\para{Alpha}
\end{slide}
\begin{slide}[id=two]{Two}
\para{Beta}
\end{slide}
\begin{slide}[id=three]{Three}
\para{Gamma}
\end{slide}
\end{deck}""") |> ignore
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliBuild dir [||])
    let output = dir.Path "output/talk"
    for name in [ "talk.pdf"; "talk.NoAnimation.pdf"; "talk.pptx"; ".tslides/png/slide-001.png"; ".tslides/build.json" ] do
        Assert.True(File.Exists(Path.Combine(output, name)), $"Missing {name}")
    let visible =
        Directory.GetFileSystemEntries output
        |> Array.map Path.GetFileName
        |> Array.filter (fun name -> not (name.StartsWith(".")))
        |> Array.sort
    Assert.Equal<string>([| "talk.NoAnimation.pdf"; "talk.pdf"; "talk.pptx" |], visible)
    let cache = Path.Combine(dir.Path "output/.tslides/cache/slides")
    let entries () =
        Directory.GetDirectories(cache, "*", SearchOption.AllDirectories)
        |> Array.filter (fun path -> File.Exists(Path.Combine(path, "slide.json")))
    Assert.Equal(3, entries().Length)
    let pdf = Path.Combine(output, "talk.pdf")
    let before = File.GetLastWriteTimeUtc pdf
    let beforeEntries = entries() |> Array.map Path.GetFileName |> Set.ofArray
    Assert.Equal(0, cliBuild dir [||])
    Assert.Equal(before, File.GetLastWriteTimeUtc pdf)
    Assert.Equal<Set<string>>(beforeEntries, entries() |> Array.map Path.GetFileName |> Set.ofArray)

    let source = dir.Path "talk.tslides.tex"
    File.WriteAllText(source, File.ReadAllText(source).Replace("Beta", "Beta changed"))
    Assert.Equal(0, cliBuild dir [||])
    let afterEntries = entries() |> Array.map Path.GetFileName |> Set.ofArray
    Assert.Equal(4, afterEntries.Count)
    let added = Set.difference afterEntries beforeEntries |> Seq.exactlyOne
    use document = JsonDocument.Parse(File.ReadAllText(Path.Combine(cache, added.Substring(0, 2), added, "slide.json")))
    Assert.Equal("two", document.RootElement.GetProperty("slide").GetProperty("id").GetString())
    let text = poppler "pdftotext" [ "-layout"; pdf; "-" ]
    Assert.Contains("Beta changed", text)
    Assert.Contains("Alpha", text)
    let incremental =
        Directory.GetFiles(Path.Combine(output, ".tslides", "png"), "*.png")
        |> Array.map (fun file -> Path.GetFileName file, File.ReadAllBytes file)
        |> Map.ofArray
    Directory.Delete(dir.Path "output", true)
    Assert.Equal(0, cliBuild dir [||])
    let clean =
        Directory.GetFiles(Path.Combine(output, ".tslides", "png"), "*.png")
        |> Array.map (fun file -> Path.GetFileName file, File.ReadAllBytes file)
        |> Map.ofArray
    Assert.Equal<string>(incremental |> Map.keys |> Seq.toArray, clean |> Map.keys |> Seq.toArray)
    for pair in incremental do Assert.Equal<byte array>(pair.Value, clean[pair.Key])

[<Fact>]
let ``changes to a nested style invalidate cached slide formatting`` () =
    use dir = new Workspace()
    let write line = dir.Write("talk.tslides.tex", source ("\\para[id=body]{" + line + "}")) |> ignore
    let build () = Assert.Equal(0, cliBuild dir [| "--format"; "pdf"; "--emit-ir" |])
    let style () =
        let deck = Json.read<Deck> (dir.Path "output/talk/.tslides/talk.ir.json")
        deck.Slides[0].Elements
        |> Array.pick (fun el ->
            match el.Paint with TextPaint value when el.Id = "body" -> Some value.Lines[0].Runs | _ -> None)
        |> Array.pick (function Glyphs run when run.Text = "B" -> Some run.Style | _ -> None)
    write @"\textbf{A}\emph{B}"
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    build ()
    Assert.False((style ()).Bold)
    write @"\textbf{A\emph{B}}"
    build ()
    let nested = style ()
    Assert.True nested.Bold
    Assert.True nested.Italic

[<Fact>]
let ``changing the deck source directory invalidates reused outputs`` () =
    use dir = new Workspace()
    for name, color in [ "draft", "ff0000"; "final", "0000ff" ] do
        Directory.CreateDirectory(dir.Path name) |> ignore
        dir.Write(name + "/logo.svg", $"""<svg xmlns="http://www.w3.org/2000/svg" width="20" height="20"><rect width="20" height="20" fill="#{color}"/></svg>""") |> ignore
        dir.Write(name + "/talk.tslides.tex", source @"\image[id=logo,width=20]{logo.svg}{Logo}") |> ignore
    let build folder =
        writeManifest dir "output" None [ "talk", folder + "/talk.tslides.tex" ]
        Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
        Cache.hashFile (dir.Path "output/talk/.tslides/png/slide-001.png")
    let draft = build "draft"
    let final = build "final"
    Assert.NotEqual<string>(draft, final)

[<Fact>]
let ``a figure records shared TeX inputs for cache invalidation`` () =
    use dir = new Workspace()
    Directory.CreateDirectory(dir.Path "fig") |> ignore
    dir.Write("fig/style.tex", "\\def\\boxcolor{red}\n") |> ignore
    dir.Write("fig/flow.tikz", "\\input{./style.tex}\n\\begin{tikzpicture}\\fill[\\boxcolor] (0,0) rectangle (2,1);\\end{tikzpicture}\n") |> ignore
    dir.Write("talk.tslides.tex", """\begin{deck}
\title{Figures}
\begin{slide}[id=one]{Figure}
\image[id=flow,width=30]{fig/flow.tikz}{Flow}
\end{slide}
\begin{slide}[id=two]{Text}
\para{Unchanged}
\end{slide}
\end{deck}""") |> ignore
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    Assert.Equal(2, Directory.GetFiles(dir.Path "fig").Length)
    let cache = dir.Path "output/.tslides/cache/slides"
    let entries () =
        Directory.GetDirectories(cache, "*", SearchOption.AllDirectories)
        |> Array.filter (fun path -> File.Exists(Path.Combine(path, "slide.json")))
    Assert.Equal(2, entries().Length)
    let assets = Directory.GetFiles(dir.Path "output/.tslides/cache/assets", "asset.json", SearchOption.AllDirectories)
    let metadata = File.ReadAllText(Assert.Single assets)
    Assert.Contains("style.tex", metadata)
    let png = dir.Path "output/talk/.tslides/png/slide-001.png"
    let pngHash () =
        use stream = File.OpenRead png
        SHA256.HashData stream |> Convert.ToHexString
    let before = pngHash()

    dir.Write("fig/style.tex", "\\def\\boxcolor{blue}\n") |> ignore
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    Assert.Equal(3, entries().Length)
    Assert.True((before <> pngHash()), "Expected the exported preview to change.")
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    Assert.Equal(3, entries().Length)
    Assert.Single(Directory.GetFiles(dir.Path "output/.tslides/cache/assets", "asset.json", SearchOption.AllDirectories)) |> ignore

[<Fact>]
let ``layout artwork uses the cache and changing it invalidates the cover slide`` () =
    use dir = new Workspace()
    Directory.CreateDirectory(dir.Path "art") |> ignore
    let paint color =
        dir.Write("art/bg.svg", $"""<svg xmlns="http://www.w3.org/2000/svg" width="160" height="90" viewBox="0 0 160 90"><rect width="160" height="90" fill="{color}"/></svg>""") |> ignore
    paint "#DDEEDD"
    dir.Write("template.json", """{
      "backgrounds": {
        "lab-bg": {
          "backgroundColor": "FFFFFF",
          "artwork": [{ "src": "art/bg.svg" }]
        }
      },
      "layouts": {
        "cover": {
          "background": "lab-bg",
          "textBoxes": {
            "title": { "field": "title", "rectMm": [10, 35, 140, 20], "sizePt": 22, "align": "center" }
          }
        }
      }
    }""") |> ignore
    dir.Write("talk.tslides.tex", """\begin{deck}
\title{Cover}
\maketitleslide[id=cover,layout=cover]
\begin{slide}[id=body,background=lab-bg]{Body}
\para{Managed slide sharing the background.}
\end{slide}
\end{deck}""") |> ignore
    writeManifest dir "output" (Some "template.json") [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    let digest index =
        let png = dir.Path $"output/talk/.tslides/png/slide-{index:D3}.png"
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes png))
    let beforeCover, beforeBody = digest 1, digest 2
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    Assert.Equal(beforeCover, digest 1)
    Assert.Equal(beforeBody, digest 2)
    paint "#DDDDEE"
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    let afterCover, afterBody = digest 1, digest 2
    Assert.NotEqual<string>(beforeCover, afterCover)
    Assert.NotEqual<string>(beforeBody, afterBody)
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    Assert.Equal(afterCover, digest 1)
    Assert.Equal(afterBody, digest 2)

[<Fact>]
let ``slide footer overrides invalidate only the modified slide`` () =
    use dir = new Workspace()
    let render second =
        dir.Write("talk.tslides.tex", $"""\begin{{deck}}
\title{{Footers}}
\footer{{Shared left}}
\begin{{slide}}[id=one]{{One}}
\para{{First slide.}}
\end{{slide}}
\begin{{slide}}[id=two]{{Two}}
{second}
\para{{Second slide.}}
\end{{slide}}
\end{{deck}}""") |> ignore
    render ""
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    let cache = dir.Path "output/.tslides/cache/slides"
    let entries () =
        Directory.GetDirectories(cache, "*", SearchOption.AllDirectories)
        |> Array.filter (fun directory -> File.Exists(Path.Combine(directory, "slide.json")))
        |> Array.length
    Assert.Equal(2, entries())
    render "\\footer[side=right]{Right override\\\\second line}"
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    Assert.Equal(3, entries())
    let text = poppler "pdftotext" [ "-layout"; dir.Path "output/talk/talk.pdf"; "-" ]
    Assert.Contains("Right override", text)
    Assert.Contains("second line", text)
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    Assert.Equal(3, entries())

[<Fact>]
let ``forced rebuild refreshes previously untracked figure inputs`` () =
    use dir = new Workspace()
    Directory.CreateDirectory(dir.Path "fig") |> ignore
    dir.Write("fig/shape.tikz", "\\def\\mycolor{red}\n\\IfFileExists{shadowed.tex}{\\input{shadowed.tex}}{}\n\\begin{tikzpicture}\\fill[\\mycolor] (0,0) rectangle (2,1);\\end{tikzpicture}\n") |> ignore
    dir.Write("talk.tslides.tex", """\begin{deck}
\title{Shadowing}
\begin{slide}[id=one]{One}
\image[id=shape,width=25]{fig/shape.tikz}{Shape}
\end{slide}
\end{deck}""") |> ignore
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    let png = dir.Path "output/talk/.tslides/png/slide-001.png"
    let pngHash () =
        use stream = File.OpenRead png
        SHA256.HashData stream |> Convert.ToHexString
    let before = pngHash()

    dir.Write("fig/shadowed.tex", "\\def\\mycolor{blue}\n") |> ignore
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    Assert.Equal(before, pngHash())
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf"; "--rebuild" |])
    Assert.True((before <> pngHash()), "Expected the exported preview to change.")
    let metadata = Directory.GetFiles(dir.Path "output/.tslides/cache/assets", "asset.json", SearchOption.AllDirectories)
    Assert.Contains("shadowed.tex", File.ReadAllText(Assert.Single metadata))

[<Fact>]
let ``format filters still write previews and the no-animation PDF`` () =
    use dir = new Workspace()
    dir.Write("talk.tslides.tex", source "\\textbox[id=body]{Static PDF and preview}") |> ignore
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    Assert.Equal(1, cliBuild dir [| "--format"; "png" |])
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf-no-animation" |])
    let output = dir.Path "output/talk"
    Assert.True(File.Exists(Path.Combine(output, "talk.NoAnimation.pdf")))
    Assert.False(File.Exists(Path.Combine(output, "talk.pdf")))
    Assert.False(File.Exists(Path.Combine(output, "talk.pptx")))
    Assert.True(File.Exists(Path.Combine(output, ".tslides/png/slide-001.png")))

[<Fact>]
let ``publishing previews preserves artwork in a deck's top-level png directory`` () =
    use dir = new Workspace()
    Directory.CreateDirectory(dir.Path "talk/png") |> ignore
    let artwork = """<svg xmlns="http://www.w3.org/2000/svg" width="20" height="20"><rect width="20" height="20" fill="#3D8E20"/></svg>"""
    let logo = dir.Write("talk/png/logo.svg", artwork)
    dir.Write("talk/slides.tslides.tex", source @"\image[id=logo,width=20]{png/logo.svg}{Logo}") |> ignore
    writeManifest dir "." None [ "talk", "talk/slides.tslides.tex" ]
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    Assert.Equal(artwork, File.ReadAllText logo)
    Assert.Equal(Path.GetFullPath logo, Path.GetFullPath (Assert.Single(Directory.GetFiles(dir.Path "talk/png"))))
    Assert.True(File.Exists(dir.Path "talk/.tslides/png/slide-001.png"))

[<Theory>]
[<InlineData("init", "--help")>]
[<InlineData("init", "-h")>]
[<InlineData("build", "--help")>]
[<InlineData("validate", "--help")>]
let ``command help succeeds before loading a manifest`` command option =
    Assert.Equal(0, TSlides.Cli.main [| command; option |])

[<Fact>]
let ``the shared seed keeps each LaTeX job's cache writes private`` () =
    use dir = new Workspace()
    let figure = "\\begin{tikzpicture}\\node{Figure};\\end{tikzpicture}\n"
    let write path script =
        dir.Write(path, "\\directlua{" + script + "}\n" + figure) |> ignore
    write "first.tikz"
        """local cache = os.getenv("TEXMFCACHE")
assert(cache and cache ~= "", "missing TEXMFCACHE")
local f = assert(io.open(cache .. "/tslides-job-marker", "w")); f:close()"""
    write "second.tikz"
        """local cache = os.getenv("TEXMFCACHE")
assert(cache and cache ~= "", "missing TEXMFCACHE")
assert(not io.open(cache .. "/tslides-job-marker", "r"), "cache write leaked from another job")"""
    let deck =
        dir.Write("talk.tslides.tex",
                  source "\\image[id=first,width=20]{first.tikz}{First figure}\n\\image[id=second,width=20]{second.tikz}{Second figure}")
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    let fontCacheRoot = dir.Path "output/.tslides/tex-fonts-v1"
    let start = ProcessStartInfo(cliExecutable, UseShellExecute = false, RedirectStandardError = true)
    for argument in
        [ "build"; "--manifest"; dir.Path "tslides.json"; "--format"; "pdf" ] do
        start.ArgumentList.Add argument
    use child = Process.Start start
    let error = child.StandardError.ReadToEndAsync()
    if not (child.WaitForExit(60000)) then
        child.Kill(true)
        failwith "The slide build exceeded 60 seconds."
    Assert.True(child.ExitCode = 0, error.GetAwaiter().GetResult())
    let entries = Directory.GetDirectories fontCacheRoot
    Assert.NotEmpty entries
    for entry in entries do Assert.True(File.Exists(Path.Combine(entry, "sha256")))
    Assert.Empty(Directory.GetFiles(fontCacheRoot, "tslides-job-marker", SearchOption.AllDirectories))
    Assert.Empty(Directory.GetFiles(dir.Path "", "tslides-job-marker", SearchOption.AllDirectories))
    Assert.Empty(Directory.GetDirectories(fontCacheRoot, ".seed-*", SearchOption.AllDirectories))
    let temporaryCaches =
        Directory.GetDirectories(dir.Path "output", "*", SearchOption.AllDirectories)
        |> Array.filter (fun path -> Path.GetFileName path = ".texmf-cache")
    Assert.Empty temporaryCaches

[<Fact>]
let ``a publish failure keeps the previous outputs and unrelated directories`` () =
    use dir = new Workspace()
    dir.Write("talk.tslides.tex", source "\\textbox[id=body]{A slide}") |> ignore
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    Directory.CreateDirectory(dir.Path "output/talk/talk.pptx") |> ignore
    let pdf = dir.Write("output/talk/talk.pdf", "previous PDF")
    let unrelated = dir.Write("output/talk/talk.pptx/notes.txt", "existing notes")
    let exitCode = cliBuild dir [| "--format"; "pdf"; "--format"; "pptx" |]
    Assert.Equal(1, exitCode)
    Assert.Equal("previous PDF", File.ReadAllText pdf)
    Assert.Equal("existing notes", File.ReadAllText unrelated)
