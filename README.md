# QuickLook.Plugin.PDLViewer

Preview page description language files in [QuickLook for Windows](https://github.com/QL-Win/QuickLook).
This includes PostScript-based Adobe Illustrator files such as the Illustrator 3 drawings
described in [QuickLook issue #1978](https://github.com/QL-Win/QuickLook/issues/1978).

## Installation and use

Use QuickLook 4.6 (x64) on Windows with .NET Framework 4.8. The package includes
its own WPF page viewer and rendering engine. Previews work without any other
QuickLook plugins or a separate Ghostscript installation.

1. Start QuickLook, select `QuickLook.Plugin.PDLViewer.qlplugin` in File Explorer, and press **Space**.
2. Click **Install**, then quit and restart QuickLook.
3. Select a legacy `.ai` file, an `.eps` file, or another supported file and press **Space** to preview it.

Hold **Ctrl** and scroll the mouse wheel to zoom. Drag the page to pan and
double-click to fit the window. For multipage documents, click a thumbnail
or scroll past the top or bottom of a page to change pages.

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
drawing procedures. PDLViewer skips PDF-compatible Illustrator files and files
that contain only private editing data.

## How it works

The plugin reads a short header before claiming a file. A separate x64 process
uses [Ghostscript.NET](https://github.com/ArtifexSoftware/Ghostscript.NET) and
the bundled [GhostPDL library](https://www.nuget.org/packages/Ghostscript.NativeAssets/10.8.2)
to render pages directly with the display device. It runs with `-dSAFER` and `-dEPSCrop`. For artwork
with a bounding box but no EPSF declaration, the renderer adds the declaration
to a temporary copy. The original file stays unchanged.

The display callback sends BGR pixels over a pipe to the plugin's WPF page viewer,
which draws the bitmaps directly without a PDF or image file on disk. The first pass
renders the document at 72 DPI. After 32 MiB of previews the renderer sends
thumbnails for subsequent pages. When you switch pages or zoom in, the plugin
requests a sharper rendering of the selected page from the original document
as needed, up to 480 DPI and 25,165,824 pixels per page.

Each render request is limited to 30 seconds, 2,048 pages and 128 MiB of pixel
data. Closing the preview or switching files cancels the active renderer and
removes its temporary working directory.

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

After building, run the integration tests with 64-bit Windows PowerShell.
The tests use the restored `QuickLook.Common` NuGet package and verify that
no other QuickLook plugins load.

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\tests\Smoke.ps1
```

The tests render the WPF preview offscreen without starting the tray app.
Pass `-QuickLookPath` to use a directory containing a specific `QuickLook.Common.dll`
or `-PluginPath` to test an extracted installer instead of `bin\Release`.

## Third-party software

See [third-party notices](THIRD-PARTY-NOTICES.md) and the
[GNU AGPL v3 text](LICENSE-AGPL.txt) for the bundled Artifex components.
