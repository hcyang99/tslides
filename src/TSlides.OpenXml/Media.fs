// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides.OpenXml

open System
open System.Collections.Generic
open System.IO
open DocumentFormat.OpenXml
open DocumentFormat.OpenXml.Packaging
open TSlides
open TSlides.OpenXml.Builder

module internal Media =
    type Store =
        { Resources: string
          Assets: Map<string, Asset>
          Images: Dictionary<string, ImagePart * ImagePart> }

    let create (deck: Deck) (resources: string) =
        { Resources = resources
          Assets = deck.Assets |> Array.map (fun asset -> asset.Id, asset) |> Map.ofArray
          Images = Dictionary<string, ImagePart * ImagePart>() }

    let private addImagePart (owner: OpenXmlPart) (kind: PartTypeInfo) (relationship: string) : ImagePart =
        match owner with
        | :? SlidePart as slide -> slide.AddImagePart(kind, relationship)
        | :? SlideLayoutPart as layout -> layout.AddImagePart(kind, relationship)
        | _ -> invalidOp $"Cannot add an image part to '{owner.Uri}'."

    let private addRelationships (owner: OpenXmlPart) (nextRelationship: int ref) (store: Store) assetId =
        let asset =
            match store.Assets.TryFind assetId with
            | Some asset -> asset
            | None -> invalidOp $"Unknown picture asset '{assetId}'."
        match store.Images.TryGetValue assetId with
        | true, (pngPart, svgPart) ->
            let png = $"rId{nextRelationship.Value}"
            let vector = $"rId{nextRelationship.Value + 1}"
            nextRelationship.Value <- nextRelationship.Value + 2
            owner.AddPart(pngPart, png) |> ignore
            owner.AddPart(svgPart, vector) |> ignore
            png, vector
        | _ ->
            let png = $"rId{nextRelationship.Value}"
            let vector = $"rId{nextRelationship.Value + 1}"
            nextRelationship.Value <- nextRelationship.Value + 2
            let pngPart = addImagePart owner ImagePartType.Png png
            use stream = File.OpenRead(Path.Combine(store.Resources, asset.Png))
            pngPart.FeedData stream
            let svgPart = addImagePart owner ImagePartType.Svg vector
            use stream = File.OpenRead(Path.Combine(store.Resources, asset.Svg))
            svgPart.FeedData stream
            store.Images.Add(assetId, (pngPart, svgPart))
            png, vector

    let relationships owner store =
        let localImages = Dictionary<string, string * string>()
        let nextRelationship = ref 2
        fun assetId ->
            match localImages.TryGetValue assetId with
            | true, ids -> ids
            | _ ->
                let ids = addRelationships owner nextRelationship store assetId
                localImages.Add(assetId, ids)
                ids

    let picture (id: int) name (png: string) (vector: string) (image: Picture) =
        let picture = PPicture()
        let nonVisual = PNonVisualPictureProperties()
        add nonVisual (PNonVisualDrawingProperties(Id = UInt32Value(uint32 id), Name = str name, Description = str image.Source))
        let drawingProperties = PNonVisualPictureDrawingProperties()
        add drawingProperties (APictureLocks(NoChangeAspect = boolValue true))
        add nonVisual drawingProperties
        add nonVisual (PApplicationNonVisualDrawingProperties())
        add picture nonVisual
        let bounds, crop =
            match image.Clip with
            | Some clip when image.Bounds.Width > clip.Width || image.Bounds.Height > clip.Height ->
                let fraction extent overflow =
                    if extent <= 0 then 0
                    else min 50000 (max 0 (int (Math.Round(50000. * float overflow / float extent))))
                let horizontal = fraction image.Bounds.Width (image.Bounds.Width - clip.Width)
                let vertical = fraction image.Bounds.Height (image.Bounds.Height - clip.Height)
                clip, Some(horizontal, vertical)
            | _ -> image.Bounds, None
        let fill = PBlipFill()
        let blip = ABlip(Embed = str png)
        let extensions = ABlipExtensionList()
        let extension = ABlipExtension(Uri = str "{96DAC541-7B7A-43D3-8B79-37D633B846F1}")
        add extension (SVGBlip(Embed = str vector))
        add extensions extension
        add blip extensions
        add fill blip
        crop
        |> Option.iter (fun (horizontal, vertical) ->
            let source = ASourceRectangle()
            source.Left <- i32 horizontal
            source.Right <- i32 horizontal
            source.Top <- i32 vertical
            source.Bottom <- i32 vertical
            add fill source)
        let stretch = AStretch()
        add stretch (AFillRectangle())
        add fill stretch
        add picture fill
        let properties = PShapeProperties()
        add properties (Builder.transform2D bounds)
        add properties (Builder.preset AShapeTypeValues.Rectangle None)
        add picture properties
        picture
