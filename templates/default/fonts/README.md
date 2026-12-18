# Bundled fonts

- The eight CMU Sans Serif and CMU Typewriter Text TrueType files are from
  [Computer Modern Unicode 0.7.0](https://sourceforge.net/projects/cm-unicode/files/cm-unicode/0.7.0/),
  `cm-unicode-0.7.0-ttf.tar.xz`. See `CMU-OFL.txt`.
- `DejaVuMathTeXGyre.ttf` is the MATH-table face from
  [DejaVu Fonts 2.37](https://github.com/dejavu-fonts/dejavu-fonts/releases/tag/version_2_37),
  `dejavu-fonts-ttf-2.37.tar.bz2`. See `DejaVu-LICENSE.txt`.
- `DejaVuSans.ttf` is the regular face from the same archive. It is used as
  a per-symbol fallback for inline math and permits editable embedding.

From the project root, verify the original files with
`cd templates/default/fonts && sha256sum -c SHA256SUMS`.
