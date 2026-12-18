# Runtime setup

Install the [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
for the published CLI or the .NET 10 SDK to build from source. Deck builds
require LuaHBTeX (`lualatex`), `kpsewhich`, and Poppler's `pdfinfo` and
`pdftocairo` on `PATH`. SVG conversion and the default fonts are bundled.

Build only trusted decks and `.tex`/`.tikz` figures. TSlides runs external
tools with your permissions and without a sandbox. LuaHBTeX runs with
`--no-shell-escape`; each tool invocation has a 60-second timeout.

## Linux

For Debian or Ubuntu, install TeX Live and Poppler through APT:

```sh
sudo apt-get update
sudo apt-get install -y texlive-luatex texlive-latex-recommended texlive-pictures poppler-utils
```

On other distributions, use the equivalent packages. For a direct
[TeX Live](https://tug.org/texlive/) installation, add its `bin/<platform>`
directory to `PATH` and install missing TeX packages with:

```sh
tlmgr install collection-luatex collection-latexrecommended pgfplots
```

Use the OS package manager for Poppler and OS-managed TeX Live. TikZ figures,
including the compiler tour's, require `pgfplots`.

## macOS

Install [MacTeX](https://tug.org/mactex/) and Poppler with Homebrew:

```sh
brew install --cask mactex-no-gui
brew install poppler
```

Open a new shell or add `/Library/TeX/texbin` to `PATH`.

## Windows

Install [MiKTeX](https://miktex.org/download) and Poppler (for example,
`winget install --id oschwartz10612.Poppler --exact --silent`). Open a new
PowerShell session with both tools on `PATH`.

Disable MiKTeX's automatic installer and install the packages before building
to avoid dialogs in headless sessions:

```powershell
initexmf --set-config-value="[MPM]AutoInstall=0"
miktex --disable-installer packages install fontspec unicode-math lualatex-math lua-uni-algos luatexbase ctablestack pgfplots
```

If the LuaLaTeX format needs to be built, use:

```powershell
miktex --disable-installer formats build --engine luahbtex lualatex
```

For an all-users installation, add `--admin` from an elevated terminal.

## Verify the setup

In the shell that will run TSlides:

```sh
dotnet --list-runtimes
lualatex --version
kpsewhich unicode-math.sty
kpsewhich pgfplots.sty
pdfinfo -v
pdftocairo -v
```

Expect `Microsoft.NETCore.App 10.0.x`, `LuaHBTeX`, and a path from each
`kpsewhich` command. Run `tslides build` in an initialized workspace to verify
the full toolchain.
