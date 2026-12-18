// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides.OpenXml

open System
open System.Collections.Generic
open System.IO
open DocumentFormat.OpenXml
open DocumentFormat.OpenXml.Packaging
open TSlides
open TSlides.OpenXml.Builder

module internal Content =
    // DrawingML anchors at the top, while the measured line has a baseline.
    let private ascent fonts (run: MeasuredRun) =
        int (Math.Round(float (snd (runStyleSize run)) * (runFace fonts run).AscentRatio))

    let private textBounds fonts x width baseline (runs: MeasuredRun array) =
        let minimum = Units.fromPoints 1.
        let size = runs |> Array.fold (fun n run -> max n (snd (runStyleSize run))) minimum
        let minimumRise = int (Math.Round(float minimum * (styleFace fonts Style.plain).AscentRatio))
        let rise = runs |> Array.fold (fun n run -> max n (ascent fonts run)) minimumRise
        { X = x
          Y = baseline - rise
          Width = max width (Units.fromPoints 1.)
          Height = size * 3 / 2 }

    let private mathRuns = Array.exists (function InlineMath _ -> true | _ -> false)

    let private polygon (shape: Shape) =
        let width, height = shape.Bounds.Width, shape.Bounds.Height
        let radius = min shape.Corner (min (width / 2) height)
        let point x y = APoint(X = str (string x), Y = str (string y))
        let move x y =
            let element = AMoveTo()
            add element (point x y)
            element
        let line x y =
            let element = ALineTo()
            add element (point x y)
            element
        let quadratic ax ay x y =
            let element = AQuadraticBezierCurveTo()
            add element (point ax ay)
            add element (point x y)
            element
        let geometry = ACustomGeometry()
        add geometry (AAdjustValueList())
        add geometry (AShapeGuideList())
        add geometry (AAdjustHandleList())
        add geometry (AConnectionSiteList())
        add geometry (ARectangle(Left = str "l", Top = str "t", Right = str "r", Bottom = str "b"))
        let paths = APathList()
        let path = APath(Width = i64 (int64 width), Height = i64 (int64 height))
        if shape.Role = "panel-strip" then
            add path (move 0 height)
            add path (line 0 radius)
            add path (quadratic 0 0 radius 0)
            add path (line (width - radius) 0)
            add path (quadratic width 0 width radius)
            add path (line width height)
        else
            add path (move 0 0)
            add path (line width (height / 2))
            add path (line 0 height)
        add path (ACloseShapePath())
        add paths path
        add geometry paths
        geometry

    let private decoration id name (shape: Shape) =
        let geometry: OpenXmlElement =
            match shape.Role with
            | "panel-strip" | "bullet-right" -> polygon shape :> OpenXmlElement
            | _ when shape.Corner > 0 ->
                let small = min shape.Bounds.Width shape.Bounds.Height
                let adjustment = min 50000 (int (int64 shape.Corner * 100000L / int64 small))
                Builder.preset AShapeTypeValues.RoundRectangle (Some adjustment) :> OpenXmlElement
            | _ -> Builder.preset AShapeTypeValues.Rectangle None :> OpenXmlElement
        Builder.decoration id name shape.Bounds geometry shape.Fill

    let private table fonts (template: SlideTemplate) nativeMath (id: int) name (grid: TableGrid) =
        let frame = PGraphicFrame()
        let nonVisual = PNonVisualGraphicFrameProperties()
        add nonVisual (PNonVisualDrawingProperties(Id = UInt32Value (uint32 id), Name = str name))
        add nonVisual (PNonVisualGraphicFrameDrawingProperties())
        add nonVisual (PApplicationNonVisualDrawingProperties())
        add frame nonVisual
        let transform = PTransform()
        transform.Offset <- AOffset(X = i64 (Units.emu grid.Bounds.X), Y = i64 (Units.emu grid.Bounds.Y))
        transform.Extents <- AExtents(Cx = i64 (Units.emu grid.Bounds.Width), Cy = i64 (Units.emu grid.Bounds.Height))
        add frame transform
        let graphic = AGraphic()
        let data = AGraphicData(Uri = str "http://schemas.openxmlformats.org/drawingml/2006/table")
        let table = ATable()
        add table (ATableProperties())
        let columns = ATableGrid()
        for column in grid.Columns do
            add columns (AGridColumn(Width = i64 (Units.emu column.Width)))
        add table columns
        for rowIndex, row in Array.indexed grid.Rows do
            let tableRow = ATableRow(Height = i64 (Units.emu row.Height))
            let topRule = TableRules.horizontal template.Table grid rowIndex
            let bottomRule = TableRules.horizontal template.Table grid (rowIndex + 1)
            for columnIndex, cell in Array.indexed row.Cells do
                let text = cell.Text
                let lines = text.Lines |> Array.map _.Runs
                let top =
                    match lines |> Array.tryFind (Array.isEmpty >> not) with
                    | Some runs ->
                        let rise = runs |> Array.map (ascent fonts) |> Array.max
                        max 0 (text.Lines[0].Baseline - cell.Bounds.Y - rise)
                    | None -> text.Bounds.Y - cell.Bounds.Y
                let left = text.Bounds.X - cell.Bounds.X
                let right = cell.Bounds.Width - left - text.Bounds.Width
                let spacing =
                    if text.Lines.Length > 1 then Some(text.Lines[1].Baseline - text.Lines[0].Baseline)
                    else None
                let cellBody = ATextBody()
                add cellBody (Builder.bodyProperties())
                add cellBody (AListStyle())
                add cellBody
                    (Builder.paragraph fonts nativeMath text.Color text.Alignment lines spacing None (Style.plain, template.Text.Table))
                let tableCell = ATableCell()
                add tableCell cellBody
                let properties = ATableCellProperties()
                properties.LeftMargin <- i32 (Builder.emu left)
                properties.RightMargin <- i32 (Builder.emu right)
                properties.TopMargin <- i32 (Builder.emu top)
                properties.BottomMargin <- i32 0
                properties.Anchor <- EnumValue<ATextAnchoringTypeValues>(ATextAnchoringTypeValues.Top)
                let border (line: DocumentFormat.OpenXml.Drawing.LinePropertiesType) width =
                    if width = 0 then add line (ANoFill())
                    else
                        line.Width <- i32 (Builder.emu width)
                        add line (Builder.solid template.Colors["ink"])
                    add properties line
                border (ALeftBorderLineProperties()) (TableRules.vertical template.Table grid columnIndex)
                border (ARightBorderLineProperties()) (TableRules.vertical template.Table grid (columnIndex + 1))
                border (ATopBorderLineProperties()) topRule
                border (ABottomBorderLineProperties()) bottomRule
                add properties (ANoFill())
                add tableCell properties
                add tableRow tableCell
            add table tableRow
        add data table
        add graphic data
        add frame graphic
        frame

    let private timing (clicks: Click array) (shapes: Dictionary<string, ResizeArray<int>>) =
        let mutable id = 0
        let nextId () =
            id <- id + 1
            uint32 id
        let node () =
            let element = PCommonTimeNode()
            element.Id <- u32 (nextId())
            element
        let children (element: PCommonTimeNode) =
            let list = PChildTimeNodeList()
            add element list
            list
        let delay (element: PCommonTimeNode) value =
            let list = PStartConditionList()
            let condition = PCondition()
            condition.Delay <- str value
            add list condition
            add element list
        let timing = PTiming()
        let nodes = PTimeNodeList()
        add timing nodes
        let rootPar = PParallelTimeNode()
        add nodes rootPar
        let root = node ()
        root.Duration <- str "indefinite"
        root.Restart <- EnumValue<PTimeNodeRestartValues>(PTimeNodeRestartValues.Never)
        root.NodeType <- EnumValue<PTimeNodeValues>(PTimeNodeValues.TmingRoot)
        add rootPar root
        let rootChildren = children root
        let sequence = PSequenceTimeNode()
        sequence.Concurrent <- boolValue true
        sequence.NextAction <- EnumValue<PNextActionValues>(PNextActionValues.Seek)
        add rootChildren sequence
        let sequenceNode = node ()
        sequenceNode.Duration <- str "indefinite"
        sequenceNode.NodeType <- EnumValue<PTimeNodeValues>(PTimeNodeValues.MainSequence)
        add sequence sequenceNode
        let clickList = children sequenceNode
        for click in clicks do
            let clickPar = PParallelTimeNode()
            add clickList clickPar
            let clickNode = node ()
            clickNode.Fill <- EnumValue<PTimeNodeFillValues>(PTimeNodeFillValues.Hold)
            add clickPar clickNode
            delay clickNode "indefinite"
            let clickChildren = children clickNode
            let innerPar = PParallelTimeNode()
            add clickChildren innerPar
            let innerNode = node ()
            innerNode.Fill <- EnumValue<PTimeNodeFillValues>(PTimeNodeFillValues.Hold)
            add innerPar innerNode
            delay innerNode "0"
            let effects = children innerNode
            let mutable first = true
            for action in click.Actions do
                for shape in shapes[action.Target] do
                    let effectPar = PParallelTimeNode()
                    add effects effectPar
                    let effect = node ()
                    effect.PresetId <- i32 1
                    effect.PresetClass <-
                        EnumValue<PTimeNodePresetClassValues>(
                            if action.Kind = Appear then PTimeNodePresetClassValues.Entrance
                            else PTimeNodePresetClassValues.Exit)
                    effect.PresetSubtype <- i32 0
                    effect.Fill <- EnumValue<PTimeNodeFillValues>(PTimeNodeFillValues.Hold)
                    effect.NodeType <-
                        EnumValue<PTimeNodeValues>(
                            if first then PTimeNodeValues.ClickEffect
                            else PTimeNodeValues.WithEffect)
                    add effectPar effect
                    delay effect "0"
                    let set = PSetBehavior()
                    add (children effect) set
                    let behavior = PCommonBehavior()
                    add set behavior
                    let behaviorNode = node ()
                    behaviorNode.Duration <- str "1"
                    behaviorNode.Fill <- EnumValue<PTimeNodeFillValues>(PTimeNodeFillValues.Hold)
                    add behavior behaviorNode
                    delay behaviorNode "0"
                    let target = PTargetElement()
                    add target (PShapeTarget(ShapeId = str (string shape)))
                    add behavior target
                    let attributes = PAttributeNameList()
                    add attributes (PAttributeName(Text = "style.visibility"))
                    add behavior attributes
                    let value = PToVariantValue()
                    add value
                        (PStringVariantValue(Val = str (if action.Kind = Appear then "visible" else "hidden")))
                    add set value
                    first <- false
        let navigation (list: OpenXmlCompositeElement) (event: PTriggerEventValues) =
            let condition = PCondition()
            condition.Event <- EnumValue<PTriggerEventValues>(event)
            condition.Delay <- str "0"
            let target = PTargetElement()
            add target (PSlideTarget())
            add condition target
            add list condition
        let previous = PPreviousConditionList()
        navigation previous PTriggerEventValues.OnPrevious
        add sequence previous
        let next = PNextConditionList()
        navigation next PTriggerEventValues.OnNext
        add sequence next
        timing

    let slide fonts (deck: Deck) (source: Slide) (slidePart: SlidePart) (media: Media.Store) =
        let imageRelationships = Media.relationships slidePart media
        let targets = Dictionary<string, ResizeArray<int>>()
        let mutable shapeId = 1

        let allocate (element: Element) =
            shapeId <- shapeId + 1
            if not (targets.ContainsKey element.BlockId) then targets.Add(element.BlockId, ResizeArray())
            targets[element.BlockId].Add shapeId
            shapeId

        let page = PSlide()
        let data = PCommonSlideData(Name = str source.Id)
        add page data
        let tree = groupTree()
        add data tree

        let emitPicture (element: Element) (image: Picture) =
            let png, vector = imageRelationships image.AssetId
            add tree (Media.picture (allocate element) element.Id png vector image)

        let emitText (element: Element) (text: TextBox) =
            let mutable slot = text.Slot
            let emit makeBody bounds alignment lines spacing field =
                let id = allocate element
                add tree
                    (alternateMath (Array.exists mathRuns lines) (fun nativeMath ->
                        Builder.textShapeWith (makeBody()) fonts nativeMath id element.Id
                            (slot |> Option.bind slotPlaceholder)
                            bounds text.Color alignment lines spacing field (Style.plain, 14.)))
                slot <- None
            let lines = text.Lines
            let isFooter =
                match text.Slot, text.Field with
                | Some Footer, _ | Some FooterRight, _ -> true
                | _, Some ("footer" | "footerLeft" | "footerRight" | "footer-left" | "footer-right") -> true
                | _ -> false
            if text.Slot = Some SlideNumber || text.Field = Some "slideNumber" then
                let line = lines[0]
                let runs = line.Runs
                let bounds = textBounds fonts text.Bounds.X text.Bounds.Width line.Baseline runs
                let guid = $"{{00000000-0000-4000-8000-{source.Number:D12}}}"
                emit Builder.bodyProperties bounds text.Alignment [|runs|] None (Some(guid, text.LogicalText))
            elif isFooter && lines.Length > 0 then
                let spacing =
                    lines |> Array.pairwise |> Array.map (fun (first, next) -> next.Baseline - first.Baseline)
                    |> fun distances ->
                        if distances.Length > 0 && Array.forall (fun value -> abs(value - distances[0]) < 4) distances then
                            Some distances[0]
                        else None
                emit Builder.footerBodyProperties text.Bounds text.Alignment (lines |> Array.map (fun line -> line.Runs)) spacing None
            else
                let mutable index = 0
                while index < lines.Length do
                    let line = lines[index]
                    let runs = line.Runs
                    let position (values: MeasuredRun array) =
                        match Array.tryHead values with
                        | Some (Glyphs fragment) -> fragment.X
                        | Some (InlineMath formula) -> formula.Bounds.X
                        | None -> text.Bounds.X
                    let firstX = position runs
                    let group = ResizeArray([ runs ])
                    let mutable spacing = None
                    let mutable more = true
                    while more && index + 1 < lines.Length do
                        let next = lines[index + 1]
                        let distance = next.Baseline - lines[index].Baseline
                        if abs(position next.Runs - firstX) < 4
                           && (spacing |> Option.forall (fun value -> abs(value - distance) < 4)) then
                            group.Add next.Runs
                            spacing <- Some distance
                            index <- index + 1
                        else
                            more <- false
                    let bounds =
                        textBounds fonts firstX (text.Bounds.X + text.Bounds.Width - firstX + Units.fromPoints 2.)
                            line.Baseline runs
                    let height = bounds.Height + lines[index].Baseline - line.Baseline
                    emit Builder.bodyProperties { bounds with Height = height } Left (group.ToArray()) spacing None
                    index <- index + 1
                if slot.IsSome then emit Builder.bodyProperties text.Bounds text.Alignment [||] None None

        for element in source.Elements do
            match element.Paint with
            | ShapePaint shape -> add tree (decoration (allocate element) element.Id shape)
            | PicturePaint image -> emitPicture element image
            | TextPaint text -> emitText element text
            | TablePaint grid ->
                let id = allocate element
                let containsMath =
                    grid.Rows |> Array.exists (fun row ->
                        row.Cells |> Array.exists (fun cell -> cell.Text.Lines |> Array.exists (fun line -> mathRuns line.Runs)))
                add tree (alternateMath containsMath (fun nativeMath -> table fonts deck.Template nativeMath id element.Id grid))

        let map = PColorMapOverride()
        add map (AMasterColorMapping())
        add page map
        if source.Clicks.Length > 0 then add page (timing source.Clicks targets)
        slidePart.Slide <- page
