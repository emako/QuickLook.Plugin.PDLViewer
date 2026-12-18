param(
    [string]$QuickLookPath,
    [string]$PluginPath = "$PSScriptRoot\..\bin\Release"
)

# Run in a fresh Windows PowerShell 5.1 STA process, as QuickLook uses .NET Framework.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Windows.Forms
$app = [Windows.Application]::new()
[Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Threading.DispatcherSynchronizationContext]::new())

if (!$QuickLookPath) {
    $assets = Get-Content -Raw "$PSScriptRoot\..\src\QuickLook.Plugin.PDLViewer\obj\project.assets.json" | ConvertFrom-Json
    $common = $assets.libraries.PSObject.Properties | Where-Object { $_.Name -like 'QuickLook.Common/*' }
    $QuickLookPath = Join-Path $assets.project.restore.packagesPath "$($common.Value.path)\lib\net462"
}
$ql = (Resolve-Path -LiteralPath $QuickLookPath).Path
[void][Reflection.Assembly]::LoadFrom("$ql\QuickLook.Common.dll")
[void][Reflection.Assembly]::LoadFrom((Resolve-Path "$PluginPath\QuickLook.Plugin.PDLViewer.dll").Path)

$plugin = [QuickLook.Plugin.PDLViewer.Plugin]::new()
$plugin.Init()
$context = [QuickLook.Common.Plugin.ContextObject]::new()
$context.add_PropertyChanged({
    param($sender, $eventArgs)
    if ($eventArgs.PropertyName -eq 'ViewerContent' -and $sender.ViewerContent) {
        $view = $sender.ViewerContent
        $viewport = [Windows.Size]::new(480, 360)
        $view.Measure($viewport)
        $view.Arrange([Windows.Rect]::new($viewport))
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
    $view = $context.ViewerContent
    $panel = $view.FindName('pagePanel')
    $view.UpdateLayout()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new(
        $view.ActualWidth, $view.ActualHeight, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($view)
    $pixel = [byte[]]::new(4)
    $point = $panel.TranslatePoint([Windows.Point]::new($panel.ActualWidth * $X, $panel.ActualHeight * $Y), $view)
    $rect = [Windows.Int32Rect]::new($point.X, $point.Y, 1, 1)
    $bitmap.CopyPixels($rect, $pixel, 4, 0)
    if (!$pixel[3]) { throw "Expected page content at $point" }
    return [Windows.Media.Color]::FromRgb($pixel[2], $pixel[1], $pixel[0])
}

function Send-PreviewWheel([int]$Delta) {
    $event = [Windows.Input.MouseWheelEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice, 0, $Delta)
    $event.RoutedEvent = [Windows.UIElement]::MouseWheelEvent
    $context.ViewerContent.FindName('pagePanel').RaiseEvent($event)
}

function Wait-ForResolution([int]$Width) {
    $panel = $context.ViewerContent.FindName('pagePanel')
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($panel.Source.PixelWidth -lt $Width) {
        if ($timer.Elapsed.TotalSeconds -gt 8) { throw "Expected at least ${Width}px, got $($panel.Source.PixelWidth)px at zoom $($panel.ZoomFactor)" }
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 10
    }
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
    $size = $context.ViewerContent.FindName('pagePanel').Source
    if ($size.Width -ne 240 -or $size.Height -ne 160) { throw "Incorrect artboard bounds $size" }
    $center = Get-PreviewPixel 0.5 0.5
    if ($center.B -le $center.R -or (Get-PreviewPixel 0.05 0.1).R -lt 245) { throw 'Incorrect AI rendering' }

    $panel = $context.ViewerContent.FindName('pagePanel')
    Wait-ForResolution 480
    if ($panel.ZoomFactor -ne 2) { throw 'Incorrect initial fit' }
    $panel.Zoom(5.0, [Windows.Point]::new(120, 180))
    Wait-ForResolution 1200
    if ([Math]::Abs($panel.Source.Width - 240) -gt 1) { throw 'Zoom changed the logical artboard size' }
    if ((Get-PreviewPixel 0.1 0.5).R -lt 245 -or (Get-PreviewPixel 0.4 0.5).R -gt 100) {
        throw 'Zoom or refinement moved the artwork away from the pointer'
    }

    $artwork = [IO.File]::ReadAllText("$PSScriptRoot\Samples\Triangle.ai")
    $legacy = $artwork.Replace(' EPSF-3.0', '')
    [IO.File]::WriteAllText("$folder\legacy.ai", $legacy)
    Open-TestPreview "$folder\legacy.ai"
    $size = $context.ViewerContent.FindName('pagePanel').Source
    if ($size.Width -ne 240 -or $size.Height -ne 160) { throw 'Lost the artboard without EPSF' }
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
    $first = Get-PreviewPixel 0.5 0.5
    if ($first.R -lt 245 -or $first.G -gt 30) { throw 'Missing red first page' }
    $panel = $context.ViewerContent.FindName('pagePanel')
    $panel.Zoom(3.0, [Windows.Point]::new(165, 180))
    Send-PreviewWheel -480
    if ($context.ViewerContent.CurrentPage -ne 0) { throw 'Wheel skipped a zoomed page' }
    Send-PreviewWheel -120
    if ($context.ViewerContent.CurrentPage -ne 1 -or $panel.ZoomFactor -ne 1.5) { throw 'Wheel did not advance and fit' }
    Send-PreviewWheel 120
    if ($context.ViewerContent.CurrentPage -ne 0) { throw 'Wheel did not return to the first page' }
    $context.ViewerContent.CurrentPage = 1
    Wait-ForResolution 240
    $second = Get-PreviewPixel 0.5 0.5
    if ($second.G -lt 245 -or $second.R -gt 30 -or !$context.Title.StartsWith('2 / 2')) { throw 'Paging failed' }

    # Exceed the full-page preview cache. The final page must refine from its thumbnail.
    [IO.File]::WriteAllText("$folder\many.ps", @'
%!PS
<< /PageSize [612 792] >> setpagedevice
1 1 31 { 31 div 0 0 setrgbcolor 0 0 612 792 rectfill showpage } for
'@)
    Open-TestPreview "$folder\many.ps" 31
    $context.ViewerContent.CurrentPage = 30
    Wait-ForResolution 240
    if ((Get-PreviewPixel 0.5 0.5).R -lt 250) { throw 'Wrong page after thumbnail refinement' }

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
    Wait-ForResolution 480
    if (!$context.Title.EndsWith('Triangle.ai')) { throw 'A cancelled preview replaced the current title' }
    if (Get-ChildItem -LiteralPath $folder -Filter 'QuickLook.PDL-*') { throw 'Leaked a render directory' }
    $others = [AppDomain]::CurrentDomain.GetAssemblies().GetName().Name |
        Where-Object { $_ -like 'QuickLook.Plugin.*' -and $_ -ne 'QuickLook.Plugin.PDLViewer' }
    if ($others) { throw "Unexpected QuickLook plugins loaded: $others" }
    Write-Output 'Passed detection, direct rendering, zoom, AI bounds and pixels, paging, printer job, error and cancellation tests.'
}
finally {
    $plugin.Cleanup()
    $env:TEMP = $previousTemp
    if ($folder.Parent.FullName -eq (Resolve-Path -LiteralPath $previousTemp).Path.TrimEnd('\') -and $folder.Name -like 'PDLTest-*') {
        Remove-Item -LiteralPath $folder.FullName -Force -Recurse
    }
}
