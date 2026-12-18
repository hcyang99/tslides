# Slide fixtures

- [`animated.tslides.tex`](animated.tslides.tex) covers click groups and
  live slide numbers.
- [`inline-math.tslides.tex`](inline-math.tslides.tex) covers editable inline
  equations and fallback glyphs in prose and table cells.
- [`chart.tikz`](chart.tikz) is a PGFPlots figure used in rendering tests.

To check animation interactively, register `animated.tslides.tex` in a
workspace manifest, build with `--format pptx`, and play the slideshow:

| State | Panel | Right-hand reveal | Exit-only line | Persistent text |
| --- | --- | --- | --- | --- |
| Initial | hidden | hidden | visible | visible |
| After click 1 | visible | visible | visible | visible |
| After click 2 | hidden | visible | hidden | visible |

The click timing follows a
[PowerPoint-authored Appear example](https://comp.nus.edu.sg/~vldb2010/slidestopost/2/ppt/slides/slide8.xml):
`tmRoot → mainSeq → indefinite click → zero-delay group`. The group sets
`style.visibility` on every shape emitted for the target block. See
[PowerPoint compatibility](../../../docs/pptx-compatibility.md) for desktop tests.
