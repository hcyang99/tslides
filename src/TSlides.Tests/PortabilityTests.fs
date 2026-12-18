// SPDX-License-Identifier: MIT OR Apache-2.0

module TSlides.Tests.PortabilityTests

open System
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open TSlides
open Xunit
open TSlides.Tests.TestSupport

let private runTSlides (dir: Workspace) (extra: string array) (environment: (string * string) list) =
    let start =
        ProcessStartInfo(cliExecutable, UseShellExecute = false,
                         RedirectStandardOutput = true, RedirectStandardError = true)
    for key, value in environment do start.Environment[key] <- value
    for argument in
        Array.append [| "build"; "--manifest"; dir.Path "tslides.json"; "--font-cache"; sharedFontCache |] extra do
        start.ArgumentList.Add argument
    use child = Process.Start start
    let stdout = child.StandardOutput.ReadToEndAsync()
    let stderr = child.StandardError.ReadToEndAsync()
    if not (child.WaitForExit 60000) then
        child.Kill(true)
        failwith "The slide build exceeded 60 seconds."
    child.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult()

let private fileHash path =
    use stream = File.OpenRead path
    SHA256.HashData stream |> Convert.ToHexString

[<Fact>]
let ``the PATH resolver reports missing tools clearly`` () =
    let name = "tslides-missing-tool-" + Guid.NewGuid().ToString("N")
    let error = Assert.Throws<Toolchain.JobError>(fun () -> Toolchain.resolveTool name |> ignore)
    Assert.Contains(name, error.Message)
    Assert.Contains("PATH", error.Message)
    let rooted = Path.Combine(Path.GetTempPath(), "tslides-missing-tool-" + Guid.NewGuid().ToString("N"))
    let error = Assert.Throws<Toolchain.JobError>(fun () -> Toolchain.resolveTool rooted |> ignore)
    Assert.Contains(rooted, error.Message)
    Assert.Contains("not found", error.Message)

[<Fact>]
let ``a build with missing tools reports the required tool instead of a child process failure`` () =
    use dir = new Workspace()
    dir.Write("talk.tslides.tex", source "\\textbox[id=body]{Text}") |> ignore
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    let empty = dir.Path "empty-bin"
    Directory.CreateDirectory empty |> ignore
    let code, _, stderr = runTSlides dir [| "--format"; "pdf" |] [ "PATH", empty ]
    Assert.Equal(1, code)
    Assert.Contains("lualatex", stderr)
    Assert.Contains("PATH", stderr)
    Assert.DoesNotContain("exited with status", stderr)

[<Fact>]
let ``an unchanged workspace does not invoke TeX or Poppler tools`` () =
    if not (OperatingSystem.IsWindows()) then
        use dir = new Workspace()
        dir.Write("talk.tslides.tex", source "\\textbox[id=body]{Unchanged}") |> ignore
        writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
        let toolDirectory = dir.Path "fake bin"
        Directory.CreateDirectory toolDirectory |> ignore
        let log = dir.Path "tool log.txt"
        let realTools =
            [ "lualatex"; "kpsewhich"; "pdfinfo"; "pdftocairo" ]
            |> List.map (fun name -> name, Toolchain.resolveTool name)
        for name, real in realTools do
            let wrapper = Path.Combine(toolDirectory, name)
            let escaped = real.Replace("\"", "\\\"")
            let escapedLog = log.Replace("'", "'\\''")
            let script =
                "#!/bin/sh\nprintf '%s\\n' '" + name + "' >> '" + escapedLog + "'\nexec \""
                + escaped + "\" \"$@\"\n"
            File.WriteAllText(wrapper, script)
            File.SetUnixFileMode(wrapper,
                UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute)
        let environment =
            [ "PATH", toolDirectory + string Path.PathSeparator + Environment.GetEnvironmentVariable "PATH" ]
        let first, _, firstError = runTSlides dir [| "--format"; "pdf" |] environment
        if first <> 0 then failwith firstError
        Assert.True(File.Exists log)
        let firstLog = File.ReadAllText log
        Assert.Contains("lualatex", firstLog)
        File.WriteAllText(log, "")
        let second, _, secondError = runTSlides dir [| "--format"; "pdf" |] environment
        if second <> 0 then failwith secondError
        Assert.Equal("", File.ReadAllText log)

[<Fact>]
let ``a previously built workspace fails clearly when a required tool disappears`` () =
    use dir = new Workspace()
    dir.Write("talk.tslides.tex", source "\\textbox[id=body]{Previously built}") |> ignore
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    let output = dir.Path "output/talk/talk.pdf"
    Assert.True(File.Exists output)
    let empty = dir.Path "empty-bin"
    Directory.CreateDirectory empty |> ignore
    let code, _, stderr = runTSlides dir [| "--format"; "pdf" |] [ "PATH", empty ]
    Assert.Equal(1, code)
    Assert.Contains("lualatex", stderr)
    Assert.Contains("PATH", stderr)
    Assert.True(File.Exists output)

[<Fact>]
let ``missing asset metadata cannot serve a stale slide after an included input changes`` () =
    use dir = new Workspace()
    Directory.CreateDirectory(dir.Path "fig") |> ignore
    dir.Write("fig/style.tex", "\\def\\boxcolor{red}\n") |> ignore
    dir.Write("fig/flow.tikz", "\\input{style.tex}\n\\begin{tikzpicture}\\fill[\\boxcolor] (0,0) rectangle (2,1);\\end{tikzpicture}\n") |> ignore
    dir.Write("talk.tslides.tex", """\begin{deck}
\title{Figures}
\begin{slide}[id=one]{Figure}
\image[id=flow,width=30]{fig/flow.tikz}{Flow}
\end{slide}
\end{deck}""") |> ignore
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    let png = dir.Path "output/talk/.tslides/png/slide-001.png"
    if not (File.Exists png) then failwith "Expected the generated PDF preview."
    let before = fileHash png
    let assets = Directory.GetFiles(dir.Path "output/.tslides/cache/assets", "asset.json", SearchOption.AllDirectories)
    Assert.NotEmpty assets
    for asset in assets do File.Delete asset
    dir.Write("fig/style.tex", "\\def\\boxcolor{blue}\n") |> ignore
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    Assert.NotEqual<string>(before, fileHash png)
    let metadata = Directory.GetFiles(dir.Path "output/.tslides/cache/assets", "asset.json", SearchOption.AllDirectories)
    Assert.Contains("style.tex", File.ReadAllText(Assert.Single metadata))

[<Fact>]
let ``asset paths reject traversal and symlink escapes`` () =
    use dir = new Workspace()
    Directory.CreateDirectory(dir.Path "sub") |> ignore
    dir.Write("outside.tikz", "\\begin{tikzpicture}\\end{tikzpicture}\n") |> ignore
    dir.Write("sub/outside.tikz", "\\begin{tikzpicture}\\end{tikzpicture}\n") |> ignore
    let literals = [ "../outside.tikz"; "sub/../outside.tikz"; "..\\outside.tikz"; "sub\\..\\outside.tikz"; "sub/..\\outside.tikz" ]
    for literal in literals do
        let file = dir.Write("bad.tslides.tex", source $"\\image[id=img]{{{literal}}}{{Caption}}")
        let diagnostic = caught (fun () -> Parser.read file)
        Assert.Equal("asset", diagnostic.Code)
        Assert.Equal("img", diagnostic.ElementId)

    if not (OperatingSystem.IsWindows()) then
        let deckDirectory = dir.Path "deck"
        Directory.CreateDirectory deckDirectory |> ignore
        let outside = dir.Path "outside-symlink.tikz"
        File.WriteAllText(outside, "\\begin{tikzpicture}\\end{tikzpicture}\n")
        let link = Path.Combine(deckDirectory, "link.tikz")
        File.CreateSymbolicLink(link, Path.GetRelativePath(deckDirectory, outside)) |> ignore
        let deck = dir.Write("deck/talk.tslides.tex", source "\\image[id=img]{link.tikz}{Caption}")
        let diagnostic = caught (fun () -> Parser.read deck)
        Assert.Equal("asset", diagnostic.Code)
        Assert.Equal("img", diagnostic.ElementId)

        let outsideDirectory = dir.Path "outside-figures"
        Directory.CreateDirectory outsideDirectory |> ignore
        File.WriteAllText(Path.Combine(outsideDirectory, "figure.tikz"), "\\begin{tikzpicture}\\end{tikzpicture}\n")
        let directoryLink = Path.Combine(deckDirectory, "figures")
        Directory.CreateSymbolicLink(directoryLink, outsideDirectory) |> ignore
        let deck = dir.Write("deck/talk.tslides.tex", source "\\image[id=img]{figures/figure.tikz}{Caption}")
        let diagnostic = caught (fun () -> Parser.read deck)
        Assert.Equal("asset", diagnostic.Code)
        Assert.Equal("img", diagnostic.ElementId)

[<Fact>]
let ``workspace paths with spaces and Unicode build and track figure inputs`` () =
    use dir = new Workspace()
    let figures = "tålk space/fig üres"
    Directory.CreateDirectory(dir.Path figures) |> ignore
    dir.Write(figures + "/stylé.tex", "\\def\\boxcolor{red}\n") |> ignore
    dir.Write(figures + "/flow chart.tikz",
              "\\input{stylé.tex}\n\\begin{tikzpicture}\\fill[\\boxcolor] (0,0) rectangle (2,1);\\end{tikzpicture}\n") |> ignore
    dir.Write("tålk space/my talk.tslides.tex",
              source "\\image[id=flow,width=30]{fig üres/flow chart.tikz}{Spaced figure}") |> ignore
    writeManifest dir "out späce" None [ "talk", "tålk space/my talk.tslides.tex" ]
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    let png = dir.Path "out späce/talk/.tslides/png/slide-001.png"
    Assert.True(File.Exists png)
    let before = fileHash png
    dir.Write(figures + "/stylé.tex", "\\def\\boxcolor{blue}\n") |> ignore
    Assert.Equal(0, cliBuild dir [| "--format"; "pdf" |])
    Assert.NotEqual<string>(before, fileHash png)

[<Fact>]
let ``font cache lives under the project output directory`` () =
    let root = Path.Combine(Path.GetTempPath(), "tslides-project")
    Assert.Equal(Path.Combine(root, ".tslides", "tex-fonts-v1"), Cache.fontCacheDirectory root)

[<Fact>]
let ``ambient tool environment does not leak into builds`` () =
    use dir = new Workspace()
    dir.Write("talk.tslides.tex", source "\\textbox[id=body]{Isolated}") |> ignore
    writeManifest dir "output" None [ "talk", "talk.tslides.tex" ]
    let hostile = dir.Path "hostile"
    Directory.CreateDirectory hostile |> ignore
    let environment =
        [ "PATH", Environment.GetEnvironmentVariable "PATH"
          "TEXMFCACHE", hostile
          "TEXINPUTS", hostile
          "LUA_PATH", Path.Combine(hostile, "?.lua")
          "FONTCONFIG_FILE", dir.Path "missing-fonts.conf"
          "XDG_CACHE_HOME", hostile ]
    let code, _, stderr = runTSlides dir [| "--format"; "pdf" |] environment
    Assert.True((code = 0), stderr)
    Assert.Empty(Directory.EnumerateFileSystemEntries hostile)

[<Fact>]
let ``private directories use owner-only permissions on Unix`` () =
    use dir = new Workspace()
    let path = dir.Path "private-dir"
    let info = Toolchain.createPrivateDirectory path
    Assert.True(Directory.Exists info.FullName)
    if not (OperatingSystem.IsWindows()) then
        let mode = int (File.GetUnixFileMode path)
        Assert.Equal(0, mode &&& 63)

