// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides

open System
open System.Diagnostics
open System.Globalization
open System.IO
open System.Runtime.InteropServices
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Text.RegularExpressions
open System.Threading
open System.Collections.Generic
open System.Xml
open System.Xml.Linq

module private TeXJobs =
    let svgToPdf directory input =
        try
            SvgConversion.convert input (Path.Combine(directory, "svg.pdf"))
        with error ->
            raise (Toolchain.JobError $"SVG conversion failed: {error.Message}")

    let private latexArgs filename =
        [ "--no-shell-escape"; "--nosocket"; "--interaction=nonstopmode"; "--halt-on-error"; filename ]

    let texPath (path: string) = path.Replace(Path.DirectorySeparatorChar, '/')

    let private runLatexJob seed workingDirectory directory environment arguments =
        let localCache = Path.Combine(directory, ".texmf-cache")
        if Directory.Exists localCache then Directory.Delete(localCache, true)
        try
            match seed with
            | Some cache when Directory.Exists cache ->
                Toolchain.copyDirectory cache (Path.Combine(localCache, "luatex-cache"))
            | _ -> Directory.CreateDirectory localCache |> ignore
            let settings =
                [ "LC_ALL", "C"
                  "openin_any", "a"
                  "openout_any", "a"
                  "TEXMFCACHE", localCache
                  "TSLIDES_TEX_OUTPUT", texPath directory
                  "TSLIDES_TEX_FONTS", Path.GetFullPath(Path.Combine(directory, "..", "fonts")) |> texPath ]
                @ environment
            let outputArgument = "--output-directory=" + texPath directory
            Toolchain.runIn workingDirectory directory settings "lualatex" (outputArgument :: arguments) |> ignore
        finally
            if Directory.Exists localCache then Directory.Delete(localCache, true)

    let latexWithFontCache seed directory filename =
        runLatexJob seed directory directory [] (latexArgs filename)

    let private texInputPath path =
        texPath (Path.GetFullPath path) + "//"

    let latexFigure seed sourceRoot source directory jobName filename environment =
        let separator = string Path.PathSeparator
        let workingDirectory = Path.GetDirectoryName(source: string)
        let inputs =
            [ "."; texPath directory; texInputPath workingDirectory; texInputPath sourceRoot; "" ]
            |> String.concat separator
        let arguments = "--recorder" :: ("--jobname=" + jobName) :: latexArgs (texPath filename)
        runLatexJob seed workingDirectory directory (("TEXINPUTS", inputs) :: environment) arguments

    let prepareFontCache directory cacheDirectory =
        Directory.CreateDirectory cacheDirectory |> ignore
        Toolchain.run directory
            [ "LC_ALL", "C"
              "TEXMFCACHE", cacheDirectory
              "openin_any", "a"
              "openout_any", "a" ]
            "lualatex" (latexArgs "seed.tex") |> ignore

module FontCache =
    let private seedDocument = """\documentclass{article}
\input{fonts.tex}
\DeckLoadMathFallback
\begin{document}
Plain \textbf{bold} \textit{italic} \textbf{\textit{bold italic}}.
\texttt{Plain \textbf{bold} \textit{italic} \textbf{\textit{bold italic}}}.
{\DeckMathFallback}
\(x^2+\frac{1}{2}\)
\end{document}
"""

    let private hash parts =
        String.concat "\u0000" parts |> Encoding.UTF8.GetBytes |> SHA256.HashData |> Convert.ToHexString

    let private fileHash path =
        use stream = File.OpenRead path
        SHA256.HashData stream |> Convert.ToHexString

    let private files directory =
        if Directory.Exists directory then
            let options = EnumerationOptions(RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint)
            Directory.EnumerateFiles(directory, "*", options)
        else Seq.empty

    let private resolveLink (path: string) =
        try
            let target = FileInfo(path).ResolveLinkTarget(true)
            if isNull target then path else target.FullName
        with _ -> path

    let private kpsewhich scratch arguments =
        Toolchain.resolveTool "kpsewhich" |> ignore
        let status, stdout, stderr =
            Toolchain.runCommand scratch Toolchain.parsedOutputEnvironment "kpsewhich" arguments
        if status <> 0 && status <> 1 then
            raise (Toolchain.JobError $"kpsewhich exited with status {status}.\n{stderr.Trim()}")
        stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)
        |> Array.map (fun line -> line.Trim())
        |> Array.filter (not << String.IsNullOrWhiteSpace)
        |> Array.toList

    let private fingerprint scratch preamble (fonts: FontFace array) =
        let toolFiles =
            let lualatex = resolveLink (Toolchain.resolveTool "lualatex")
            let kpsewhichTool = resolveLink (Toolchain.resolveTool "kpsewhich")
            let kpseFiles =
                [ "lualatex.fmt"; "luaotfload-main.lua"; "fontspec.sty"; "unicode-math.sty"; "texmf.cnf"; "ls-R"; "luaotfload.conf" ]
                |> List.collect (fun name -> kpsewhich scratch [ "-progname=lualatex"; "-engine=luahbtex"; "-all"; name ])
            lualatex :: kpsewhichTool :: kpseFiles |> List.distinct
        let luaotfload =
            match toolFiles |> List.tryFind (fun path -> Path.GetFileName path = "luaotfload-main.lua") with
            | Some path -> path
            | None -> raise (IOException "Cannot identify luaotfload.")
        seq {
            yield seedDocument
            yield fileHash preamble
            for font in fonts do yield font.File + ":" + font.Sha256
            for file in Seq.append toolFiles (files (Path.GetDirectoryName luaotfload) |> Seq.sort) |> Seq.distinct |> Seq.sort do
                yield file
                yield fileHash file
        } |> hash

    let private cacheHash directory =
        let rec members (path: string) = seq {
            let attributes = File.GetAttributes path
            if attributes.HasFlag FileAttributes.ReparsePoint then
                raise (IOException "Unexpected link in the TeX font cache.")
            if attributes.HasFlag FileAttributes.Directory then
                for child in Directory.EnumerateFileSystemEntries path do yield! members child
            else yield path
        }
        let entries = members directory |> Seq.sort |> Seq.toArray
        if Array.isEmpty entries then raise (IOException "The TeX font cache is empty.")
        entries |> Seq.collect (fun file -> [ Path.GetRelativePath(directory, file); fileHash file ]) |> hash

    let private publish root entry preamble fontDirectory =
        let staging = Path.Combine(root, ".seed-" + Guid.NewGuid().ToString("N"))
        Toolchain.createPrivateDirectory staging |> ignore
        try
            let job = Path.Combine(staging, "job")
            let cache = Path.Combine(job, ".texmf-cache")
            Toolchain.createPrivateDirectory job |> ignore
            Directory.CreateDirectory cache |> ignore
            Toolchain.copyDirectory fontDirectory (Path.Combine(staging, "fonts"))
            File.Copy(preamble, Path.Combine(job, "fonts.tex"))
            File.WriteAllText(Path.Combine(job, "seed.tex"), seedDocument)
            TeXJobs.prepareFontCache job cache
            let prepared = Path.Combine(staging, "prepared")
            Directory.CreateDirectory prepared |> ignore
            let generated = Path.Combine(cache, "luatex-cache")
            if not (Directory.Exists generated) then raise (IOException "LuaTeX did not produce a font cache.")
            let target = Path.Combine(prepared, "luatex-cache")
            Directory.Move(generated, target)
            File.WriteAllText(Path.Combine(prepared, "sha256"), cacheHash target)
            Directory.Move(prepared, entry)
        finally
            if Directory.Exists staging then Directory.Delete(staging, true)

    let prepare cacheRoot scratch preamble fontDirectory fonts =
        Toolchain.resolveTool "lualatex" |> ignore
        Toolchain.resolveTool "kpsewhich" |> ignore
        try
            let cacheRoot = Path.GetFullPath cacheRoot
            Toolchain.createPrivateDirectory cacheRoot |> ignore
            let key = fingerprint scratch preamble fonts
            let entry = Path.Combine(cacheRoot, key)
            let cache = Path.Combine(entry, "luatex-cache")
            let checksum = Path.Combine(entry, "sha256")
            let valid () =
                Directory.Exists entry
                && (try cacheHash cache = File.ReadAllText checksum with :? IOException -> false)
            if not (valid ()) then
                use mutex = new Mutex(false, "tslides-font-cache-" + hash [ entry ])
                let acquired =
                    try mutex.WaitOne(TimeSpan.FromSeconds 60.)
                    with :? AbandonedMutexException -> true
                if acquired then
                    try
                        if not (valid ()) then
                            if File.Exists entry then File.Delete entry
                            elif Directory.Exists entry then Directory.Delete(entry, true)
                            publish cacheRoot entry preamble fontDirectory
                    finally
                        mutex.ReleaseMutex()
            if valid () then Some cache else None
        with
        | Toolchain.JobError _ | :? IOException | :? UnauthorizedAccessException -> None

module TeX =
    let private resource name = Path.Combine(AppContext.BaseDirectory, "tex", name)
    let private utf8 = UTF8Encoding(false, true)
    let private write path (text: string) = File.WriteAllText(path, text, utf8)
    let private point = Units.fromPoints
    let private bp (n: float) = n.ToString("0.############", CultureInfo.InvariantCulture) + "bp"
    let private kern n = "\\kern" + bp n + " "
    let private bottom (b: Bounds) = b.Y + b.Height
    let private right (b: Bounds) = b.X + b.Width
    let private plain = Style.plain
    let private styled (style: Style) = function
        | "textbf" -> { style with Bold = true }
        | "emph" -> { style with Italic = not style.Italic }
        | _ -> { style with Mono = true; Family = None }

    let private layoutPreamble (template: SlideTemplate) (canvas: Bounds) =
        let s = template.Spacing
        let table = template.Table
        [ yield $"\\def\\DeckPageWidth{{{canvas.Width}sp}}"
          yield $"\\def\\DeckPageHeight{{{canvas.Height}sp}}"
          let leadingScale = int (Math.Round(template.Text.NonProseLeadingRatio * 1000000.))
          yield $"\\def\\DeckNonProseLeadingScale{{{leadingScale}}}"
          for name, size in
              [ "ProseLeading", template.Text.ProseLeading
                "PanelTop", s.PanelTop; "PanelBottom", s.PanelBottom
                "PanelInset", s.PanelInset; "PanelInsets", 2. * s.PanelInset
                "CellInset", table.CellInset; "CellInsets", 2. * table.CellInset; "CellPadding", table.CellPadding
                "ListMarkerWidth", s.ListMarkerWidth; "ListMarkerGap", s.ListMarkerGap
                "ListIndent", s.ListMarkerWidth + s.ListMarkerGap; "ColumnGap", s.ColumnGap
                "SlideTitleTop", s.SlideTitleTop; "SlideTitleInset", s.SlideTitleInset
                "SlideTitleInsets", 2. * s.SlideTitleInset; "AfterSlideTitle", s.AfterSlideTitle
                "ContentInset", s.ContentInset; "ContentInsets", 2. * s.ContentInset
                "OpeningTop", s.OpeningTop; "OpeningInset", s.OpeningInset; "OpeningInsets", 2. * s.OpeningInset
                "FooterLeft", s.FooterLeft; "FooterRight", s.FooterRight; "FooterBottom", s.FooterBottom
                "FooterGap", s.FooterGap
                "FooterReserved", s.FooterLeft + s.FooterGap + s.NumberWidth + s.FooterRight
                "NumberWidth", s.NumberWidth ] do
              yield $"\\def\\Deck{name}{{{bp size}}}" ]
        |> String.concat "\n"

    let private figureColors (template: SlideTemplate) =
        [ for KeyValue(name, hex) in Templates.figurePalette template do
              let channel offset = Convert.ToInt32(hex.Substring(offset, 2), 16)
              yield $"\\definecolor{{{name}}}{{RGB}}{{{channel 0},{channel 2},{channel 4}}}" ]
        |> String.concat "\n"

    let private familyCommandName (name: string) =
        let hexDigits = "abcdefghijklmnop"
        let encoded =
            name |> Seq.collect (fun c ->
                let code = int c
                [ for shift in [ 12; 8; 4; 0 ] -> string hexDigits[(code >>> shift) &&& 15] ]) |> Seq.toArray
        "DeckFamily" + System.String.Concat encoded

    let private styleFamily (style: Style) =
        if style.Mono then "\\ttfamily"
        else
            match style.Family with
            | Some name -> "\\" + familyCommandName name
            | None -> ""

    let private fontPreamble path (roles: FontRoles) (fonts: FontFace array) =
        // File names are generated from the bytes, so TeX only sees portable names.
        let filenames = fonts |> Array.map (fun font -> font.Id, Path.GetFileName font.File) |> Map.ofArray
        let file id = filenames[id]
        let faceOptions (faces: FontFamily<string>) =
            let regular, bold, italic, boldItalic = file faces.Regular, file faces.Bold, file faces.Italic, file faces.BoldItalic
            $"[Path={path},UprightFont={regular},BoldFont={bold},ItalicFont={italic},BoldItalicFont={boldItalic},Renderer=Node]{{{regular}}}"
        let family command faces = $"\\{command}{faceOptions faces}"
        let fallback = file roles.InlineMathFallback
        let display = file roles.DisplayMath
        [
            yield "\\usepackage{fontspec}"
            yield family "setsansfont" roles.Sans
            yield family "setmonofont" roles.Mono
            for KeyValue(name, faces) in roles.Families do
                yield $"\\newfontfamily\\{familyCommandName name}{faceOptions faces}"
            yield $"\\newcommand\\DeckLoadMathFallback{{\\newfontface\\DeckMathFallback[Path={path},Renderer=Node]{{{fallback}}}}}"
            yield "\\renewcommand{\\familydefault}{\\sfdefault}"
            yield "\\usepackage{unicode-math}"
            yield $"\\setmathfont[Path={path}]{{{display}}}"
            yield "\\tracinglostchars=3"
        ]
        |> String.concat "\n"

    let private assetJob =
        """\documentclass{article}
\newcommand\DeckOutputFile[1]{\directlua{tex.sprint(-2, os.getenv("TSLIDES_TEX_OUTPUT") .. "/#1")}}
\input{\DeckOutputFile{fonts.tex}}
\usepackage{xcolor}
%PREAMBLE%
\pagestyle{empty}
\newbox\asset
\begin{document}
\setbox\asset=\hbox{%CONTENT%}
\pagewidth=\wd\asset
\pageheight=\dimexpr\ht\asset+\dp\asset\relax
\pdfvariable horigin=0pt
\pdfvariable vorigin=0pt
\directlua{local f=assert(io.open(os.getenv("TSLIDES_TEX_OUTPUT") .. "/size.txt","w"));
  f:write(tex.box[\number\asset].width, " ", tex.box[\number\asset].height, " ", tex.box[\number\asset].depth); f:close()}
\shipout\vbox{\offinterlineskip\box\asset}
\end{document}
"""

    type private TokenKind = Letter | Space | FixedSpace | Newline | Formula of Location * string * MathNode<MathSymbol> list
    type private Token = { Text: string; Style: Style; Kind: TokenKind; Offset: int }
    type private TextPlan =
        { Tag: int; Logical: string; Alignment: Alignment; Size: int; Color: string
          Slot: Slot option; Field: string option; At: Location; Owner: string }
    type private Tagged = { Page: int; Id: string; At: Location }
    type private LineEvent =
        | Positioned of first: int * last: int * font: string * size: int * Glyph
        | MathPositioned of span: int * token: int * font: string * size: int * Glyph
        | Interword of source: int * x: int * advance: int
        | InlineBox of source: int * Bounds * depth: int
    type private LineData =
        { Tag: int; Bounds: Bounds; Baseline: int; Events: ResizeArray<LineEvent> }
    type private Geometry =
        { Boxes: Dictionary<int, Bounds>; Lines: Dictionary<int, ResizeArray<LineData>> }

    let private tokens style parts =
        let pieces = ResizeArray<Token>()
        let mutable pending = None
        let mutable position = 0
        let mutable atStart = true
        let add (style: Style) kind (text: string) =
            pieces.Add { Text = text; Style = style; Kind = kind; Offset = position }
            position <- position + text.Length
            atStart <- kind = Newline
        let flush() =
            if not atStart then pending |> Option.iter (fun s -> add s Space " ")
            pending <- None
        let rec visit style = function
            | Text text ->
                let characters = StringInfo.GetTextElementEnumerator text
                while characters.MoveNext() do
                    let word = characters.GetTextElement()
                    if word |> Seq.forall Char.IsWhiteSpace then
                        if pending.IsNone then pending <- Some style
                    else
                        flush()
                        add style Letter word
            | Styled(name, children) -> List.iter (visit (styled style name)) children
            | PreservedSpace -> flush(); add style FixedSpace " "
            | ForcedBreak -> pending <- None; add style Newline "\n"
            | Math(at, source, nodes) -> flush(); add style (Formula(at, source, nodes)) "\uFFFC"
        List.iter (visit style) parts
        pieces.ToArray()

    let private logical (pieces: Token array) = String.Concat(pieces |> Array.map (fun p -> p.Text))
    let private alignment = function Left -> 0 | Center -> 1 | Right -> 2

    let private measurements filename (canvas: Bounds) (tags: Dictionary<int, Tagged>) (pages: SlideSource array) =
        let boxes, lines, lineIds = Dictionary(), Dictionary(), Dictionary()
        let mutable page, ox, oy = 0, 0, 0
        let mutable version, ended = false, false
        let fail message =
            let source = pages[max 0 (min (pages.Length - 1) (page - 1))]
            Diagnostics.fail "measurement" source.At source.Id message
        let checkTag tag =
            match tags.TryGetValue tag with
            | true, info when info.Page = page -> ()
            | _ -> fail $"Unexpected measurement tag {tag} on page {page}."
        let box x y w h =
            if w < 0 || h < 0 then fail "TeX reported a box with a negative size."
            { X = x - ox; Y = y - oy; Width = w; Height = h }
        let line id =
            match lineIds.TryGetValue(id) with
            | true, (linePage, data) when linePage = page -> data
            | _ -> fail $"Unknown measured line {id}."
        try
            for record in File.ReadLines filename do
                use doc = JsonDocument.Parse record
                let root = doc.RootElement
                let kind = root.GetProperty("kind").GetString()
                let data = root.GetProperty("data")
                let n i = data[i].GetInt32()
                let dims i = box (n i) (n(i + 1)) (n(i + 2)) (n(i + 3))
                if ended || (not version && kind <> "version") then fail "Invalid measurement stream order."
                match kind with
                | "version" when not version && n 0 = 1 -> version <- true
                | "page" when n 0 = page + 1 && n 0 <= pages.Length ->
                    page <- n 0
                    ox <- n 3; oy <- n 4
                    if abs(n 1 - canvas.Width) > 2 || abs(n 2 - canvas.Height) > 2 then
                        fail $"Unexpected page size {n 1} × {n 2} sp."
                | "box" ->
                    let tag = n 0
                    checkTag tag
                    if not (boxes.TryAdd(tag, dims 1)) then fail $"Repeated measurement for tag {tag}."
                | "line" ->
                    let tag, id = n 0, n 1
                    checkTag tag
                    let data = { Tag = tag; Bounds = dims 2; Baseline = n 6 - oy; Events = ResizeArray() }
                    if not (lineIds.TryAdd(id, (page, data))) then fail $"Repeated line {id}."
                    if not (lines.ContainsKey tag) then lines.Add(tag, ResizeArray())
                    lines[tag].Add data
                | "glyph" ->
                    let glyph =
                        { GlyphId = n 3; X = n 6 - ox; Y = n 7 - oy; Advance = n 8
                          Ink = dims 9; SourceStart = 0; SourceLength = 0 }
                    let event =
                        if n 13 = 0 then Positioned(n 1, n 2, data[4].GetString(), n 5, glyph)
                        else MathPositioned(n 13, n 1, data[4].GetString(), n 5, glyph)
                    (line (n 0)).Events.Add event
                | "space" -> (line (n 0)).Events.Add(Interword(n 1, n 2 - ox, n 3))
                | "inline" -> (line (n 0)).Events.Add(InlineBox(n 1, dims 2, n 6))
                | "end" when n 0 = page -> ended <- true
                | _ -> fail $"Unexpected measurement record '{kind}'."
        with
        | :? IOException as error -> fail error.Message
        | :? JsonException as error -> fail error.Message
        | :? InvalidOperationException as error -> fail error.Message
        if not ended || page <> pages.Length then fail "Incomplete measurement stream."
        for KeyValue(tag, info) in tags do
            if not (boxes.ContainsKey tag) then Diagnostics.fail "measurement" info.At info.Id $"Missing geometry for '{info.Id}'."
        { Boxes = boxes; Lines = lines }

    let internal assemble (resolved: ResolvedTemplate) (source: DeckSource) slides assets =
        let metadata = Option.map (tokens plain >> logical) >> Option.defaultValue ""
        let template = resolved.Style
        let defaultBackground = TemplateBackgrounds.background template "default"
        let elementsFor id =
            slides
            |> Array.tryFind (fun slide -> slide.Layout = id)
            |> Option.map (fun slide -> slide.LayoutElements)
            |> Option.defaultValue [||]
        let baseLayouts =
            [| { Id = "title"; Kind = TitleLayout; Slots = [| Title; Subtitle; Author |]
                 BackgroundColor = defaultBackground.BackgroundColor; Elements = elementsFor "title" }
               { Id = "content"; Kind = ContentLayout; Slots = [| Title; Footer; SlideNumber |]
                 BackgroundColor = defaultBackground.BackgroundColor; Elements = elementsFor "content" } |]
        let extraLayouts =
            slides
            |> Array.choose (fun slide ->
                if slide.Layout = "title" || slide.Layout = "content" then None
                else
                    match source.Slides |> List.tryFind (fun authored -> authored.Id = slide.Id) with
                    | None -> None
                    | Some authored ->
                        let kind, slots =
                            match authored.Kind with
                            | ManagedTitle -> TitleLayout, [| Title; Subtitle; Author |]
                            | ManagedContent -> ContentLayout, [| Title; Footer; SlideNumber |]
                            | Custom -> CustomLayout, [||]
                        let background = TemplateBackgrounds.background template (TemplateBackgrounds.backgroundName template authored)
                        Some { Id = slide.Layout; Kind = kind; Slots = slots
                               BackgroundColor = background.BackgroundColor; Elements = slide.LayoutElements })
            |> Array.distinctBy (fun layout -> layout.Id)
        let layouts = Array.append baseLayouts extraLayouts
        let footerText side =
            Footers.resolveDeck template source side
            |> Option.map (tokens plain >> logical)
            |> Option.defaultValue ""
        { Version = 1; Canvas = Templates.canvas template; Title = metadata source.Title
          Subtitle = metadata source.Subtitle; Author = metadata source.Author
          Footer = footerText LeftFooter; FooterRight = footerText RightFooter
          Layouts = layouts
          FontRoles = resolved.FontRoles; Fonts = resolved.FontFiles |> Array.map fst
          Assets = assets; Slides = slides; Template = template }

    let internal compileSelected (resolved: ResolvedTemplate) scratch resources cache fontCacheRoot force (selected: (int * int) array) (source: DeckSource) =
        Templates.validateDeck resolved source
        let template = resolved.Style
        let roles = resolved.FontRoles
        let fontId = FontRoles.face roles
        let canvas = Templates.canvas template
        let sourceRoot = Path.GetDirectoryName source.At.File
        let colors, sizes, spacing = template.Colors, template.Text, template.Spacing
        let palette = figureColors template
        let root = Path.GetFullPath scratch
        let output = Path.GetFullPath resources
        Directory.CreateDirectory(root) |> ignore
        Directory.CreateDirectory(output) |> ignore
        let fonts = resolved.FontFiles |> Array.map fst
        let preambleFile = Path.Combine(root, "fonts.tex")
        write preambleFile (fontPreamble "../fonts/" roles fonts)
        let fontDirectory = Path.Combine(root, "fonts")
        Directory.CreateDirectory fontDirectory |> ignore
        for font, bytes in resolved.FontFiles do
            File.WriteAllBytes(Path.Combine(fontDirectory, Path.GetFileName font.File), bytes)
        let directory = Path.Combine(root, "deck")
        let media = Path.GetRelativePath(directory, output).Replace(Path.DirectorySeparatorChar, '/').TrimEnd('/') + "/"
        let tags = Dictionary<int, Tagged>()
        let textTokens = Dictionary<int, int * Token>()
        let assets = ResizeArray<Asset>()
        let formulas = Dictionary<int, MathNode<int> list>()
        let mathTokens = Dictionary<int, int * MathSymbol * Style>()
        let assetJobs = Dictionary<string, Asset>()
        let mutable page = 0
        let mutable word = 0
        let fontCache =
            match fontCacheRoot with
            | Some cacheRoot ->
                try FontCache.prepare cacheRoot root preambleFile fontDirectory fonts
                with Toolchain.JobError message ->
                    Diagnostics.fail "layout-job" source.At "deck" message
            | None -> None
        let latex = TeXJobs.latexWithFontCache fontCache
        let next at id =
            let tag = tags.Count + 1
            tags.Add(tag, { Page = page; Id = id; At = at })
            tag
        let makeAsset at owner input (size: float) color body =
            let cacheKey =
                match input with
                | Some (path: string) -> Cache.figureAssetKey resolved sourceRoot path
                | None -> Cache.equationAssetKey resolved size color body
            match assetJobs.TryGetValue cacheKey with
            | true, asset -> asset
            | _ ->
                let cached =
                    match cache with
                    | Some directory when not force -> Cache.readAsset directory cacheKey
                    | _ -> None
                let result =
                    match cached with
                    | Some entry ->
                        Cache.copyAsset cache.Value cacheKey entry.Asset output
                        entry.Asset
                    | None ->
                        let directory = Path.Combine(root, cacheKey)
                        Directory.CreateDirectory(directory) |> ignore
                        let fontPath = """\directlua{tex.sprint(-2, os.getenv("TSLIDES_TEX_FONTS") .. "/")}"""
                        write (Path.Combine(directory, "fonts.tex")) (fontPreamble fontPath roles fonts)
                        try
                            let artifact name =
                                let file = FileInfo(Path.Combine(directory, name))
                                if not (isNull file.LinkTarget) || not file.Exists then
                                    Diagnostics.fail "asset-job" at owner $"The job did not produce a regular '{name}' file."
                                file.FullName
                            let onePage name =
                                let pages = Toolchain.run directory Toolchain.popplerEnvironment "pdfinfo" [ name ]
                                if not (Regex.IsMatch(pages, @"(?m)^Pages:\s+1\s*$")) then
                                    Diagnostics.fail "asset" at owner "The image must have exactly one PDF page."
                                pages
                            let texJob =
                                match input with
                                | Some (path: string) ->
                                    let ext = Path.GetExtension(path).ToLowerInvariant()
                                    match ext with
                                    | ".tikz" ->
                                        File.Copy(resource "figure-preamble.tex", Path.Combine(directory, "figure-preamble.tex"))
                                        write (Path.Combine(directory, "figure-colors.tex")) palette
                                        Some(@"\input{\DeckOutputFile{figure-preamble.tex}}",
                                             """\input{\directlua{tex.sprint(-2, os.getenv("TSLIDES_TIKZ_SOURCE"))}}""")
                                    | ".tex" ->
                                        write (Path.Combine(directory, "figure-colors.tex")) palette
                                        TeXJobs.latexFigure fontCache sourceRoot path directory "figure" path []
                                        artifact "figure.pdf" |> ignore
                                        onePage "figure.pdf" |> ignore
                                        Some("\\usepackage{graphicx}", "\\includegraphics{figure.pdf}")
                                    | ".svg" ->
                                        let padRight, padBottom = TeXJobs.svgToPdf directory path
                                        if padRight = 0. && padBottom = 0. then
                                            File.Move(artifact "svg.pdf", Path.Combine(directory, "job.pdf"))
                                            None
                                        else
                                            // TeX can trim the raster-grid padding without scaling the vector artwork.
                                            Some("\\usepackage{graphicx}",
                                                 $"\\includegraphics[trim=0bp {bp padBottom} {bp padRight} 0bp,clip]{{svg.pdf}}")
                                    | _ ->
                                        let filename = "image" + ext
                                        File.Copy(path, Path.Combine(directory, filename), true)
                                        if ext = ".pdf" then onePage filename |> ignore
                                        Some("\\usepackage{graphicx}", $"\\includegraphics{{{filename}}}")
                                | None ->
                                    let texSize = size.ToString(CultureInfo.InvariantCulture)
                                    Some("", $"\\color[HTML]{{{color}}}\\fontsize{{{texSize}bp}}{{{texSize}bp}}\\selectfont\\(\\displaystyle {body}\n\\)")
                            for preamble, content in Option.toList texJob do
                                let wrapper = Path.Combine(directory, "job.tex")
                                write wrapper (assetJob.Replace("%PREAMBLE%", preamble).Replace("%CONTENT%", content))
                                match input with
                                | Some path when Path.GetExtension(path).Equals(".tikz", StringComparison.OrdinalIgnoreCase) ->
                                    TeXJobs.latexFigure fontCache sourceRoot path directory "job" wrapper
                                        [ "TSLIDES_TIKZ_SOURCE", TeXJobs.texPath path ]
                                | _ -> latex directory "job.tex"
                            let assetDependencies =
                                match input with
                                | Some (path: string) ->
                                    let ext = Path.GetExtension(path).ToLowerInvariant()
                                    if ext = ".tikz" then
                                        Cache.sourceDependencies sourceRoot root (Path.Combine(directory, "job.fls")) path
                                    elif ext = ".tex" then
                                        Cache.sourceDependencies sourceRoot root (Path.Combine(directory, "figure.fls")) path
                                    else [||]
                                | None -> [||]
                            let contentKey =
                                match input with
                                | Some _ -> Cache.figureContentKey cacheKey assetDependencies
                                | None -> cacheKey
                            let assetId = Cache.assetId contentKey
                            artifact "job.pdf" |> ignore
                            let info = onePage "job.pdf"
                            let width, height, depth =
                                match texJob with
                                | None ->
                                    let page = Regex.Match(info, @"(?m)^Page size:\s+([0-9.]+) x ([0-9.]+) pts\b")
                                    if not page.Success then
                                        Diagnostics.fail "asset-job" at owner "Could not read the SVG's PDF page dimensions."
                                    let dimension (index: int) = Double.Parse(page.Groups[index].Value, CultureInfo.InvariantCulture)
                                    let w, h = dimension 1, dimension 2
                                    if w > 2000. || h > 2000. then
                                        Diagnostics.fail "asset-size" at owner $"Asset measures {w:F2} × {h:F2} pt."
                                    point w, point h, 0
                                | Some _ ->
                                    let sizes = File.ReadAllText(artifact "size.txt").Split(' ', StringSplitOptions.RemoveEmptyEntries)
                                    match sizes |> Array.map (fun size -> Int32.TryParse size) with
                                    | [| (true, w); (true, h); (true, d) |] when h >= 0 && d >= 0 && int64 h + int64 d <= int64 Int32.MaxValue -> w, h, d
                                    | _ -> Diagnostics.fail "asset-job" at owner "The image job reported invalid box dimensions."
                            if width <= 0 || height + depth <= 0 || width > point 2000. || height + depth > point 2000. then
                                Diagnostics.fail "asset-size" at owner $"Asset measures {Units.points width:F2} × {Units.points (height + depth):F2} pt."
                            let outline pdf =
                                Toolchain.run directory Toolchain.popplerEnvironment "pdftocairo" [ "-svg"; "-origpagesizes"; pdf; "asset.svg" ] |> ignore
                            try outline "job.pdf"
                            with Toolchain.JobError message when message.Contains("_cairo_hash_table_destroy", StringComparison.Ordinal) ->
                                // Cairo's SVG surface can abort on fonts in nested PDF forms.
                                Toolchain.run directory Toolchain.popplerEnvironment "pdftocairo" [ "-pdf"; "-origpagesizes"; "job.pdf"; "outline.pdf" ] |> ignore
                                outline "outline.pdf"
                            use reader = XmlReader.Create(artifact "asset.svg", XmlReaderSettings(DtdProcessing = DtdProcessing.Prohibit))
                            let svg = XDocument.Load reader
                            let viewport = svg.Root.Attribute(XName.Get "viewBox")
                            let near sp (n: string) =
                                match Double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture) with
                                | true, value -> abs(value - Units.points sp) < 0.02
                                | _ -> false
                            match if isNull viewport then [||] else viewport.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) with
                            | [| "0"; "0"; w; h |] when near width w && near (height + depth) h -> ()
                            | _ -> Diagnostics.fail "asset" at owner "The outlined SVG viewport does not match the measured PDF crop."
                            for node in svg.Descendants() do
                                if node.Name.LocalName = "text" ||
                                   node.Attributes() |> Seq.exists (fun a ->
                                       a.Name.LocalName = "href" && not (a.Value.StartsWith("#") || a.Value.StartsWith("data:image/"))) then
                                    Diagnostics.fail "asset" at owner "The outlined SVG contains live text or an external reference."
                            Toolchain.run directory Toolchain.popplerEnvironment "pdftocairo" [ "-r"; "288"; "-png"; "-singlefile"; "-transp"; "job.pdf"; "asset" ] |> ignore
                            for name, extension in [ "job.pdf", ".pdf"; "asset.svg", ".svg"; "asset.png", ".png" ] do
                                File.Copy(artifact name, Path.Combine(output, assetId + extension))
                            let asset =
                                { Id = assetId; Pdf = assetId + ".pdf"; Svg = assetId + ".svg"; Png = assetId + ".png"
                                  Crop = { X = 0; Y = 0; Width = width; Height = height + depth }
                                  Advance = width; Height = height; Depth = depth }
                            cache |> Option.iter (fun directory -> Cache.writeAsset directory cacheKey asset output assetDependencies |> ignore)
                            asset
                        with
                        | Toolchain.JobError message -> Diagnostics.fail "asset-job" at owner message
                        | :? IOException as error -> Diagnostics.fail "asset-job" at owner error.Message
                        | :? XmlException as error -> Diagnostics.fail "asset-job" at owner error.Message
                assets.Add result
                assetJobs.Add(cacheKey, result)
                result
        let mathAsset at owner size color body =
            makeAsset at owner None size color body

        let formula span (size: float) (style: Style) nodes =
            let register (symbol: MathSymbol) =
                let id = mathTokens.Count + 1
                let mono = defaultArg symbol.Mono style.Mono
                let preferred =
                    { Bold = style.Bold || symbol.Bold; Italic = symbol.Italic
                      Mono = mono
                      Family = if mono then None else style.Family }
                mathTokens.Add(id, (span, symbol, preferred))
                id
            let nodes = List.map (MathNode.map register) nodes
            formulas.Add(span, nodes)
            let rec render (size: float) = function
                | MathSymbol token ->
                    let _, symbol, preferred = mathTokens[token]
                    let family =
                        if preferred.Mono then "\\ttfamily"
                        else
                            match preferred.Family with
                            | Some name -> "\\" + familyCommandName name
                            | None -> "\\sffamily"
                    let style =
                        [ family
                          if preferred.Bold then "\\bfseries"
                          if preferred.Italic then "\\itshape" ] |> String.concat ""
                    let cp = Rune.GetRuneAt(symbol.Text, 0).Value
                    let texSize = size.ToString(CultureInfo.InvariantCulture)
                    $"\\hbox{{\\normalfont\\fontsize{{{texSize}bp}}{{{texSize}bp}}\\selectfont{style}\\DeckMathChar{{{token}}}{{{cp}}}}}"
                | MathGroup children -> "{" + renderList size children + "}"
                | MathScripts(nucleus, sub, sup) ->
                    let scriptSize = size * 0.7
                    let script marker = function
                        | [] -> ""
                        | nodes -> marker + "{" + renderList scriptSize nodes + "}"
                    render size nucleus + script "_" sub + script "^" sup
            and renderList size nodes = List.map (render size) nodes |> String.concat ""
            let body = renderList size nodes
            $"\\DeckInline{{{span}}}{{{body}}}"

        let text at (id: string) (size: float) color align slot field style parts =
            let tag = next at id
            let authoredId = id.Split('/', 2)[0]
            let pieces = tokens style parts
            let buffer = StringBuilder()
            for piece in pieces do
                word <- word + 1
                let span = word
                textTokens.Add(span, (tag, piece))
                let content =
                    match piece.Kind with
                    | Letter ->
                        piece.Text.Normalize().EnumerateRunes()
                        |> Seq.map (fun rune -> $"\\DeckChar{{{span}}}{{{rune.Value}}}")
                        |> String.concat ""
                    | Space -> $"\\DeckSpace{{{span}}}"
                    | FixedSpace -> $"\\DeckFixedSpace{{{span}}}"
                    | Newline -> "\\DeckBreak{}"
                    | Formula(_, _, nodes) -> formula span size piece.Style nodes
                buffer.Append('{') |> ignore
                match styleFamily piece.Style with
                | "" -> ()
                | family -> buffer.Append(family + " ") |> ignore
                if piece.Style.Bold then buffer.Append("\\bfseries ") |> ignore
                if piece.Style.Italic then buffer.Append("\\itshape ") |> ignore
                buffer.Append(content).Append("}%\n") |> ignore
            let plan =
                { Tag = tag; Logical = logical pieces; Alignment = align; Size = point size
                  Color = color; Slot = slot; Field = field; At = at; Owner = authoredId }
            let texSize = size.ToString(CultureInfo.InvariantCulture)
            plan, $"\\DeckText{{{tag}}}{{{texSize}}}{{{alignment align}}}{{{buffer}}}"

        let bounds (geometry: Geometry) tag = geometry.Boxes[tag]
        let overflow at owner axis amount =
            Diagnostics.fail "layout-overflow" at owner $"Measured {axis} overflow: {Units.points amount:F2} pt ({amount} sp)."
        let measureText prose (plan: TextPlan) (geometry: Geometry) =
            let box = bounds geometry plan.Tag
            let fail message = Diagnostics.fail "measurement" plan.At plan.Owner message
            let token source =
                match textTokens.TryGetValue source with
                | true, (tag, p) when tag = plan.Tag -> p
                | _ -> fail $"Unmapped glyph source {source}."
            let measureLine (line: LineData) =
                let runs = ResizeArray<MeasuredRun>()
                let glyphs = ResizeArray<Glyph>()
                let mutable fragment: TextFragment option = None
                let flush() =
                    fragment |> Option.iter (fun run ->
                        let slice = plan.Logical.Substring(run.SourceStart, run.SourceLength)
                        runs.Add(Glyphs { run with Text = slice; Glyphs = glyphs.ToArray() }))
                    glyphs.Clear()
                    fragment <- None
                let add first last font size x advance glyph =
                    let start, finish = first.Offset, last.Offset + last.Text.Length
                    let left, endAt =
                        match fragment with
                        | Some previous when previous.Style = first.Style && previous.Font = font
                                             && (previous.Size = size || glyphs.Count = 0 && abs(previous.Size - size) <= 1)
                                             && start >= previous.SourceStart && start <= previous.SourceStart + previous.SourceLength ->
                            previous.X, max finish (previous.SourceStart + previous.SourceLength)
                        | _ ->
                            flush()
                            x, finish
                    glyph |> Option.iter glyphs.Add
                    let beginAt = fragment |> Option.map (fun f -> f.SourceStart) |> Option.defaultValue start
                    fragment <- Some { Text = ""; Style = first.Style
                                       Font = font; Size = size; X = left; Advance = x + advance - left
                                       SourceStart = beginAt; SourceLength = endAt - beginAt; Glyphs = [||] }
                let check x width =
                    let excess = max (box.X - x) (x + width - right box)
                    if excess > point 0.05 then overflow plan.At plan.Owner "horizontal" excess
                let mathGlyphs = Dictionary<int, TextFragment>()
                for event in line.Events do
                    match event with
                    | MathPositioned(span, id, file, size, glyph) ->
                        let owner, symbol, preferred = mathTokens[id]
                        let source = token span
                        let font = Path.GetFileNameWithoutExtension file
                        if owner <> span || glyph.GlyphId <= 0 then fail $"Invalid measurement for math glyph '{symbol.Text}'."
                        let style =
                            if font = fontId preferred then preferred
                            elif font = roles.InlineMathFallback then plain
                            else fail $"Unexpected face '{file}' for math glyph '{symbol.Text}'."
                        let glyph = { glyph with SourceStart = source.Offset; SourceLength = source.Text.Length }
                        if not (mathGlyphs.TryAdd(id,
                            { Text = symbol.Text; Style = style; Font = font; Size = size
                              X = glyph.X; Advance = glyph.Advance; SourceStart = source.Offset
                              SourceLength = source.Text.Length; Glyphs = [| glyph |] })) then
                            fail $"Repeated measurement for math glyph '{symbol.Text}'."
                    | _ -> ()
                for event in line.Events do
                    match event with
                    | Positioned(first, last, file, size, glyph) ->
                        if glyph.GlyphId <= 0 then fail $"Missing glyph in '{file}'."
                        let start, finish = token first, token last
                        let font = Path.GetFileNameWithoutExtension file
                        if font <> fontId start.Style then fail $"Unexpected face '{file}' for '{start.Text}'."
                        check glyph.X glyph.Advance
                        add start finish font size glyph.X glyph.Advance
                            (Some { glyph with SourceStart = start.Offset; SourceLength = finish.Offset + finish.Text.Length - start.Offset })
                    | Interword(source, x, advance) ->
                        let span = token source
                        let size =
                            fragment |> Option.filter (fun f -> f.Style = span.Style) |> Option.map (fun f -> f.Size)
                            |> Option.defaultValue plan.Size
                        check x advance
                        add span span (fontId span.Style) size x advance None
                    | InlineBox(source, area, depth) ->
                        flush()
                        check area.X area.Width
                        let span = token source
                        let resolve id =
                            match mathGlyphs.TryGetValue id with
                            | true, glyph -> glyph
                            | _ -> fail $"Missing geometry for math glyph {id}."
                        let nodes = formulas[source] |> List.map (MathNode.map resolve)
                        let original = match span.Kind with Formula(_, original, _) -> original | _ -> fail "Unexpected inline math source."
                        runs.Add(InlineMath
                            { Source = original; Nodes = nodes; Bounds = area; Depth = depth; Size = plan.Size
                              SourceStart = span.Offset; SourceLength = span.Text.Length })
                    | MathPositioned _ -> ()
                flush()
                let runBounds = function
                    | Glyphs run -> run.X, run.X + run.Advance
                    | InlineMath formula -> formula.Bounds.X, right formula.Bounds
                let advance =
                    if runs.Count = 0 then 0
                    else snd (runBounds runs[runs.Count - 1]) - fst (runBounds runs[0])
                { Bounds = line.Bounds; Baseline = line.Baseline; Advance = advance; Runs = runs.ToArray() }
            let lines =
                match geometry.Lines.TryGetValue(plan.Tag) with
                | true, measured -> measured |> Seq.map measureLine |> Seq.toArray
                | _ -> fail "Missing text lines."
            if prose then
                let hasMath line = line.Runs |> Array.exists (function InlineMath _ -> true | _ -> false)
                for first, second in Array.pairwise lines do
                    if (hasMath first || hasMath second) && second.Baseline - first.Baseline > point (sizes.ProseLeading + 0.05) then
                        Diagnostics.fail "layout-overflow" plan.At plan.Owner $"Inline math exceeds the {sizes.ProseLeading:g} pt line spacing. Move it to an equation block."
            { Bounds = box; LogicalText = plan.Logical; Color = plan.Color; Alignment = plan.Alignment
              Slot = plan.Slot; Field = plan.Field; Lines = lines }

        let rectFromMm (rect: float array) =
            let pointsPerMm = 72. / 25.4
            { X = point (rect[0] * pointsPerMm)
              Y = point (rect[1] * pointsPerMm)
              Width = point (rect[2] * pointsPerMm)
              Height = point (rect[3] * pointsPerMm) }
        let alignmentOf = function
            | "center" -> Center
            | "right" -> Right
            | _ -> Left
        let fontStyle font bold italic =
            { plain with
                Bold = bold
                Italic = italic
                Mono = font = "mono"
                Family = if font = "sans" || font = "mono" then None else Some font }
        let fitBounds (asset: Asset) (target: Bounds) fit =
            let sourceWidth, sourceHeight = float asset.Crop.Width, float asset.Crop.Height
            if sourceWidth <= 0. || sourceHeight <= 0. then target
            else
                let sx, sy = float target.Width / sourceWidth, float target.Height / sourceHeight
                let scale = if fit = "cover" then max sx sy else min sx sy
                let width = max 1 (int (Math.Round(sourceWidth * scale)))
                let height = max 1 (int (Math.Round(sourceHeight * scale)))
                { X = target.X + (target.Width - width) / 2
                  Y = target.Y + (target.Height - height) / 2
                  Width = width; Height = height }
        let layoutIdFor (authored: SlideSource) =
            match authored.Kind with
            | ManagedTitle -> TemplateBackgrounds.managedLayoutId "title" authored.Background
            | ManagedContent -> TemplateBackgrounds.managedLayoutId "content" authored.Background
            | Custom ->
                match authored.Layout with
                | Some id when template.Layouts.ContainsKey id -> id
                | Some id -> Diagnostics.fail "layout" authored.At authored.Id $"Unknown layout '{id}'."
                | None -> Diagnostics.fail "layout" authored.At authored.Id "A custom slide requires a layout."
        let footerAvailableWidth =
            Units.points canvas.Width - spacing.FooterLeft - spacing.FooterRight - spacing.FooterGap - spacing.NumberWidth
        let footerWidths left right =
            match left, right with
            | true, true ->
                let width = (footerAvailableWidth - spacing.FooterGap) / 2.
                width, width
            | true, false -> footerAvailableWidth, 0.
            | false, true -> 0., footerAvailableWidth
            | false, false -> 0., 0.
        let backgroundElements = Dictionary<string, Element array>()
        let backgroundElementsFor name =
            match backgroundElements.TryGetValue name with
            | true, elements -> elements
            | _ ->
                let background = TemplateBackgrounds.background template name
                let at = { File = resolved.File; Line = 1; Column = 1 }
                let elements =
                    background.Artwork
                    |> Array.mapi (fun index item ->
                        let asset = makeAsset at name (Some item.Src) 0. "" ""
                        let target = rectFromMm item.RectMm
                        let bounds = fitBounds asset target item.Fit
                        { Id = $"@background-{name}/artwork-{index + 1}"
                          BlockId = "@background"
                          At = at
                          Paint = PicturePaint { AssetId = asset.Id; Bounds = bounds; Source = item.Src; Clip = Some target } })
                backgroundElements.Add(name, elements)
                elements
        let allSlides =
            selected |> Array.mapi (fun position (index, number) ->
                page <- position + 1
                let authored = source.Slides[index]
                let paints = ResizeArray<Geometry -> Element>()
                let limits = ResizeArray<int * Location * string>()
                let customLimits = ResizeArray<int * Location * string * int * bool>()
                let fallbackFooters = ResizeArray<string>()
                let anchoredFooters = ResizeArray<string>()
                let customRects = ResizeArray<string * Bounds>()
                let paint at owner id value =
                    paints.Add(fun geometry -> { Id = id; BlockId = owner; At = at; Paint = value geometry })
                let textbox fixedLeading at owner id size color align slot style parts =
                    let plan, tex = text at id size color align slot None style parts
                    paint at owner id (measureText fixedLeading plan >> TextPaint)
                    plan.Tag, tex
                let shape at owner id role fill corner area =
                    paint at owner id (fun g ->
                        ShapePaint { Role = role; Bounds = area g; Fill = fill; Corner = point corner })
                let picture at owner id source (asset: Asset) tag enclosing =
                    paint at owner id (fun g ->
                        let b, parent = bounds g tag, bounds g enclosing
                        let excess = max (parent.X - b.X) (right b - right parent)
                        if excess > point 0.05 then overflow at id "horizontal" excess
                        PicturePaint { AssetId = asset.Id; Bounds = b; Source = source; Clip = None })
                let rec block (owner: string) (panel: (PanelKind * PanelVariant) option) (authored: Block) =
                    let id, at = authored.Id, authored.At
                    let blockTag = next at id
                    limits.Add(blockTag, at, id)
                    let bodyColor = colors[if panel.IsSome then "panelBody" else "ink"]
                    let code = panel |> Option.exists (fun (_, variant) -> variant = Code)
                    let bodyStyle = { plain with Mono = code }
                    let body =
                        match authored.Body with
                        | TextBox(mono, prose) when mono || code ->
                            let bodySize = if code then sizes.Code elif panel.IsSome then sizes.PanelBody else sizes.Mono
                            textbox false at owner id bodySize bodyColor Left None { plain with Mono = true } prose |> snd
                        | TextBox(_, prose) ->
                            let size = if panel.IsSome then sizes.PanelBody else sizes.Prose
                            let _, tex = textbox true at owner id size bodyColor Left None plain prose
                            $"\\DeckProse{{{tex}}}"
                        | List(numbered, items) ->
                            let bodySize = if code then sizes.Code elif panel.IsSome then sizes.PanelBody else sizes.List
                            let rows =
                                items |> List.mapi (fun i prose ->
                                    let itemId = $"{id}/item-{i + 1}"
                                    let markerId = itemId + "/marker"
                                    let itemPlan, content = text at itemId bodySize bodyColor Left None None bodyStyle prose
                                    let marker =
                                        if numbered then
                                            textbox false at owner markerId bodySize bodyColor Right None bodyStyle [Text $"{i + 1}."] |> snd
                                        else
                                            let markerTag = next at markerId
                                            let fill, _ = Templates.panel template (panel |> Option.map fst |> Option.defaultValue Info)
                                            shape at owner markerId "bullet-right" fill 0. (fun g ->
                                                let b = bounds g markerTag
                                                let lines = g.Lines[itemPlan.Tag]
                                                let baseline = lines[0].Baseline
                                                let markerSize = point spacing.BulletSize
                                                let rise = if panel.IsSome then spacing.PanelBulletRise else spacing.SlideBulletRise
                                                let center = baseline - point rise
                                                { X = right b - point spacing.BulletInset - markerSize; Y = center - markerSize / 2
                                                  Width = markerSize; Height = markerSize })
                                            $"\\hbox attr \\DeckAttrbox\\space {markerTag} to \\hsize{{\\hfil}}"
                                    paint at owner itemId (measureText true itemPlan >> TextPaint)
                                    $"\\DeckItem{{{marker}}}{{{content}}}")
                            let items = String.concat (kern spacing.ListGap) rows
                            $"\\DeckProse{{{items}}}"
                        | Panel(kind, variant, title, children) ->
                            let panelTag = next at (id + "/panel")
                            let titleId = id + "/title"
                            let plan, titleTex = text at titleId sizes.PanelTitle colors["panelTitle"] Left None None plain title
                            let fill, tint = Templates.panel template kind
                            let stripHeight g = bottom (bounds g plan.Tag) + point spacing.PanelStripPadding - (bounds g panelTag).Y
                            shape at owner id $"panel-{kind.ToString().ToLowerInvariant()}" tint spacing.PanelCorner
                                (fun g -> bounds g panelTag)
                            shape at owner (id + "/strip") "panel-strip" fill spacing.PanelCorner
                                (fun g -> { bounds g panelTag with Height = stripHeight g })
                            paint at owner titleId (measureText false plan >> TextPaint)
                            let inner = compileContent (Some owner) (Some(kind, variant)) true children
                            $"\\DeckPanel{{{panelTag}}}{{{titleTex}{kern spacing.PanelTitleGap}{inner}}}"
                        | Table(columns, dividers, caption, header, rows) ->
                            let gridTag = next at (id + "/grid")
                            let captionId, captionTex =
                                match caption with
                                | Some parts ->
                                    let captionId = id + "/caption"
                                    let _, tex = textbox false at owner captionId sizes.TableCaption colors["ink"] Left None plain parts
                                    Some captionId, tex + kern template.Table.CaptionGap
                                | None -> None, ""
                            let rows = (header |> Option.map (fun cells -> [true, cells]) |> Option.defaultValue []) @ List.map (fun cells -> false, cells) rows
                            let rowPlans =
                                rows |> List.mapi (fun i (heading, cells) ->
                                    let rowId = $"{id}/row-{i + 1}"
                                    let rowTag = next at rowId
                                    let cells =
                                        List.zip columns cells |> List.mapi (fun j (align, prose) ->
                                            let cellId = $"{rowId}/cell-{j + 1}"
                                            let tag = next at cellId
                                            let plan, tex = text at (cellId + "/text") sizes.Table colors["ink"] align None None plain prose
                                            tag, plan, $"\\DeckCell{{{tag}}}{{\\dimexpr\\hsize/{columns.Length}\\relax}}{{{tex}}}")
                                    let tex = cells |> List.map (fun (_, _, tex) -> tex) |> String.concat ""
                                    (rowTag, heading, cells), $"\\DeckRow{{{rowTag}}}{{{tex}}}")
                            paint at owner id (fun geometry ->
                                let rows =
                                    rowPlans |> List.map (fun ((tag, heading, cells), _) ->
                                        let row = bounds geometry tag
                                        { Height = row.Height; IsHeader = heading
                                          Cells = cells |> List.map (fun (tag, plan, _) ->
                                              { Bounds = { bounds geometry tag with Y = row.Y; Height = row.Height }
                                                Text = measureText false plan geometry }) |> List.toArray }) |> List.toArray
                                let grid = bounds geometry gridTag
                                let widths = List.mapi (fun i align -> { Width = rows[0].Cells[i].Bounds.Width; Alignment = align }) columns
                                TablePaint
                                    { Bounds = grid; Rows = rows; Columns = Array.ofList widths
                                      ColumnDividers = dividers; CaptionId = captionId })
                            let body = rowPlans |> List.map snd |> String.concat ""
                            $"{captionTex}\\DeckBlock{{{gridTag}}}{{{body}}}"
                        | Figure(width, path, caption) ->
                            let asset = makeAsset at id (Some path) 0. "" ""
                            let tag = next at (id + "/figure")
                            picture at owner id (Path.GetRelativePath(Path.GetDirectoryName source.At.File, path)) asset tag blockTag
                            let _, captionTex = textbox false at owner (id + "/caption") sizes.FigureCaption colors["muted"] Center None plain caption
                            $"\\DeckFigure{{{tag}}}{{\\dimexpr\\hsize*{width}/100\\relax}}{{{media}{asset.Pdf}}}{kern spacing.FigureCaptionGap}{captionTex}"
                        | Equation formula ->
                            let tag = next at (id + "/equation")
                            let equationSize = if panel.IsSome then sizes.PanelMath else sizes.DisplayMath
                            let asset = mathAsset at id equationSize bodyColor formula
                            picture at owner id formula asset tag blockTag
                            $"\\DeckNaturalPicture{{{tag}}}{{{media}{asset.Pdf}}}"
                    $"\\DeckBlock{{{blockTag}}}{{{body}}}"
                and compileContent owner panel trailingGap content =
                    let tex = StringBuilder()
                    let appendGap isProse = function
                        | Gap _ :: _ -> ()
                        | [] when not trailingGap -> ()
                        | Block { Body = TextBox(false, _) } :: _ when isProse -> tex.Append(kern spacing.ParagraphGap) |> ignore
                        | _ -> tex.Append(kern spacing.BlockGap) |> ignore
                    let rec append = function
                        | Block authored :: rest ->
                            tex.Append(block (defaultArg owner authored.Id) panel authored) |> ignore
                            let isProse = match authored.Body with TextBox(false, _) -> true | _ -> false
                            appendGap isProse rest
                            append rest
                        | Columns((l, lb), (r, rb)) :: rest ->
                            let left = compileContent owner panel false lb
                            let right = compileContent owner panel false rb
                            tex.Append($"\\DeckColumns{{{l}}}{{{r}}}{{{left}}}{{{right}}}") |> ignore
                            appendGap false rest
                            append rest
                        | Gap size :: rest ->
                            let points = match size with Small -> spacing.SmallGap | Medium -> spacing.MediumGap | Large -> spacing.LargeGap
                            tex.Append(kern points) |> ignore
                            append rest
                        | [] -> ()
                    append content
                    tex.ToString()
                let layout = layoutIdFor authored
                let layoutElements = backgroundElementsFor (TemplateBackgrounds.backgroundName template authored)
                let rootTag = next authored.At authored.Id
                let slot id which text =
                    let style = Templates.slot template (authored.Kind = ManagedTitle) which
                    textbox false authored.At authored.Id (authored.Id + "/" + id)
                        style.Size style.Color style.Alignment (Some which) style.Style text |> snd
                let tex, footerTag =
                    match authored.Kind with
                    | ManagedTitle ->
                        let parts =
                            [ yield slot "title" Title source.Title.Value
                              match source.Subtitle with
                              | Some value -> yield kern spacing.AfterOpeningTitle + slot "subtitle" Subtitle value
                              | None -> ()
                              match source.Author with
                              | Some value -> yield kern spacing.AfterSubtitle + slot "author" Author value
                              | None -> () ]
                        let body = String.concat "" parts
                        $"\\DeckOpening{{{rootTag}}}{{{body}}}", None
                    | ManagedContent ->
                        let title = authored.Title.Value
                        let head = slot "title" Title title
                        let content = compileContent None None true authored.Content
                        let footerTag = next authored.At (authored.Id + "/footline")
                        let footerLeft = Footers.resolve template source authored LeftFooter
                        let footerRight = Footers.resolve template source authored RightFooter
                        let leftWidth, rightWidth = footerWidths footerLeft.IsSome footerRight.IsSome
                        let footer =
                            footerLeft
                            |> Option.map (fun parts -> slot "footer" Footer parts)
                            |> Option.defaultValue ""
                        let footerRightTex =
                            footerRight
                            |> Option.map (fun parts -> slot "footer-right" FooterRight parts)
                            |> Option.defaultValue ""
                        let number = if source.Numbers then slot "number" SlideNumber [Text(string number)] else ""
                        $"\\DeckContent{{{rootTag}}}{{{head}}}{{{content}}}{{\\DeckFooter{{{footerTag}}}{{{bp leftWidth}}}{{{footer}}}{{{bp rightWidth}}}{{{footerRightTex}}}{{{number}}}}}", Some footerTag
                    | Custom ->
                        let customId = authored.Layout.Value
                        let config = template.Layouts[customId]
                        let pieces = ResizeArray<string>()
                        let footerLeft = Footers.resolve template source authored LeftFooter
                        let footerRight = Footers.resolve template source authored RightFooter
                        let leftWidth, rightWidth = footerWidths footerLeft.IsSome footerRight.IsSome
                        let fieldValue = function
                            | "title" -> authored.Title
                            | "subtitle" -> source.Subtitle
                            | "author" -> source.Author
                            | "slideNumber" -> if source.Numbers then Some [ Text(string number) ] else None
                            | name ->
                                match Footers.fieldSide name with
                                | Some LeftFooter -> footerLeft
                                | Some RightFooter -> footerRight
                                | None -> source.Fields.TryFind name
                        for KeyValue(boxName, box) in config.TextBoxes do
                            let rect = rectFromMm box.RectMm
                            let rectBottom = bottom rect
                            let elementId = authored.Id + "/" + boxName
                            let footerSide = Footers.fieldSide box.Field
                            fieldValue box.Field |> Option.iter (fun value ->
                                let style = fontStyle box.Font box.Bold box.Italic
                                let plan, texBox =
                                    text authored.At elementId box.SizePt box.Color (alignmentOf box.Align) None (Some box.Field) style value
                                paint authored.At authored.Id elementId (measureText false plan >> TextPaint)
                                customRects.Add(elementId, rect)
                                match footerSide with
                                | Some _ ->
                                    if box.Field = "footer" then
                                        pieces.Add(
                                            $"\\DeckPlaceFooter{{{bp (Units.points rect.X)}}}{{{bp (Units.points rect.Y)}}}"
                                            + $"{{{bp (Units.points rectBottom)}}}{{{bp (Units.points rect.Width)}}}{{{texBox}}}")
                                    else
                                        pieces.Add(
                                            $"\\DeckPlaceBottom{{{bp (Units.points rect.X)}}}{{{bp (Units.points rectBottom)}}}"
                                            + $"{{{bp (Units.points rect.Width)}}}{{{texBox}}}")
                                    anchoredFooters.Add elementId
                                | None ->
                                    pieces.Add(
                                        $"\\DeckPlace{{{bp (Units.points rect.X)}}}{{{bp (Units.points rect.Y)}}}"
                                        + $"{{{bp (Units.points rect.Width)}}}{{{texBox}}}")
                                    customLimits.Add(plan.Tag, authored.At, authored.Id, rectBottom, false))
                        let hasFooterAnchor side =
                            config.TextBoxes
                            |> Map.exists (fun _ box -> Footers.fieldSide box.Field = Some side)
                        let addFallbackFooter side parts =
                            let suffix, fieldName, slotRole =
                                match side with
                                | LeftFooter -> "footer", "footer", Slot.Footer
                                | RightFooter -> "footer-right", "footerRight", Slot.FooterRight
                            let style = Templates.slot template false slotRole
                            let elementId = authored.Id + "/" + suffix
                            let plan, texBox =
                                text authored.At elementId style.Size style.Color style.Alignment None (Some fieldName) style.Style parts
                            paint authored.At authored.Id elementId (measureText false plan >> TextPaint)
                            let leftX = point spacing.FooterLeft
                            let rightEdge = canvas.Width - point (spacing.FooterRight + spacing.FooterGap + spacing.NumberWidth)
                            let x, width =
                                match side with
                                | LeftFooter -> leftX, leftWidth
                                | RightFooter -> rightEdge - point rightWidth, rightWidth
                            let bottomY = canvas.Height - point spacing.FooterBottom
                            pieces.Add(
                                $"\\DeckPlaceBottom{{{bp (Units.points x)}}}{{{bp (Units.points bottomY)}}}"
                                + $"{{{bp width}}}{{{texBox}}}")
                            fallbackFooters.Add elementId
                        for side in [ LeftFooter; RightFooter ] do
                            if not (hasFooterAnchor side) then
                                match Footers.slideExplicit authored side with
                                | Some parts -> addFallbackFooter side parts
                                | None -> ()
                        let body = String.concat "" pieces
                        $"\\DeckSpecialPage{{{rootTag}}}{{{body}}}", None
                authored, tex, layout, rootTag, footerTag, layoutElements, paints, limits, customLimits, fallbackFooters, anchoredFooters, customRects)

        Directory.CreateDirectory(directory) |> ignore
        for name in [ "layout.tex"; "measure.lua" ] do File.Copy(resource name, Path.Combine(directory, name))
        File.Copy(preambleFile, Path.Combine(directory, "fonts.tex"))
        let tex = allSlides |> Array.map (fun (_, tex, _, _, _, _, _, _, _, _, _, _) -> tex) |> String.concat "\n"
        let preamble = layoutPreamble template canvas
        let loadMath = if mathTokens.Count > 0 then "\\DeckLoadMathFallback\n" else ""
        write (Path.Combine(directory, "job.tex")) $"{preamble}\n\\input{{layout.tex}}\n{loadMath}\\begin{{document}}\n{tex}\n\\end{{document}}\n"
        try latex directory "job.tex"
        with Toolchain.JobError message ->
            let missingMath = Regex.Match(message, "TSLIDES-MATH-GLYPH:([0-9]+)")
            if missingMath.Success then
                let span, symbol, style = mathTokens[Int32.Parse(missingMath.Groups[1].Value)]
                let tag, token = textTokens[span]
                let at = match token.Kind with Formula(at, _, _) -> at | _ -> tags[tag].At
                let cp = Rune.GetRuneAt(symbol.Text, 0).Value
                let family id = (fonts |> Array.find (fun font -> font.Id = id)).Family
                Diagnostics.fail "missing-glyph" at (tags[tag].Id.Split('/', 2)[0])
                    $"Inline math glyph '{symbol.Text}' (U+{cp:X4}) is absent from {family (fontId style)} and {family roles.InlineMathFallback}. Use a display equation or another symbol."
            let missing = Regex.Match(message, "TSLIDES-MISSING:([0-9]+)")
            if missing.Success then
                let tag, token = textTokens[Int32.Parse(missing.Groups[1].Value)]
                let info = tags[tag]
                let font = fonts |> Array.find (fun font -> font.Id = fontId token.Style)
                Diagnostics.fail "missing-glyph" info.At (info.Id.Split('/', 2)[0]) $"The '{font.Family}' face has no glyph for '{token.Text}'."
            Diagnostics.fail "layout-job" source.At "deck" message
        let selectedPages = selected |> Array.map (fun (index, _) -> source.Slides[index])
        let geometry = measurements (Path.Combine(directory, "layout.jsonl")) canvas tags selectedPages
        let slides =
            allSlides |> Array.mapi (fun i (authored, _, layout, rootTag, footerTag, layoutElements, paints, limits, customLimits, fallbackFooters, anchoredFooters, customRects) ->
                let number = snd selected[i]
                let limit =
                    match authored.Kind with
                    | ManagedContent ->
                        match footerTag with
                        | Some tag -> min (canvas.Height - point spacing.ContentBottomClearance) ((bounds geometry tag).Y - point spacing.FooterClearance)
                        | None -> canvas.Height - point spacing.ContentBottomClearance
                    | ManagedTitle -> canvas.Height - point spacing.OpeningBottomClearance
                    | Custom -> canvas.Height
                for tag, at, owner in limits do
                    let excess = bottom (bounds geometry tag) - limit
                    if excess > point 0.05 then overflow at owner "vertical" excess
                for tag, at, owner, limitY, anchoredBottom in customLimits do
                    let box = bounds geometry tag
                    let excess = if anchoredBottom then limitY - box.Y else bottom box - limitY
                    if excess > point 0.05 then
                        Diagnostics.fail "layout-overflow" at owner $"Measured vertical overflow in layout '{layout}': {Units.points excess:F2} pt ({excess} sp)."
                let root = bounds geometry rootTag
                if bottom root > limit + point spacing.BlockGap then overflow authored.At authored.Id "vertical" (bottom root - limit)
                let elements = paints |> Seq.map (fun painter -> painter geometry) |> Seq.toArray
                let elementBounds (element: Element) =
                    match element.Paint with
                    | TextPaint t -> t.Bounds
                    | ShapePaint s -> s.Bounds
                    | TablePaint t -> t.Bounds
                    | PicturePaint p -> p.Bounds
                let fallbackIds = Set.ofSeq fallbackFooters
                let anchoredIds = Set.ofSeq anchoredFooters
                let declaredRects = customRects |> Seq.map (fun (id, rect) -> id, rect) |> Map.ofSeq
                let collisionBounds (element: Element) =
                    match declaredRects.TryFind element.Id with
                    | Some rect -> rect
                    | None -> elementBounds element
                let tolerance = point 0.05
                let overlaps (left: Bounds) (right: Bounds) =
                    min (right.X + right.Width) (left.X + left.Width) - max right.X left.X > tolerance
                    && min (right.Y + right.Height) (left.Y + left.Height) - max right.Y left.Y > tolerance
                if not (Set.isEmpty fallbackIds) then
                    for fallback in elements |> Array.filter (fun element -> fallbackIds.Contains element.Id) do
                        let area = elementBounds fallback
                        for other in elements |> Array.filter (fun element -> not (fallbackIds.Contains element.Id)) do
                            if overlaps area (collisionBounds other) then
                                Diagnostics.fail "layout-overflow" fallback.At authored.Id
                                    $"Footer '{fallback.Id}' would overlap layout text '{other.Id}' on layout '{layout}'."
                if not (Set.isEmpty anchoredIds) then
                    for footer in elements |> Array.filter (fun element -> anchoredIds.Contains element.Id) do
                        let area = elementBounds footer
                        for other in elements |> Array.filter (fun element ->
                            not (anchoredIds.Contains element.Id) && not (fallbackIds.Contains element.Id)) do
                            if overlaps area (collisionBounds other) then
                                Diagnostics.fail "layout-overflow" footer.At authored.Id
                                    $"Footer '{footer.Id}' would overlap layout text '{other.Id}' on layout '{layout}'."
                for element in elements do
                    let b = elementBounds element
                    let excess = max (max -b.X -b.Y) (max (right b - canvas.Width) (bottom b - canvas.Height))
                    if excess > point 0.05 then overflow element.At element.BlockId "page" excess
                { Id = authored.Id; At = authored.At; Layout = layout; Number = number
                  Elements = elements; LayoutElements = layoutElements; Clicks = authored.Clicks })
        assemble resolved source slides (assets.ToArray())

    let private compileWithTemplate fontCacheRoot (template: ResolvedTemplate) scratch resources (source: DeckSource) =
        Templates.stageFonts template resources
        let all = source.Slides |> List.mapi (fun index _ -> index, index + 1) |> Array.ofList
        compileSelected template scratch resources None fontCacheRoot false all source

    let compileWithFontCache fontCacheRoot scratch resources source =
        compileWithTemplate fontCacheRoot (Templates.load None) scratch resources source

    let compile scratch resources source =
        compileWithFontCache (Some (Path.Combine(scratch, "tex-fonts-v1"))) scratch resources source
