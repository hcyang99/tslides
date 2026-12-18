# TSlides: Create PPTX from TeX

TSlides builds PDF, editable PowerPoint, and PNG previews from LaTeX-style
slide decks. All three exports share a layout measured by LuaHBTeX.

## Start a deck

Install the [runtime dependencies](docs/setup.md) and put `tslides` on your
`PATH`, or [run it from source](docs/development.md).

```sh
tslides init my-talk
cd my-talk
tslides validate
tslides build
```

Edit `talk.tslides.tex` for content and `templates/default/template.json` for
appearance. Documents go to `build/talk/` and previews to
`build/talk/.tslides/png/`.

## Guides

- [Authoring](docs/authoring.md): deck syntax, templates, and build options.
- [Compiler tour](examples/compiler-tour/compiler-tour.tslides.tex): a deck
  demonstrating tables, math, figures, and click animations.
- [Development](docs/development.md): run from source, test, and debug.
- [Build pipeline](docs/build-pipeline.md): layout, exports, and caching.
- [PowerPoint compatibility](docs/pptx-compatibility.md): package rules and
  desktop verification.

## License

TSlides is dual-licensed under either of

- [MIT license](LICENSE-MIT)
- [Apache License, Version 2.0](LICENSE-APACHE)

at your option.

Unless you explicitly state otherwise, any contribution intentionally submitted
for inclusion in TSlides by you, as defined in the Apache-2.0 license, shall be
dual licensed as above, without any additional terms or conditions.

The bundled fonts in `templates/default/fonts/` remain under their own
licenses; see [`templates/default/fonts/README.md`](templates/default/fonts/README.md).
