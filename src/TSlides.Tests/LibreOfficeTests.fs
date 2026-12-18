// SPDX-License-Identifier: MIT OR Apache-2.0

module TSlides.Tests.LibreOfficeTests

open System
open System.Diagnostics
open System.Globalization
open System.IO
open System.Text.RegularExpressions
open System.Xml.Linq
open TSlides
open Xunit
open TSlides.Tests.TestSupport

type LibreOfficeFactAttribute() as this =
    inherit FactAttribute()
    do
        if OperatingSystem.IsWindows() then
            this.Skip <- "The LibreOffice check runs on Linux/non-Windows; use the PowerPoint COM check on Windows."

[<LibreOfficeFact>]
[<Trait("Category", "LibreOffice")>]
let ``LibreOffice imports and renders the compiler tour`` () =
    use dir = new Workspace()
    let deck = compile dir compilerTourSource
    let pptx = dir.Path "compiler-tour.pptx"
    OpenXml.Export.write pptx (dir.Path "assets") deck

    let fontConfig = dir.Path "fonts.conf"
    let fonts = XElement(XName.Get "fontconfig")
    fonts.Add(XElement(XName.Get "dir", bundledFonts))
    fonts.Add(XElement(XName.Get "cachedir", dir.Path "font-cache"))
    let config = XDocument(XDocumentType("fontconfig", null, "fonts.dtd", null), fonts)
    config.Save fontConfig

    let outputDirectory = dir.Path "impress"
    Directory.CreateDirectory outputDirectory |> ignore
    let profile = Uri(dir.Path "lo-profile").AbsoluteUri
    let start =
        ProcessStartInfo("soffice", UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true)
    start.Environment["LC_ALL"] <- "C.UTF-8"
    start.Environment["FONTCONFIG_FILE"] <- fontConfig
    for argument in
        [ $"-env:UserInstallation={profile}"; "--headless"; "--convert-to"; "pdf:impress_pdf_Export"
          "--outdir"; outputDirectory; pptx ] do
        start.ArgumentList.Add argument
    use child = Process.Start start
    let stdout, stderr = child.StandardOutput.ReadToEndAsync(), child.StandardError.ReadToEndAsync()
    if not (child.WaitForExit(60000)) then
        child.Kill(true)
        child.WaitForExit()
        failwith "LibreOffice exceeded the 60 second time limit."
    let pdf = Path.Combine(outputDirectory, "compiler-tour.pdf")
    Assert.True(child.ExitCode = 0 && File.Exists pdf, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult())

    let count = string deck.Slides.Length
    let info = poppler "pdfinfo" [ "-f"; "1"; "-l"; count; pdf ]
    Assert.Matches($@"(?m)^Pages:[ \t]+{count}$", info)
    let sizes = Regex.Matches(info, @"(?m)^Page[ \t]+\d+[ \t]+size:[ \t]+([\d.]+) x ([\d.]+) pts")
    Assert.Equal(deck.Slides.Length, sizes.Count)
    let width, height = Units.points deck.Canvas.Width, Units.points deck.Canvas.Height
    for size in sizes do
        let dimension (index: int) = Double.Parse(size.Groups[index].Value, CultureInfo.InvariantCulture)
        Assert.InRange(dimension 1, width - 0.02, width + 0.02)
        Assert.InRange(dimension 2, height - 0.02, height + 0.02)

    let text page = poppler "pdftotext" [ "-f"; page; "-l"; page; "-layout"; pdf; "-" ]
    let second = text "2"
    Assert.Contains("Positioned glyphs", second)
    Assert.Matches(@"(?m)^[ \t]+and vector assets\b", second)
    Assert.Contains("From source to measured layout", second)
    Assert.Matches(@"(?m)^.*TSlides compiler[ \t]+2[ \t]*$", second)
    Assert.Matches($@"(?m)^.*TSlides compiler[ \t]+{count}[ \t]*$", text count)
