// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides

open System
open System.IO
open System.Text.Json
open System.Text.Json.Serialization

type Location = { File: string; Line: int; Column: int }
type Diagnostic = { Code: string; Message: string; Location: Location; ElementId: string }
exception SlideError of Diagnostic

module Diagnostics =
    let fail code location id message =
        raise (SlideError { Code = code; Message = message; Location = location; ElementId = id })

type Style = { Bold: bool; Italic: bool; Mono: bool; Family: string option }
module Style =
    let plain = { Bold = false; Italic = false; Mono = false; Family = None }

type MathSymbol = { Text: string; Bold: bool; Italic: bool; Mono: bool option }
type MathNode<'T> =
    | MathSymbol of 'T
    | MathGroup of MathNode<'T> list
    | MathScripts of nucleus: MathNode<'T> * subscript: MathNode<'T> list * superscript: MathNode<'T> list

module MathNode =
    let rec map f = function
        | MathSymbol symbol -> MathSymbol(f symbol)
        | MathGroup nodes -> MathGroup(List.map (map f) nodes)
        | MathScripts(nucleus, subscript, superscript) ->
            MathScripts(map f nucleus, List.map (map f) subscript, List.map (map f) superscript)

    let rec symbols = function
        | MathSymbol symbol -> seq { yield symbol }
        | MathGroup nodes -> Seq.collect symbols nodes
        | MathScripts(nucleus, subscript, superscript) ->
            seq { yield! symbols nucleus; yield! Seq.collect symbols subscript; yield! Seq.collect symbols superscript }

type Inline =
    | Text of string
    | Styled of string * Inline list
    | ForcedBreak
    | PreservedSpace
    | Math of Location * source: string * MathNode<MathSymbol> list

type Alignment = Left | Center | Right
type PanelKind = Info | Example | Alert
type PanelVariant = Standard | Code
type GapSize = Small | Medium | Large
type Block = { Id: string; At: Location; Body: BlockBody }
and BlockBody =
    | TextBox of mono: bool * Inline list
    | List of numbered: bool * Inline list list
    | Panel of PanelKind * PanelVariant * Inline list * Content list
    | Table of Alignment list * columnDividers: int array * caption: Inline list option * head: Inline list list option * rows: Inline list list list
    | Figure of widthPercent: int * path: string * caption: Inline list
    | Equation of source: string
and Content =
    | Block of Block
    | Columns of (int * Content list) * (int * Content list)
    | Gap of GapSize
type AnimationKind = Appear | Disappear
type Action = { Kind: AnimationKind; Target: string; At: Location }
type Click = { Step: int; Actions: Action array }
type SlideKind = ManagedTitle | ManagedContent | Custom
type FooterSide = LeftFooter | RightFooter
type SlideSource =
    { Id: string
      At: Location
      Kind: SlideKind
      Background: string option
      Layout: string option
      Title: Inline list option
      FooterLeft: Inline list option
      FooterRight: Inline list option
      Content: Content list
      Clicks: Click array }
type DeckSource =
    { At: Location
      Title: Inline list option
      Subtitle: Inline list option
      Author: Inline list option
      FooterLeft: Inline list option
      FooterRight: Inline list option
      Fields: Map<string, Inline list>
      Numbers: bool
      Slides: SlideSource list }

// Geometry is in integer TeX scaled points, with a top-left page origin.
module Units =
    let spInInch = 72.27 * 65536.
    let fromPoints n = int (Math.Round(n * spInInch / 72.))
    let points n = float n * 72. / spInInch
    let emu n = int64 (Math.Round(float n * 914400. / spInInch))

type Bounds = { X: int; Y: int; Width: int; Height: int }
type FontFace =
    { Id: string; File: string; Family: string; FaceIndex: int; Sha256: string; AscentRatio: float }
type FontFamily<'Face> = { Regular: 'Face; Bold: 'Face; Italic: 'Face; BoldItalic: 'Face }
type FontRoles =
    { Sans: FontFamily<string>
      Mono: FontFamily<string>
      Families: Map<string, FontFamily<string>>
      InlineMathFallback: string
      DisplayMath: string }

module FontRoles =
    let variants (family: FontFamily<'Face>) =
        [ family.Regular; family.Bold; family.Italic; family.BoldItalic ]

    let face (roles: FontRoles) (style: Style) =
        let family =
            match style.Family with
            | Some name ->
                match roles.Families.TryFind name with
                | Some family -> family
                | None -> roles.Sans
            | None -> if style.Mono then roles.Mono else roles.Sans
        match style.Bold, style.Italic with
        | false, false -> family.Regular
        | true, false -> family.Bold
        | false, true -> family.Italic
        | true, true -> family.BoldItalic

type Glyph =
    { GlyphId: int; X: int; Y: int; Advance: int; Ink: Bounds
      SourceStart: int; SourceLength: int }
type TextFragment =
    { Text: string; Style: Style; Font: string; Size: int
      SourceStart: int; SourceLength: int; X: int; Advance: int; Glyphs: Glyph array }
type Picture = { AssetId: string; Bounds: Bounds; Source: string; Clip: Bounds option }
type InlineFormula =
    { Source: string; Nodes: MathNode<TextFragment> list; Bounds: Bounds; Depth: int
      Size: int; SourceStart: int; SourceLength: int }
type MeasuredRun = Glyphs of TextFragment | InlineMath of InlineFormula
type Line = { Bounds: Bounds; Baseline: int; Advance: int; Runs: MeasuredRun array }
type Slot = Title | Subtitle | Author | Footer | FooterRight | SlideNumber
type TextBox =
    { Bounds: Bounds; LogicalText: string; Color: string; Alignment: Alignment
      Slot: Slot option; Field: string option; Lines: Line array }
type Shape =
    { Role: string; Bounds: Bounds; Fill: string; Corner: int }
type Cell = { Bounds: Bounds; Text: TextBox }
type TableRow = { Height: int; IsHeader: bool; Cells: Cell array }
type TableColumn = { Width: int; Alignment: Alignment }
type TableGrid =
    { Bounds: Bounds; Columns: TableColumn array; Rows: TableRow array
      ColumnDividers: int array; CaptionId: string option }
type Paint = TextPaint of TextBox | ShapePaint of Shape | TablePaint of TableGrid | PicturePaint of Picture
type Element = { Id: string; BlockId: string; At: Location; Paint: Paint }
type Asset =
    { Id: string; Pdf: string; Svg: string; Png: string; Crop: Bounds; Advance: int; Height: int; Depth: int }
type LayoutKind = TitleLayout | ContentLayout | CustomLayout
type Layout =
    { Id: string
      Kind: LayoutKind
      Slots: Slot array
      BackgroundColor: string
      Elements: Element array }
type Slide =
    { Id: string
      At: Location
      Layout: string
      Number: int
      Elements: Element array
      LayoutElements: Element array
      Clicks: Click array }
type CanvasSize = { WidthMm: float; HeightMm: float }
type TemplateText =
    { OpeningTitle: float; Subtitle: float; Author: float; SlideTitle: float; Footer: float
      Prose: float; ProseLeading: float; Mono: float; List: float; PanelTitle: float; PanelBody: float
      Code: float; Table: float; TableCaption: float; FigureCaption: float; DisplayMath: float; PanelMath: float
      NonProseLeadingRatio: float }
type TemplateSpacing =
    { SlideTitleTop: float; SlideTitleInset: float; ContentInset: float; AfterSlideTitle: float
      OpeningTop: float; OpeningInset: float; AfterOpeningTitle: float; AfterSubtitle: float
      OpeningBottomClearance: float; ContentBottomClearance: float
      FooterLeft: float; FooterRight: float; FooterBottom: float; FooterGap: float; FooterClearance: float; NumberWidth: float
      ColumnGap: float; PanelTop: float; PanelBottom: float; PanelInset: float; PanelStripPadding: float
      PanelTitleGap: float; PanelCorner: float; BlockGap: float; ParagraphGap: float; ListGap: float
      SmallGap: float; MediumGap: float; LargeGap: float; ListMarkerWidth: float; ListMarkerGap: float
      BulletSize: float; BulletInset: float; SlideBulletRise: float; PanelBulletRise: float; FigureCaptionGap: float }
type TemplateTable =
    { CellInset: float; CellPadding: float; CaptionGap: float; OuterRule: float; InnerRule: float }
type TemplateArtwork =
    { Src: string; RectMm: float array; Fit: string }
type TemplateTextBox =
    { Field: string; RectMm: float array; Font: string; SizePt: float; Align: string; Color: string
      Bold: bool; Italic: bool }
type TemplateBackground =
    { BackgroundColor: string; Artwork: TemplateArtwork array }
type TemplateLayout =
    { Background: string; TextBoxes: Map<string, TemplateTextBox> }
type TemplateFooters = { Left: string; Right: string }
type SlideTemplate =
    { Name: string; Canvas: CanvasSize; Colors: Map<string, string>; FigureColors: Map<string, string>
      Text: TemplateText; Spacing: TemplateSpacing; Table: TemplateTable
      Footers: TemplateFooters; Backgrounds: Map<string, TemplateBackground>; Layouts: Map<string, TemplateLayout> }
type ResolvedTemplate =
    { Style: SlideTemplate; FontRoles: FontRoles; FontFiles: (FontFace * byte array) array; File: string }

module Footers =
    let inlineText (text: string) =
        let normalized = text.Replace("\r\n", "\n").Replace('\r', '\n')
        if String.IsNullOrEmpty normalized then []
        else
            let lines = normalized.Split('\n')
            [ for index, line in Array.indexed lines do
                  if index > 0 then yield ForcedBreak
                  yield Text line ]

    let templateDefault (template: SlideTemplate) side =
        let value =
            match side with
            | LeftFooter -> template.Footers.Left
            | RightFooter -> template.Footers.Right
        if String.IsNullOrWhiteSpace value then None else Some(inlineText value)

    let deckOverride (source: DeckSource) side =
        match side with
        | LeftFooter -> source.FooterLeft
        | RightFooter -> source.FooterRight

    let slideOverride (source: SlideSource) side =
        match side with
        | LeftFooter -> source.FooterLeft
        | RightFooter -> source.FooterRight

    let private nonEmpty = function
        | Some parts when not (List.isEmpty parts) -> Some parts
        | _ -> None

    let resolveDeck template source side =
        match deckOverride source side with
        | Some _ as value -> nonEmpty value
        | None -> templateDefault template side

    let resolve template source slide side =
        match slideOverride slide side with
        | Some _ as value -> nonEmpty value
        | None -> resolveDeck template source side

    let slideExplicit slide side =
        slideOverride slide side |> nonEmpty

    let fieldSide = function
        | "footer" | "footerLeft" | "footer-left" -> Some LeftFooter
        | "footerRight" | "footer-right" -> Some RightFooter
        | _ -> None

module TemplateBackgrounds =
    let background (template: SlideTemplate) (name: string) =
        if name = "none" then
            { BackgroundColor = template.Colors["background"]; Artwork = [||] }
        else
            match template.Backgrounds.TryFind name with
            | Some value -> value
            | None -> invalidOp $"Unknown background '{name}'."

    let backgroundName (template: SlideTemplate) (slide: SlideSource) =
        match slide.Kind with
        | Custom ->
            slide.Layout
            |> Option.bind template.Layouts.TryFind
            |> Option.map _.Background
            |> Option.defaultValue "default"
        | ManagedTitle | ManagedContent -> defaultArg slide.Background "default"

    let managedLayoutId baseName (choice: string option) =
        match choice with
        | None | Some "default" -> baseName
        | Some name -> baseName + "@" + name

type Deck =
    { Version: int; Canvas: Bounds; Title: string; Subtitle: string; Author: string; Footer: string; FooterRight: string
      Layouts: Layout array; FontRoles: FontRoles; Fonts: FontFace array; Assets: Asset array; Slides: Slide array
      Template: SlideTemplate }

module TableRules =
    // Boundaries count the rows or columns before the rule.
    let horizontal (style: TemplateTable) (grid: TableGrid) boundary =
        if boundary = 0 || boundary = grid.Rows.Length then Units.fromPoints style.OuterRule
        elif grid.Rows[boundary - 1].IsHeader then Units.fromPoints style.InnerRule
        else 0

    let vertical (style: TemplateTable) (grid: TableGrid) boundary =
        if Array.contains boundary grid.ColumnDividers then Units.fromPoints style.InnerRule else 0

// Use explicit discriminators for the two heterogeneous arrays in the IR.
module Json =
    let private options = JsonSerializerOptions(PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true)
    let private tagged (writer: Utf8JsonWriter) (settings: JsonSerializerOptions) (kind: string) value =
        writer.WriteStartObject()
        writer.WriteString("kind", kind)
        writer.WritePropertyName("value")
        JsonSerializer.Serialize(writer, value, settings)
        writer.WriteEndObject()
    let private names<'T> (parse: string -> 'T) =
        { new JsonConverter<'T>() with
            override _.Read(reader, _, _) = parse (reader.GetString())
            override _.Write(writer, value, _) = writer.WriteStringValue(string value) }
    do
        options.Converters.Add(
            { new JsonConverter<MeasuredRun>() with
                override _.Read(reader, _, settings) =
                    use document = JsonDocument.ParseValue(&reader)
                    let root = document.RootElement
                    let value = root.GetProperty "value"
                    match root.GetProperty("kind").GetString() with
                    | "text" -> Glyphs(value.Deserialize<TextFragment>(settings))
                    | "math" -> InlineMath(value.Deserialize<InlineFormula>(settings))
                    | kind -> raise (JsonException $"Unknown text run kind '{kind}'.")
                override _.Write(writer, value, settings) =
                    match value with
                    | Glyphs text -> tagged writer settings "text" text
                    | InlineMath formula -> tagged writer settings "math" formula })
        options.Converters.Add(
            { new JsonConverter<MathNode<TextFragment>>() with
                override _.Read(reader, _, settings) =
                    use document = JsonDocument.ParseValue(&reader)
                    let root = document.RootElement
                    let value = root.GetProperty "value"
                    match root.GetProperty("kind").GetString() with
                    | "symbol" -> MathSymbol(value.Deserialize<TextFragment>(settings))
                    | "group" -> MathGroup(value.Deserialize<MathNode<TextFragment> list>(settings))
                    | "scripts" ->
                        MathScripts(
                            value.GetProperty("nucleus").Deserialize<MathNode<TextFragment>>(settings),
                            value.GetProperty("subscript").Deserialize<MathNode<TextFragment> list>(settings),
                            value.GetProperty("superscript").Deserialize<MathNode<TextFragment> list>(settings))
                    | kind -> raise (JsonException $"Unknown math node kind '{kind}'.")
                override _.Write(writer, value, settings) =
                    match value with
                    | MathSymbol symbol -> tagged writer settings "symbol" symbol
                    | MathGroup nodes -> tagged writer settings "group" nodes
                    | MathScripts(nucleus, subscript, superscript) ->
                        tagged writer settings "scripts" {| Nucleus = nucleus; Subscript = subscript; Superscript = superscript |} })
        options.Converters.Add(
            { new JsonConverter<Paint>() with
                override _.Read(reader, _, settings) =
                    use document = JsonDocument.ParseValue(&reader)
                    let root = document.RootElement
                    let value = root.GetProperty "value"
                    match root.GetProperty("kind").GetString() with
                    | "text" -> TextPaint(value.Deserialize<TextBox>(settings))
                    | "shape" -> ShapePaint(value.Deserialize<Shape>(settings))
                    | "table" -> TablePaint(value.Deserialize<TableGrid>(settings))
                    | "picture" -> PicturePaint(value.Deserialize<Picture>(settings))
                    | kind -> raise (JsonException $"Unknown paint kind '{kind}'.")
                override _.Write(writer, value, settings) =
                    match value with
                    | TextPaint text -> tagged writer settings "text" text
                    | ShapePaint shape -> tagged writer settings "shape" shape
                    | TablePaint grid -> tagged writer settings "table" grid
                    | PicturePaint picture -> tagged writer settings "picture" picture })
        options.Converters.Add(names<Alignment> (function "Left" -> Left | "Center" -> Center | _ -> Right))
        options.Converters.Add(names<Slot> (function "Title" -> Title | "Subtitle" -> Subtitle | "Author" -> Author | "Footer" -> Footer | "FooterRight" -> FooterRight | _ -> SlideNumber))
        options.Converters.Add(names<SlideKind> (function "ManagedTitle" -> ManagedTitle | "ManagedContent" -> ManagedContent | _ -> Custom))
        options.Converters.Add(names<LayoutKind> (function "TitleLayout" -> TitleLayout | "ContentLayout" -> ContentLayout | _ -> CustomLayout))
        options.Converters.Add(names<AnimationKind> (function "Appear" -> Appear | _ -> Disappear))
    let serialize value = JsonSerializer.Serialize(value, options)
    let write path value = File.WriteAllText(path, serialize value)
    let read<'T> path = JsonSerializer.Deserialize<'T>(File.ReadAllText path, options) |> fun value ->
        if isNull (box value) then raise (JsonException $"'{path}' did not contain a {typeof<'T>.Name}.")
        value
