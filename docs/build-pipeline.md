# Deck build pipeline

```text
tslides.json + .tslides.tex + template and fonts
  → DeckSource → prepared assets + LuaHBTeX measurements → Deck (layout IR)
      ├─ Skia     → PDF, NoAnimation.pdf, PNG previews
      └─ Open XML → PPTX
```

## From source to measured layout

1. [`Program.fs`](../src/TSlides.Cli/Program.fs) resolves the workspace and
   [`Parser.fs`](../src/TSlides.Core/Parser.fs) produces a `DeckSource` with
   authored IDs and source locations.
2. [`Build.fs`](../src/TSlides.Core/Build.fs) stages fonts and checks the slide
   cache. [`TeX.fs`](../src/TSlides.Core/TeX.fs) prepares single-page PDFs,
   outlined SVGs, and PNG fallbacks for figures and display equations. LuaHBTeX
   handles TeX figures; [TSlides.Svg](../src/TSlides.Svg/Program.fs) converts
   SVG input to PDF with Skia; Poppler checks PDFs and makes the derivatives.
   TeX trims fractional SVG viewport padding without rescaling the artwork.
3. [`layout.tex`](../src/TSlides.Core/Runtime/layout.tex) tags TeX boxes and
   text. LuaHBTeX shapes and lays them out;
   [`measure.lua`](../src/TSlides.Core/Runtime/measure.lua) writes bounds,
   baselines, and glyph positions to `layout.jsonl`.
4. `TeX.fs` joins measurements to the authored content and checks overflow.
   `Build.fs` assembles measured and cached slides in deck order. Both exporters
   receive the resulting `Deck` and its staged assets.

## The shared layout

[`Model.fs`](../src/TSlides.Core/Model.fs) defines the IR. Geometry uses integer
TeX scaled points (`sp`) from a top-left origin. One inch is `72.27 × 65,536`
scaled points, `72` PDF points (`Units.points`), or `914,400` DrawingML EMU
(`Units.emu`).

Slide `elements` are in paint order. A block can emit multiple elements with
distinct `id` values and a shared `blockId` for animation. Text stores positioned
glyphs and styled runs. Slides reference layouts that carry shared backgrounds
and artwork. Inspect the versioned JSON and assets with `--emit-ir`; see
[Debug a rendering issue](development.md#debug-a-rendering-issue).

## PDF and PNG: Skia

[`TSlides.Skia/Export.fs`](../src/TSlides.Skia/Export.fs) draws positioned
glyphs, shapes, table rules, and SVGs onto PDF or bitmap surfaces. Click frames
reuse geometry and change element visibility.

## PPTX: Open XML

[`TSlides.OpenXml/Export.fs`](../src/TSlides.OpenXml/Export.fs) creates one
slide part per authored slide. [`Content.fs`](../src/TSlides.OpenXml/Content.fs)
places objects and maps block IDs to shape IDs for timing.
[`Builder.fs`](../src/TSlides.OpenXml/Builder.fs) writes editable runs and
native inline math using the measured positions and line breaks.
[`Fonts.fs`](../src/TSlides.OpenXml/Fonts.fs) embeds all faces of the sans
family and used mono or named families, plus the inline math fallback if used.
See [PowerPoint compatibility](pptx-compatibility.md) for package rules.

## Incremental builds and output publication

- `<deck output>/.tslides/build.json` tracks the build key, resolved tools,
  inputs, and output hashes. A fully current build skips TeX and exports.
- `<manifest outDir>/.tslides/cache/` stores measured slides and prepared
  assets. [`Cache.fs`](../src/TSlides.Core/Cache.fs) tracks TeX figure
  dependencies from `.fls` logs so edits to includes invalidate dependent
  figures and slides.
- `<manifest outDir>/.tslides/tex-fonts-v1/` stores the prepared `luaotfload`
  cache. Each TeX job copies it into a private `TEXMFCACHE`. Jobs use private
  home and temp directories and a controlled environment.

`--rebuild` bypasses deck, slide, and asset cache reads; a valid font cache can
still be reused. The CLI stages all requested exports and previews, then
publishes under a per-deck lock with rollback on move failures. It records
`build.json` after publishing and saving any requested IR.
