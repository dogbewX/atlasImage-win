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

To build a signed release, pass `-CertPath` and `-CertPassword` (or set `ATLAS_SIGN_PFX` / `ATLAS_SIGN_PASSWORD`).
To build with `.NET 9 NativeAOT` (requires MSVC C++ linker), add `-NativeAot`.

`dotnet publish` output is staged in `build.noindex\publish-<runtime>-<guid8>`, which is deleted when the script finishes (even on failure). Only the final installer and zip go to `dist\`. Both `build.noindex/` and `dist/` are git-ignored.

### aiFactory step markers

`release.ps1` prints aiFactory step markers on stdout, each on its own line, in this order:

| Step | Markers |
| --- | --- |
| `tests` | `::step tests`, then `::step-skipped tests` when `AIFACTORY_SUITE_PASSED_SHA` is set and equals `git rev-parse HEAD`; otherwise it runs `scripts\check.ps1` and prints `::step-done tests` (or exits non-zero on failure) |
| `build` | `::step build` before `dotnet publish`, `::step-done build` after it |
| `sign` | `::step sign`, then `::step-done sign` when a certificate was used or `::step-skipped sign` when there is none |
| `package` | `::step package` before the zip and installer, `::step-done package` after both |

## 3. Publish to AtlasSuite (`releases/windows/atlasimage/`)

Publishes the Windows installer and portable zip (when ≤ 95 MB) into `dogbewX/AtlasSuite/releases/windows/atlasimage/`, replacing only older `AtlasImage-*` files there, and updates the `atlasimage-win` entry of `versions.json` and the AtlasImage (Windows) row and section of `README.md`. Other apps' entries and `releases/mac/` are never touched.

Legacy cleanup: older releases lived in `release/win/`. The script deletes every `AtlasImage-*` file in the legacy `release/win/` folder, then removes `release/win` and `release` if they are left empty. The deletions are committed with the new files.

```powershell
.\scripts\sync-suite.ps1 -Version 1.1.0
```

Add `-DryRun` to stage and inspect changes locally before pushing. `-DistDir` (default `<repo>\dist`), `-WorkDir` (clone target, default a temp folder) and `-SuiteRepoUrl` (also accepts a local bare repo path) let you run it against a local sandbox.
