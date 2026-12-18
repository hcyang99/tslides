# Starter deck

Install the runtime dependencies listed in `docs/setup.md` in your initialized
workspace. From the directory containing `tslides.json`, run:

```sh
tslides validate
tslides build
```

Find `talk.pptx`, `talk.pdf`, and `talk.NoAnimation.pdf` in `build/talk/`.
PNG previews are in `build/talk/.tslides/png/`.

Edit `talk.tslides.tex` for content, `tslides.json` to add decks, and
`templates/default/template.json` to change the theme or `madrid-cover` layout
in an initialized workspace. See `docs/authoring.md` for syntax and examples.
