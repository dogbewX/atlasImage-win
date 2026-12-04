# Builds AtlasImage for Windows: self-contained single-file portable .zip + Inno Setup installer .exe.
# Optional Authenticode signing via -CertPath / $env:ATLAS_SIGN_PFX + $env:ATLAS_SIGN_PASSWORD.
param(
    [string]$Version = "1.0.0",
    [string]$Runtime = "win-x64",
    [switch]$NativeAot,
    [switch]$SkipInstaller,
    [string]$CertPath = $env:ATLAS_SIGN_PFX,
    [string]$CertPassword = $env:ATLAS_SIGN_PASSWORD,
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet -and (Test-Path "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe")) {
    $env:Path = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:Path"
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$distDir = Join-Path $repoRoot "dist"
$publishDir = Join-Path $distDir ("staging-" + $Runtime + "-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$zipPath = Join-Path $distDir "AtlasImage-$Version-$Runtime.zip"
$installerPath = Join-Path $distDir "AtlasImage-$Version-setup-x64.exe"

New-Item -ItemType Directory -Force -Path $distDir | Out-Null

function Invoke-SignTool([string]$FilePath) {
    if ([string]::IsNullOrWhiteSpace($CertPath) -or -not (Test-Path $CertPath)) { return }
    $signtool = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if (-not $signtool) {
        Write-Warning "signtool.exe not found on PATH; skipping Authenticode signing for $FilePath"
        return
    }
    Write-Output "Signing $FilePath ..."
    $signArgs = @("sign", "/fd", "SHA256", "/f", $CertPath, "/tr", $TimestampUrl, "/td", "SHA256")
    if (-not [string]::IsNullOrWhiteSpace($CertPassword)) {
        $signArgs += @("/p", $CertPassword)
    }
    $signArgs += $FilePath
    & $signtool.Source @signArgs
    if ($LASTEXITCODE -ne 0) { throw "signtool failed for $FilePath" }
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

Write-Output "=== Publishing AtlasImage $Version ($Runtime) ==="
& dotnet @pubArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Invoke-SignTool (Join-Path $publishDir "AtlasImage.exe")

# Build portable .zip
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
Compress-Archive -Path "$publishDir\*" -DestinationPath $zipPath -CompressionLevel Optimal
$zipMb = [Math]::Round((Get-Item $zipPath).Length / 1MB, 2)
Write-Output "Built portable zip: $zipPath ($zipMb MB)"

# Build Inno Setup installer .exe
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

    Invoke-SignTool $installerPath
    $exeMb = [Math]::Round((Get-Item $installerPath).Length / 1MB, 2)
    Write-Output "Built installer: $installerPath ($exeMb MB)"
}
