// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides.OpenXml

open System
open DocumentFormat.OpenXml
open DocumentFormat.OpenXml.Packaging
open TSlides
open TSlides.OpenXml.Builder

type internal DeckParts =
    { Master: SlideMasterPart
      Layouts: SlideLayoutPart array }

module internal Design =
    let private theme textFonts (template: SlideTemplate) =
        let palette = template.Colors
        let theme = ATheme()
        theme.Name <- str template.Name
        let elements = AThemeElements()
        add theme elements

        let colors = AColorScheme()
        colors.Name <- str "TSlides"
        let color name value =
            let element = name ()
            add element (ARgbColorModelHex(Val = hex value))
            element
        colors.Dark1Color <- color (fun () -> ADark1Color()) palette["ink"]
        colors.Light1Color <- color (fun () -> ALight1Color()) palette["background"]
        colors.Dark2Color <- color (fun () -> ADark2Color()) palette["muted"]
        colors.Light2Color <- color (fun () -> ALight2Color()) palette["secondaryBackground"]
        colors.Accent1Color <- color (fun () -> AAccent1Color()) palette["slideTitle"]
        colors.Accent2Color <- color (fun () -> AAccent2Color()) template.FigureColors["Green"]
        colors.Accent3Color <- color (fun () -> AAccent3Color()) palette["exampleHeader"]
        colors.Accent4Color <- color (fun () -> AAccent4Color()) palette["alertHeader"]
        colors.Accent5Color <- color (fun () -> AAccent5Color()) palette["infoHeader"]
        colors.Accent6Color <- color (fun () -> AAccent6Color()) template.FigureColors["Coral"]
        colors.Hyperlink <- color (fun () -> AHyperlink()) palette["deckTitle"]
        colors.FollowedHyperlinkColor <- color (fun () -> AFollowedHyperlinkColor()) palette["followedLink"]
        add elements colors

        let fonts = AFontScheme()
        let sans = (styleFace textFonts Style.plain).Family
        fonts.Name <- str sans
        let major = AMajorFont()
        add major (ALatinFont(Typeface = str sans))
        add major (AEastAsianFont(Typeface = str ""))
        add major (AComplexScriptFont(Typeface = str ""))
        fonts.MajorFont <- major
        let minor = AMinorFont()
        add minor (ALatinFont(Typeface = str sans))
        add minor (AEastAsianFont(Typeface = str ""))
        add minor (AComplexScriptFont(Typeface = str ""))
        fonts.MinorFont <- minor
        add elements fonts

        let format = AFormatScheme()
        format.Name <- str "TSlides"
        let phColor () = ASchemeColor(Val = EnumValue<ASchemeColorValues>(ASchemeColorValues.PhColor))
        let fills = AFillStyleList()
        for _ in 1..3 do
            let fill = ASolidFill()
            add fill (phColor())
            add fills fill
        add format fills
        let lines = ALineStyleList()
        for width in [6350; 12700; 19050] do
            let line = AOutline(Width = i32 width)
            let fill = ASolidFill()
            add fill (phColor())
            add line fill
            add lines line
        add format lines
        let effects = AEffectStyleList()
        for _ in 1..3 do
            let style = AEffectStyle()
            add style (AEffectList())
            add effects style
        add format effects
        let backgrounds = ABackgroundFillStyleList()
        for _ in 1..3 do
            let fill = ASolidFill()
            add fill (phColor())
            add backgrounds fill
        add format backgrounds
        add elements format
        theme

    let private placeholderBounds (deck: Deck) kind layoutId which =
        let measured =
            deck.Slides
            |> Array.filter (fun slide -> slide.Layout = layoutId)
            |> Array.tryPick (fun slide ->
                slide.Elements
                |> Array.tryPick (fun element ->
                    match element.Paint with
                    | TextPaint text when text.Slot = Some which -> Some text.Bounds
                    | _ -> None))
        measured |> Option.defaultWith (fun () ->
            let s = deck.Template.Spacing
            let opening = kind = TitleLayout
            let size role = (Templates.slot deck.Template opening role).Size
            let point = Units.fromPoints
            let lineHeight size = size * deck.Template.Text.NonProseLeadingRatio
            let inset margin y size =
                { X = point margin; Y = point y
                  Width = deck.Canvas.Width - point (2. * margin)
                  Height = point (lineHeight size) }
            let subtitleTop = s.OpeningTop + lineHeight (size Title) + s.AfterOpeningTitle
            let footerHeight = lineHeight (size Footer)
            let footerY = deck.Canvas.Height - point (s.FooterBottom + footerHeight)
            match which with
            | Title when opening -> inset s.OpeningInset s.OpeningTop (size Title)
            | Title -> inset s.SlideTitleInset s.SlideTitleTop (size Title)
            | Subtitle -> inset s.OpeningInset subtitleTop (size Subtitle)
            | Author -> inset s.OpeningInset (subtitleTop + lineHeight (size Subtitle) + s.AfterSubtitle) (size Author)
            | Footer ->
                { X = point s.FooterLeft; Y = footerY
                  Width = deck.Canvas.Width - point (s.FooterLeft + s.FooterGap + s.NumberWidth + s.FooterRight)
                  Height = point footerHeight }
            | FooterRight ->
                { X = point (s.FooterLeft + s.FooterGap); Y = footerY
                  Width = deck.Canvas.Width - point (s.FooterLeft + 2. * s.FooterGap + s.NumberWidth + s.FooterRight)
                  Height = point footerHeight }
            | SlideNumber ->
                { X = deck.Canvas.Width - point (s.FooterRight + s.NumberWidth); Y = footerY
                  Width = point s.NumberWidth; Height = point footerHeight })

    let private placeholders fonts (deck: Deck) (source: Layout) (tree: PShapeTree) =
        source.Slots
        |> Array.iteri (fun i role ->
            let opening = source.Kind = TitleLayout
            let style = Templates.slot deck.Template opening role
            add tree
                (Builder.textShapeWith
                    (if role = Footer then Builder.footerBodyProperties() else Builder.bodyProperties())
                    fonts false (i + 2) (string role) (slotPlaceholder role)
                    (placeholderBounds deck source.Kind source.Id role) style.Color style.Alignment [||] None None (style.Style, style.Size)))

    let private masterPlaceholders fonts (deck: Deck) (tree: PShapeTree) =
        [| MasterTitle; MasterAuthor; MasterFooter; MasterSlideNumber |]
        |> Array.iteri (fun i role ->
            let slot = masterSlot role
            let style = Templates.slot deck.Template false slot
            add tree
                (Builder.textShapeWith
                    (if slot = Footer then Builder.footerBodyProperties() else Builder.bodyProperties())
                    fonts false (i + 2) (masterName role) (Some (masterPlaceholder role))
                    (placeholderBounds deck ContentLayout "" slot) style.Color style.Alignment [||] None None (style.Style, style.Size)))

    let private master fonts (deck: Deck) (part: SlideMasterPart) (layouts: SlideLayoutPart array) =
        let master = PSlideMaster()
        let data = PCommonSlideData(Name = str deck.Template.Name)
        add master data
        let tree = groupTree()
        add data tree
        masterPlaceholders fonts deck tree
        let map = PColorMap()
        map.Background1 <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.Light1)
        map.Text1 <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.Dark1)
        map.Background2 <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.Light2)
        map.Text2 <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.Dark2)
        map.Accent1 <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.Accent1)
        map.Accent2 <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.Accent2)
        map.Accent3 <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.Accent3)
        map.Accent4 <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.Accent4)
        map.Accent5 <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.Accent5)
        map.Accent6 <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.Accent6)
        map.Hyperlink <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.Hyperlink)
        map.FollowedHyperlink <- EnumValue<PColorSchemeIndexValues>(PColorSchemeIndexValues.FollowedHyperlink)
        add master map
        let ids = PSlideLayoutIdList()
        add master ids
        layouts
        |> Array.iteri (fun i layout ->
            let id = PSlideLayoutId(Id = u32 (2147483649u + uint32 i))
            id.RelationshipId <- str (part.GetIdOfPart layout)
            add ids id)
        let headerFooter = PHeaderFooter()
        headerFooter.Header <- boolValue false
        headerFooter.DateTime <- boolValue false
        headerFooter.Footer <- boolValue true
        headerFooter.SlideNumber <- boolValue true
        add master headerFooter
        let styles = PTextStyles()
        add styles (PTitleStyle())
        add styles (PBodyStyle())
        add styles (POtherStyle())
        add master styles
        master

    let private layout fonts deck (media: Media.Store) (source: Layout) (part: SlideLayoutPart) =
        let layout = PSlideLayout()
        let kind = if source.Kind = TitleLayout then PSlideLayoutValues.Title else PSlideLayoutValues.Object
        layout.Type <- EnumValue<PSlideLayoutValues>(kind)
        layout.Preserve <- boolValue true
        let data = PCommonSlideData(Name = str source.Id)
        let background = PBackground()
        let backgroundProperties = PBackgroundProperties()
        add backgroundProperties (Builder.solid source.BackgroundColor)
        add background backgroundProperties
        add data background
        add layout data
        let tree = groupTree()
        add data tree
        let mutable shapeId = source.Slots.Length + 1
        let imageRelationships = Media.relationships part media
        for element in source.Elements do
            match element.Paint with
            | PicturePaint image ->
                shapeId <- shapeId + 1
                let png, vector = imageRelationships image.AssetId
                add tree (Media.picture shapeId element.Id png vector image)
            | _ -> ()
        placeholders fonts deck source tree
        let map = PColorMapOverride()
        add map (AMasterColorMapping())
        add layout map
        let headerFooter = PHeaderFooter()
        let enabled = source.Kind = ContentLayout
        headerFooter.Header <- boolValue false
        headerFooter.DateTime <- boolValue false
        headerFooter.Footer <- boolValue enabled
        headerFooter.SlideNumber <- boolValue enabled
        add layout headerFooter
        layout

    let createParts fonts (presentation: PresentationPart) (deck: Deck) (media: Media.Store) =
        let masterPart = presentation.AddNewPart<SlideMasterPart>("rId1")
        // Create the theme under ppt/theme/theme1.xml, relate it to the
        // master, then drop the temporary presentation-level relationship.
        // The part survives because the master still references it.
        let themePart = presentation.AddNewPart<ThemePart>("rId0")
        themePart.Theme <- theme fonts deck.Template
        masterPart.AddPart(themePart, "rId1") |> ignore
        presentation.DeletePart(themePart) |> ignore
        let layoutParts =
            deck.Layouts
            |> Array.mapi (fun i _ -> masterPart.AddNewPart<SlideLayoutPart>($"rId{i + 2}"))
        for part in layoutParts do part.AddPart(masterPart, "rId1") |> ignore
        masterPart.SlideMaster <- master fonts deck masterPart layoutParts
        layoutParts
        |> Array.iteri (fun i part -> part.SlideLayout <- layout fonts deck media deck.Layouts[i] part)
        { Master = masterPart; Layouts = layoutParts }
