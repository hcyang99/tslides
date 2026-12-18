# Authoring slides

## A minimal deck

```tex
\begin{deck}
  \title{Measurements}
  \author{Ada Example}
  \maketitleslide[id=opening]

  \begin{slide}[id=summary]{Results}
    \para{The samples satisfy \math{x_i \leq 10}.}
    \para[id=takeaway]{The result is \textbf{repeatable}.}
    \appear[step=1]{takeaway}
  \end{slide}
\end{deck}
```

## Workspaces

After [setting up the runtime](setup.md), run `tslides init my-talk` and
`cd my-talk`. `init` takes a new or empty directory and defaults to the
current directory. It copies a starter deck (`talk.tslides.tex`), the
editable default template (`templates/default/template.json`), these guides,
and schemas under `.tslides/schemas/`.

`tslides.json` lists decks, with one `.tslides.tex` source per deck. Paths
are relative to the manifest. Set `template` or `outDir` at workspace level
or override either on a deck. This minimal manifest uses the bundled template
and the default `build` output directory:

```json
{
  "version": 1,
  "decks": [
    { "name": "talk", "source": "talk.tslides.tex" }
  ]
}
```

## Build and validate

```sh
tslides validate
tslides build
tslides build talk --format pdf-no-animation
```

`validate` checks the manifest, templates, deck syntax, and direct asset paths
without TeX or external tool discovery. `build` defaults to all decks and all
three document formats: `pdf`, `pptx`, and `pdf-no-animation`.

| Option | Effect |
| --- | --- |
| `--manifest FILE` | Select a manifest for `validate` or `build`. |
| `--format FORMAT` | Select an export; repeat for multiple formats. |
| `--emit-ir` | Save the versioned layout and assets under the deck's `.tslides/`. |
| `--rebuild` | Bypass the build cache, including when a new file shadows a TeX include. |
| `--font-cache DIR` | Override the LuaLaTeX font cache location (default: `<outDir>/.tslides/tex-fonts-v1/`). |
| `--diagnostics json` | Write structured errors to standard error. |

The starter writes `talk.pdf`, `talk.NoAnimation.pdf`, and `talk.pptx` to
`build/talk/`. Builds also write or reuse 1920-pixel-wide PNG previews in
`build/talk/.tslides/png/`, regardless of the requested document formats.

PDF and PNG show the initial state and one frame per click. For example,
`slide-002-step-000.png` is the initial state on animated slide 2;
`slide-001.png` is an unanimated slide. `talk.NoAnimation.pdf` shows every
block on one page per authored slide. PowerPoint keeps native click effects,
editable text and inline equations, and live slide numbers. Figures and
display equations are SVG pictures with PNG fallbacks.

## Slide content

Use unique slide and block IDs matching `[a-z][a-z0-9-]*`. Paragraph IDs
are optional unless you need to target the paragraph in an animation.

- **Prose:** Use `\para{...}` or `\textbox[id=...]{...}`. Whitespace collapses;
  use `\\` for a line break, `\ ` for a preserved space, and `\textbf`,
  `\emph`, or `\texttt` for inline styles. Use `variant=mono` for a monospaced
  text box.
- **Lists and panels:** Use `bullets` or `enumerate` with `\item`. A
  `panel` (`kind=info`, `example`, or `alert`) can hold paragraphs, text boxes,
  lists, and display equations. `variant=code` uses a monospaced body; use
  `\\` for line breaks and `\ ` for indentation.
- **Columns and spacing:** Put two `column` environments inside `columns`.
  Both are top-aligned; `[weight=...]` is a positive integer (default `1`).
  Replace automatic spacing with `\gap{small}`, `\gap{medium}`, or
  `\gap{large}` (3, 6, or 12 pt by default).
- **Tables:** Use `\begin{table}[id=...,cols=lr]` with an optional braced
  caption, an optional `\head`, and at least one `\row`. Supply one braced
  cell per `l`, `c`, or `r`; use `|` for a group divider (`cols=lrr|rr`).
  Use `\\` to break lines within a cell. The caption animates with the table.
- **Math:** Use `\math{...}` for compact inline math with one level of scripts;
  use `\math{a/b}` for an inline ratio. Put stacked fractions, radicals, large
  operators, stretchy delimiters, and matrices in `\begin{equation}[id=...]`.
  The default template uses CMU, with DejaVu Sans for missing inline symbols
  and DejaVu Math TeX Gyre for display math.

### Images

`\image[id=workflow,width=85]{figures/workflow.pdf}{Workflow caption}` uses
85% of the available width, preserving aspect ratio (default width: 100%).
Paths are literal and relative to the deck. Use single-page PDF, SVG, PNG,
or JPEG. A `.tex` figure must be a self-contained LaTeX document producing
one tight page. A `.tikz` figure is a fragment that gets the template fonts,
TikZ/PGFPlots, and built-in styles such as `flowarrow` and `deck axis`.
Figures can load includes or images relative to their own directory.

Set TikZ swatches in the template's `figureColors` (for example,
`"LabPurple": "7040A0"` for `fill=LabPurple`). Built-in swatches include
`SkyBlue`, `Orange`, `Green`, `Coral`, and `Amethyst`, plus shared colors such
as `ink` and `muted`. A standalone `.tex` figure can load the palette with
`\usepackage{xcolor}` and `\input{figure-colors.tex}` before `\begin{document}`.

### Animations

Put click actions at the end of the slide, for example `\appear[step=1]{id}`
followed by `\disappear[step=2]{id}`. Targets must be direct blocks on the slide
or in a column. Steps start at 1 without gaps; actions in the same step play
together. A block can appear and disappear once each. It starts hidden if it
has an `\appear` action; otherwise it starts visible.

## Templates

Edit the initialized template or select a partial JSON file with
`"template": "lab.json"` in the manifest. Partial templates merge onto the
bundled default (160 × 90 mm). Canvas and artwork geometry use millimeters;
text sizes, spacing, and table measurements use points. Colors are six hex
digits without `#`. For all properties, see `tslides-template-v1.schema.json`.

### Fonts

`fonts` can replace `sans`, `mono`, `inlineMathFallback`, and `displayMath`
independently. For `sans`, `mono`, or a named family used in layout text boxes,
provide `regular`, `bold`, `italic`, and `boldItalic` together. These must be
static TrueType faces from one family, with editable embedding permitted.
The regular inline fallback also requires editable embedding. The display font
must be a static OpenType font (`.ttf` or `.otf`) with a `MATH` table.
Use font file paths relative to the template that declares them.

### Backgrounds and custom layouts

**Managed slides** use the built-in title or content layout. Set
`background=name` on a slide to select a named background; the default is
`default`. Use `background=none` to keep the template base color without
artwork. Backgrounds leave the content geometry unchanged.

**Custom slides** use a named `layouts` entry for covers or dividers. They
use positioned text boxes to display metadata. Body blocks and animations are
only available on managed slides. The starter uses `layout=madrid-cover`
on `\maketitleslide`. This `lab.json` example uses your `artwork/band.svg`
as a divider background:

```json
{
  "backgrounds": {
    "lab": {
      "backgroundColor": "F4F8F7",
      "artwork": [{ "src": "artwork/band.svg", "rectMm": [0, 82, 160, 8] }]
    }
  },
  "layouts": {
    "lab-divider": {
      "background": "lab",
      "textBoxes": {
        "title": { "field": "title", "rectMm": [12, 28, 136, 16], "sizePt": 20 }
      }
    }
  }
}
```

```tex
\begin{customslide}[id=methods,layout=lab-divider]{Methods}
\end{customslide}
```

- Artwork takes a single-page PDF, SVG, PNG, or JPEG, relative to the template.
  `rectMm` is `[x, y, width, height]` from the top left. `fit` defaults to
  `contain` when a rectangle is supplied and `cover` (fill and crop) for
  full-slide artwork. The canvas clips artwork at its edges.
- Layout names `title` and `content` are reserved. A layout's `background`
  defaults to `default`. Text boxes require `rectMm` and `sizePt`; their
  default font is `sans`, alignment is `left`, and color is `ink`. Text wraps
  within the box; overflow is a build error.
- `field` defaults to the box name. Use `title`, `subtitle`, `author`,
  `footerLeft` (also `footer` or `footer-left`), `footerRight` (also
  `footer-right`), `slideNumber`, or a deck field set with `\field{name}{value}`.
  A box is omitted if its optional field has no value.

### Footers and slide numbers

Each footer side resolves in order: slide declaration, deck declaration, then
template `footers.left` or `footers.right`. Use `\footer{...}` for the left or
`\footer[side=right]{...}` for the right. An empty declaration hides that side;
repeat declarations for the same side on a slide are errors. Use `\\` for a
line break. Wrapped footers grow upward.

Managed title slides count but display neither footers nor numbers. On
managed content slides, numbers are shown by default; use
`\footer[numbers=off]{...}` at deck level to disable them. Custom layouts
show these values through their text boxes. An explicit slide footer on a
custom slide without a matching box goes in the standard bottom corner if
it fits without overlapping other text. In a layout, the legacy `footer`
field stays top-aligned until it would overflow its box; the side-specific
fields are bottom-aligned.
