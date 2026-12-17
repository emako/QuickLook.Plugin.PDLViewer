$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

dotnet build "$PSScriptRoot\QuickLook.Plugin.PDLViewer.slnx" -c Release
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }

$output = Join-Path $PSScriptRoot 'bin\Release'
$package = Join-Path $PSScriptRoot 'QuickLook.Plugin.PDLViewer.qlplugin'
$staging = Join-Path $output ([IO.Path]::GetRandomFileName())
$archive = [IO.Compression.ZipFile]::Open($staging, 'Create')
try {
    # GhostscriptProcessor needs neither SkiaSharp's rasterizer nor the
    # Office libraries. QuickLook supplies Common and the PDF viewer.
    foreach ($entry in @(
        'QuickLook.Plugin.Metadata.config'
        'QuickLook.Plugin.PDLViewer.dll'
        'Translations.config'
        'Renderer/PDLRenderer.exe'
        'Renderer/PDLRenderer.exe.config'
        'Renderer/Ghostscript.NET.dll'
        'Renderer/gpdldll64.dll'
    )) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $output $entry), $entry)
    }
    foreach ($entry in 'LICENSE-AGPL.txt', 'THIRD-PARTY-NOTICES.md') {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $PSScriptRoot $entry), $entry)
    }
}
finally {
    $archive.Dispose()
}
Move-Item -LiteralPath $staging -Destination $package -Force
Write-Output "Built $package"
