// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides

open System
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open System.Text.RegularExpressions

type DeckSpec =
    { Name: string
      Source: string
      Template: string option
      OutDir: string option }

type Manifest =
    { File: string
      Root: string
      OutDir: string
      Template: string option
      Decks: DeckSpec array }

module Manifest =
    let defaultName = "tslides.json"
    let version = 1

    let private fail file message =
        Diagnostics.fail "manifest" { File = file; Line = 1; Column = 1 } "workspace" message

    let private relative file name (value: string) =
        if String.IsNullOrWhiteSpace value then fail file $"'{name}' cannot be blank."
        if Path.IsPathRooted value then fail file $"'{name}' must be a relative path."
        try Path.GetFullPath(value, Path.GetDirectoryName file)
        with
        | :? ArgumentException as error -> fail file $"'{name}' is not a valid path: {error.Message}"
        | :? NotSupportedException as error -> fail file $"'{name}' is not a valid path: {error.Message}"

    let private requiredString file (property: string) (node: JsonObject) =
        match node[property] with
        | :? JsonValue as value ->
            match value.TryGetValue<string>() with
            | true, text -> text
            | _ -> fail file $"'{property}' must be a string."
        | null -> fail file $"'{property}' is required."
        | _ -> fail file $"'{property}' must be a string."

    let private optionalString file (property: string) (node: JsonObject) =
        match node[property] with
        | null -> None
        | :? JsonValue as value ->
            match value.TryGetValue<string>() with
            | true, text -> Some text
            | _ -> fail file $"'{property}' must be a string."
        | _ -> fail file $"'{property}' must be a string."

    let private checkProperties file allowed (node: JsonObject) =
        for KeyValue(name, _) in node do
            if not (Set.contains name allowed) then fail file $"Unknown property '{name}'."

    let private objectOf file property (node: JsonNode) =
        match node with
        | :? JsonObject as value -> value
        | _ -> fail file $"'{property}' must be an object."

    let private stringArray file property (node: JsonNode) =
        match node with
        | :? JsonArray as values ->
            values |> Seq.mapi (fun index value ->
                match value with
                | :? JsonValue as item ->
                    match item.TryGetValue<string>() with
                    | true, text -> text
                    | _ -> fail file $"'{property}[{index}]' must be a string."
                | _ -> fail file $"'{property}[{index}]' must be a string.") |> Array.ofSeq
        | _ -> fail file $"'{property}' must be an array."

    let private validateName file (name: string) =
        if not (Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9_-]*\z")) then
            fail file $"Deck name '{name}' must start with a letter or digit and contain only letters, digits, '-' or '_'. Leading dots are not allowed."

    let load path =
        let file = Path.GetFullPath(defaultArg path defaultName)
        if not (File.Exists file) then
            let hint =
                match path with
                | None -> "Run 'tslides init' in an empty directory, create tslides.json, or pass --manifest FILE."
                | Some _ -> "Check the path passed to --manifest."
            Diagnostics.fail "manifest" { File = file; Line = 1; Column = 1 } "workspace"
                $"Manifest '{file}' was not found. {hint}"
        let invalidJson (error: JsonException) =
            let line, column =
                match error.LineNumber, error.BytePositionInLine with
                | line, column when line.HasValue && column.HasValue ->
                    int line.Value + 1, int column.Value + 1
                | _ -> 1, 1
            Diagnostics.fail "manifest" { File = file; Line = line; Column = column } "workspace" error.Message
        let root =
            try
                match JsonNode.Parse(File.ReadAllText file) with
                | :? JsonObject as value -> value
                | _ -> fail file "The manifest must be a JSON object."
            with
            | :? JsonException as error -> invalidJson error
            | :? IOException as error -> fail file error.Message
            | :? UnauthorizedAccessException as error -> fail file error.Message
        checkProperties file (set [ "$schema"; "version"; "template"; "outDir"; "decks" ]) root
        match root["$schema"] with
        | null -> ()
        | :? JsonValue as value ->
            match value.TryGetValue<string>() with
            | true, text when not (String.IsNullOrWhiteSpace text) -> ()
            | _ -> fail file "'$schema' must be a nonblank string."
        | _ -> fail file "'$schema' must be a nonblank string."
        let actualVersion =
            match root["version"] with
            | :? JsonValue as value ->
                match value.TryGetValue<int>() with
                | true, number -> number
                | _ -> fail file "'version' must be an integer."
            | null -> fail file "'version' is required."
            | _ -> fail file "'version' must be an integer."
        if actualVersion <> version then fail file $"Unsupported manifest version {actualVersion}; expected {version}."
        let workspaceOut =
            optionalString file "outDir" root
            |> Option.defaultValue "build"
            |> relative file "outDir"
        if String.IsNullOrWhiteSpace(Path.GetFileName(Path.TrimEndingDirectorySeparator workspaceOut)) then
            fail file "'outDir' must name an output directory."
        let workspaceTemplate =
            optionalString file "template" root |> Option.map (relative file "template")
        workspaceTemplate |> Option.iter (fun value ->
            if not (File.Exists value) then fail file $"Template '{value}' was not found." )
        let decks =
            match root["decks"] with
            | :? JsonArray as items ->
                items |> Seq.mapi (fun index item ->
                    let node = objectOf file $"decks[{index}]" item
                    checkProperties file (set [ "name"; "source"; "template"; "outDir" ]) node
                    let name = requiredString file "name" node
                    validateName file name
                    let source = requiredString file "source" node |> relative file $"decks[{index}].source"
                    if not (File.Exists source) then
                        fail file $"Deck '{name}' source '{source}' was not found."
                    let template =
                        optionalString file "template" node
                        |> Option.map (relative file $"decks[{index}].template")
                    template |> Option.iter (fun value ->
                        if not (File.Exists value) then
                            fail file $"Deck '{name}' template '{value}' was not found.")
                    let deckOut =
                        optionalString file "outDir" node
                        |> Option.map (relative file $"decks[{index}].outDir")
                    deckOut |> Option.iter (fun value ->
                        if String.IsNullOrWhiteSpace(Path.GetFileName(Path.TrimEndingDirectorySeparator value)) then
                            fail file $"Deck '{name}' outDir must name a directory.")
                    { Name = name; Source = source; Template = template; OutDir = deckOut }) |> Array.ofSeq
            | null -> fail file "'decks' is required."
            | _ -> fail file "'decks' must be an array."
        if Array.isEmpty decks then fail file "'decks' must contain at least one deck."
        let duplicateName =
            decks |> Array.countBy (fun deck -> deck.Name.ToLowerInvariant()) |> Array.tryFind (fun (_, count) -> count > 1)
        match duplicateName with
        | Some(name, _) -> fail file $"Deck name '{name}' is used more than once."
        | None -> ()
        let outputRoot (deck: DeckSpec) = defaultArg deck.OutDir workspaceOut
        let outputs = decks |> Array.map (fun deck -> Path.Combine(outputRoot deck, deck.Name)) |> Array.map Path.GetFullPath
        let duplicateOutput =
            outputs |> Array.countBy (fun path -> if OperatingSystem.IsWindows() then path.ToLowerInvariant() else path)
            |> Array.tryFind (fun (_, count) -> count > 1)
        match duplicateOutput with
        | Some(path, _) -> fail file $"More than one deck publishes to '{path}'."
        | None -> ()
        { File = file
          Root = defaultArg (Option.ofObj (Path.GetDirectoryName file)) "."
          OutDir = workspaceOut
          Template = workspaceTemplate
          Decks = decks }

    let outputRoot (manifest: Manifest) (deck: DeckSpec) =
        Path.Combine(defaultArg deck.OutDir manifest.OutDir, deck.Name)
        |> Path.GetFullPath

    let templatePath (manifest: Manifest) (deck: DeckSpec) : string option =
        match deck.Template with Some value -> Some value | None -> manifest.Template
