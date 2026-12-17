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
.\scripts\release.ps1 -Version 1.1.0 -Runtime win-x64
```

`release.ps1` first runs `scripts/check.ps1`, then publishes into a temporary `build.noindex\publish-<runtime>-<id>` staging folder (deleted when the script ends); only the final artifacts are written to `dist\`.

It prints aiFactory step markers on their own lines, in order:

| Step | Markers |
|---|---|
| tests | `::step tests`, then `::step-skipped tests` when `AIFACTORY_SUITE_PASSED_SHA` equals `git rev-parse HEAD` (the suite already passed at this commit), otherwise `::step-done tests` after `check.ps1` passes (a failure exits non-zero) |
| build | `::step build` before `dotnet publish`, `::step-done build` after |
| sign | `::step sign`, then `::step-done sign` when a certificate was used or `::step-skipped sign` when there is none |
| package | `::step package` before the zip and installer, `::step-done package` after both |

To build a signed release, pass `-CertPath` and `-CertPassword` (or set `ATLAS_SIGN_PFX` / `ATLAS_SIGN_PASSWORD`).
To build with `.NET 9 NativeAOT` (requires MSVC C++ linker), add `-NativeAot`.

## 3. Publish to AtlasSuite (`releases/windows/atlasimage/`)

Publishes the Windows installer and portable zip (when ≤ 95 MB) into `dogbewX/AtlasSuite/releases/windows/atlasimage/`, replacing only earlier `AtlasImage-*` files there, and updates the `atlasimage-win` entry of `versions.json` plus the AtlasImage (Windows) row and section of `README.md` with the new download URLs. Other apps' entries, `releases/mac/` and every non-AtlasImage file are left untouched.

It also cleans up the legacy layout: every `AtlasImage-*` file under `release/win/` is deleted, and `release/win/` and `release/` are removed when that leaves them empty. The deletions are part of the sync commit.

```powershell
.\scripts\sync-suite.ps1 -Version 1.1.0
```

Add `-DryRun` to stage and inspect changes locally before pushing (the work folder is kept). `-DistDir <path>` reads the artifacts from another folder (default `dist\`), `-WorkDir <path>` picks the clone folder (default a new `%TEMP%\AtlasSuiteSync_<guid>`), and `-SuiteRepoUrl` also accepts a local bare-repository path for sandbox testing.
