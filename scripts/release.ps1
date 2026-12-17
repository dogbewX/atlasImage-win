# Builds AtlasImage for Windows: self-contained single-file portable .zip + Inno Setup installer .exe.
# Optional Authenticode signing via -CertPath / $env:ATLAS_SIGN_PFX + $env:ATLAS_SIGN_PASSWORD.
# Emits aiFactory step markers (::step / ::step-done / ::step-skipped) for tests, build, sign, package, tag, publish and sync.
# Skips the tests step when $env:AIFACTORY_SUITE_PASSED_SHA equals the current HEAD.
param(
    [string]$Version = "1.1.0",
    [string]$Runtime = "win-x64",
    [switch]$NativeAot,
    [switch]$SkipInstaller,
    [switch]$Publish,
    [switch]$SkipPublish,
    [string]$Repo = "dogbewX/atlasImage-win",
    [string]$CertPath = $env:ATLAS_SIGN_PFX,
    [string]$CertPassword = $env:ATLAS_SIGN_PASSWORD,
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"
$shouldPublish = (-not $SkipPublish) -and ($Publish.IsPresent -or ($env:AIFACTORY_RELEASE -eq "1"))

$sdkCheck = (& dotnet --list-sdks 2>$null) -join "`n"
if ($sdkCheck -notmatch '(?m)^9\.') {
    foreach ($candidate in @("$env:LOCALAPPDATA\Microsoft\dotnet", "$env:USERPROFILE\.dotnet")) {
        if (Test-Path (Join-Path $candidate "dotnet.exe")) {
            $candSdks = (& (Join-Path $candidate "dotnet.exe") --list-sdks 2>$null) -join "`n"
            if ($candSdks -match '(?m)^9\.') {
                $env:DOTNET_ROOT = $candidate
                $env:PATH = "$candidate;$env:PATH"
                break
            }
        }
    }
}

function Resolve-GhExe {
    $cmd = Get-Command gh -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($cand in @(
        "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\GitHub.cli_Microsoft.Winget.Source_8wekyb3d8bbwe\bin\gh.exe",
        "$env:LOCALAPPDATA\Microsoft\WinGet\Links\gh.exe",
        "C:\Program Files\GitHub CLI\gh.exe"
    )) {
        if (Test-Path $cand) { return $cand }
    }
    throw "GitHub CLI (gh.exe) not found on PATH."
}

if (-not $PSBoundParameters.ContainsKey("Version") -and -not [string]::IsNullOrWhiteSpace($env:AIFACTORY_RELEASE_VERSION)) {
    $Version = $env:AIFACTORY_RELEASE_VERSION.Trim().TrimStart("v")
}

$tag = "v$Version"
$repoRoot = Split-Path -Parent $PSScriptRoot
$distDir = Join-Path $repoRoot "dist"
$publishDir = Join-Path $repoRoot ("build.noindex\publish-" + $Runtime + "-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$zipPath = Join-Path $distDir "AtlasImage-$Version-$Runtime.zip"
$installerPath = Join-Path $distDir "AtlasImage-$Version-setup-x64.exe"

New-Item -ItemType Directory -Force -Path $distDir | Out-Null

function Invoke-SignTool([string]$FilePath) {
    # Returns $true when the file was signed with a certificate.
    if ([string]::IsNullOrWhiteSpace($CertPath) -or -not (Test-Path $CertPath)) { return $false }
    $signtool = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if (-not $signtool) {
        Write-Warning "signtool.exe not found on PATH; skipping Authenticode signing for $FilePath"
        return $false
    }
    Write-Host "Signing $FilePath ..."
    $signArgs = @("sign", "/fd", "SHA256", "/f", $CertPath, "/tr", $TimestampUrl, "/td", "SHA256")
    if (-not [string]::IsNullOrWhiteSpace($CertPassword)) {
        $signArgs += @("/p", $CertPassword)
    }
    $signArgs += $FilePath
    & $signtool.Source @signArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "signtool failed for $FilePath" }
    return $true
}

# --- tests ---
Write-Output "::step tests"
$headSha = (git -C $repoRoot rev-parse HEAD 2>$null)
if (-not [string]::IsNullOrWhiteSpace($env:AIFACTORY_SUITE_PASSED_SHA) -and $env:AIFACTORY_SUITE_PASSED_SHA.Trim() -eq "$headSha".Trim()) {
    Write-Output "Suite already passed at $headSha; skipping tests"
    Write-Output "::step-skipped tests"
} else {
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot "check.ps1")
    if ($LASTEXITCODE -ne 0) {
        Write-Output "Tests failed (exit $LASTEXITCODE); aborting release"
        exit $LASTEXITCODE
    }
    Write-Output "::step-done tests"
}

$pubArgs = @(
    "publish",
    (Join-Path $repoRoot "src\AtlasImage.App\AtlasImage.App.csproj"),
    "-c", "Release",
    "-r", $Runtime,
    "--self-contained", "true",
    "-p:Version=$Version",
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=true",
    "-p:DebugType=None",
    "-p:DebugSymbols=false",
    "-o", $publishDir
)
if ($NativeAot) {
    $pubArgs += "-p:PublishAot=true"
}

try {
    # --- build ---
    Write-Output "::step build"
    Write-Output "=== Publishing AtlasImage $Version ($Runtime) ==="
    & dotnet @pubArgs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Output "::step-done build"

    # --- sign ---
    Write-Output "::step sign"
    $signed = Invoke-SignTool (Join-Path $publishDir "AtlasImage.exe")
    if ($signed) {
        Write-Output "::step-done sign"
    } else {
        Write-Output "::step-skipped sign"
    }

    # --- package ---
    Write-Output "::step package"
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
    Compress-Archive -Path "$publishDir\*" -DestinationPath $zipPath -CompressionLevel Optimal
    $zipMb = [Math]::Round((Get-Item $zipPath).Length / 1MB, 2)
    Write-Output "Built portable zip: $zipPath ($zipMb MB)"
    Write-Output "RELEASE VERSION: $Version"
    Write-Output "RELEASE ARTIFACT: $zipPath"

    $releaseAssets = @($zipPath)

    if (-not $SkipInstaller) {
        $iscc = @(
            "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
            "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
            "C:\Program Files\Inno Setup 6\ISCC.exe"
        ) | Where-Object { Test-Path $_ } | Select-Object -First 1

        if (-not $iscc) {
            $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
            if ($cmd) { $iscc = $cmd.Source }
        }

        if (-not $iscc) {
            throw "Inno Setup 6 (ISCC.exe) not found. Install via: winget install --id JRSoftware.InnoSetup --scope user"
        }

        $issPath = Join-Path $repoRoot "installer\AtlasImage.iss"
        Write-Output "=== Building Inno Setup Installer ==="
        & $iscc "/DAppVersion=$Version" "/DPublishDir=$publishDir" "/DOutputDir=$distDir" $issPath
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        Invoke-SignTool $installerPath | Out-Null
        $exeMb = [Math]::Round((Get-Item $installerPath).Length / 1MB, 2)
        Write-Output "Built installer: $installerPath ($exeMb MB)"
        Write-Output "RELEASE ARTIFACT: $installerPath"
        $releaseAssets += $installerPath
    }
    Write-Output "::step-done package"

    if ($shouldPublish) {
        # --- tag ---
        Write-Output "::step tag"
        $existingTag = (git -C $repoRoot tag -l $tag)
        if (-not $existingTag) {
            git -C $repoRoot tag -a $tag -m "Release $tag"
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
        $env:GIT_TERMINAL_PROMPT = "0"
        git -C $repoRoot push origin $tag
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        Write-Output "RELEASE TAG: $tag"
        Write-Output "::step-done tag"

        # --- publish ---
        Write-Output "::step publish"
        $ghExe = Resolve-GhExe
        $releaseUrl = "https://github.com/$Repo/releases/tag/$tag"
        & $ghExe release view $tag --repo $Repo *> $null
        if ($LASTEXITCODE -eq 0) {
            & $ghExe release upload $tag @releaseAssets --repo $Repo --clobber
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        } else {
            & $ghExe release create $tag @releaseAssets --repo $Repo --title "AtlasImage $tag" --generate-notes
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
        Write-Output "RELEASE URL: $releaseUrl"
        Write-Output "::link GitHub Release $releaseUrl"
        Write-Output "::step-done publish"

        # --- sync ---
        if (-not $SkipInstaller -and (Test-Path $installerPath)) {
            Write-Output "::step sync"
            & pwsh -NoProfile -File (Join-Path $PSScriptRoot "sync-suite.ps1") -Version $Version -DistDir $distDir
            if ($LASTEXITCODE -ne 0) {
                Start-Sleep -Seconds 3
                & pwsh -NoProfile -File (Join-Path $PSScriptRoot "sync-suite.ps1") -Version $Version -DistDir $distDir
                if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
            }
            Write-Output "::link AtlasSuite https://github.com/dogbewX/AtlasSuite"
            Write-Output "::step-done sync"
        }
    }
}
finally {
    # Staging lives under build.noindex/; final artifacts stay in dist/
    if (Test-Path $publishDir) {
        Remove-Item -Recurse -Force $publishDir -ErrorAction SilentlyContinue
    }
}
