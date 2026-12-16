# Runs full solution build + all automated test suites (or build-only when -Quick is passed).
# Used by local devs, CI, and aiFactory (`checks` and `quick_check`).
param(
    [switch]$Quick
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

# Ensure user-installed .NET 9 SDK ($env:LOCALAPPDATA\Microsoft\dotnet) takes precedence
# over any older system-wide .NET host in Program Files.
$localDotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"
if ((Test-Path (Join-Path $localDotnet "dotnet.exe")) -and ($env:Path -notlike "$localDotnet*")) {
    $env:Path = "$localDotnet;$env:Path"
}

Push-Location $root
try {
    Write-Output "=== Building AtlasImage.sln ==="
    dotnet build AtlasImage.sln --configuration Release -warnaserror
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    if (-not $Quick) {
        Write-Output "=== Running Tests ==="
        dotnet test AtlasImage.sln --configuration Release --no-build --verbosity normal
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    Write-Output "=== All checks passed ==="
}
finally {
    Pop-Location
}
