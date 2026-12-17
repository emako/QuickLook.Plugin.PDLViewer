# QuickLook.Plugin.PDLViewer

Preview page description language files in [QuickLook for Windows](https://github.com/QL-Win/QuickLook).
This includes PostScript-based Adobe Illustrator files such as the Illustrator 3 drawings
described in [QuickLook issue #1978](https://github.com/QL-Win/QuickLook/issues/1978).

## Installation and use

Use QuickLook 4.6 (x64) on Windows with .NET Framework 4.8. Keep QuickLook's
bundled PDFViewer and ImageViewer plugins enabled. The plugin package includes
the rendering engine, so you don't need to install Ghostscript separately.

1. Start QuickLook, select `QuickLook.Plugin.PDLViewer.qlplugin` in File Explorer, and press **Space**.
2. Click **Install**, then quit and restart QuickLook.
3. Select a legacy `.ai` file, an `.eps` file, or another supported file and press **Space** to preview it.

Hold **Ctrl** and scroll the mouse wheel to zoom. For multipage documents,
click a thumbnail to switch pages.

## Supported formats

| Format | Extensions | Recognition |
| --- | --- | --- |
| Legacy Adobe Illustrator | `.ai`, `.ait` | PostScript or binary EPS |
| Encapsulated PostScript | `.eps`, `.epsf`, `.epsi` | PostScript or DOS binary EPS |
| PostScript | `.ps` | PostScript, including Ctrl+D and PJL prefixes |
| Printer jobs | `.pdl`, `.prn`, `.pjl`, `.pcl`, `.pcl5`, `.pcl6`, `.pclxl`, `.pxl` | PostScript, PCL escape sequences, PCL XL headers or PJL |
| XPS and OpenXPS | `.xps`, `.oxps` | ZIP package |

The extension alone cannot identify the contents of a print job. Plain text printer
exports and proprietary printer languages are outside the supported set. Legacy
Illustrator files need a printable PostScript representation, including any required
drawing procedures. PDF-compatible Illustrator files stay with QuickLook's PDF viewer.
QuickLook cannot preview Illustrator files that contain only private editing data.

## How it works

The plugin reads a short header before claiming a file. A separate x64 process
uses [Ghostscript.NET](https://github.com/ArtifexSoftware/Ghostscript.NET) and
the bundled [GhostPDL library](https://www.nuget.org/packages/Ghostscript.NativeAssets/10.8.2)
to produce a temporary PDF. It runs with `-dSAFER` and `-dEPSCrop`. For artwork
with a bounding box but no EPSF declaration, the renderer adds the declaration
to a temporary copy. The original file stays unchanged.

QuickLook's PDF viewer displays the result from memory. The plugin removes the
temporary directory after conversion and stops an active renderer when the preview
closes or switches files. Conversion is limited to 30 seconds and 128 MiB of PDF output.

## Build and test

On Windows, use a .NET SDK with `.slnx` support (tested with SDK 11) and the
.NET Framework 4.6.2 and 4.8 targeting packs. NuGet supplies QuickLook.Common,
Ghostscript.NET and the native binaries.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

The installer is written to `QuickLook.Plugin.PDLViewer.qlplugin` in the repository root.
For a quick manual check, preview [Triangle.ai](tests/Samples/Triangle.ai) and
[TwoPages.ps](tests/Samples/TwoPages.ps). Expect a blue triangle on a tightly
cropped page and a two-page document with red and green rectangles.

Run the integration tests with 64-bit Windows PowerShell and the directory
containing `QuickLook.Common.dll` and the bundled plugins.

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\tests\Smoke.ps1 -QuickLookPath ..\QuickLook\Build\Debug
```

The tests load QuickLook's WPF controls without starting the tray app. Pass
`-PluginPath` to test an extracted installer instead of `bin\Release`.

## Third-party software

See [third-party notices](THIRD-PARTY-NOTICES.md) and the
[GNU AGPL v3 text](LICENSE-AGPL.txt) for the bundled Artifex components.
