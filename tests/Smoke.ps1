param(
    [string]$QuickLookPath = "$PSScriptRoot\..\..\QuickLook\Build\Debug",
    [string]$PluginPath = "$PSScriptRoot\..\bin\Release"
)

# Run in a fresh Windows PowerShell 5.1 STA process, as QuickLook uses .NET Framework.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Windows.Forms
$app = [Windows.Application]::new()
$app.Resources['SegoeFluent'] = [Windows.Media.FontFamily]::new('Segoe Fluent Icons')
$app.Resources['SegoeMDL2'] = [Windows.Media.FontFamily]::new('Segoe MDL2 Assets')
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Threading.DispatcherSynchronizationContext]::new())

$ql = (Resolve-Path -LiteralPath $QuickLookPath).Path
[void][Reflection.Assembly]::LoadFrom("$ql\QuickLook.Common.dll")
foreach ($name in 'ImageViewer', 'PDFViewer') {
    [void][Reflection.Assembly]::LoadFrom("$ql\QuickLook.Plugin\QuickLook.Plugin.$name\QuickLook.Plugin.$name.dll")
}
[void][Reflection.Assembly]::LoadFrom((Resolve-Path "$PluginPath\QuickLook.Plugin.PDLViewer.dll").Path)

$plugin = [QuickLook.Plugin.PDLViewer.Plugin]::new()
$plugin.Init()
$context = [QuickLook.Common.Plugin.ContextObject]::new()
$context.add_PropertyChanged({
    param($sender, $eventArgs)
    if ($eventArgs.PropertyName -eq 'ViewerContent' -and $sender.ViewerContent) {
        $view = $sender.ViewerContent
        $view.Measure($sender.PreferredSize)
        $view.Arrange([Windows.Rect]::new($sender.PreferredSize))
        $view.UpdateLayout()
    }
})

function Open-TestPreview([string]$Path, [int]$Pages = 1) {
    if (!$plugin.CanHandle($Path)) { throw "Unexpected rejection of $Path" }
    $plugin.Cleanup()
    $context.Reset()
    $plugin.Prepare($Path, $context)
    $plugin.View($Path, $context)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($context.IsBusy) {
        if ($timer.Elapsed.TotalSeconds -gt 10) { throw "Preview timed out for $Path" }
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 10
    }
    $viewer = $context.ViewerContent
    if ($Pages -eq 0) {
        if (!$viewer.Text) { throw "Expected an error message for $Path" }
    } elseif ($viewer.TotalPages -ne $Pages -or !$viewer.FindName('pagePanel').Source) {
        throw "Missing rendered page or wrong page count for $Path. $($viewer.Text)"
    }
}

function Get-PreviewPixel([double]$X, [double]$Y) {
    $source = $context.ViewerContent.FindName('pagePanel').Source
    $bitmap = [Windows.Media.Imaging.FormatConvertedBitmap]::new($source, [Windows.Media.PixelFormats]::Bgra32, $null, 0)
    $pixel = [byte[]]::new(4)
    $rect = [Windows.Int32Rect]::new($bitmap.PixelWidth * $X, $bitmap.PixelHeight * $Y, 1, 1)
    $bitmap.CopyPixels($rect, $pixel, 4, 0)
    return [Windows.Media.Color]::FromRgb($pixel[2], $pixel[1], $pixel[0])
}

$previousTemp = $env:TEMP
$folder = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ("PDLTest-" + [guid]::NewGuid()))
try {
    $env:TEMP = $folder.FullName
    foreach ($file in 'modern.ai', 'unrelated.prn', 'other.txt', 'truncated.eps') {
        $text = switch ($file) {
            'modern.ai' { '%PDF-1.7' }
            'unrelated.prn' { 'a spreadsheet' }
            'other.txt' { '%!PS-Adobe-3.0' }
            'truncated.eps' { '%!' }
        }
        [IO.File]::WriteAllText("$folder\$file", $text)
        if ($plugin.CanHandle("$folder\$file")) { throw "Unexpected match for $file" }
    }

    Open-TestPreview "$PSScriptRoot\Samples\Triangle.ai"
    $size = $context.ViewerContent.PdfDocumentWrapper.PdfDocument.PageSizes[0]
    if ($size.Width -ne 180 -or $size.Height -ne 120) { throw "Incorrect artboard bounds $size" }
    $center = Get-PreviewPixel 0.5 0.5
    if ($center.B -le $center.R -or (Get-PreviewPixel 0.05 0.05).R -lt 245) { throw 'Incorrect AI rendering' }

    $artwork = [IO.File]::ReadAllText("$PSScriptRoot\Samples\Triangle.ai")
    $legacy = $artwork.Replace(' EPSF-3.0', '')
    [IO.File]::WriteAllText("$folder\legacy.ai", $legacy)
    Open-TestPreview "$folder\legacy.ai"
    $size = $context.ViewerContent.PdfDocumentWrapper.PdfDocument.PageSizes[0]
    if ($size.Width -ne 180 -or $size.Height -ne 120) { throw 'Lost the artboard without EPSF' }
    if ([IO.File]::ReadAllText("$folder\legacy.ai") -cne $legacy) { throw 'Source was modified' }

    # A DOS EPS header gives the offset and length of the PostScript section.
    $header = [byte[]]::new(30)
    ([byte[]](0xc5, 0xd0, 0xd3, 0xc6)).CopyTo($header, 0)
    [BitConverter]::GetBytes($header.Length).CopyTo($header, 4)
    [BitConverter]::GetBytes($artwork.Length).CopyTo($header, 8)
    $header[28] = $header[29] = 255
    [IO.File]::WriteAllBytes("$folder\binary.eps", ($header + [Text.Encoding]::ASCII.GetBytes($artwork)))
    Open-TestPreview "$folder\binary.eps"
    if ((Get-PreviewPixel 0.5 0.5).R -gt 100) { throw 'Missing EPS artwork' }

    $pages = "$folder\$([char]0x56fe) 100%.PS"
    Copy-Item -LiteralPath "$PSScriptRoot\Samples\TwoPages.ps" -Destination $pages
    Open-TestPreview $pages 2
    if ((Get-PreviewPixel 0.5 0.5).G -gt 30) { throw 'Missing red first page' }
    $context.ViewerContent.CurrentPage = 1
    if ((Get-PreviewPixel 0.5 0.5).R -gt 30 -or !$context.Title.StartsWith('2 / 2')) { throw 'Paging failed' }

    $escape = [char]27
    [IO.File]::WriteAllText("$folder\job.pdl", "${escape}E${escape}&l0OHello`f${escape}E")
    Open-TestPreview "$folder\job.pdl"
    [IO.File]::WriteAllText("$folder\invalid.ps", "%!PS`nInvalidCommand showpage")
    Open-TestPreview "$folder\invalid.ps" 0

    # Switch away while the interpreter is still running. No stale callback or job should survive.
    [IO.File]::WriteAllText("$folder\slow.ps", "%!PS`n{} loop")
    $plugin.View("$folder\slow.ps", $context)
    Start-Sleep -Milliseconds 350
    Open-TestPreview "$PSScriptRoot\Samples\Triangle.ai"
    if (!$context.Title.EndsWith('Triangle.ai')) { throw 'A cancelled preview replaced the current title' }
    if (Get-ChildItem -LiteralPath $folder -Filter 'QuickLook.PDL-*') { throw 'Leaked a conversion directory' }
    Write-Output 'Passed detection, AI bounds and pixels, paging, printer job, error and cancellation tests.'
}
finally {
    $plugin.Cleanup()
    $env:TEMP = $previousTemp
    if ($folder.Parent.FullName -eq (Resolve-Path -LiteralPath $previousTemp).Path.TrimEnd('\') -and $folder.Name -like 'PDLTest-*') {
        Remove-Item -LiteralPath $folder.FullName -Force -Recurse
    }
}
