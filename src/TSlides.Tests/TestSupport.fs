// SPDX-License-Identifier: MIT OR Apache-2.0

module TSlides.Tests.TestSupport

open System
open System.Diagnostics
open System.IO
open System.IO.Compression
open System.Security.Cryptography
open System.Text.Json
open System.Xml.Linq
open DocumentFormat.OpenXml
open DocumentFormat.OpenXml.Packaging
open DocumentFormat.OpenXml.Validation
open TSlides
open Xunit

type Workspace() =
    let root = Path.Combine(Path.GetTempPath(), "tslides-test-" + Guid.NewGuid().ToString("N"))
    do Directory.CreateDirectory root |> ignore
    member _.Path(name: string) = Path.Combine(root, name)
    member this.Write(name, contents: string) =
        let path = this.Path name
        File.WriteAllText(path, contents)
        path
    interface IDisposable with
        member _.Dispose() = Directory.Delete(root, true)

let sharedFontCache =
    let path = Path.Combine(Path.GetTempPath(), "tslides-test-font-cache-" + string Environment.ProcessId)
    Directory.CreateDirectory path |> ignore
    AppDomain.CurrentDomain.ProcessExit.Add(fun _ ->
        try Directory.Delete(path, true) with _ -> ())
    path

let cliExecutable =
    Path.Combine(AppContext.BaseDirectory, if OperatingSystem.IsWindows() then "tslides.exe" else "tslides")

let compilerTourSource =
    Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "../../examples/compiler-tour/compiler-tour.tslides.tex"))

let fixture file = Path.Combine(__SOURCE_DIRECTORY__, "Fixtures", file)
let bundledFonts = Path.Combine(AppContext.BaseDirectory, "templates", "default", "fonts")
let bundledFont file = Path.Combine(bundledFonts, file)
let source content = "\\begin{deck}\n\\begin{slide}[id=only]{A title}\n" + content + "\n\\end{slide}\n\\end{deck}"

let writeManifest (dir: Workspace) outDir template decks =
    let text value = JsonSerializer.Serialize(value: string)
    let deck (name: string, source: string) =
        sprintf "{\"name\":%s,\"source\":%s}" (text name) (text source)
    let templateField =
        match template with
        | Some value -> ",\"template\":" + text value
        | None -> ""
    let contents =
        sprintf "{\"version\":1,\"outDir\":%s%s,\"decks\":[%s]}"
            (text outDir) templateField (decks |> List.map deck |> String.concat ",")
    dir.Write("tslides.json", contents) |> ignore

let cliBuild (dir: Workspace) extra =
    TSlides.Cli.main
        (Array.append [| "build"; "--manifest"; dir.Path "tslides.json"; "--font-cache"; sharedFontCache |] extra)

let cliValidate (dir: Workspace) extra =
    TSlides.Cli.main (Array.append [| "validate"; "--manifest"; dir.Path "tslides.json" |] extra)

let caught action =
    let error = Assert.Throws<SlideError>(fun () -> action() |> ignore)
    match (error :> exn) with SlideError diagnostic -> diagnostic | _ -> failwith "Expected SlideError."

let compile (dir: Workspace) file =
    let assets = dir.Path "assets"
    let result = Parser.read file |> TeX.compileWithFontCache (Some sharedFontCache) (dir.Path "scratch") assets
    for font in result.Fonts do
        let staged = File.ReadAllBytes(Path.Combine(assets, font.File))
        Assert.Equal(font.Sha256, Convert.ToHexString(SHA256.HashData staged).ToLowerInvariant())
    result

let validatePptx (path: string) =
    use document = PresentationDocument.Open(path, false)
    for version in
        [ FileFormatVersions.Office2007
          FileFormatVersions.Office2010
          FileFormatVersions.Office2013
          FileFormatVersions.Office2016
          FileFormatVersions.Office2019
          FileFormatVersions.Microsoft365 ] do
        let validator = OpenXmlValidator(version)
        let issues =
            validator.Validate(document)
            // MS-ODRAWXML §2.2.5 requires OMML inside a14:m in a paragraph.
            // SDK 3.3 models a14:m as a leaf and doesn't validate that tree.
            |> Seq.filter (fun error ->
                not (error.Node :? DocumentFormat.OpenXml.Office2010.Drawing.TextMath
                     && error.Description.EndsWith("is a leaf element and cannot contain children.", StringComparison.Ordinal)))
            |> Seq.map (fun error -> $"{error.Part.Uri}: {error.Path.XPath}: {error.Description}")
            |> String.concat "\n"
        Assert.True((issues = ""), $"{version}:\n{issues}")

let poppler program arguments =
    let settings = ProcessStartInfo(program, UseShellExecute = false, RedirectStandardOutput = true)
    settings.StandardOutputEncoding <- System.Text.Encoding.UTF8
    settings.Environment["LC_ALL"] <- "C.UTF-8"
    for arg in arguments do settings.ArgumentList.Add arg
    use proc = Process.Start settings
    let output = proc.StandardOutput.ReadToEnd().Replace("\r\n", "\n").Replace('\r', '\n')
    Assert.True(proc.WaitForExit(15000) && proc.ExitCode = 0)
    output

let p = XNamespace.Get "http://schemas.openxmlformats.org/presentationml/2006/main"
let a = XNamespace.Get "http://schemas.openxmlformats.org/drawingml/2006/main"
let xml (zip: ZipArchive) name =
    use stream = zip.GetEntry(name).Open()
    XDocument.Load stream
let attr name (node: XElement) = node.Attribute(XName.Get name).Value
let rel = XNamespace.Get "http://schemas.openxmlformats.org/package/2006/relationships"
let types = XNamespace.Get "http://schemas.openxmlformats.org/package/2006/content-types"
let svg = XNamespace.Get "http://schemas.microsoft.com/office/drawing/2016/SVG/main"
let r = XNamespace.Get "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
let m = XNamespace.Get "http://schemas.openxmlformats.org/officeDocument/2006/math"
let mc = XNamespace.Get "http://schemas.openxmlformats.org/markup-compatibility/2006"
let a14 = XNamespace.Get "http://schemas.microsoft.com/office/drawing/2010/main"

let relationships (zip: ZipArchive) name =
    (xml zip name).Root.Elements(rel + "Relationship")
    |> Seq.map (fun node -> attr "Id" node, attr "Type" node, attr "Target" node)
    |> Seq.toList

let kind (value: string) = value.Substring(value.LastIndexOf '/' + 1)
let targetName (value: string) = value.Split('/') |> Array.last

let assertPowerPointCompatibility (zip: ZipArchive) slideCount layoutCount =
    let entries = zip.Entries |> Seq.map (fun entry -> entry.FullName) |> Set.ofSeq
    Assert.Contains("ppt/theme/theme1.xml", entries)
    Assert.DoesNotContain("ppt/slideMasters/theme/theme1.xml", entries)
    let masterNames =
        entries
        |> Seq.filter (fun name -> name.StartsWith("ppt/slideMasters/slideMaster", StringComparison.Ordinal)
                                   && name.EndsWith(".xml", StringComparison.Ordinal))
        |> Seq.toList
    Assert.Single(masterNames) |> ignore
    let presentation = relationships zip "ppt/_rels/presentation.xml.rels"
    Assert.False(presentation |> List.exists (fun (_, relationship, _) -> kind relationship = "theme"))
    let masterRelationships = relationships zip "ppt/slideMasters/_rels/slideMaster1.xml.rels"
    Assert.Contains(masterRelationships, fun (_, relationship, target) ->
        kind relationship = "theme" && targetName target = "theme1.xml")
    let layoutNames =
        entries
        |> Seq.filter (fun name -> name.StartsWith("ppt/slideLayouts/slideLayout", StringComparison.Ordinal)
                                   && name.EndsWith(".xml", StringComparison.Ordinal))
        |> Seq.sort
        |> Seq.toList
    Assert.Equal(layoutCount, layoutNames.Length)
    Assert.Equal(layoutNames.Length, masterRelationships |> List.filter (fun (_, relationship, _) -> kind relationship = "slideLayout") |> List.length)
    for layoutName in layoutNames do
        Assert.Contains(relationships zip $"ppt/slideLayouts/_rels/{Path.GetFileName layoutName}.rels",
                        fun (_, relationship, _) -> kind relationship = "slideMaster")
    let master = xml zip "ppt/slideMasters/slideMaster1.xml"
    let allowed = Set.ofList [ "title"; "body"; "dt"; "ftr"; "sldNum" ]
    let masterPlaceholders = master.Descendants(p + "ph") |> Seq.toList
    Assert.NotEmpty(masterPlaceholders)
    for placeholder in masterPlaceholders do
        Assert.Contains(attr "type" placeholder, allowed)
    Assert.False(masterPlaceholders |> List.exists (fun placeholder -> attr "type" placeholder = "subTitle"))
    Assert.Equal(masterPlaceholders.Length,
                 (masterPlaceholders |> List.map (fun placeholder -> attr "idx" placeholder) |> List.distinct |> List.length))
    let textStyles = master.Root.Element(p + "txStyles")
    Assert.NotNull textStyles
    Assert.NotNull(textStyles.Element(p + "titleStyle"))
    Assert.NotNull(textStyles.Element(p + "bodyStyle"))
    Assert.NotNull(textStyles.Element(p + "otherStyle"))
    Assert.NotNull(master.Root.Element(p + "clrMap"))
    let theme = xml zip "ppt/theme/theme1.xml"
    Assert.Equal("TSlides Default", attr "name" theme.Root)
    Assert.Contains(theme.Descendants(a + "latin"), fun face -> attr "typeface" face = "CMU Sans Serif")
    let layoutPlaceholders =
        layoutNames
        |> List.map (fun name ->
            let placeholders = (xml zip name).Descendants(p + "ph") |> Seq.toList
            Assert.Equal(placeholders.Length,
                         (placeholders |> List.map (fun placeholder -> attr "idx" placeholder) |> List.distinct |> List.length))
            Path.GetFileName name,
            (placeholders
             |> Seq.map (fun placeholder -> attr "type" placeholder, attr "idx" placeholder)
             |> Set.ofSeq))
        |> Map.ofList
    let shapeParts =
        [ yield "ppt/slideMasters/slideMaster1.xml"
          yield! layoutNames
          for i in 1 .. slideCount do yield $"ppt/slides/slide{i}.xml" ]
    for part in shapeParts do
        let page = xml zip part
        for shape in page.Descendants(p + "sp") do
            let body = shape.Element(p + "txBody")
            Assert.NotNull body
            Assert.NotEmpty(body.Elements(a + "p"))
        for placeholder in page.Descendants(p + "ph") do
            Assert.Equal(p + "nvPr", placeholder.Parent.Name)
            Assert.Equal(p + "nvSpPr", placeholder.Parent.Parent.Name)
            Assert.Equal(p + "sp", placeholder.Parent.Parent.Parent.Name)
        for table in page.Descendants(a + "tbl") do
            Assert.NotNull(table.Element(a + "tblPr"))
            Assert.NotNull(table.Element(a + "tblGrid"))
            for cell in table.Descendants(a + "tc") do
                Assert.NotNull(cell.Element(a + "txBody"))
                Assert.NotNull(cell.Element(a + "tcPr"))
        for zone in page.Descendants(a14 + "m") do
            Assert.Equal(a + "p", zone.Parent.Name)
            Assert.Equal(m + "oMath", (Assert.Single(zone.Elements())).Name)
            let choice = Assert.Single(zone.Ancestors(mc + "Choice"))
            Assert.Equal("a14", attr "Requires" choice)
            Assert.NotNull(choice.Parent.Element(mc + "Fallback"))
            for run in zone.Descendants(m + "r") do
                Assert.NotNull(run.Element(m + "t"))
                Assert.NotNull(run.Element(m + "rPr").Element(m + "nor"))
                Assert.NotNull(run.Element(a + "rPr").Element(a + "latin"))
    for i in 1 .. slideCount do
        let page = xml zip $"ppt/slides/slide{i}.xml"
        let relationships = relationships zip $"ppt/slides/_rels/slide{i}.xml.rels"
        let layoutTarget =
            relationships
            |> List.pick (fun (_, relationship, target) ->
                if kind relationship = "slideLayout" then Some(targetName target) else None)
        let layout = layoutPlaceholders[layoutTarget]
        let slidePlaceholders = page.Descendants(p + "ph") |> Seq.toList
        Assert.Equal(slidePlaceholders.Length,
                     (slidePlaceholders |> List.map (fun placeholder -> attr "idx" placeholder) |> List.distinct |> List.length))
        for placeholder in slidePlaceholders do
            let key = attr "type" placeholder, attr "idx" placeholder
            if snd key <> "4294967295" then Assert.Contains(key, layout)
        let targets = page.Descendants(p + "cNvPr") |> Seq.map (fun node -> attr "id" node) |> Set.ofSeq
        for target in page.Descendants(p + "spTgt") do
            Assert.Contains(attr "spid" target, targets)
        for field in page.Descendants(a + "fld") do
            Assert.Equal("slidenum", attr "type" field)
            Assert.Equal(string i, field.Element(a + "t").Value)
        for picture in page.Descendants(p + "pic") do
            let blip = picture.Descendants(a + "blip") |> Seq.exactlyOne
            let png = blip.Attribute(r + "embed").Value
            let vector = blip.Descendants(svg + "svgBlip") |> Seq.exactlyOne
            let pngTarget = targetName (relationships |> List.find (fun (id, _, _) -> id = png) |> fun (_, _, target) -> target)
            let vectorTarget = targetName (relationships |> List.find (fun (id, _, _) -> id = vector.Attribute(r + "embed").Value) |> fun (_, _, target) -> target)
            Assert.EndsWith(".png", pngTarget)
            Assert.EndsWith(".svg", vectorTarget)
            Assert.Contains("ppt/media/" + pngTarget, entries)
            Assert.Contains("ppt/media/" + vectorTarget, entries)
    let contentTypes = xml zip "[Content_Types].xml"
    for overrideNode in contentTypes.Root.Elements(types + "Override") do
        Assert.Contains((attr "PartName" overrideNode).TrimStart('/'), entries)
