# Runs full solution build + all automated test suites.
$ErrorActionPreference = "Stop"

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet -and (Test-Path "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe")) {
    $env:Path = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:Path"
}

Write-Output "=== Building AtlasImage.sln ==="
dotnet build AtlasImage.sln --configuration Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Output "=== Running Tests ==="
dotnet test AtlasImage.sln --configuration Release --no-build --verbosity normal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Output "=== All checks passed ==="
