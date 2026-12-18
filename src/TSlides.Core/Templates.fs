// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open System.Text.Json.Serialization
open System.Text.RegularExpressions

module Templates =
    let private defaultDirectory = Path.Combine(AppContext.BaseDirectory, "templates", "default")

    let canvas (template: SlideTemplate) =
        { X = 0; Y = 0
          Width = Units.fromPoints (template.Canvas.WidthMm * 72. / 25.4)
          Height = Units.fromPoints (template.Canvas.HeightMm * 72. / 25.4) }

    let panel (template: SlideTemplate) = function
        | Info -> template.Colors["infoHeader"], template.Colors["infoFill"]
        | Example -> template.Colors["exampleHeader"], template.Colors["exampleFill"]
        | Alert -> template.Colors["alertHeader"], template.Colors["alertFill"]

    let figurePalette (template: SlideTemplate) =
        template.FigureColors
        |> Map.fold (fun palette name color -> Map.add name color palette) template.Colors
        |> Map.add "coral" template.FigureColors["Coral"]

    let slot (template: SlideTemplate) opening role =
        let colors, sizes = template.Colors, template.Text
        let color, alignment, size =
            match role with
            | Title when opening -> colors["deckTitle"], Left, sizes.OpeningTitle
            | Title -> colors["slideTitle"], Left, sizes.SlideTitle
            | Subtitle -> colors["muted"], Left, sizes.Subtitle
            | Author -> colors["ink"], Left, sizes.Author
            | Footer -> colors["muted"], Left, sizes.Footer
            | FooterRight -> colors["muted"], Right, sizes.Footer
            | SlideNumber -> colors["slideNumber"], Right, sizes.Footer
        {| Color = color; Alignment = alignment; Size = size
           Style = { Style.plain with Bold = opening && role = Title } |}

    let private options =
        JsonSerializerOptions(PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                              UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                              RespectRequiredConstructorParameters = true)

    let private read path =
        match JsonNode.Parse(File.ReadAllText path) with
        | :? JsonObject as root -> root
        | _ -> raise (JsonException "Expected a JSON object.")

    let rec private merge prefix (target: JsonObject) (overrides: JsonObject) =
        for KeyValue(key, value) in overrides do
            let property = prefix + key
            match target[key], value with
            | _, null -> raise (JsonException $"'{property}' cannot be null.")
            | (:? JsonObject as section), (:? JsonObject as changes) -> merge (property + ".") section changes
            | _ -> target[key] <- value.DeepClone()

    let private layoutNamePattern = Regex(@"\A[a-z][a-z0-9-]*\z", RegexOptions.CultureInvariant)
    let private artworkExtensions = set [ ".svg"; ".pdf"; ".png"; ".jpg"; ".jpeg" ]

    let private jsonObject name (node: JsonNode) =
        match node with
        | :? JsonObject as value -> value
        | _ -> raise (JsonException $"'{name}' must be an object.")

    let private jsonArray name (node: JsonNode) =
        match node with
        | :? JsonArray as value -> value
        | _ -> raise (JsonException $"'{name}' must be an array.")

    let private jsonString name (node: JsonNode) =
        match node with
        | :? JsonValue as value ->
            match value.TryGetValue<string>() with
            | true, text -> text
            | _ -> raise (JsonException $"'{name}' must be a string.")
        | _ -> raise (JsonException $"'{name}' must be a string.")

    let private jsonNumber name (node: JsonNode) =
        match node with
        | :? JsonValue as value ->
            match value.TryGetValue<double>() with
            | true, number when Double.IsFinite number -> number
            | _ -> raise (JsonException $"'{name}' must be a number.")
        | _ -> raise (JsonException $"'{name}' must be a number.")

    let private jsonBool name (node: JsonNode) =
        match node with
        | :? JsonValue as value ->
            match value.TryGetValue<bool>() with
            | true, flag -> flag
            | _ -> raise (JsonException $"'{name}' must be true or false.")
        | _ -> raise (JsonException $"'{name}' must be true or false.")

    let private numberArray (values: float seq) =
        let array = JsonArray()
        for value in values do array.Add(JsonValue.Create(value: float))
        array

    let private validateRect name (node: JsonNode) =
        let values = jsonArray name node
        if values.Count <> 4 then raise (JsonException $"'{name}' must contain [x, y, width, height].")
        let numbers =
            values |> Seq.mapi (fun index value -> jsonNumber $"{name}[{index}]" value) |> Seq.toArray
        if numbers[2] <= 0. || numbers[3] <= 0. then
            raise (JsonException $"'{name}' must have a positive width and height.")
        numbers

    let private ensureObject (name: string) (root: JsonObject) : JsonObject =
        match root[name] :> obj with
        | null ->
            let value = JsonObject()
            root[name] <- value
            value
        | :? JsonObject as value -> value
        | _ -> raise (JsonException $"'{name}' must be an object.")

    let private ensureLayoutsObject (root: JsonObject) = ensureObject "layouts" root
    let private ensureBackgroundsObject (root: JsonObject) = ensureObject "backgrounds" root
    let private ensureFootersObject (root: JsonObject) = ensureObject "footers" root

    let private normalizeFooters (root: JsonObject) =
        let footers = ensureFootersObject root
        for side in [ "left"; "right" ] do
            if not (footers.ContainsKey side) then footers[side] <- JsonValue.Create ""
            jsonString $"footers.{side}" footers[side] |> ignore

    let private resolveBackgroundSources (root: JsonObject) (baseDirectory: string) =
        let backgrounds = ensureBackgroundsObject root
        for KeyValue(name, node) in backgrounds do
            let background = jsonObject $"backgrounds.{name}" node
            match background["artwork"] with
            | null -> ()
            | :? JsonArray as items ->
                items |> Seq.iteri (fun index item ->
                    let item = jsonObject $"backgrounds.{name}.artwork[{index}]" item
                    let src =
                        match item["src"] with
                        | null -> raise (JsonException $"backgrounds.{name}.artwork[{index}].src is required.")
                        | value -> jsonString $"backgrounds.{name}.artwork[{index}].src" value
                    if String.IsNullOrWhiteSpace src then
                        raise (JsonException $"backgrounds.{name}.artwork[{index}].src cannot be blank.")
                    let full = Path.GetFullPath(src, baseDirectory)
                    item["src"] <- JsonValue.Create full)
            | _ -> raise (JsonException $"'backgrounds.{name}.artwork' must be an array.")

    let private normalizeBackgrounds (root: JsonObject) =
        let colors = jsonObject "colors" root["colors"]
        let ink = jsonString "colors.ink" colors["ink"]
        let fallbackBackground = jsonString "colors.background" colors["background"]
        let canvas = jsonObject "canvas" root["canvas"]
        let width = jsonNumber "canvas.widthMm" canvas["widthMm"]
        let height = jsonNumber "canvas.heightMm" canvas["heightMm"]
        let backgrounds = ensureBackgroundsObject root
        let layouts = ensureLayoutsObject root
        let colorPattern = Regex(@"\A[0-9A-Fa-f]{6}\z", RegexOptions.CultureInvariant)
        let checkColor name (value: string) =
            if not (colorPattern.IsMatch value) then
                raise (JsonException $"'{name}' must be six hexadecimal digits.")
        let fieldPattern = Regex(@"\A[a-z][a-z0-9-]*\z", RegexOptions.CultureInvariant)
        if not (backgrounds.ContainsKey "default") then
            let value = JsonObject()
            value["backgroundColor"] <- JsonValue.Create(fallbackBackground: string)
            value["artwork"] <- JsonArray()
            backgrounds["default"] <- value
        for KeyValue(name, node) in backgrounds do
            if not (layoutNamePattern.IsMatch name) then
                raise (JsonException $"Invalid background name '{name}'; use [a-z][a-z0-9-]*.")
            if name = "none" then
                raise (JsonException "Background name 'none' is reserved for disabling background artwork.")
            let background = jsonObject $"backgrounds.{name}" node
            if not (background.ContainsKey "backgroundColor") then
                background["backgroundColor"] <- JsonValue.Create fallbackBackground
            let color = jsonString $"backgrounds.{name}.backgroundColor" background["backgroundColor"]
            checkColor $"backgrounds.{name}.backgroundColor" color
            background["backgroundColor"] <- JsonValue.Create(color.ToUpperInvariant())
            match background["artwork"] with
            | null -> background["artwork"] <- (JsonArray() :> JsonNode)
            | :? JsonArray as artwork ->
                artwork |> Seq.iteri (fun index itemNode ->
                    let prefix = $"backgrounds.{name}.artwork[{index}]"
                    let item = jsonObject prefix itemNode
                    let src =
                        match item["src"] with
                        | null -> raise (JsonException $"{prefix}.src is required.")
                        | value -> jsonString $"{prefix}.src" value
                    if not (artworkExtensions.Contains (Path.GetExtension(src).ToLowerInvariant())) then
                        raise (JsonException $"{prefix}.src: expected rendered artwork (PDF, SVG, PNG, or JPEG). Render .tex or .tikz files before using them in a template.")
                    if not (File.Exists src) then
                        raise (JsonException $"{prefix}.src: artwork '{src}' was not found.")
                    let hasRect = item.ContainsKey "rectMm"
                    if not hasRect then
                        item["rectMm"] <- numberArray [ 0.; 0.; width; height ]
                    else
                        validateRect $"{prefix}.rectMm" item["rectMm"] |> ignore
                    if not (item.ContainsKey "fit") then
                        item["fit"] <- JsonValue.Create(if hasRect then "contain" else "cover")
                    match jsonString $"{prefix}.fit" item["fit"] with
                    | "cover" | "contain" -> ()
                    | _ -> raise (JsonException $"'{prefix}.fit' must be 'cover' or 'contain'."))
            | _ -> raise (JsonException $"'backgrounds.{name}.artwork' must be an array.")
        for KeyValue(name, node) in layouts do
            if not (layoutNamePattern.IsMatch name) then
                raise (JsonException $"Invalid layout name '{name}'; use [a-z][a-z0-9-]*.")
            if name = "title" || name = "content" then
                raise (JsonException $"Layout name '{name}' is reserved for the built-in layout.")
            let layout = jsonObject $"layouts.{name}" node
            if not (layout.ContainsKey "background") then layout["background"] <- JsonValue.Create "default"
            let background = jsonString $"layouts.{name}.background" layout["background"]
            if not (backgrounds.ContainsKey background) then
                raise (JsonException $"layouts.{name}.background: unknown background '{background}'.")
            match layout["textBoxes"] with
            | null -> layout["textBoxes"] <- (JsonObject() :> JsonNode)
            | :? JsonObject as boxes ->
                for KeyValue(boxName, boxNode) in boxes do
                    if not (layoutNamePattern.IsMatch boxName) then
                        raise (JsonException $"Invalid text box name '{boxName}' in layout '{name}'; use [a-z][a-z0-9-]*.")
                    let prefix = $"layouts.{name}.textBoxes.{boxName}"
                    let box = jsonObject prefix boxNode
                    if not (box.ContainsKey "rectMm") then
                        raise (JsonException $"{prefix}.rectMm is required.")
                    validateRect $"{prefix}.rectMm" box["rectMm"] |> ignore
                    if not (box.ContainsKey "field") then
                        box["field"] <- JsonValue.Create boxName
                    let field = jsonString $"{prefix}.field" box["field"]
                    if field <> "slideNumber" && field <> "footerLeft" && field <> "footerRight"
                       && not (fieldPattern.IsMatch field) then
                        raise (JsonException $"'{prefix}.field' must be slideNumber, footerLeft, footerRight, or match [a-z][a-z0-9-]*.")
                    if field = "content" then
                        raise (JsonException $"'{prefix}.field': custom layouts do not support the content field.")
                    if not (box.ContainsKey "sizePt") then
                        raise (JsonException $"{prefix}.sizePt is required.")
                    let size = jsonNumber $"{prefix}.sizePt" box["sizePt"]
                    if size < 1. || size > 400. then
                        raise (JsonException $"'{prefix}.sizePt' must be between 1 and 400.")
                    if not (box.ContainsKey "font") then box["font"] <- JsonValue.Create "sans"
                    let font = jsonString $"{prefix}.font" box["font"]
                    if String.IsNullOrWhiteSpace font then
                        raise (JsonException $"'{prefix}.font' cannot be blank.")
                    if not (box.ContainsKey "align") then box["align"] <- JsonValue.Create "left"
                    match jsonString $"{prefix}.align" box["align"] with
                    | "left" | "center" | "right" -> ()
                    | _ -> raise (JsonException $"'{prefix}.align' must be 'left', 'center', or 'right'.")
                    if not (box.ContainsKey "color") then box["color"] <- JsonValue.Create ink
                    let color = jsonString $"{prefix}.color" box["color"]
                    checkColor $"{prefix}.color" color
                    box["color"] <- JsonValue.Create(color.ToUpperInvariant())
                    if not (box.ContainsKey "bold") then box["bold"] <- JsonValue.Create false
                    jsonBool $"{prefix}.bold" box["bold"] |> ignore
                    if not (box.ContainsKey "italic") then box["italic"] <- JsonValue.Create false
                    jsonBool $"{prefix}.italic" box["italic"] |> ignore
            | _ -> raise (JsonException $"'layouts.{name}.textBoxes' must be an object.")

    let private validate (root: JsonObject) (template: SlideTemplate) =
        if String.IsNullOrWhiteSpace template.Name then raise (JsonException "Template name cannot be blank.")
        for section, colors in [ "colors", template.Colors; "figureColors", template.FigureColors ] do
            for KeyValue(name, color) in colors do
                if not (Regex.IsMatch(name, @"\A[A-Za-z][A-Za-z0-9_-]*\z")) then
                    raise (JsonException $"Invalid color name '{section}.{name}'.")
                if isNull color || not (Regex.IsMatch(color, @"\A[0-9A-Fa-f]{6}\z")) then
                    raise (JsonException $"Color '{section}.{name}' must be six hexadecimal digits.")
        for group, low, high in
            [ "canvas", 25.4, 1422.4; "text", 1., 400.; "spacing", 0., 4000.; "table", 0., 100. ] do
            for KeyValue(key, value) in root[group].AsObject() do
                let low, high = if group = "text" && key = "nonProseLeadingRatio" then 1., 4. else low, high
                let number = value.GetValue<double>()
                if not (Double.IsFinite number) || number < low || number > high then
                    raise (JsonException $"'{group}.{key}' must be between {low:g} and {high:g}.")

        let page = canvas template
        let width, height = Units.points page.Width, Units.points page.Height
        let s = template.Spacing
        if max (max s.OpeningInset s.SlideTitleInset * 2.) (s.ContentInset * 2. + s.ColumnGap) >= width
           || s.FooterLeft + s.FooterRight + s.NumberWidth + 2. * s.FooterGap >= width then
            raise (JsonException "Template margins, columns, or footers leave no horizontal room on the canvas.")
        if s.OpeningTop + s.OpeningBottomClearance >= height
           || s.SlideTitleTop + s.AfterSlideTitle + s.ContentBottomClearance >= height
           || s.FooterBottom + s.FooterClearance >= height then
            raise (JsonException "Template spacing leaves no vertical room on the canvas.")
        if s.BulletSize <= 0. || s.ListMarkerWidth <= 0. || s.NumberWidth <= 0. then
            raise (JsonException "Bullet size, list marker width, and slide number width must be positive.")
        if Math.Round(1920. * height / width) > 8192. then
            raise (JsonException "The canvas is too tall for a 1920-pixel-wide PNG preview.")

    let private resolveColors (overrides: JsonObject option) (template: SlideTemplate) =
        let explicitFigures =
            match overrides |> Option.map (fun node -> node["figureColors"]) with
            | Some (:? JsonObject as figures) -> figures
            | _ -> JsonObject()
        let figures =
            template.FigureColors
            |> Map.remove "coral"
            |> Map.map (fun name value ->
                if explicitFigures.ContainsKey name then value
                else
                    // Old templates stored figure swatches in `colors`.
                    let legacy = template.Colors.TryFind name
                    if name = "Coral" then
                        template.FigureColors.TryFind "coral"
                        |> Option.orElse legacy
                        |> Option.orElseWith (fun () -> template.Colors.TryFind "coral")
                        |> Option.defaultValue value
                    else defaultArg legacy value)
        let normalize = Map.map (fun _ (color: string) -> color.ToUpperInvariant())
        { template with Colors = normalize template.Colors; FigureColors = normalize figures }

    let private fontRolePattern = Regex(@"\A[a-z][a-z0-9-]{0,31}\z", RegexOptions.CultureInvariant)
    let private fixedFontRoles = set [ "sans"; "mono"; "inlineMathFallback"; "displayMath" ]

    let private extractFonts (root: JsonObject) =
        match root["fonts"] with
        | null when not (root.ContainsKey "fonts") -> None
        | :? JsonObject as fonts ->
            root.Remove "fonts" |> ignore
            for KeyValue(role, _) in fonts do
                if not (fixedFontRoles.Contains role) && not (fontRolePattern.IsMatch role) then
                    raise (JsonException $"Invalid font role 'fonts.{role}'.")
            Some fonts
        | _ -> raise (JsonException "'fonts' must be an object.")

    let private resolveFonts (defaultFonts: JsonObject) (customFonts: JsonObject option) customDirectory =
        let files = Dictionary<string, FontFace * byte array>()
        let setting (role: string) =
            match customFonts with
            | Some fonts when fonts.ContainsKey role -> Some(fonts[role], customDirectory)
            | _ ->
                match defaultFonts[role] with
                | null -> None
                | value -> Some(value, defaultDirectory)
        let face key directory editable expectedStyle (value: JsonNode) =
            let invalid message = raise (JsonException($"'fonts.{key}': {message}"))
            let file =
                match value with
                | :? JsonValue as literal ->
                    match literal.TryGetValue<string>() with
                    | true, name when not (String.IsNullOrWhiteSpace name) -> Path.GetFullPath(name, directory)
                    | _ -> invalid "Expected a nonempty font file path."
                | _ -> invalid "Expected a nonempty font file path."
            try
                let bytes = File.ReadAllBytes file
                let font = OpenType.read bytes
                if editable then
                    if not font.TrueType then invalid $"'{file}' must use TrueType outlines for editable embedding."
                    if not font.Editable then
                        invalid $"'{file}' does not permit editable embedding (flags 0x{font.Rights:X4})."
                    for id in [ 2us; 4us; 5us ] do font.Name id |> ignore
                elif not font.HasMath then
                    invalid $"'{file}' must have an OpenType MATH table."
                if expectedStyle <> (font.Bold, font.Italic) then
                    invalid $"'{file}' has the wrong bold/italic style for this role."
                let sha = Cache.hashBytes bytes
                let id = "font-" + sha
                let extension = if font.TrueType then ".ttf" else ".otf"
                let info =
                    { Id = id; File = "fonts/" + id + extension; Family = font.Family
                      FaceIndex = 0; Sha256 = sha; AscentRatio = font.AscentRatio }
                files.TryAdd(id, (info, bytes)) |> ignore
                info
            with
            | :? InvalidDataException as error -> invalid $"'{file}': {error.Message}"
            | :? IOException as error -> invalid error.Message
            | :? UnauthorizedAccessException as error -> invalid error.Message
        let family role =
            let value, directory =
                match setting role with
                | Some setting -> setting
                | None -> raise (JsonException $"'fonts.{role}' is required.")
            let keys = [ "regular", (false, false); "bold", (true, false)
                         "italic", (false, true); "boldItalic", (true, true) ]
            match value with
            | :? JsonObject as faces when faces.Count = keys.Length && List.forall (fst >> faces.ContainsKey) keys ->
                let load (key, style) = face (role + "." + key) directory true style faces[key]
                let loaded = keys |> List.map load
                let regular = List.head loaded
                if loaded |> List.exists (fun font -> font.Family <> regular.Family) then
                    raise (JsonException $"'fonts.{role}' must use one font family across all four styles.")
                { Regular = loaded[0].Id; Bold = loaded[1].Id
                  Italic = loaded[2].Id; BoldItalic = loaded[3].Id }
            | _ -> raise (JsonException $"'fonts.{role}' must provide regular, bold, italic, and boldItalic font files together.")
        let single role editable =
            let value, directory =
                match setting role with
                | Some setting -> setting
                | None -> raise (JsonException $"'fonts.{role}' is required.")
            (face role directory editable (false, false) value).Id
        let namedRoles =
            seq {
                yield! defaultFonts |> Seq.map _.Key
                match customFonts with Some fonts -> yield! fonts |> Seq.map _.Key | None -> () }
            |> Seq.filter (fun role -> not (fixedFontRoles.Contains role))
            |> Seq.distinct
            |> Seq.sort
            |> Seq.map (fun role -> role, family role)
            |> Map.ofSeq
        let roles =
            { Sans = family "sans"; Mono = family "mono"; Families = namedRoles
              InlineMathFallback = single "inlineMathFallback" true; DisplayMath = single "displayMath" false }
        // PowerPoint has one embedded face per family and style.
        let editableFaces =
            [ yield! FontRoles.variants roles.Sans |> List.indexed
              yield! FontRoles.variants roles.Mono |> List.indexed
              for KeyValue(_, named) in roles.Families do
                  yield! FontRoles.variants named |> List.indexed
              yield 0, roles.InlineMathFallback ]
        for (variant, familyName), faces in editableFaces |> List.groupBy (fun (variant, id) -> variant, (fst files[id]).Family) do
            if faces |> List.distinct |> List.length > 1 then
                let key = [| "regular"; "bold"; "italic"; "boldItalic" |][variant]
                raise (JsonException $"The 'fonts' roles specify different {key} faces for family '{familyName}'.")
        roles, (files.Values |> Seq.sortBy (fun (font, _) -> font.Id) |> Seq.toArray)

    let stageFonts (template: ResolvedTemplate) resources =
        let directory = Path.Combine(resources, "fonts")
        Directory.CreateDirectory directory |> ignore
        for font, bytes in template.FontFiles do
            File.WriteAllBytes(Path.Combine(resources, font.File), bytes)
        for notice in Directory.EnumerateFiles(Path.Combine(defaultDirectory, "fonts"), "*.txt") do
            File.Copy(notice, Path.Combine(directory, Path.GetFileName notice), true)

    let validateDeck (template: ResolvedTemplate) (source: DeckSource) =
        for slide in source.Slides do
            match slide.Kind with
            | ManagedTitle | ManagedContent ->
                if slide.Layout.IsSome then
                    Diagnostics.fail "layout" slide.At slide.Id "Managed slides cannot use a custom layout."
                match slide.Background with
                | Some "none" -> ()
                | Some name when template.Style.Backgrounds.ContainsKey name -> ()
                | Some name -> Diagnostics.fail "background" slide.At slide.Id $"Unknown background '{name}'."
                | None -> ()
            | Custom ->
                match slide.Layout with
                | Some id when id = "title" || id = "content" ->
                    Diagnostics.fail "layout" slide.At slide.Id $"Layout '{id}' is reserved for managed slides."
                | Some id when template.Style.Layouts.ContainsKey id -> ()
                | Some id -> Diagnostics.fail "layout" slide.At slide.Id $"Unknown layout '{id}'."
                | None -> Diagnostics.fail "layout" slide.At slide.Id "A custom slide requires a layout."
                if slide.Background.IsSome then
                    Diagnostics.fail "layout" slide.At slide.Id "Custom slides use the background defined by their layout."
                if not (List.isEmpty slide.Content) || not (Array.isEmpty slide.Clicks) then
                    Diagnostics.fail "layout" slide.At slide.Id
                        "Custom slides allow only a title and text fields from their layout, not body content."

    let load path =
        let bundled = Path.Combine(defaultDirectory, "template.json")
        let file = path |> Option.map Path.GetFullPath |> Option.defaultValue bundled
        let fail message =
            Diagnostics.fail "template" { File = file; Line = 1; Column = 1 } "deck" message
        let invalidJson (error: JsonException) =
            let line, column =
                match error.LineNumber, error.BytePositionInLine with
                | line, column when line.HasValue && column.HasValue ->
                    int line.Value + 1, int column.Value + 1
                | _ -> 1, 1
            Diagnostics.fail "template" { File = file; Line = line; Column = column } "deck" error.Message
        try
            let root = read bundled
            let defaultFonts = extractFonts root |> Option.defaultWith (fun () -> raise (JsonException "Missing default fonts."))
            resolveBackgroundSources root defaultDirectory
            let overrides = path |> Option.map (fun _ -> read file)
            let customDirectory = Path.GetDirectoryName file
            overrides |> Option.iter (fun custom -> resolveBackgroundSources custom customDirectory)
            let customFonts =
                overrides |> Option.bind (fun custom ->
                    let fonts = extractFonts custom
                    merge "" root custom
                    fonts)
            normalizeBackgrounds root
            normalizeFooters root
            let template = root.Deserialize<SlideTemplate>(options)
            validate root template
            let roles, fonts = resolveFonts defaultFonts customFonts customDirectory
            for KeyValue(layoutName, layout) in template.Layouts do
                for KeyValue(boxName, box) in layout.TextBoxes do
                    if box.Font <> "sans" && box.Font <> "mono" && not (roles.Families.ContainsKey box.Font) then
                        raise (JsonException $"layouts.{layoutName}.textBoxes.{boxName}.font: unknown font '{box.Font}'.")
            { Style = resolveColors overrides template
              FontRoles = roles; FontFiles = fonts; File = file }
        with
        | :? JsonException as error -> invalidJson error
        | :? ArgumentException as error -> fail error.Message
        | :? InvalidOperationException as error -> fail error.Message
        | :? IOException as error -> fail error.Message
        | :? UnauthorizedAccessException as error -> fail error.Message
