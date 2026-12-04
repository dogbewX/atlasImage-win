# Builds a lightweight self-contained Windows release zip (and NativeAOT when -NativeAot is passed).
param(
    [string]$Version = "1.0.0",
    [string]$Runtime = "win-x64",
    [switch]$NativeAot
)

$ErrorActionPreference = "Stop"
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet -and (Test-Path "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe")) {
    $env:Path = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:Path"
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $repoRoot "dist\publish-$Runtime"
$zipPath = Join-Path $repoRoot "dist\AtlasImage-$Version-$Runtime.zip"

if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
New-Item -ItemType Directory -Force -Path (Join-Path $repoRoot "dist") | Out-Null

$args = @(
    "publish",
    (Join-Path $repoRoot "src\AtlasImage.App\AtlasImage.App.csproj"),
    "-c", "Release",
    "-r", $Runtime,
    "--self-contained", "true",
    "-p:Version=$Version",
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=true",
    "-o", $publishDir
)
if ($NativeAot) {
    $args += "-p:PublishAot=true"
}

& dotnet @args
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
Compress-Archive -Path "$publishDir\*" -DestinationPath $zipPath -CompressionLevel Optimal

$sizeMb = [Math]::Round((Get-Item $zipPath).Length / 1MB, 2)
Write-Output "Built $zipPath ($sizeMb MB)"
