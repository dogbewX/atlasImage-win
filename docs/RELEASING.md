# Releasing AtlasImage for Windows

## Prerequisites

- Windows 10/11 (x64)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install --id JRSoftware.InnoSetup --scope user`)
- Optional for Authenticode signing: Windows SDK `signtool.exe` + code-signing `.pfx` certificate (`ATLAS_SIGN_PFX` and `ATLAS_SIGN_PASSWORD` environment variables)
- Optional for NativeAOT builds: Visual Studio 2022 C++ Desktop Build Tools (`-NativeAot` flag)

## 1. Verify Build & Tests

```powershell
.\scripts\check.ps1
```

## 2. Build Release Artifacts

Produces both `dist\AtlasImage-<version>-setup-x64.exe` (Inno Setup per-user installer with `"Open With › AtlasImage"` registration) and `dist\AtlasImage-<version>-win-x64.zip` (self-contained portable archive):

```powershell
.\scripts\release.ps1 -Version 1.0.0 -Runtime win-x64
```

To build a signed release, pass `-CertPath` and `-CertPassword` (or set `ATLAS_SIGN_PFX` / `ATLAS_SIGN_PASSWORD`).
To build with `.NET 9 NativeAOT` (requires MSVC C++ linker), add `-NativeAot`.

## 3. Publish to AtlasSuite (`release/win/`)

Publishes the Windows installer and portable zip into `dogbewX/AtlasSuite/release/win/` and updates `versions.json` (`atlasimage-win`) and `README.md` without modifying any macOS files:

```powershell
.\scripts\sync-suite.ps1 -Version 1.0.0
```

Add `-DryRun` to stage and inspect changes locally before pushing.
