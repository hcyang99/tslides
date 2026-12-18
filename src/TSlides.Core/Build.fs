// SPDX-License-Identifier: MIT OR Apache-2.0

namespace TSlides

open System
open System.IO

module Build =
    let private usedAssets (slide: Slide) =
        Array.append slide.LayoutElements slide.Elements
        |> Array.choose (fun element ->
            match element.Paint with
            | PicturePaint picture -> Some picture.AssetId
            | _ -> None)
        |> Set.ofArray

    let private blockLocations (source: DeckSource) =
        let locations = Collections.Generic.Dictionary<string, Location>()
        let rec block (value: Block) =
            locations[value.Id] <- value.At
            match value.Body with
            | Panel(_, _, _, children) -> for child in children do content child
            | _ -> ()
        and content (value: Content) =
            match value with
            | Block value -> block value
            | Columns((_, left), (_, right)) -> for child in left @ right do content child
            | Gap _ -> ()
        for slide in source.Slides do
            locations[slide.Id] <- slide.At
            for child in slide.Content do content child
        locations

    let private withCurrentLocation (locations: Collections.Generic.Dictionary<string, Location>) (source: DeckSource) (slide: Slide) =
        let current = source.Slides |> List.tryFind (fun authored -> authored.Id = slide.Id)
        match current with
        | Some authored ->
            let elements =
                slide.Elements |> Array.map (fun (element: Element) ->
                    let root =
                        match element.Id.IndexOf '/' with
                        | index when index > 0 -> element.Id.Substring(0, index)
                        | _ -> element.Id
                    let location =
                        [ element.Id; root; element.BlockId ]
                        |> List.tryPick (fun key ->
                            match locations.TryGetValue key with
                            | true, at -> Some at
                            | _ -> None)
                    match location with
                    | Some at -> { element with At = at }
                    | None -> element)
            { slide with At = authored.At; Elements = elements; Clicks = authored.Clicks }
        | None -> slide

    let compileWithCache (template: ResolvedTemplate) scratch resources cache fontCacheRoot force (source: DeckSource) =
        Templates.validateDeck template source
        Templates.stageFonts template resources
        let selected =
            source.Slides |> List.mapi (fun index _ -> index, index + 1) |> Array.ofList
        let keys = selected |> Array.map (fun (index, number) -> Cache.slideKey cache template source number source.Slides[index])
        let load (index: int) =
            if force then None
            else
                match Cache.readSlide cache keys[index] with
                | Some entry when entry.Assets |> Array.forall (fun asset ->
                    [ asset.Pdf; asset.Svg; asset.Png ]
                    |> List.forall (fun name ->
                        File.Exists(Path.Combine(Cache.slideDirectory cache keys[index], "assets", name)))) ->
                    Some entry
                | _ -> None
        let locations = blockLocations source
        let cached = Array.init selected.Length load
        let missing =
            selected |> Array.indexed |> Array.choose (fun (position, value) ->
                if cached[position].IsNone then Some value else None)
        let fresh =
            if Array.isEmpty missing then None
            else Some(TeX.compileSelected template scratch resources (Some cache) fontCacheRoot force missing source)
        let freshByIndex =
            match fresh with
            | None -> Map.empty
            | Some deck -> missing |> Array.mapi (fun position value -> fst value, deck.Slides[position]) |> Map.ofArray
        let freshAssets =
            match fresh with Some deck -> deck.Assets | None -> [||]
        let allAssets = Collections.Generic.Dictionary<string, Asset>()
        let addAsset (asset: Asset) = if not (allAssets.ContainsKey asset.Id) then allAssets.Add(asset.Id, asset)
        for asset in freshAssets do addAsset asset
        let slides =
            selected |> Array.mapi (fun position (index, _) ->
                match cached[position] with
                | Some entry ->
                    Cache.copySlideAssets cache keys[position] entry.Assets resources
                    for asset in entry.Assets do addAsset asset
                    withCurrentLocation locations source entry.Slide
                | None ->
                    let slide = freshByIndex[index]
                    let used = usedAssets slide
                    let assets = freshAssets |> Array.filter (fun asset -> used.Contains asset.Id)
                    let stableKey = Cache.slideKey cache template source (snd selected[position]) source.Slides[index]
                    Cache.writeSlide cache stableKey slide assets resources |> ignore
                    for asset in assets do addAsset asset
                    slide)
        TeX.assemble template source slides (allAssets.Values |> Seq.sortBy (fun asset -> asset.Id) |> Seq.toArray)
