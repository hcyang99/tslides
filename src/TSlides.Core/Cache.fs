// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides

open System
open System.Collections.Generic
open System.Globalization
open System.IO
open System.Runtime.InteropServices
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Threading

type CacheDependency = { Path: string; Sha256: string }

type CachedAsset =
    { Version: int
      Key: string
      Asset: Asset
      Dependencies: CacheDependency array }

type CachedSlide =
    { Version: int
      Key: string
      Slide: Slide
      Assets: Asset array }

module Cache =
    let version = 1
    let private hex (bytes: byte array) = Convert.ToHexString(bytes).ToLowerInvariant()
    let hashText (value: string) = SHA256.HashData(Encoding.UTF8.GetBytes value) |> hex
    let hashFile path =
        use stream = File.OpenRead path
        SHA256.HashData stream |> hex
    let hashBytes (value: byte array) = SHA256.HashData value |> hex
    let combine values = String.concat "\u0000" values |> hashText

    let private normalizeRid (value: string) = value.Replace('_', '-').ToLowerInvariant()

    let private ridCompatible (rid: string) =
        let runtimeRid = normalizeRid RuntimeInformation.RuntimeIdentifier
        let rid = normalizeRid rid
        let osRid =
            if OperatingSystem.IsWindows() then "win"
            elif OperatingSystem.IsMacOS() then "osx"
            else "linux"
        let arch =
            match RuntimeInformation.ProcessArchitecture with
            | Architecture.X64 -> "x64"
            | Architecture.X86 -> "x86"
            | Architecture.Arm64 -> "arm64"
            | Architecture.Arm -> "arm"
            | architecture -> architecture.ToString().ToLowerInvariant()
        rid = runtimeRid
        || (osRid = "linux" && runtimeRid.Contains("musl") && rid = $"linux-musl-{arch}")
        || (osRid = "linux" && not (runtimeRid.Contains("musl")) && rid = $"linux-{arch}")
        || (osRid <> "linux" && rid = osRid)
        || (osRid <> "linux" && rid = $"{osRid}-{arch}")

    let private runtimeDependencyFiles root =
        let dependencies = Path.Combine(root, "tslides.deps.json")
        if not (File.Exists dependencies) then []
        else
            try
                use manifest = JsonDocument.Parse(File.ReadAllText dependencies)
                let target = manifest.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString()
                let groups = manifest.RootElement.GetProperty("targets").GetProperty(target)
                [ for group in groups.EnumerateObject() do
                      match group.Value.TryGetProperty "runtime" with
                      | true, files ->
                          for file in files.EnumerateObject() do yield Path.GetFileName file.Name
                      | _ -> ()
                      match group.Value.TryGetProperty "runtimeTargets" with
                      | true, files ->
                          for file in files.EnumerateObject() do
                              let asset = file.Value
                              match asset.TryGetProperty "assetType", asset.TryGetProperty "rid" with
                              | (true, assetType), (true, rid) when assetType.GetString() = "native" && ridCompatible (rid.GetString()) ->
                                  yield file.Name.Replace('/', Path.DirectorySeparatorChar)
                              | _ -> ()
                      | _ -> () ]
                |> List.distinct
                |> List.sort
            with _ -> []

    let private resolveLink (path: string) =
        try
            let target = FileInfo(path).ResolveLinkTarget(true)
            if isNull target then path else target.FullName
        with _ -> path

    let private fileEntry key (path: string) =
        try
            if File.Exists path then
                let target = resolveLink path
                let info = FileInfo(target)
                if info.Exists then key, Some target, $"{key}\t{target}\t{info.Length}\t{info.LastWriteTimeUtc.Ticks}"
                else key, None, $"{key}\tmissing"
            else key, None, $"{key}\tmissing"
        with _ -> key, None, $"{key}\tmissing"

    let private executableEntry key resolve =
        try
            let resolved = resolve ()
            let target = resolveLink resolved
            let info = FileInfo(target)
            if info.Exists then key, Some target, $"{key}\t{resolved}\t{target}\t{info.Length}\t{info.LastWriteTimeUtc.Ticks}"
            else key, None, $"{key}\t{resolved}\tmissing"
        with Toolchain.JobError _ -> key, None, $"{key}\tmissing"

    let private runtimeEntries () =
        let root = AppContext.BaseDirectory
        let fixedEntries =
            [ for relative in [ "tex/layout.tex"; "tex/measure.lua"; "tex/figure-preamble.tex"; "tslides.dll"; "tslides.deps.json" ] do
                  let key = relative.Replace('\\', '/')
                  let path = Path.Combine(root, relative)
                  yield fileEntry key path
              for relative in runtimeDependencyFiles root do
                  let key = relative.Replace('\\', '/')
                  let path = Path.Combine(root, relative)
                  yield fileEntry key path ]
        let discovered =
            if Directory.Exists root then
                Directory.EnumerateFiles(root, "TSlides.*.dll")
                |> Seq.sort
                |> Seq.map (fun path -> fileEntry (Path.GetFileName path) path)
                |> Seq.toList
            else []
        let tools =
            [ executableEntry "lualatex" (fun () -> Toolchain.resolveTool "lualatex")
              executableEntry "kpsewhich" (fun () -> Toolchain.resolveTool "kpsewhich")
              executableEntry "pdfinfo" (fun () -> Toolchain.resolveTool "pdfinfo")
              executableEntry "pdftocairo" (fun () -> Toolchain.resolveTool "pdftocairo") ]
        (fixedEntries @ discovered @ tools)
        |> List.distinctBy (fun (key, _, _) -> key)
        |> List.sortBy (fun (key, _, _) -> key)

    let runtimeMetadata () =
        runtimeEntries ()
        |> List.map (fun (_, _, descriptor) -> descriptor)
        |> combine

    type RuntimeFingerprint() =
        let gate = obj()
        let mutable cached : (string * string) option = None
        member _.Value =
            lock gate (fun () ->
                let entries = runtimeEntries ()
                let metadata = entries |> List.map (fun (_, _, descriptor) -> descriptor) |> combine
                match cached with
                | Some(previous, value) when previous = metadata -> value
                | _ ->
                    let parts =
                        [ for key, target, _ in entries do
                              let hash =
                                  match target with
                                  | Some path ->
                                      try hashFile path
                                      with _ -> "unreadable"
                                  | None -> "missing"
                              yield $"{key}:{hash}" ]
                    let value = combine parts
                    cached <- Some(metadata, value)
                    value)

    let runtime = RuntimeFingerprint()

    let cacheDirectory root = Path.Combine(root, ".tslides", "cache")
    let fontCacheDirectory root = Path.Combine(root, ".tslides", "tex-fonts-v1")
    let slideDirectory (cache: string) (key: string) = Path.Combine(cache, "slides", key.Substring(0, 2), key)
    let assetDirectory (cache: string) (key: string) = Path.Combine(cache, "assets", key.Substring(0, 2), key)

    let templateIdentity (template: ResolvedTemplate) =
        combine [ Json.serialize template.Style; Json.serialize template.FontRoles
                  Json.serialize (template.FontFiles |> Array.map fst) ]

    let assetKey (template: ResolvedTemplate) kind identity =
        combine [ string version; runtime.Value; templateIdentity template; kind; identity ]

    let figureAssetKey (template: ResolvedTemplate) sourceRoot (path: string) =
        let full = Path.GetFullPath path
        let extension = Path.GetExtension(full).ToLowerInvariant()
        let identity =
            if extension = ".tex" || extension = ".tikz" then sourceRoot + "\u0000" + full
            else
                try hashFile full
                with _ -> "missing\u0000" + full
        assetKey template "figure" (extension + "\u0000" + identity)

    let equationAssetKey (template: ResolvedTemplate) (size: float) (color: string) (body: string) =
        assetKey template "equation"
            (String.Join("\u0000", [ size.ToString("R", CultureInfo.InvariantCulture); color; body ]))

    let assetId (key: string) = "asset-" + key.Substring(0, 16)

    let private pathWithin root (path: string) =
        let root = Path.GetFullPath root
        let path = Path.GetFullPath path
        let relative = Path.GetRelativePath(root, path)
        if Path.IsPathRooted relative then false
        else
            let segments =
                relative.Split([| Path.DirectorySeparatorChar; Path.AltDirectorySeparatorChar |], StringSplitOptions.RemoveEmptyEntries)
            not (segments |> Array.contains "..")

    let sourceDependencies root scratch (fls: string) (source: string) =
        let mapped =
            if not (File.Exists fls) then Seq.empty
            else
                let lines = File.ReadAllLines fls
                let workingDirectory =
                    lines
                    |> Array.tryPick (fun line ->
                        if line.StartsWith("PWD ", StringComparison.Ordinal) then
                            let path = line.Substring 4
                            if Path.IsPathFullyQualified path then Some path else None
                        else None)
                    |> Option.defaultValue (Path.GetDirectoryName source)
                lines
                |> Seq.choose (fun line ->
                    if not (line.StartsWith("INPUT ", StringComparison.Ordinal)) then None
                    else
                        let input = line.Substring 6
                        try
                            let path = Path.GetFullPath(input, workingDirectory)
                            if not (pathWithin scratch path)
                               && (not (Path.IsPathRooted input) || pathWithin root path)
                               && File.Exists path then Some path
                            else None
                        with :? ArgumentException -> None)
        Seq.append (Seq.singleton (Path.GetFullPath source)) mapped
        |> Seq.distinct
        |> Seq.sort
        |> Seq.map (fun path -> { Path = path; Sha256 = hashFile path })
        |> Seq.toArray

    let private sourceFigures (source: DeckSource) =
        let rec content (items: Content list) = seq {
            for item in items do
                match item with
                | Block block ->
                    match block.Body with
                    | Figure(_, path, _) -> yield path
                    | Panel(_, _, _, children) -> yield! content children
                    | _ -> ()
                | Columns((_, left), (_, right)) ->
                    yield! content left
                    yield! content right
                | Gap _ -> ()
        }
        seq { for slide in source.Slides do yield! content slide.Content }

    let dependenciesValid (dependencies: CacheDependency array) =
        dependencies
        |> Array.forall (fun dependency ->
            try
                not (String.IsNullOrEmpty dependency.Path)
                && File.Exists dependency.Path && hashFile dependency.Path = dependency.Sha256
            with _ -> false)

    let dependencyFingerprint (dependencies: CacheDependency array) =
        dependencies
        |> Array.map (fun dependency ->
            let hash =
                try
                    if File.Exists dependency.Path then hashFile dependency.Path else "missing"
                with _ -> "missing"
            dependency.Path + "\u0000" + hash)
        |> combine

    let figureContentKey (key: string) dependencies =
        combine [ key; dependencyFingerprint dependencies ]

    let private assetFilesPresent directory (asset: Asset) =
        [ asset.Pdf; asset.Svg; asset.Png ]
        |> List.forall (fun name -> File.Exists(Path.Combine(directory, name)))

    let readAsset cache key =
        let directory = assetDirectory cache key
        let metadata = Path.Combine(directory, "asset.json")
        try
            if File.Exists metadata then
                let value = Json.read<CachedAsset> metadata
                if value.Version = version && value.Key = key
                   && dependenciesValid value.Dependencies
                   && assetFilesPresent directory value.Asset then Some value
                else None
            else None
        with _ -> None

    let readAssetDependencies cache key =
        try
            let metadata = Path.Combine(assetDirectory cache key, "asset.json")
            if File.Exists metadata then
                let value = Json.read<CachedAsset> metadata
                if value.Version = version && value.Key = key then Some value.Dependencies else None
            else None
        with _ -> None

    let private backgroundFigures template (source: DeckSource) =
        source.Slides
        |> Seq.map (TemplateBackgrounds.backgroundName template.Style)
        |> Seq.distinct
        |> Seq.collect (fun name ->
            (TemplateBackgrounds.background template.Style name).Artwork |> Seq.map (fun artwork -> artwork.Src))

    let buildInputs cache (template: ResolvedTemplate) (source: DeckSource) =
        let sourceRoot = Path.GetDirectoryName source.At.File
        Seq.append (sourceFigures source) (backgroundFigures template source)
        |> Seq.map Path.GetFullPath
        |> Seq.distinct
        |> Seq.collect (fun full ->
            let extension = Path.GetExtension(full).ToLowerInvariant()
            if extension = ".tikz" || extension = ".tex" then
                let key = figureAssetKey template sourceRoot full
                match readAssetDependencies cache key with
                | Some dependencies -> Seq.ofArray dependencies
                | None -> Seq.singleton { Path = ""; Sha256 = "missing-asset-metadata:" + key }
            else
                Seq.singleton { Path = full; Sha256 = hashFile full })
        |> Seq.distinctBy (fun dependency -> dependency.Path)
        |> Seq.sortBy (fun dependency -> dependency.Path)
        |> Seq.toArray

    let private locked key action =
        use mutex = new Mutex(false, "tslides-cache-" + hashText key)
        let acquired =
            try mutex.WaitOne(TimeSpan.FromSeconds 60.)
            with :? AbandonedMutexException -> true
        if acquired then
            try
                action()
                true
            finally mutex.ReleaseMutex()
        else false

    let writeAsset cache key (asset: Asset) sourceDirectory dependencies =
        let target = assetDirectory cache key
        Directory.CreateDirectory(Path.GetDirectoryName target) |> ignore
        locked key (fun () ->
            let staging = target + ".tmp-" + Guid.NewGuid().ToString("N")
            Directory.CreateDirectory staging |> ignore
            try
                for name in [ asset.Pdf; asset.Svg; asset.Png ] do
                    File.Copy(Path.Combine(sourceDirectory, name), Path.Combine(staging, name), true)
                Json.write (Path.Combine(staging, "asset.json"))
                    { Version = version; Key = key; Asset = asset; Dependencies = dependencies }
                if Directory.Exists target then Directory.Delete(target, true)
                Directory.Move(staging, target)
            finally
                if Directory.Exists staging then Directory.Delete(staging, true))

    let copyAsset cache key (asset: Asset) target =
        let source = assetDirectory cache key
        Directory.CreateDirectory target |> ignore
        for name in [ asset.Pdf; asset.Svg; asset.Png ] do
            File.Copy(Path.Combine(source, name), Path.Combine(target, name), true)

    let slideKey cache (template: ResolvedTemplate) (deckSource: DeckSource) (number: int) (slide: SlideSource) =
        let builder = StringBuilder()
        let add (value: obj) = builder.Append(value).Append('\u0000') |> ignore
        let rec inlineValue (value: Inline) =
            match value with
            | Text text -> add "t"; add text
            | Styled(name, children) ->
                add "s"; add name; add children.Length
                for child in children do inlineValue child
            | ForcedBreak -> add "br"
            | PreservedSpace -> add "sp"
            | Math(_, source, nodes) ->
                add "m"; add source
                let rec appendNode (value: MathNode<MathSymbol>) =
                    match value with
                    | MathSymbol symbol ->
                        add "y"; add symbol.Text; add symbol.Bold; add symbol.Italic
                        match symbol.Mono with Some value -> add value | None -> add "n"
                    | MathGroup children -> add "g"; for child in children do appendNode child
                    | MathScripts(nucleus, subscript, superscript) ->
                        add "x"; appendNode nucleus; add "sub"; for child in subscript do appendNode child
                        add "sup"; for child in superscript do appendNode child
                for child in nodes do appendNode child
        let figure path =
            let full = Path.GetFullPath(path)
            let extension = Path.GetExtension(full).ToLowerInvariant()
            if extension = ".tikz" || extension = ".tex" then
                let key = figureAssetKey template (Path.GetDirectoryName deckSource.At.File) full
                match readAssetDependencies cache key with
                | Some dependencies -> dependencyFingerprint dependencies
                | None -> combine [ "missing-asset-metadata"; key; Guid.NewGuid().ToString("N") ]
            else hashFile full
        let backgroundName = TemplateBackgrounds.backgroundName template.Style slide
        let rec content (value: Content) =
            match value with
            | Block value -> add "k"; block value
            | Columns((lw, left), (rw, right)) ->
                add "c"; add lw; for child in left do content child
                add "c"; add rw; for child in right do content child
            | Gap size -> add "gap"; add (string size)
        and block (value: Block) =
            add "b"; add value.Id
            match value.Body with
            | TextBox(mono, parts) -> add "text"; add mono; for part in parts do inlineValue part
            | List(numbered, items) ->
                add "list"; add numbered
                for item in items do add "item"; for part in item do inlineValue part
            | Panel(kind, variant, title, body) ->
                add "panel"; add (string kind); add (string variant)
                for part in title do inlineValue part
                for child in body do content child
            | Table(columns, dividers, caption, head, rows) ->
                add "table"
                for column in columns do add (string column)
                for divider in dividers do add divider
                caption |> Option.iter (fun parts -> add "caption"; for part in parts do inlineValue part)
                head |> Option.iter (fun cells ->
                    add "head"
                    for cell in cells do add "cell"; for part in cell do inlineValue part)
                for row in rows do
                    add "row"
                    for cell in row do add "cell"; for part in cell do inlineValue part
            | Figure(width, path, caption) ->
                add "figure"; add width; add (figure path)
                for part in caption do inlineValue part
            | Equation source -> add "equation"; add source
        add "version"; add version; add "runtime"; add runtime.Value
        add "template"; add (templateIdentity template)
        add "kind"; add (string slide.Kind)
        match slide.Background with Some name -> add "background"; add name | None -> add "background"; add ""
        match slide.Layout with Some name -> add "layout"; add name | None -> add "layout"; add ""
        add "effective-background"; add backgroundName
        let footerValue label (value: Inline list option) =
            match value with
            | None -> add label; add "inherit"
            | Some parts -> add label; add "override"; add parts.Length; for part in parts do inlineValue part
        footerValue "deck-footer-left" deckSource.FooterLeft
        footerValue "deck-footer-right" deckSource.FooterRight
        add "numbers"; add deckSource.Numbers
        deckSource.Title |> Option.iter (fun parts -> add "deck-title"; for part in parts do inlineValue part)
        deckSource.Subtitle |> Option.iter (fun parts -> add "subtitle"; for part in parts do inlineValue part)
        deckSource.Author |> Option.iter (fun parts -> add "author"; for part in parts do inlineValue part)
        for KeyValue(name, parts) in deckSource.Fields do
            add "field"; add name; for part in parts do inlineValue part
        for artwork in (TemplateBackgrounds.background template.Style backgroundName).Artwork do
            add "artwork"; add (figure artwork.Src); add artwork.Fit
        add "slide"; add slide.Id; add number
        footerValue "slide-footer-left" slide.FooterLeft
        footerValue "slide-footer-right" slide.FooterRight
        slide.Title |> Option.iter (fun parts -> add "title"; for part in parts do inlineValue part)
        for child in slide.Content do content child
        for click in slide.Clicks do
            add "click"; add click.Step
            for action in click.Actions do
                add (string action.Kind); add action.Target
        combine [builder.ToString()]

    let readSlide cache key =
        try
            let path = Path.Combine(slideDirectory cache key, "slide.json")
            if File.Exists path then
                let value = Json.read<CachedSlide> path
                if value.Version = version && value.Key = key then Some value else None
            else None
        with _ -> None

    let writeSlide cache key (slide: Slide) assets sourceDirectory =
        let target = slideDirectory cache key
        Directory.CreateDirectory(Path.GetDirectoryName target) |> ignore
        locked key (fun () ->
            let staging = target + ".tmp-" + Guid.NewGuid().ToString("N")
            Directory.CreateDirectory staging |> ignore
            try
                let assetDirectory = Path.Combine(staging, "assets")
                Directory.CreateDirectory assetDirectory |> ignore
                for asset in assets do
                    for name in [ asset.Pdf; asset.Svg; asset.Png ] do
                        File.Copy(Path.Combine(sourceDirectory, name), Path.Combine(assetDirectory, name), true)
                Json.write (Path.Combine(staging, "slide.json"))
                    { Version = version; Key = key; Slide = slide; Assets = assets }
                if Directory.Exists target then Directory.Delete(target, true)
                Directory.Move(staging, target)
            finally
                if Directory.Exists staging then Directory.Delete(staging, true))

    let copySlideAssets cache key assets target =
        let source = Path.Combine(slideDirectory cache key, "assets")
        Directory.CreateDirectory target |> ignore
        for asset in assets do
            for name in [ asset.Pdf; asset.Svg; asset.Png ] do
                File.Copy(Path.Combine(source, name), Path.Combine(target, name), true)
