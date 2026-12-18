// SPDX-License-Identifier: MIT OR Apache-2.0

module TSlides.Tests.PowerPointTests

open System
open System.Diagnostics
open System.Globalization
open System.IO
open System.Reflection
open System.Runtime.ExceptionServices
open System.Runtime.InteropServices
open System.Text.RegularExpressions
open TSlides
open Xunit
open TSlides.Tests.TestSupport

let private powerpointProgId = "PowerPoint.Application"

type PowerPointFactAttribute() as this =
    inherit FactAttribute()
    do
        if not (OperatingSystem.IsWindows()) then
            this.Skip <- "PowerPoint COM checks run only on Windows."

let private invoke (target: obj) (name: string) (flags: BindingFlags) (args: obj array) : obj =
    try
        target.GetType().InvokeMember(name, flags, null, target, args)
    with :? TargetInvocationException as error when not (isNull error.InnerException) ->
        ExceptionDispatchInfo.Capture(error.InnerException).Throw()
        Unchecked.defaultof<obj>

let private get (target: obj) (name: string) = invoke target name BindingFlags.GetProperty null
let private setProperty (target: obj) (name: string) (value: obj) =
    invoke target name BindingFlags.SetProperty [| value |] |> ignore
let private call (target: obj) (name: string) (args: obj array) =
    invoke target name BindingFlags.InvokeMethod args

let private release (value: obj) =
    if not (isNull value) && Marshal.IsComObject value then
        try Marshal.FinalReleaseComObject value |> ignore with _ -> ()

let private collectionCount (collection: obj) =
    try Convert.ToInt32(get collection "Count")
    finally release collection

type private PowerPointSession() =
    let appType = Type.GetTypeFromProgID powerpointProgId
    do
        if isNull appType then
            failwith "Desktop PowerPoint is not registered for COM (PowerPoint.Application). Install desktop PowerPoint and run from a non-elevated interactive desktop session."
    let existing =
        Process.GetProcessesByName("POWERPNT") |> Array.map (fun child -> child.Id) |> Set.ofArray
    let app =
        try Activator.CreateInstance appType
        with error ->
            failwithf "Could not start PowerPoint COM automation: %s" error.Message
    let started =
        Process.GetProcessesByName("POWERPNT")
        |> Array.filter (fun child -> not (existing.Contains child.Id))
        |> Array.map (fun child -> child.Id)
    do
        try setProperty app "DisplayAlerts" (box 1) with _ -> ()
        try setProperty app "AutomationSecurity" (box 3) with _ -> ()

    member _.Open(path: string, readOnly: bool) =
        let presentations = get app "Presentations"
        try
            call presentations "Open" [| box path; box (if readOnly then -1 else 0); box 0; box 0 |]
        finally
            release presentations

    member this.WithPresentation(path: string, readOnly: bool, action: obj -> unit) =
        let presentation = this.Open(path, readOnly)
        try
            action presentation
        finally
            try call presentation "Close" [||] |> ignore with _ -> ()
            release presentation

    interface IDisposable with
        member _.Dispose() =
            try
                if not (Array.isEmpty started) then
                    try call app "Quit" [||] |> ignore with _ -> ()
                release app
                for processId in started do
                    try
                        let child = Process.GetProcessById processId
                        if not (child.WaitForExit 3000) then
                            child.Kill(true)
                            child.WaitForExit 3000 |> ignore
                    with _ -> ()
                GC.Collect()
                GC.WaitForPendingFinalizers()
            with _ -> ()

let private slideCount (presentation: obj) =
    collectionCount (get presentation "Slides")

let private withSlide (presentation: obj) (index: int) (action: obj -> unit) =
    let slides = get presentation "Slides"
    let slide =
        try call slides "Item" [| box index |]
        finally release slides
    try action slide finally release slide

let private slideSize (presentation: obj) =
    let setup = get presentation "PageSetup"
    try
        Convert.ToDouble(get setup "SlideWidth"), Convert.ToDouble(get setup "SlideHeight")
    finally release setup

let private designCount (presentation: obj) =
    collectionCount (get presentation "Designs")

let private layoutCount (presentation: obj) =
    let master = get presentation "SlideMaster"
    try collectionCount (get master "CustomLayouts")
    finally release master

let private shapeNames (slide: obj) =
    let shapes = get slide "Shapes"
    try
        let count = Convert.ToInt32(get shapes "Count")
        [ for index in 1 .. count ->
              let shape = call shapes "Item" [| box index |]
              try Convert.ToString(get shape "Name")
              finally release shape ]
    finally release shapes

let private shape (slide: obj) (name: string) =
    let shapes = get slide "Shapes"
    try call shapes "Item" [| box name |]
    finally release shapes

let private textFrameText (shape: obj) =
    if Convert.ToInt32(get shape "HasTextFrame") = 0 then ""
    else
        let frame = get shape "TextFrame"
        try
            if Convert.ToInt32(get frame "HasText") = 0 then ""
            else
                let range = get frame "TextRange"
                try Convert.ToString(get range "Text")
                finally release range
        finally release frame

let private tableDimensions (shape: obj) =
    let table = get shape "Table"
    try
        let rows = get table "Rows"
        let rowCount = try Convert.ToInt32(get rows "Count") finally release rows
        let columns = get table "Columns"
        let columnCount = try Convert.ToInt32(get columns "Count") finally release columns
        rowCount, columnCount
    finally release table

let private cellShape (tableShape: obj) (row: int) (column: int) =
    let table = get tableShape "Table"
    try
        let cell = call table "Cell" [| box row; box column |]
        try get cell "Shape" finally release cell
    finally release table

let private textRuns (shape: obj) =
    let frame = get shape "TextFrame"
    try
        let range = get frame "TextRange"
        try
            let text = Convert.ToString(get range "Text")
            let runs = ResizeArray<string * string>()
            for index in 0 .. text.Length - 1 do
                let character = call range "Characters" [| box (index + 1); box 1 |]
                try
                    let font = get character "Font"
                    let name = try Convert.ToString(get font "Name") finally release font
                    let value = text.Substring(index, 1)
                    if runs.Count > 0 then
                        let previousText, previousFont = runs[runs.Count - 1]
                        if previousFont = name then runs[runs.Count - 1] <- (previousText + value, name)
                        else runs.Add(value, name)
                    else
                        runs.Add(value, name)
                finally release character
            runs |> Seq.toList
        finally release range
    finally release frame

type private AnimationEffect =
    { Name: string
      Exit: bool
      Trigger: int }

let private mainSequence (slide: obj) =
    let timeline = get slide "TimeLine"
    try
        let sequence = get timeline "MainSequence"
        try
            let count = Convert.ToInt32(get sequence "Count")
            [ for index in 1 .. count ->
                  let effect = call sequence "Item" [| box index |]
                  try
                      let target = get effect "Shape"
                      let name = try Convert.ToString(get target "Name") finally release target
                      let exit = Convert.ToInt32(get effect "Exit") <> 0
                      let timing = get effect "Timing"
                      let trigger =
                          try Convert.ToInt32(get timing "TriggerType") finally release timing
                      { Name = name; Exit = exit; Trigger = trigger }
                  finally release effect ]
        finally release sequence
    finally release timeline

let private exportPdf (presentation: obj) (path: string) =
    call presentation "SaveAs" [| box path; box 32 |] |> ignore
    if not (File.Exists path) then failwith $"PowerPoint did not create '{path}'."

[<PowerPointFact>]
[<Trait("Category", "PowerPoint")>]
let ``PowerPoint opens and exports the compiler tour`` () =
    use dir = new Workspace()
    let deck = compile dir compilerTourSource
    let pptx = dir.Path "compiler-tour.pptx"
    OpenXml.Export.write pptx (dir.Path "assets") deck
    let pdf = dir.Path "compiler-tour.pdf"

    use powerpoint = new PowerPointSession()
    powerpoint.WithPresentation(pptx, true, fun presentation ->
        Assert.Equal(12, slideCount presentation)
        let width, height = slideSize presentation
        Assert.InRange(width, Units.points deck.Canvas.Width - 0.1, Units.points deck.Canvas.Width + 0.1)
        Assert.InRange(height, Units.points deck.Canvas.Height - 0.1, Units.points deck.Canvas.Height + 0.1)
        Assert.Equal(1, designCount presentation)
        Assert.Equal(3, layoutCount presentation)

        withSlide presentation 2 (fun slide ->
            Assert.Contains("overview", shapeNames slide)
            let overview = shape slide "overview"
            try
                let text = textFrameText overview
                Assert.Contains("TSlides.Cli runs the pipeline", text)
                Assert.Contains("café keeps its accent", text)
                Assert.Contains("layout IR", text)
            finally release overview

            let number = shape slide "architecture/number"
            try Assert.Equal("2", textFrameText number)
            finally release number

            let table = shape slide "backends"
            try
                let rows, columns = tableDimensions table
                Assert.Equal(3, rows)
                Assert.Equal(3, columns)
                let cell = cellShape table 2 3
                try
                    let text = textFrameText cell
                    Assert.Contains("Positioned glyphs", text)
                    Assert.Contains("and vector assets", text)
                finally release cell
            finally release table)

        withSlide presentation 12 (fun slide ->
            let number = shape slide "verify/number"
            try Assert.Equal("12", textFrameText number)
            finally release number)

        exportPdf presentation pdf)

    let info = poppler "pdfinfo" [ "-f"; "1"; "-l"; "12"; pdf ]
    Assert.Matches(@"(?m)^Pages:[ \t]+12$", info)
    let sizes = Regex.Matches(info, @"(?m)^Page[ \t]+\d+[ \t]+size:[ \t]+([\d.]+) x ([\d.]+) pts")
    Assert.Equal(12, sizes.Count)
    let expectedWidth, expectedHeight = Units.points deck.Canvas.Width, Units.points deck.Canvas.Height
    for size in sizes do
        let dimension (index: int) = Double.Parse(size.Groups[index].Value, CultureInfo.InvariantCulture)
        Assert.InRange(dimension 1, expectedWidth - 0.1, expectedWidth + 0.1)
        Assert.InRange(dimension 2, expectedHeight - 0.1, expectedHeight + 0.1)

    let pageText page = poppler "pdftotext" [ "-f"; page; "-l"; page; "-layout"; pdf; "-" ]
    let second = pageText "2"
    Assert.Contains("Positioned glyphs", second)
    Assert.Matches(@"(?m)^[ \t]+and vector assets\b", second)
    Assert.Contains("From source to measured layout", second)
    Assert.Matches(@"(?m)^.*TSlides compiler[ \t]+2[ \t]*$", second)
    Assert.Matches(@"(?m)^.*TSlides compiler[ \t]+12[ \t]*$", pageText "12")

[<PowerPointFact>]
[<Trait("Category", "PowerPoint")>]
let ``PowerPoint keeps inline math editable with its fallback font`` () =
    use dir = new Workspace()
    let result = compile dir (fixture "inline-math.tslides.tex")
    let pptx = dir.Path "inline-math.pptx"
    OpenXml.Export.write pptx (dir.Path "assets") result
    let pdf = dir.Path "inline-math.pdf"

    use powerpoint = new PowerPointSession()
    powerpoint.WithPresentation(pptx, true, fun presentation ->
        Assert.Equal(1, slideCount presentation)
        withSlide presentation 1 (fun slide ->
            let mixed = shape slide "mixed"
            try
                let text = textFrameText mixed
                Assert.Contains("Before", text)
                Assert.Contains("≤", text)
                Assert.Contains("≠", text)
                Assert.Contains("∞", text)
                Assert.Contains("after.", text)
                Assert.Contains("This second line stays in the same text box.", text)
                let runs = textRuns mixed
                for symbol in [ "≤"; "≠"; "∞" ] do
                    Assert.Contains(runs, fun (runText, font) -> runText = symbol && font = "DejaVu Sans")
                Assert.Contains(runs, fun (runText, font) -> runText.Contains("Before") && font = "CMU Sans Serif")
            finally release mixed

            let table = shape slide "math-table"
            try
                let cell = cellShape table 2 1
                try
                    let text = textFrameText cell
                    Assert.Contains("If", text)
                    Assert.Contains("∈", text)
                    Assert.Contains("continue.", text)
                    let runs = textRuns cell
                    Assert.Contains(runs, fun (runText, font) -> runText = "∈" && font = "DejaVu Sans")
                finally release cell
            finally release table)

        exportPdf presentation pdf)

    let text = poppler "pdftotext" [ "-layout"; pdf; "-" ]
    for symbol in [ "≤"; "≠"; "∞"; "∈" ] do Assert.Contains(symbol, text)
    Assert.Contains("This second line stays in the same text box.", text)
    let fonts = poppler "pdffonts" [ pdf ]
    let fontRows =
        fonts.Split('\n', StringSplitOptions.RemoveEmptyEntries)
        |> Array.filter (fun line -> line.Contains("TrueType"))
    Assert.True(fontRows.Length >= 2, fonts)
    for row in fontRows do Assert.Matches(@"\byes\b", row)

[<PowerPointFact>]
[<Trait("Category", "PowerPoint")>]
let ``PowerPoint preserves click animations and renumbers live slide fields`` () =
    use dir = new Workspace()
    let result = compile dir (fixture "animated.tslides.tex")
    let pptx = dir.Path "animated.pptx"
    OpenXml.Export.write pptx (dir.Path "assets") result

    use powerpoint = new PowerPointSession()
    powerpoint.WithPresentation(pptx, true, fun presentation ->
        Assert.Equal(3, slideCount presentation)
        withSlide presentation 2 (fun slide ->
            let effects = mainSequence slide
            Assert.Equal(16, effects.Length)
            let entrance, exit = effects |> List.take 8, effects |> List.skip 8
            Assert.All(entrance, fun effect -> Assert.False effect.Exit)
            Assert.All(exit, fun effect -> Assert.True effect.Exit)
            // TriggerType 1 starts a click group; 2 runs with the previous effect.
            let clickStarts = effects |> List.filter (fun effect -> effect.Trigger = 1)
            Assert.Equal(2, clickStarts.Length)
            Assert.Equal("reveal", clickStarts[0].Name)
            Assert.False clickStarts[0].Exit
            Assert.Equal("reveal", clickStarts[1].Name)
            Assert.True clickStarts[1].Exit
            for index in [ 1 .. 7 ] @ [ 9 .. 15 ] do Assert.Equal(2, effects[index].Trigger)

            let entranceNames = entrance |> List.map _.Name |> Set.ofList
            Assert.Contains("reveal", entranceNames)
            Assert.Contains("reveal/title", entranceNames)
            Assert.Contains("same-click", entranceNames)
            Assert.DoesNotContain("exit-only", entranceNames)
            Assert.DoesNotContain("persistent", entranceNames)
            let exitNames = exit |> List.map _.Name |> Set.ofList
            Assert.Contains("reveal", exitNames)
            Assert.Contains("exit-only", exitNames)
            Assert.DoesNotContain("same-click", exitNames)
            Assert.DoesNotContain("persistent", exitNames)

            let number = shape slide "animated/number"
            try Assert.Equal("2", textFrameText number)
            finally release number))

    let copy = dir.Path "animated-copy.pptx"
    File.Copy(pptx, copy)
    let renumbered = dir.Path "animated-copy.pdf"
    powerpoint.WithPresentation(copy, false, fun presentation ->
        withSlide presentation 1 (fun slide ->
            let duplicate = call slide "Duplicate" [||]
            release duplicate)
        Assert.Equal(4, slideCount presentation)
        for index, shapeName in [ 3, "animated/number"; 4, "closing/number" ] do
            withSlide presentation index (fun slide ->
                let number = shape slide shapeName
                try Assert.Equal(string index, textFrameText number)
                finally release number)
        exportPdf presentation renumbered)

    let text = poppler "pdftotext" [ "-layout"; renumbered; "-" ]
    Assert.Matches(@"(?m)^.*Animation fixture[ \t]+3[ \t]*$", text)
    Assert.Matches(@"(?m)^.*Animation fixture[ \t]+4[ \t]*$", text)
