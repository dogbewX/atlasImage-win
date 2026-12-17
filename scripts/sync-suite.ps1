# Syncs a built Windows release of AtlasImage into dogbewX/AtlasSuite under releases/windows/atlasimage/
# Replaces only AtlasImage for Windows' entry in versions.json, README.md, and its release files.
# Removes legacy AtlasImage-* files from release/win/ (and the folders if left empty).
# Never touches releases/mac/, downloads/ or any other app's files.
param(
    [string]$Version = "1.1.0",
    [string]$SuiteRepoUrl = "https://github.com/dogbewX/AtlasSuite.git",
    [string]$ReleaseDate = (Get-Date -Format "yyyy-MM-dd"),
    [string]$DistDir = "",
    [string]$WorkDir = "",
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$distDir = if ([string]::IsNullOrWhiteSpace($DistDir)) { Join-Path $repoRoot "dist" } else { $DistDir }
$installerFile = Join-Path $distDir "AtlasImage-$Version-setup-x64.exe"
$zipFile = Join-Path $distDir "AtlasImage-$Version-win-x64.zip"

if (-not (Test-Path $installerFile)) {
    throw "Missing installer: $installerFile. Run scripts/release.ps1 -Version $Version first."
}

$maxBytes = 95MB
if ((Get-Item $installerFile).Length -gt $maxBytes) {
    throw "Installer exceeds GitHub 95 MB safety limit: $installerFile"
}

$workDir = if ([string]::IsNullOrWhiteSpace($WorkDir)) {
    Join-Path ([System.IO.Path]::GetTempPath()) ("AtlasSuiteSync_" + [Guid]::NewGuid().ToString("N"))
} else { $WorkDir }
# --no-local keeps --depth meaningful (and quiet) when -SuiteRepoUrl is a local bare-repo path
git clone --depth 1 --no-local $SuiteRepoUrl $workDir
if ($LASTEXITCODE -ne 0) { throw "Failed to clone $SuiteRepoUrl" }

try {
    $winDir = Join-Path $workDir "releases\windows\atlasimage"
    New-Item -ItemType Directory -Force -Path $winDir | Out-Null

    # Remove previous AtlasImage files in releases/windows/atlasimage only
    Get-ChildItem -Path $winDir -Filter "AtlasImage-*" -File -ErrorAction SilentlyContinue | Remove-Item -Force

    # Legacy cleanup: AtlasImage-* files in release/win, then empty release/win and release folders
    $legacyRoot = Join-Path $workDir "release"
    $legacyWin = Join-Path $legacyRoot "win"
    if (Test-Path $legacyWin) {
        Get-ChildItem -Path $legacyWin -Filter "AtlasImage-*" -File | Remove-Item -Force
        if (-not (Get-ChildItem -Path $legacyWin -Force)) { Remove-Item -Force $legacyWin }
    }
    if ((Test-Path $legacyRoot) -and -not (Get-ChildItem -Path $legacyRoot -Force)) {
        Remove-Item -Force $legacyRoot
    }

    Copy-Item $installerFile (Join-Path $winDir (Split-Path -Leaf $installerFile))
    $hasZip = (Test-Path $zipFile) -and ((Get-Item $zipFile).Length -le $maxBytes)
    if ($hasZip) {
        Copy-Item $zipFile (Join-Path $winDir (Split-Path -Leaf $zipFile))
    }

    $rawBase = "https://github.com/dogbewX/AtlasSuite/raw/main/releases/windows/atlasimage"
    $installerUrl = "$rawBase/$(Split-Path -Leaf $installerFile)"
    $zipUrl = if ($hasZip) { "$rawBase/$(Split-Path -Leaf $zipFile)" } else { $null }

    # Update versions.json preserving all other apps verbatim
    $versionsPath = Join-Path $workDir "versions.json"
    $manifest = Get-Content $versionsPath -Raw | ConvertFrom-Json
    $entry = [ordered]@{
        name = "AtlasImage (Windows)"
        version = $Version
        released = $ReleaseDate
        installer = $installerUrl
        requires = "Windows 10 or Windows 11 (x64)"
        repo = "dogbewX/atlasImage-win"
        summary = "Screenshot capture and image editor for Windows: capture an area, window or screen, annotate, paint, layers, save in seven formats."
    }
    if ($zipUrl) { $entry["zip"] = $zipUrl }

    $manifest.apps | Add-Member -NotePropertyName "atlasimage-win" -NotePropertyValue ([PSCustomObject]$entry) -Force
    $manifestJson = ($manifest | ConvertTo-Json -Depth 10) + "`n"
    [System.IO.File]::WriteAllText($versionsPath, $manifestJson, (New-Object System.Text.UTF8Encoding($false)))

    # Update README.md table & section for AtlasImage (Windows) without touching existing Mac entries
    $readmePath = Join-Path $workDir "README.md"
    $readme = Get-Content $readmePath -Raw
    $dlCell = if ($zipUrl) { "[Installer (.exe)]($installerUrl) · [Portable (.zip)]($zipUrl)" } else { "[Installer (.exe)]($installerUrl)" }
    $newRow = "| AtlasImage (Windows) | Screenshot capture and image editor for Windows: capture an area, window or screen, annotate, paint, layers, save in seven formats. | $Version | $ReleaseDate | $dlCell |"

    if ($readme -match '(?m)^\| AtlasImage \(Windows\) \|.*$') {
        $readme = [regex]::Replace($readme, '(?m)^\| AtlasImage \(Windows\) \|.*$', $newRow)
    } else {
        $readme = [regex]::Replace($readme, '(?m)(^\| AtlasDux \|.*$)', "`$1`n$newRow")
    }

    $newSection = @"
## AtlasImage (Windows)

A fast, lightweight native Windows system-tray screenshot and annotation tool styled with AtlasKit: capture an area, window, screen, or all displays with user-defined hotkeys, annotate with 20 tools (shapes, arrows, text, bullets, blur, pixelate, brushes, flood fill, layers), and save in seven formats with Mac-compatible .screenshot.json sidecars.

- Version $Version, released $ReleaseDate
- Requires Windows 10 or Windows 11 (x64)
- Download: $dlCell
- Install: run the installer (.exe) — no administrator privileges required — or extract the portable .zip.
"@.TrimEnd()

    if ($readme -match '(?ms)^## AtlasImage \(Windows\).*?(?=^## |\z)') {
        # Keep the blank line before the following section so other apps' sections stay intact
        $readme = [regex]::Replace($readme, '(?ms)^## AtlasImage \(Windows\).*?(?=^## |\z)', {
            param($m)
            if ($m.Index + $m.Length -lt $readme.Length) { $newSection + "`n`n" } else { $newSection + "`n" }
        })
    } else {
        $readme = $readme.TrimEnd() + "`n`n" + $newSection + "`n"
    }
    [System.IO.File]::WriteAllText($readmePath, $readme, (New-Object System.Text.UTF8Encoding($false)))

    if ($DryRun) {
        Write-Output "=== DRY RUN: AtlasSuite changes staged in $workDir ==="
        git -C $workDir status --short
        return
    }

    git -C $workDir config user.name "Gary Howe"
    git -C $workDir config user.email "dogbew@gmail.com"
    git -C $workDir add -A
    git -C $workDir commit -m "Sync AtlasSuite: AtlasImage (Windows) $Version in releases/windows/atlasimage"
    if ($LASTEXITCODE -ne 0) { throw "git commit in AtlasSuite failed" }
    $env:GIT_TERMINAL_PROMPT = "0"
    git -C $workDir push origin main
    if ($LASTEXITCODE -ne 0) { throw "git push to AtlasSuite failed" }
    Write-Output "Successfully synced AtlasImage (Windows) $Version to AtlasSuite/releases/windows/atlasimage"
}
finally {
    if (-not $DryRun -and (Test-Path $workDir)) {
        Remove-Item -Recurse -Force $workDir -ErrorAction SilentlyContinue
    }
}
