# Develop TSlides

## Build and test

Install the .NET 10 SDK and follow the [runtime setup guide](setup.md).
Tests also use Poppler's `pdftoppm`, `pdftotext`, and `pdffonts`. From the
repository root:

```sh
dotnet build TSlides.slnx
dotnet test TSlides.slnx
```

Run the CLI from source with `dotnet run --project src/TSlides.Cli --` followed
by a command, or use `dotnet /path/to/tslides.dll` in place of `tslides`.
The default test run excludes the
[desktop PowerPoint and LibreOffice checks](pptx-compatibility.md#automated-desktop-tests).

## Where to make changes

| Project | Responsibility |
| --- | --- |
| [`TSlides.Cli`](../src/TSlides.Cli/) | Commands, workspace initialization, build options, and output publication. |
| [`TSlides.Core`](../src/TSlides.Core/) | Parsing, manifest and template loading, LuaHBTeX layout, the shared deck model, and incremental caches. |
| [`TSlides.Svg`](../src/TSlides.Svg/) | Convert a source SVG to the PDF used by the asset pipeline. |
| [`TSlides.Skia`](../src/TSlides.Skia/) | Render PDF and PNG from the shared layout. |
| [`TSlides.OpenXml`](../src/TSlides.OpenXml/) | Write editable PowerPoint slides, design parts, fonts, and click timing. |
| [`TSlides.Tests`](../src/TSlides.Tests/) | Source validation, CLI and workspace behavior, rendering, and desktop compatibility. |

For the handoff between these projects, see the [build pipeline](build-pipeline.md).
For templates and workspace configuration, see the
[default template](../templates/default/template.json) and the
[manifest and template schemas](../schemas/).

## Debug a rendering issue

Build the compiler tour with the CLI from your checkout and save its measured
layout:

```sh
dotnet run --project src/TSlides.Cli -- build --manifest examples/compiler-tour/tslides.json --emit-ir
```

The deck is in `build/compiler-tour/`, with `compiler-tour.ir.json` and
`compiler-tour.assets/` under `.tslides/`. To trace wrapping or placement, try
the `overview` block on the `architecture` slide in the
[compiler tour](../examples/compiler-tour/compiler-tour.tslides.tex).

1. Find the slide by `id` and text by `blockId` in the IR. Check
   `paint.value.bounds`, `paint.value.lines`, and the font referenced by each run.
2. If the measurements are wrong, start in `TeX.fs`, `Runtime/layout.tex`, or
   `Runtime/measure.lua`. If only the PDF or PNG differs, start in
   `TSlides.Skia/Export.fs`.
3. For PowerPoint, compare with `compiler-tour.NoAnimation.pdf` and inspect the
   slide XML and relationships inside the PPTX. Start in
   `TSlides.OpenXml/Content.fs` for placement or `TSlides.OpenXml/Builder.fs` for
   text. Compare slideshow playback on `clicks` with the step PNGs.

Use `--rebuild` to rerun asset and layout jobs and `--diagnostics json` for
structured errors with source locations and IDs. For raw measurements, inspect
`scratch/deck/layout.jsonl` before staging cleanup or use the compiler path in
[`TestSupport.compile`](../src/TSlides.Tests/TestSupport.fs).

## Choose a test

| Change | Start here |
| --- | --- |
| Slide syntax, validation, or diagnostic locations | [`AuthoringTests.fs`](../src/TSlides.Tests/AuthoringTests.fs) |
| Measured geometry, line breaks, assets, or exporter output | [`RenderingTests.fs`](../src/TSlides.Tests/RenderingTests.fs) |
| Workspace setup, caching, or output publication | [`WorkspaceTests.fs`](../src/TSlides.Tests/WorkspaceTests.fs) |
| External tools, `PATH`, or dependency invalidation | [`PortabilityTests.fs`](../src/TSlides.Tests/PortabilityTests.fs) |

Run a focused suite, for example:

```sh
dotnet test TSlides.slnx --filter "FullyQualifiedName~RenderingTests"
```

Use the [slide fixtures](../src/TSlides.Tests/Fixtures/README.md) for animation,
inline math, and figure examples.

## Add a slide feature

1. Add syntax and validation in `Parser.fs` and represent it in `Model.fs`,
   retaining source locations and authored IDs for diagnostics.
2. Implement layout in `TeX.fs` and the TeX/Lua runtime. Check cache keys and
   serialization when adding measured inputs or IR cases.
3. Check both exporters and update the relevant tests and the
   [authoring guide](authoring.md).
