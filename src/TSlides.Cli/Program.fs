// SPDX-License-Identifier: MIT OR Apache-2.0

module TSlides.Cli

open System
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Text.Json.Nodes
open System.Threading
open TSlides

let private initUsage = """  tslides init [DIRECTORY] [--diagnostics json]
  Create a starter workspace in a new or empty directory (default: current directory)."""

let private validateUsage = "  tslides validate [--manifest FILE] [--diagnostics json]"

let private buildUsage = """  tslides build [DECK ...] [--manifest FILE] [--format FORMAT] [--rebuild]
                [--emit-ir] [--font-cache DIR] [--diagnostics json]
  Formats: pdf, pptx, pdf-no-animation. PNG previews are always written.
  If --format is omitted, pdf, pptx, and pdf-no-animation are built."""

let private usage = $"Usage:\n{initUsage}\n{validateUsage}\n{buildUsage}"
let private documentFormats = set [ "pdf"; "pptx"; "pdf-no-animation" ]

type private Options =
    { Command: string
      Directory: string option
      Manifest: string option
      Decks: string list
      Formats: Set<string>
      EmitIr: bool
      Rebuild: bool
      FontCache: string option }

exception private PublishRecovery of string

let private parse (args: string array) =
    if Array.isEmpty args || not (List.contains args[0] [ "init"; "validate"; "build" ]) then
        invalidArg "arguments" usage
    let command = args[0]
    let mutable options =
        { Command = command; Directory = None; Manifest = None; Decks = []; Formats = Set.empty
          EmitIr = false; Rebuild = false; FontCache = None }
    let rec consume = function
        | [] -> ()
        | "--manifest" :: path :: rest when command <> "init" ->
            options <- { options with Manifest = Some path }
            consume rest
        | "--diagnostics" :: "json" :: rest -> consume rest
        | "--format" :: format :: rest when command = "build" && documentFormats.Contains format ->
            options <- { options with Formats = Set.add format options.Formats }
            consume rest
        | "--format" :: format :: _ when command = "build" ->
            invalidArg "arguments" $"Unsupported document format '{format}'.\n{buildUsage}"
        | "--emit-ir" :: rest when command = "build" ->
            options <- { options with EmitIr = true }
            consume rest
        | "--rebuild" :: rest when command = "build" ->
            options <- { options with Rebuild = true }
            consume rest
        | "--font-cache" :: path :: rest when command = "build" ->
            if String.IsNullOrWhiteSpace path then
                invalidArg "arguments" "--font-cache requires a directory path."
            options <- { options with FontCache = Some path }
            consume rest
        | argument :: rest when command = "build" && not (argument.StartsWith("-", StringComparison.Ordinal)) ->
            options <- { options with Decks = options.Decks @ [ argument ] }
            consume rest
        | argument :: rest
            when command = "init" && options.Directory.IsNone && not (argument.StartsWith("-", StringComparison.Ordinal)) ->
            options <- { options with Directory = Some argument }
            consume rest
        | argument :: _ -> invalidArg "arguments" $"Unexpected or incomplete option '{argument}'.\n{usage}"
    consume (args |> Array.skip 1 |> Array.toList)
    options

let private move fromPath toPath =
    if Directory.Exists fromPath then Directory.Move(fromPath, toPath)
    else File.Move(fromPath, toPath)

type private PublishMode = ReplaceOutputs | RequireEmptyDirectory

let private requireEmptyDirectory directory stage =
    if Directory.EnumerateFileSystemEntries directory |> Seq.exists (fun path -> Some path <> stage) then
        invalidOp $"Directory '{directory}' is not empty. Choose an empty directory for tslides init."

let private publish mode stage output basename names =
    let key = SHA256.HashData(Encoding.UTF8.GetBytes(Path.Combine(output, basename))) |> Convert.ToHexString
    use mutex = new Mutex(false, "tslides-" + key)
    try mutex.WaitOne() |> ignore with :? AbandonedMutexException -> ()
    try
        if mode = RequireEmptyDirectory then requireEmptyDirectory output (Some stage)
        let restored = ResizeArray<string * string>()
        let installed = ResizeArray<string * string>()
        try
            for name, destination in names do
                let target = Path.Combine(output, destination)
                let current = Path.Combine(stage, name)
                if File.Exists target || Directory.Exists target then
                    if mode = RequireEmptyDirectory then
                        invalidOp $"Cannot initialize the workspace: '{target}' already exists."
                    let attributes = File.GetAttributes target
                    if attributes.HasFlag FileAttributes.ReparsePoint || Directory.Exists target <> Directory.Exists current then
                        invalidOp $"Output path '{target}' has an incompatible type."
                    let backup = Path.Combine(stage, "old-" + name)
                    move target backup
                    restored.Add(backup, target)
                move current target
                installed.Add(target, current)
        with error ->
            try
                for target, current in Seq.rev installed do move target current
                for backup, target in Seq.rev restored do move backup target
            with rollback ->
                raise (PublishRecovery $"Publishing failed: {error.Message}\nRollback failed: {rollback.Message}\nRecover previous outputs from '{stage}'.")
            reraise()
    finally
        mutex.ReleaseMutex()

let private initWorkspace output =
    let directory = Directory.CreateDirectory output
    if directory.Attributes.HasFlag FileAttributes.ReparsePoint then
        invalidOp $"Cannot initialize the workspace in a symbolic link: '{output}'."
    requireEmptyDirectory output None
    let stage = Path.Combine(output, ".tslides-init-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory stage |> ignore
    let mutable cleanup = true
    try
        try
            WorkspaceInit.stage stage
            let names =
                Directory.EnumerateFileSystemEntries stage
                |> Seq.map Path.GetFileName
                |> Seq.filter ((<>) Manifest.defaultName)
                |> Seq.toList
            let files = (names @ [ Manifest.defaultName ]) |> List.map (fun name -> name, name)
            publish RequireEmptyDirectory stage output Manifest.defaultName files
        with PublishRecovery _ ->
            cleanup <- false
            reraise()
    finally
        if cleanup then Directory.Delete(stage, true)
    printfn "Initialized a TSlides workspace in %s." output
    printfn "From that directory, run 'tslides validate' or 'tslides build'."

let private formats (options: Options) =
    if options.Formats.IsEmpty then documentFormats else options.Formats

let private selectedDecks (manifest: Manifest) (options: Options) =
    if List.isEmpty options.Decks then manifest.Decks
    else
        options.Decks |> List.map (fun name ->
            match manifest.Decks |> Array.tryFind (fun deck -> deck.Name = name) with
            | Some deck -> deck
            | None ->
                Diagnostics.fail "manifest" { File = manifest.File; Line = 1; Column = 1 } "workspace"
                    $"Deck '{name}' is not listed in '{manifest.File}'.") |> Array.ofList

let private deckTemplate (manifest: Manifest) (deck: DeckSpec) =
    Templates.load (Manifest.templatePath manifest deck)

let private writeIr (directory: string) (name: string) (deck: Deck) (assets: string) =
    let prefix = Path.GetFileName assets
    let relative file = prefix + "/" + file
    let value =
        { deck with
            Fonts = deck.Fonts |> Array.map (fun font -> { font with File = relative font.File })
            Assets = deck.Assets |> Array.map (fun asset ->
                { asset with Pdf = relative asset.Pdf; Svg = relative asset.Svg; Png = relative asset.Png }) }
    Json.write (Path.Combine(directory, name + ".ir.json")) value


let private outputFiles (root: string) (names: string list) : (string * string) array =
    names
    |> List.collect (fun name ->
        let path = Path.Combine(root, name)
        if File.Exists path then [ name, Cache.hashFile path ]
        elif Directory.Exists path then
            Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
            |> Seq.map (fun file ->
                let relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')
                relative, Cache.hashFile file)
            |> Seq.toList
        else [])
    |> Seq.sortBy fst
    |> Array.ofSeq

let private statePath (output: string) =
    Path.Combine(output, ".tslides", "build.json")

let private stateVersion = 1

let private stateMatches (output: string) key =
    try
        let path = statePath output
        if not (File.Exists path) then false
        else
            let root = JsonNode.Parse(File.ReadAllText path)
            let version = root["version"].GetValue<int>()
            let storedKey = root["key"].GetValue<string>()
            let stored =
                root["files"].AsArray()
                |> Seq.map (fun node -> node["path"].GetValue<string>(), node["sha256"].GetValue<string>())
                |> Array.ofSeq
            let inputs =
                root["inputs"].AsArray()
                |> Seq.map (fun node -> node["path"].GetValue<string>(), node["sha256"].GetValue<string>())
                |> Array.ofSeq
            version = stateVersion && storedKey = key
            && inputs |> Array.forall (fun (path, sha256) ->
                not (String.IsNullOrEmpty path)
                && File.Exists path && Cache.hashFile path = sha256)
            && stored |> Array.forall (fun (relative, sha256) ->
                let path = Path.Combine(output, relative.Replace('/', Path.DirectorySeparatorChar))
                File.Exists path && Cache.hashFile path = sha256)
    with _ -> false

let private writeState (output: string) key names (inputs: CacheDependency array) =
    let root = JsonObject()
    root["version"] <- JsonValue.Create(stateVersion)
    root["key"] <- JsonValue.Create(key: string)
    let inputNodes = JsonArray()
    for dependency in inputs do
        let node = JsonObject()
        node["path"] <- JsonValue.Create(dependency.Path: string)
        node["sha256"] <- JsonValue.Create(dependency.Sha256: string)
        inputNodes.Add node
    root["inputs"] <- inputNodes
    let files = JsonArray()
    for path, sha256 in outputFiles output names do
        let file = JsonObject()
        file["path"] <- JsonValue.Create(path: string)
        file["sha256"] <- JsonValue.Create(sha256: string)
        files.Add file
    root["files"] <- files
    let path = statePath output
    Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
    File.WriteAllText(path, root.ToJsonString(JsonSerializerOptions(WriteIndented = true)))

let private buildKey (source: DeckSource) (template: ResolvedTemplate) (formats: Set<string>) emitIr runtime =
    Cache.combine
        [ "build-v1"
          string Cache.version
          source.At.File
          Cache.hashFile source.At.File
          Cache.templateIdentity template
          String.Join(",", formats |> Set.toList |> List.sort)
          string emitIr
          runtime ]

let private buildDeck (manifest: Manifest) (options: Options) (deck: DeckSpec) =
    let name = deck.Name
    let output = Manifest.outputRoot manifest deck
    let cache = Cache.cacheDirectory manifest.OutDir
    let fontCache =
        match options.FontCache with
        | Some path -> Path.GetFullPath path
        | None -> Cache.fontCacheDirectory manifest.OutDir
    let source = Parser.read deck.Source
    let template = deckTemplate manifest deck
    let formats = formats options
    let state = Path.Combine(output, ".tslides")
    let pngName = "png"
    let documents =
        [ if formats.Contains "pdf" then name + ".pdf"
          if formats.Contains "pptx" then name + ".pptx"
          if formats.Contains "pdf-no-animation" then name + ".NoAnimation.pdf" ]
    let publishFiles =
        (documents |> List.map (fun file -> file, file)) @ [ pngName, Path.Combine(".tslides", pngName) ]
    let outputNames = publishFiles |> List.map snd
    let key = buildKey source template formats options.EmitIr (Cache.runtimeMetadata ())
    let irPresent =
        not options.EmitIr
        || (File.Exists(Path.Combine(state, name + ".ir.json"))
            && Directory.Exists(Path.Combine(state, name + ".assets")))
    let emitOutputs () =
        for fileName in outputNames do printfn "%s" (Path.Combine(output, fileName))
    if not options.Rebuild && irPresent && stateMatches output key then
        emitOutputs ()
    else
        let stage = Path.Combine(state, "staging", Guid.NewGuid().ToString("N"))
        let media = Path.Combine(stage, name + ".assets")
        Directory.CreateDirectory media |> ignore
        let mutable cleanup = true
        try
            try
                let compiled =
                    Build.compileWithCache template (Path.Combine(stage, "scratch")) media cache (Some fontCache)
                        options.Rebuild source
                let filename extension = name + "." + extension
                let path file = Path.Combine(stage, file)
                let pdfName = filename "pdf"
                let pptxName = filename "pptx"
                let staticPdfName = name + ".NoAnimation.pdf"
                let pdf = if formats.Contains "pdf" then Some(path pdfName) else None
                let staticPdf = if formats.Contains "pdf-no-animation" then Some(path staticPdfName) else None
                Skia.Export.write compiled media pdf (Some(path pngName))
                if staticPdf.IsSome then Skia.Export.writeNoAnimation compiled media staticPdf None
                if formats.Contains "pptx" then OpenXml.Export.write (path pptxName) media compiled
                publish ReplaceOutputs stage output name publishFiles
                if options.EmitIr then
                    let hidden = Path.Combine(state, name + ".assets")
                    if Directory.Exists hidden then Directory.Delete(hidden, true)
                    Directory.CreateDirectory state |> ignore
                    move media hidden
                    writeIr state name compiled hidden
                let inputs = Cache.buildInputs cache template source
                writeState output key outputNames inputs
                emitOutputs ()
            with PublishRecovery _ ->
                cleanup <- false
                reraise()
        finally
            if cleanup && Directory.Exists stage then Directory.Delete(stage, true)

let private run (options: Options) =
    let manifest = Manifest.load options.Manifest
    let decks = selectedDecks manifest options
    if options.Command = "validate" then
        for deck in decks do
            let source = Parser.read deck.Source
            let template = deckTemplate manifest deck
            Templates.validateDeck template source
        printfn "%s: valid (%i %s)" manifest.File decks.Length (if decks.Length = 1 then "deck" else "decks")
    else
        for deck in decks do buildDeck manifest options deck

[<EntryPoint>]
let main args =
    let json = args |> Array.pairwise |> Array.contains ("--diagnostics", "json")
    let report (diagnostic: Diagnostic) =
        if json then eprintfn "%s" (Json.serialize [| diagnostic |])
        else
            let at = diagnostic.Location
            eprintfn "%s:%i:%i: %s [%s]: %s" at.File at.Line at.Column diagnostic.Code diagnostic.ElementId diagnostic.Message
    match args with
    | [| "--help" |] | [| "-h" |] ->
        printfn "%s" usage
        0
    | [| "init"; ("--help" | "-h") |] ->
        printfn "Usage:\n%s" initUsage
        0
    | [| "build"; ("--help" | "-h") |] ->
        printfn "Usage:\n%s" buildUsage
        0
    | [| "validate"; ("--help" | "-h") |] ->
        printfn "Usage:\n%s" validateUsage
        0
    | _ ->
        let mutable file = "<command line>"
        let code = if Array.tryHead args = Some "init" then "init" else "build"
        try
            let options = parse args
            if options.Command = "init" then
                file <- options.Directory |> Option.defaultValue "." |> Path.GetFullPath |> Path.TrimEndingDirectorySeparator
                initWorkspace file
            else
                file <- defaultArg options.Manifest Manifest.defaultName
                run options
            0
        with
        | SlideError diagnostic -> report diagnostic; 1
        | error ->
            report { Code = code; Message = error.Message; Location = { File = file; Line = 1; Column = 1 }
                     ElementId = if code = "init" then "workspace" else "deck" }
            1
