# Generates Windows .ico and tray PNG icons from design/app-icon-1024.png
# Usage: pwsh/powershell -ExecutionPolicy Bypass -File scripts/make-icons.ps1
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Drawing

$repoRoot = Split-Path -Parent $PSScriptRoot
$sourcePath = Join-Path $repoRoot "design\app-icon-1024.png"
$outDir = Join-Path $repoRoot "src\AtlasImage.App\Assets"

if (-not (Test-Path $sourcePath)) {
    throw "Missing source icon: $sourcePath"
}

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$sourceBitmap = [System.Drawing.Bitmap]::FromFile($sourcePath)

function New-ResizedPngBytes([System.Drawing.Bitmap]$src, [int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($src, 0, 0, $size, $size)
    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $bytes = $ms.ToArray()
    $ms.Dispose()
    return ,$bytes
}

# Build multi-resolution PNG-compressed ICO (16, 24, 32, 48, 64, 128, 256)
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$entries = @()
foreach ($s in $sizes) {
    $entries += ,@($s, (New-ResizedPngBytes $sourceBitmap $s))
}

$icoPath = Join-Path $outDir "AtlasImage.ico"
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)

# ICONDIR header: reserved=0, type=1 (ICO), count
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$entries.Count)

$offset = 6 + (16 * $entries.Count)
foreach ($entry in $entries) {
    $s = [int]$entry[0]
    $png = [byte[]]$entry[1]
    $dim = if ($s -ge 256) { [byte]0 } else { [byte]$s }
    $bw.Write($dim)                 # width
    $bw.Write($dim)                 # height
    $bw.Write([byte]0)              # color palette
    $bw.Write([byte]0)              # reserved
    $bw.Write([UInt16]1)            # color planes
    $bw.Write([UInt16]32)           # bits per pixel
    $bw.Write([UInt32]$png.Length)  # image data size
    $bw.Write([UInt32]$offset)      # offset
    $offset += $png.Length
}

foreach ($entry in $entries) {
    $bw.Write([byte[]]$entry[1])
}

$bw.Dispose()
$fs.Dispose()

# Also export crisp PNG sizes for Avalonia UI & tray rendering
foreach ($s in @(16, 32, 64, 128, 256)) {
    $png = New-ResizedPngBytes $sourceBitmap $s
    [System.IO.File]::WriteAllBytes((Join-Path $outDir "app-icon-$s.png"), $png)
}

$sourceBitmap.Dispose()
Write-Output "Generated $icoPath and PNG assets in $outDir"
