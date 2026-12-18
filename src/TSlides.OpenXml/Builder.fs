// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides.OpenXml

open System
open DocumentFormat.OpenXml
open DocumentFormat.OpenXml.Math
open TSlides

// The SDK exposes several elements under both the Presentation and Drawing
// namespaces.  Keep the two families explicit so an element is always created
// in the namespace required by its parent.
type PPresentation = DocumentFormat.OpenXml.Presentation.Presentation
type PSlide = DocumentFormat.OpenXml.Presentation.Slide
type PSlideLayout = DocumentFormat.OpenXml.Presentation.SlideLayout
type PSlideMaster = DocumentFormat.OpenXml.Presentation.SlideMaster
type PCommonSlideData = DocumentFormat.OpenXml.Presentation.CommonSlideData
type PShapeTree = DocumentFormat.OpenXml.Presentation.ShapeTree
type PShape = DocumentFormat.OpenXml.Presentation.Shape
type PShapeProperties = DocumentFormat.OpenXml.Presentation.ShapeProperties
type PTextBody = DocumentFormat.OpenXml.Presentation.TextBody
type PPicture = DocumentFormat.OpenXml.Presentation.Picture
type PBlipFill = DocumentFormat.OpenXml.Presentation.BlipFill
type PGraphicFrame = DocumentFormat.OpenXml.Presentation.GraphicFrame
type PTransform = DocumentFormat.OpenXml.Presentation.Transform
type PGroupShapeProperties = DocumentFormat.OpenXml.Presentation.GroupShapeProperties
type PNonVisualGroupShapeProperties = DocumentFormat.OpenXml.Presentation.NonVisualGroupShapeProperties
type PNonVisualGroupShapeDrawingProperties = DocumentFormat.OpenXml.Presentation.NonVisualGroupShapeDrawingProperties
type PNonVisualShapeProperties = DocumentFormat.OpenXml.Presentation.NonVisualShapeProperties
type PNonVisualShapeDrawingProperties = DocumentFormat.OpenXml.Presentation.NonVisualShapeDrawingProperties
type PNonVisualDrawingProperties = DocumentFormat.OpenXml.Presentation.NonVisualDrawingProperties
type PNonVisualPictureProperties = DocumentFormat.OpenXml.Presentation.NonVisualPictureProperties
type PNonVisualPictureDrawingProperties = DocumentFormat.OpenXml.Presentation.NonVisualPictureDrawingProperties
type PNonVisualGraphicFrameProperties = DocumentFormat.OpenXml.Presentation.NonVisualGraphicFrameProperties
type PNonVisualGraphicFrameDrawingProperties = DocumentFormat.OpenXml.Presentation.NonVisualGraphicFrameDrawingProperties
type PApplicationNonVisualDrawingProperties = DocumentFormat.OpenXml.Presentation.ApplicationNonVisualDrawingProperties
type PPlaceholderShape = DocumentFormat.OpenXml.Presentation.PlaceholderShape
type PColorMap = DocumentFormat.OpenXml.Presentation.ColorMap
type PColorMapOverride = DocumentFormat.OpenXml.Presentation.ColorMapOverride
type PHeaderFooter = DocumentFormat.OpenXml.Presentation.HeaderFooter
type PSlideLayoutIdList = DocumentFormat.OpenXml.Presentation.SlideLayoutIdList
type PSlideLayoutId = DocumentFormat.OpenXml.Presentation.SlideLayoutId
type PSlideIdList = DocumentFormat.OpenXml.Presentation.SlideIdList
type PSlideId = DocumentFormat.OpenXml.Presentation.SlideId
type PSlideMasterIdList = DocumentFormat.OpenXml.Presentation.SlideMasterIdList
type PSlideMasterId = DocumentFormat.OpenXml.Presentation.SlideMasterId
type PSlideSize = DocumentFormat.OpenXml.Presentation.SlideSize
type PNotesSize = DocumentFormat.OpenXml.Presentation.NotesSize
type PTextStyles = DocumentFormat.OpenXml.Presentation.TextStyles
type PTitleStyle = DocumentFormat.OpenXml.Presentation.TitleStyle
type PBodyStyle = DocumentFormat.OpenXml.Presentation.BodyStyle
type POtherStyle = DocumentFormat.OpenXml.Presentation.OtherStyle
type PTiming = DocumentFormat.OpenXml.Presentation.Timing
type PTimeNodeList = DocumentFormat.OpenXml.Presentation.TimeNodeList
type PParallelTimeNode = DocumentFormat.OpenXml.Presentation.ParallelTimeNode
type PSequenceTimeNode = DocumentFormat.OpenXml.Presentation.SequenceTimeNode
type PCommonTimeNode = DocumentFormat.OpenXml.Presentation.CommonTimeNode
type PChildTimeNodeList = DocumentFormat.OpenXml.Presentation.ChildTimeNodeList
type PStartConditionList = DocumentFormat.OpenXml.Presentation.StartConditionList
type PCondition = DocumentFormat.OpenXml.Presentation.Condition
type PSetBehavior = DocumentFormat.OpenXml.Presentation.SetBehavior
type PCommonBehavior = DocumentFormat.OpenXml.Presentation.CommonBehavior
type PAttributeNameList = DocumentFormat.OpenXml.Presentation.AttributeNameList
type PAttributeName = DocumentFormat.OpenXml.Presentation.AttributeName
type PToVariantValue = DocumentFormat.OpenXml.Presentation.ToVariantValue
type PStringVariantValue = DocumentFormat.OpenXml.Presentation.StringVariantValue
type PTargetElement = DocumentFormat.OpenXml.Presentation.TargetElement
type PShapeTarget = DocumentFormat.OpenXml.Presentation.ShapeTarget
type PSlideTarget = DocumentFormat.OpenXml.Presentation.SlideTarget
type PPreviousConditionList = DocumentFormat.OpenXml.Presentation.PreviousConditionList
type PNextConditionList = DocumentFormat.OpenXml.Presentation.NextConditionList

type AText = DocumentFormat.OpenXml.Drawing.Text
type ATextBody = DocumentFormat.OpenXml.Drawing.TextBody
type AParagraph = DocumentFormat.OpenXml.Drawing.Paragraph
type AParagraphProperties = DocumentFormat.OpenXml.Drawing.ParagraphProperties
type ABodyProperties = DocumentFormat.OpenXml.Drawing.BodyProperties
type AListStyle = DocumentFormat.OpenXml.Drawing.ListStyle
type ARun = DocumentFormat.OpenXml.Drawing.Run
type ARunProperties = DocumentFormat.OpenXml.Drawing.RunProperties
type ADefaultRunProperties = DocumentFormat.OpenXml.Drawing.DefaultRunProperties
type AEndParagraphRunProperties = DocumentFormat.OpenXml.Drawing.EndParagraphRunProperties
type ABreak = DocumentFormat.OpenXml.Drawing.Break
type AField = DocumentFormat.OpenXml.Drawing.Field
type ATextCharacterPropertiesType = DocumentFormat.OpenXml.Drawing.TextCharacterPropertiesType
type ASolidFill = DocumentFormat.OpenXml.Drawing.SolidFill
type ARgbColorModelHex = DocumentFormat.OpenXml.Drawing.RgbColorModelHex
type AOutline = DocumentFormat.OpenXml.Drawing.Outline
type ANoFill = DocumentFormat.OpenXml.Drawing.NoFill
type ANoAutoFit = DocumentFormat.OpenXml.Drawing.NoAutoFit
type AShapeAutoFit = DocumentFormat.OpenXml.Drawing.ShapeAutoFit
type APresetGeometry = DocumentFormat.OpenXml.Drawing.PresetGeometry
type AAdjustValueList = DocumentFormat.OpenXml.Drawing.AdjustValueList
type AShapeGuide = DocumentFormat.OpenXml.Drawing.ShapeGuide
type ATransform2D = DocumentFormat.OpenXml.Drawing.Transform2D
type ATransformGroup = DocumentFormat.OpenXml.Drawing.TransformGroup
type AOffset = DocumentFormat.OpenXml.Drawing.Offset
type AExtents = DocumentFormat.OpenXml.Drawing.Extents
type AChildOffset = DocumentFormat.OpenXml.Drawing.ChildOffset
type AChildExtents = DocumentFormat.OpenXml.Drawing.ChildExtents
type ACustomGeometry = DocumentFormat.OpenXml.Drawing.CustomGeometry
type AShapeGuideList = DocumentFormat.OpenXml.Drawing.ShapeGuideList
type AAdjustHandleList = DocumentFormat.OpenXml.Drawing.AdjustHandleList
type AConnectionSiteList = DocumentFormat.OpenXml.Drawing.ConnectionSiteList
type ARectangle = DocumentFormat.OpenXml.Drawing.Rectangle
type APathList = DocumentFormat.OpenXml.Drawing.PathList
type APath = DocumentFormat.OpenXml.Drawing.Path
type AMoveTo = DocumentFormat.OpenXml.Drawing.MoveTo
type ALineTo = DocumentFormat.OpenXml.Drawing.LineTo
type AQuadraticBezierCurveTo = DocumentFormat.OpenXml.Drawing.QuadraticBezierCurveTo
type ACloseShapePath = DocumentFormat.OpenXml.Drawing.CloseShapePath
type APoint = DocumentFormat.OpenXml.Drawing.Point
type SVGBlip = DocumentFormat.OpenXml.Office2019.Drawing.SVG.SVGBlip
type ATable = DocumentFormat.OpenXml.Drawing.Table
type ATableProperties = DocumentFormat.OpenXml.Drawing.TableProperties
type ATableGrid = DocumentFormat.OpenXml.Drawing.TableGrid
type AGridColumn = DocumentFormat.OpenXml.Drawing.GridColumn
type ATableRow = DocumentFormat.OpenXml.Drawing.TableRow
type ATableCell = DocumentFormat.OpenXml.Drawing.TableCell
type ATableCellProperties = DocumentFormat.OpenXml.Drawing.TableCellProperties
type ALeftBorderLineProperties = DocumentFormat.OpenXml.Drawing.LeftBorderLineProperties
type ARightBorderLineProperties = DocumentFormat.OpenXml.Drawing.RightBorderLineProperties
type ATopBorderLineProperties = DocumentFormat.OpenXml.Drawing.TopBorderLineProperties
type ABottomBorderLineProperties = DocumentFormat.OpenXml.Drawing.BottomBorderLineProperties
type AGraphic = DocumentFormat.OpenXml.Drawing.Graphic
type AGraphicData = DocumentFormat.OpenXml.Drawing.GraphicData
type ASourceRectangle = DocumentFormat.OpenXml.Drawing.SourceRectangle
type PBackground = DocumentFormat.OpenXml.Presentation.Background
type PBackgroundProperties = DocumentFormat.OpenXml.Presentation.BackgroundProperties
type ABlip = DocumentFormat.OpenXml.Drawing.Blip
type ABlipExtensionList = DocumentFormat.OpenXml.Drawing.BlipExtensionList
type ABlipExtension = DocumentFormat.OpenXml.Drawing.BlipExtension
type AStretch = DocumentFormat.OpenXml.Drawing.Stretch
type AFillRectangle = DocumentFormat.OpenXml.Drawing.FillRectangle
type APictureLocks = DocumentFormat.OpenXml.Drawing.PictureLocks
type ALineSpacing = DocumentFormat.OpenXml.Drawing.LineSpacing
type ASpaceBefore = DocumentFormat.OpenXml.Drawing.SpaceBefore
type ASpaceAfter = DocumentFormat.OpenXml.Drawing.SpaceAfter
type ASpacingPoints = DocumentFormat.OpenXml.Drawing.SpacingPoints
type ANoBullet = DocumentFormat.OpenXml.Drawing.NoBullet
type ALatinFont = DocumentFormat.OpenXml.Drawing.LatinFont
type AEastAsianFont = DocumentFormat.OpenXml.Drawing.EastAsianFont
type AComplexScriptFont = DocumentFormat.OpenXml.Drawing.ComplexScriptFont
type AMasterColorMapping = DocumentFormat.OpenXml.Drawing.MasterColorMapping
type ATheme = DocumentFormat.OpenXml.Drawing.Theme
type AThemeElements = DocumentFormat.OpenXml.Drawing.ThemeElements
type AColorScheme = DocumentFormat.OpenXml.Drawing.ColorScheme
type AFontScheme = DocumentFormat.OpenXml.Drawing.FontScheme
type AMajorFont = DocumentFormat.OpenXml.Drawing.MajorFont
type AMinorFont = DocumentFormat.OpenXml.Drawing.MinorFont
type AFormatScheme = DocumentFormat.OpenXml.Drawing.FormatScheme
type AFillStyleList = DocumentFormat.OpenXml.Drawing.FillStyleList
type ALineStyleList = DocumentFormat.OpenXml.Drawing.LineStyleList
type AEffectStyleList = DocumentFormat.OpenXml.Drawing.EffectStyleList
type AEffectStyle = DocumentFormat.OpenXml.Drawing.EffectStyle
type AEffectList = DocumentFormat.OpenXml.Drawing.EffectList
type ABackgroundFillStyleList = DocumentFormat.OpenXml.Drawing.BackgroundFillStyleList
type ADark1Color = DocumentFormat.OpenXml.Drawing.Dark1Color
type ALight1Color = DocumentFormat.OpenXml.Drawing.Light1Color
type ADark2Color = DocumentFormat.OpenXml.Drawing.Dark2Color
type ALight2Color = DocumentFormat.OpenXml.Drawing.Light2Color
type AAccent1Color = DocumentFormat.OpenXml.Drawing.Accent1Color
type AAccent2Color = DocumentFormat.OpenXml.Drawing.Accent2Color
type AAccent3Color = DocumentFormat.OpenXml.Drawing.Accent3Color
type AAccent4Color = DocumentFormat.OpenXml.Drawing.Accent4Color
type AAccent5Color = DocumentFormat.OpenXml.Drawing.Accent5Color
type AAccent6Color = DocumentFormat.OpenXml.Drawing.Accent6Color
type AHyperlink = DocumentFormat.OpenXml.Drawing.Hyperlink
type AFollowedHyperlinkColor = DocumentFormat.OpenXml.Drawing.FollowedHyperlinkColor
type ASchemeColor = DocumentFormat.OpenXml.Drawing.SchemeColor

type PPlaceholderValues = DocumentFormat.OpenXml.Presentation.PlaceholderValues
type PSlideLayoutValues = DocumentFormat.OpenXml.Presentation.SlideLayoutValues
type PSlideSizeValues = DocumentFormat.OpenXml.Presentation.SlideSizeValues
type PTimeNodeValues = DocumentFormat.OpenXml.Presentation.TimeNodeValues
type PTimeNodeRestartValues = DocumentFormat.OpenXml.Presentation.TimeNodeRestartValues
type PTimeNodeFillValues = DocumentFormat.OpenXml.Presentation.TimeNodeFillValues
type PTimeNodePresetClassValues = DocumentFormat.OpenXml.Presentation.TimeNodePresetClassValues
type PNextActionValues = DocumentFormat.OpenXml.Presentation.NextActionValues
type PTriggerEventValues = DocumentFormat.OpenXml.Presentation.TriggerEventValues
type PColorSchemeIndexValues = DocumentFormat.OpenXml.Drawing.ColorSchemeIndexValues
type ATextAlignmentTypeValues = DocumentFormat.OpenXml.Drawing.TextAlignmentTypeValues
type ATextFontAlignmentValues = DocumentFormat.OpenXml.Drawing.TextFontAlignmentValues
type ATextAnchoringTypeValues = DocumentFormat.OpenXml.Drawing.TextAnchoringTypeValues
type ATextWrappingValues = DocumentFormat.OpenXml.Drawing.TextWrappingValues
type AShapeTypeValues = DocumentFormat.OpenXml.Drawing.ShapeTypeValues
type ASchemeColorValues = DocumentFormat.OpenXml.Drawing.SchemeColorValues

/// A resolved presentation placeholder.  The index is the value written to
/// p:ph/@idx and must be unique within its part.
type Placeholder = { Type: PPlaceholderValues; Index: uint32 }

/// Roles that may appear on a slide master.  Subtitle is deliberately absent:
/// ECMA-376 ST_PlaceholderType does not allow it on a slide master.
type MasterSlot = MasterTitle | MasterAuthor | MasterFooter | MasterSlideNumber

module internal Builder =
    let i32 (n: int) = Int32Value n
    let i64 (n: int64) = Int64Value n
    let u32 (n: uint32) = UInt32Value n
    let str (value: string) = StringValue value
    let hex (value: string) = HexBinaryValue value
    let points (n: int) = int (Math.Round(Units.points n * 100.))
    let emu (n: int) = int (Units.emu n)
    let boolValue (value: bool) = BooleanValue value

    let add (parent: OpenXmlElement) (child: OpenXmlElement) = parent.AppendChild child |> ignore

    let solid (color: string) =
        let fill = ASolidFill()
        add fill (ARgbColorModelHex(Val = hex color))
        fill

    let noLine () =
        let line = AOutline()
        add line (ANoFill())
        line

    let preset (name: AShapeTypeValues) adjustment =
        let geometry = APresetGeometry()
        geometry.Preset <- EnumValue<AShapeTypeValues>(name)
        let arguments = AAdjustValueList()
        adjustment
        |> Option.iter (fun value -> add arguments (AShapeGuide(Name = str "adj", Formula = str $"val {value}")))
        add geometry arguments
        geometry

    let transform2D (bounds: Bounds) =
        let transform = ATransform2D()
        add transform (AOffset(X = i64 (Units.emu bounds.X), Y = i64 (Units.emu bounds.Y)))
        add transform (AExtents(Cx = i64 (Units.emu bounds.Width), Cy = i64 (Units.emu bounds.Height)))
        transform

    let groupTree () =
        let tree = PShapeTree()
        let nonVisual = PNonVisualGroupShapeProperties()
        add nonVisual (PNonVisualDrawingProperties(Id = u32 1u, Name = str ""))
        add nonVisual (PNonVisualGroupShapeDrawingProperties())
        add nonVisual (PApplicationNonVisualDrawingProperties())
        add tree nonVisual
        let properties = PGroupShapeProperties()
        let transform = ATransformGroup()
        add transform (AOffset(X = i64 0L, Y = i64 0L))
        add transform (AExtents(Cx = i64 0L, Cy = i64 0L))
        add transform (AChildOffset(X = i64 0L, Y = i64 0L))
        add transform (AChildExtents(Cx = i64 0L, Cy = i64 0L))
        add properties transform
        add tree properties
        tree

    let bodyProperties () =
        let properties = ABodyProperties()
        properties.Wrap <- EnumValue<ATextWrappingValues>(ATextWrappingValues.None)
        properties.LeftInset <- i32 0
        properties.RightInset <- i32 0
        properties.TopInset <- i32 0
        properties.BottomInset <- i32 0
        properties.Anchor <- EnumValue<ATextAnchoringTypeValues>(ATextAnchoringTypeValues.Top)
        add properties (ANoAutoFit())
        properties

    let footerBodyProperties () =
        let properties = ABodyProperties()
        properties.Wrap <- EnumValue<ATextWrappingValues>(ATextWrappingValues.Square)
        properties.LeftInset <- i32 0
        properties.RightInset <- i32 0
        properties.TopInset <- i32 0
        properties.BottomInset <- i32 0
        properties.Anchor <- EnumValue<ATextAnchoringTypeValues>(ATextAnchoringTypeValues.Bottom)
        add properties (AShapeAutoFit())
        properties

    type TextFonts = { Roles: FontRoles; Faces: Map<string, FontFace> }

    let textFonts (deck: Deck) =
        { Roles = deck.FontRoles; Faces = deck.Fonts |> Array.map (fun face -> face.Id, face) |> Map.ofArray }

    let styleFace fonts style = fonts.Faces[FontRoles.face fonts.Roles style]

    let private configureFace (properties: ATextCharacterPropertiesType) color (style: Style) size family =
        properties.Language <- str "en-US"
        properties.FontSize <- i32 (points size)
        properties.Bold <- boolValue style.Bold
        properties.Italic <- boolValue style.Italic
        add properties (solid color)
        add properties (ALatinFont(Typeface = str family))

    let private runProperties color style size family =
        let properties = ARunProperties()
        configureFace properties color style size family
        properties

    let private alignmentValue = function
        | Left -> ATextAlignmentTypeValues.Left
        | Center -> ATextAlignmentTypeValues.Center
        | Right -> ATextAlignmentTypeValues.Right

    let runStyleSize = function
        | Glyphs run -> run.Style, run.Size
        | InlineMath formula -> Style.plain, formula.Size

    let runFace fonts = function
        | Glyphs run -> fonts.Faces[run.Font]
        | InlineMath _ -> styleFace fonts Style.plain

    let private fragmentProperties fonts color size (fragment: TextFragment) =
        runProperties color fragment.Style size fonts.Faces[fragment.Font].Family

    let mathNamespace = "http://schemas.microsoft.com/office/drawing/2010/main"

    let private mathZone fonts color (formula: InlineFormula) =
        let rec append (parent: OpenXmlElement) (node: MathNode<TextFragment>) =
            match node with
            | MathSymbol fragment ->
                let properties = RunProperties()
                add properties (NormalText())
                let text = DocumentFormat.OpenXml.Math.Text(fragment.Text)
                if String.IsNullOrWhiteSpace fragment.Text then
                    text.Space <- EnumValue<SpaceProcessingModeValues>(SpaceProcessingModeValues.Preserve)
                let run = Run(properties, fragmentProperties fonts color formula.Size fragment, text)
                add parent run
            | MathGroup nodes -> List.iter (append parent) nodes
            | MathScripts(nucleus, subscript, superscript) ->
                let control = ControlProperties()
                add control (runProperties color Style.plain formula.Size (styleFace fonts Style.plain).Family)
                let basis = Base()
                append basis nucleus
                let below = SubArgument()
                List.iter (append below) subscript
                let above = SuperArgument()
                List.iter (append above) superscript
                match subscript, superscript with
                | [], _ ->
                    let properties = SuperscriptProperties()
                    add properties control
                    add parent (Superscript(properties, basis, above))
                | _, [] ->
                    let properties = SubscriptProperties()
                    add properties control
                    add parent (Subscript(properties, basis, below))
                | _ ->
                    let properties = SubSuperscriptProperties()
                    add properties control
                    add parent (SubSuperscript(properties, basis, below, above))
        let math = OfficeMath()
        List.iter (append math) formula.Nodes
        // TextMath is modeled as a leaf by the SDK although PowerPoint's
        // DrawingML extension allows an OMML tree here.
        let zone = OpenXmlUnknownElement("a14", "m", mathNamespace)
        add zone math
        zone

    let alternateMath (containsMath: bool) (create: bool -> OpenXmlElement) =
        if not containsMath then create false
        else
            let choice = AlternateContentChoice(Requires = str "a14")
            choice.AddNamespaceDeclaration("a14", mathNamespace)
            add choice (create true)
            let fallback = AlternateContentFallback()
            add fallback (create false)
            AlternateContent(choice, fallback) :> OpenXmlElement

    let paragraph fonts nativeMath color alignment (lines: MeasuredRun array array) spacing field (defaultStyle, defaultSize) =
        let first = lines |> Array.tryPick Array.tryHead
        let style, size = first |> Option.map runStyleSize |> Option.defaultValue
                              (defaultStyle, Units.fromPoints defaultSize)
        let face = first |> Option.map (runFace fonts) |> Option.defaultWith (fun () -> styleFace fonts style)
        let family = face.Family
        let paragraph = AParagraph()
        let properties = AParagraphProperties()
        properties.Alignment <- EnumValue<ATextAlignmentTypeValues>(alignmentValue alignment)
        properties.LeftMargin <- i32 0
        properties.Indent <- i32 0
        properties.FontAlignment <- EnumValue<ATextFontAlignmentValues>(ATextFontAlignmentValues.Baseline)
        match spacing with
        | Some amount ->
            let lineSpacing = ALineSpacing()
            add lineSpacing (ASpacingPoints(Val = i32 (points amount)))
            add properties lineSpacing
        | None -> ()
        let spaceBefore = ASpaceBefore()
        add spaceBefore (ASpacingPoints(Val = i32 0))
        add properties spaceBefore
        let spaceAfter = ASpaceAfter()
        add spaceAfter (ASpacingPoints(Val = i32 0))
        add properties spaceAfter
        add properties (ANoBullet())
        let defaultRun = ADefaultRunProperties()
        configureFace defaultRun color style size family
        add properties defaultRun
        add paragraph properties
        match field with
        | Some(guid, cached) ->
            let field = AField()
            field.Id <- str guid
            field.Type <- str "slidenum"
            add field (runProperties color style size family)
            add field (AText(cached))
            add paragraph field
        | None ->
            for i in 0 .. lines.Length - 1 do
                if i > 0 then
                    let lineBreak = ABreak()
                    add lineBreak (runProperties color style size family)
                    add paragraph lineBreak
                for measured in lines[i] do
                    match measured with
                    | Glyphs fragment ->
                        add paragraph (ARun(fragmentProperties fonts color fragment.Size fragment, AText(fragment.Text)))
                    | InlineMath formula when nativeMath -> add paragraph (mathZone fonts color formula)
                    | InlineMath formula ->
                        let baseline = formula.Bounds.Y + formula.Bounds.Height - formula.Depth
                        for fragment in formula.Nodes |> Seq.collect MathNode.symbols do
                            let properties = fragmentProperties fonts color formula.Size fragment
                            let shift = baseline - fragment.Glyphs[0].Y
                            if shift <> 0 then
                                properties.Baseline <- i32 (int (Math.Round(float shift * 100000. / float formula.Size)))
                            add paragraph (ARun(properties, AText(fragment.Text)))
        let endRun = AEndParagraphRunProperties()
        configureFace endRun color style size family
        add paragraph endRun
        paragraph

    let textBodyWith body fonts nativeMath color alignment lines spacing field defaultText =
        let bodyElement = PTextBody()
        add bodyElement body
        add bodyElement (AListStyle())
        add bodyElement (paragraph fonts nativeMath color alignment lines spacing field defaultText)
        bodyElement

    let textBody fonts nativeMath color alignment lines spacing field defaultText =
        textBodyWith (bodyProperties()) fonts nativeMath color alignment lines spacing field defaultText

    let emptyTextBody () =
        let body = PTextBody()
        add body (ABodyProperties())
        add body (AListStyle())
        let paragraph = AParagraph()
        add paragraph (AEndParagraphRunProperties(Language = str "en-US"))
        add body paragraph
        body

    let textShapeWith body fonts nativeMath (id: int) name (placeholder: Placeholder option) (bounds: Bounds) color alignment lines spacing field defaultText =
        let shape = PShape()
        let nonVisual = PNonVisualShapeProperties()
        add nonVisual (PNonVisualDrawingProperties(Id = UInt32Value (uint32 id), Name = str name))
        let drawingProperties = PNonVisualShapeDrawingProperties()
        if placeholder.IsNone then drawingProperties.TextBox <- boolValue true
        add nonVisual drawingProperties
        let applicationProperties = PApplicationNonVisualDrawingProperties()
        placeholder
        |> Option.iter (fun value ->
            add applicationProperties
                (PPlaceholderShape(Type = EnumValue<PPlaceholderValues>(value.Type), Index = u32 value.Index)))
        add nonVisual applicationProperties
        add shape nonVisual
        let properties = PShapeProperties()
        add properties (transform2D bounds)
        add properties (preset AShapeTypeValues.Rectangle None)
        add properties (ANoFill())
        add properties (noLine())
        add shape properties
        add shape (textBodyWith body fonts nativeMath color alignment lines spacing field defaultText)
        shape

    let textShape fonts nativeMath (id: int) name (placeholder: Placeholder option) (bounds: Bounds) color alignment lines spacing field defaultText =
        textShapeWith (bodyProperties()) fonts nativeMath id name placeholder bounds color alignment lines spacing field defaultText

    let decoration (id: int) name (bounds: Bounds) (geometry: OpenXmlElement) fill =
        let shape = PShape()
        let nonVisual = PNonVisualShapeProperties()
        add nonVisual (PNonVisualDrawingProperties(Id = UInt32Value (uint32 id), Name = str name))
        add nonVisual (PNonVisualShapeDrawingProperties())
        add nonVisual (PApplicationNonVisualDrawingProperties())
        add shape nonVisual
        let properties = PShapeProperties()
        add properties (transform2D bounds)
        add properties geometry
        add properties (solid fill)
        add properties (noLine())
        add shape properties
        // PowerPoint 365 normalises text-less p:sp elements by adding this
        // canonical empty body.  Emit it proactively on every shape.
        add shape (emptyTextBody())
        shape

    let slotPlaceholder =
        function
        | Title -> Some { Type = PPlaceholderValues.Title; Index = 0u }
        | Subtitle -> Some { Type = PPlaceholderValues.SubTitle; Index = 1u }
        | Author -> Some { Type = PPlaceholderValues.Body; Index = 2u }
        | Footer -> Some { Type = PPlaceholderValues.Footer; Index = 10u }
        | FooterRight -> None
        | SlideNumber -> Some { Type = PPlaceholderValues.SlideNumber; Index = 11u }

    let masterPlaceholder = function
        | MasterTitle -> { Type = PPlaceholderValues.Title; Index = 0u }
        | MasterAuthor -> { Type = PPlaceholderValues.Body; Index = 2u }
        | MasterFooter -> { Type = PPlaceholderValues.Footer; Index = 10u }
        | MasterSlideNumber -> { Type = PPlaceholderValues.SlideNumber; Index = 11u }

    let masterSlot = function
        | MasterTitle -> Title
        | MasterAuthor -> Author
        | MasterFooter -> Footer
        | MasterSlideNumber -> SlideNumber

    let masterName = function
        | MasterTitle -> "Title"
        | MasterAuthor -> "Author"
        | MasterFooter -> "Footer"
        | MasterSlideNumber -> "SlideNumber"
