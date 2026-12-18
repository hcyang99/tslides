# PowerPoint compatibility

PowerPoint can repair a package that passes [Open XML SDK](https://learn.microsoft.com/office/open-xml/)
validation. The exporter and regression tests enforce these additional
structure and editability rules.

## Package rules

| Area | Export behavior |
| --- | --- |
| Placeholders | The master uses `title`, `body`, `dt`, `ftr`, and `sldNum`, with unique indices. Slide placeholders match their layout by `type` and `idx`. `p:ph` is under `p:sp/p:nvSpPr/p:nvPr` (MS-OE376 §2.1.1160–1161). |
| Text bodies and styles | Every `p:sp`, including decorations, contains a `p:txBody` with at least one paragraph. The master has `titleStyle`, `bodyStyle`, and `otherStyle` under `p:txStyles`. |
| Part relationships | Each slide points to its layout, and each layout points back to the shared master. The master points to the layouts and owns the relationship to `ppt/theme/theme1.xml` (MS-OE376 §2.1.26–27). |
| Canvas and backgrounds | `p:sldSz` preserves the template dimensions (default: `5760000 × 3240000` EMU). Layouts carry native `p:bg` fills and artwork; slides and layouts share media parts. |
| Pictures | `a:blip` references PNG and `asvg:svgBlip` references SVG (MS-ODRAWXML §1.3.3 and §2.26.1.1). |
| Tables and timing | Tables have a dimensioned grid and rows, with `a:txBody` and `a:tcPr` in each cell. Each `p:spTgt/@spid` resolves to a shape on the same slide. |
| Footers and numbers | Visible managed left footers use native `ftr` placeholders; right footers use bottom-anchored, autofitting text boxes. PowerPoint's Header & Footer **Apply** targets the selected slide. Live `slidenum` fields carry cached text and renumber on insertion. |
| Inline math | `mc:AlternateContent` wraps the shape or table with an editable `a14:m/m:oMath` choice and a DrawingML text fallback ([MS-ODRAWXML §2.2.5](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-odrawxml/853b19c7-68a9-4f9a-a2ae-5e6cb0d02e62)). SDK 3.3 models `a14:m` as a leaf; tests check its children separately. |
| Embedded fonts | `p:embeddedFontLst` points to full faces packaged as uncompressed EOT ([MS-OI29500](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/ea097c57-5794-4624-b08e-017b47051b1d)). The inline math fallback is embedded when a glyph uses it. |

## Manual verification

From the repository root, run
`tslides build --manifest examples/compiler-tour/tslides.json` and open
`build/compiler-tour/compiler-tour.pptx` in desktop PowerPoint.

1. Check that it opens without repair and retains the `TSlides Default`
   theme and `madrid-cover`, `title`, and `content` layouts.
2. Play the `clicks` slide: the first click reveals two panels; the second
   hides the temporary panel and the panel marked “Second click: hide.”
3. Insert a slide and check that the live numbers update.
4. Export a PDF from PowerPoint and compare text alignment with
   `compiler-tour.NoAnimation.pdf`, including bold, monospaced, and table text.

For inline math, build the [inline-math fixture](../src/TSlides.Tests/Fixtures/inline-math.tslides.tex)
from a workspace manifest. In PowerPoint for Mac 365 without CMU or DejaVu Sans
installed, check that `≤`, `≠`, and `∞` stay in the surrounding text and
`∈` stays in its table cell. Edit an equation and its scripts, save and reopen,
then compare spacing and fonts in the exported PDF.

## Automated desktop tests

Both suites are opt-in. The Windows suite needs desktop PowerPoint registered
as `PowerPoint.Application`, a non-elevated interactive session, and Poppler
on `PATH`. It inspects text and timing through COM, checks exported PDFs, and
verifies live renumbering.

```sh
dotnet test TSlides.slnx --filter "Category=PowerPoint"
```

The LibreOffice suite runs on non-Windows systems with LibreOffice Impress
(`soffice` on `PATH`), Fontconfig, and Poppler. It checks the compiler tour's
exported PDF for page count, page size, wrapping, and slide numbers.

```sh
dotnet test TSlides.slnx --filter "Category=LibreOffice"
```
