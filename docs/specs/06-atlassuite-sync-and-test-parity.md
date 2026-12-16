# 06 — `AtlasSuite` Directory Alignment, Release Step Markers, `CHANGELOG.md` & Full Test Suite Parity

**Goal:** Align Windows release packaging and `AtlasSuite` synchronization with `dogbewX/AtlasSuite` Issue `#1` and macOS `AtlasImage` `v1.0.6`–`v1.0.12`, add `aiFactory` release step markers, create `CHANGELOG.md`, and expand headless test coverage across every module.

**Depends on:** `05-editor-toolbar-rulers-and-ux`.

---

## 1. `AtlasSuite` Path Alignment (`scripts/sync-suite.ps1` & `docs/RELEASING.md`)

Reference: `dogbewX/AtlasSuite` Issue `#1` (*"Organize releases into Mac and Windows folders"*) and macOS `AtlasImage` `1.0.6` (`scripts/sync-suite.sh`):
- Mac apps publish under `releases/mac/<slug>/` (e.g. `releases/mac/atlasimage/`).
- Update `scripts/sync-suite.ps1` so Windows publishes under **`releases/windows/atlasimage/`** (matching `IMPLEMENTATION_PLAN.md`, `AtlasKitTests.cs`, and `AtlasSuite` Issue `#1`) instead of `release/win/`:
  1. Copy `AtlasImage-<Version>-setup-x64.exe` and `AtlasImage-<Version>-win-x64.zip` into `releases/windows/atlasimage/`, removing only previous `AtlasImage-*` files in that folder.
  2. Clean up any legacy `AtlasImage-*` files under `release/win/` (and remove `release/win` / `release` if empty), while **never** touching `releases/mac/` or any other app's entries in `versions.json` or `README.md`.
  3. Generate `versions.json` URLs under `https://github.com/dogbewX/AtlasSuite/raw/main/releases/windows/atlasimage/...`.
  4. Add a local sandbox PowerShell test (`tests/AtlasImage.Integration.Tests/ReleaseScriptsTests.cs` or `scripts/test-sync-suite.ps1` invoked from xUnit) using a temporary bare git repo fixture verifying `sync-suite.ps1 -DryRun` / local push preserves `atlasimage` (Mac) and `atlasdux` entries untouched, migrates `release/win/` → `releases/windows/atlasimage/`, and writes valid `versions.json`.

---

## 2. `aiFactory` Release Step Markers & Version Bump (`scripts/release.ps1`, `CHANGELOG.md`, `Contracts.cs`)

1. **`scripts/release.ps1`:**
   - Emit `aiFactory` canonical release step markers (`::step tests`, `::step-done tests` or `::step-skipped tests` when `$env:AIFACTORY_SUITE_PASSED_SHA` matches `git rev-parse HEAD`, `::step build`, `::step-done build`, `::step sign`, `::step package`, `::step-done package`).
   - Stage temporary publish folders under `build.noindex/` (and ensure `.gitignore` ignores `build.noindex/` and `dist/`).
2. **`CHANGELOG.md` & Version `1.1.0`:**
   - Bump `Product.Version` (`src/AtlasImage.Core/Contracts.cs`) to `"1.1.0"` and update `installer/AtlasImage.iss` default version.
   - Add `CHANGELOG.md` at the repo root with sections `## 1.1.0`, `## 1.0.2`, `## 1.0.1`, and `## 1.0.0` documenting every Windows parity milestone matching macOS `AtlasImage` `1.0.12` and `AtlasKit` `0.3.3`.

---

## 3. Comprehensive Headless Regression Test Suite (`tests/`)

Expand automated xUnit tests to verify end-to-end parity across all modules (skipping only tests requiring an interactive desktop session if headless, never failing):
- **Cross-Platform Sidecar Fixtures:** Verify exact Swift `Codable` JSON fixture compatibility (v1 legacy without `layers`, v2 multi-layer with all 13 `AnnotationKind`s, unknown future `kind` skipped lossily, `schemaVersion: 99` rejected cleanly with `UnsupportedSchemaException`).
- **Editor Operations & Brushes:** Test `Polygon` & `Curve` geometry/handles, `Shapes` outline/fill rules (cannot both be `None`), `Skew` canvas growth & Colour 2 corner fill, `InvertColors` with rectangular and free-form pixel selection, `TransparentSelection` chroma-key pixel lift, and deterministic `Airbrush` seed rendering.
- **Settings Transfer:** Verify importing a genuine macOS `com.dogbew.AtlasImage.settings` JSON (including `showInDock` → `ShowInTaskbar`, Mac Carbon `keyCode` shortcuts skipped in `SkippedShortcuts`, and `hasCompletedOnboarding` / `debugMode` / `skippedUpdateVersion` never imported).

---

## 4. Acceptance Gate

- `pwsh -NoProfile -File scripts/check.ps1` compiles with `-warnaserror` and passes 100% of unit and integration tests.
