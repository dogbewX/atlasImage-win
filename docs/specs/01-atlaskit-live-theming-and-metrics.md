# 01 — `AtlasKitWin` Live Theming, Full Token Parity & First-Run EULA Activation Gate

**Goal:** Bring `src/AtlasKitWin` and `SettingsWindow` into 100% parity with `dogbewX/AtlasKit` `v0.3.3` and macOS `AtlasImage` `v1.0.12` (GitHub Issue `#2`), including live Dark/Light/System theme updates without reopening windows, OS `UserPreferenceChanged` tracking, exact `design/tokens.json` layout/palette parity, and first-run EULA window activation handling.

**Depends on:** nothing.

---

## 1. Live System & Override Theme Updates (`src/AtlasKitWin/Theme/AtlasTheme.cs`)

1. **Windows OS Theme Change Listener:**
   - Subscribe once (idempotently) to `Microsoft.Win32.SystemEvents.UserPreferenceChanged` (guarded in `try/catch` so headless test runners never fail).
   - When `_overrideDark is null` (`AppearanceMode.System`) and the Windows `AppsUseLightTheme` registry value changes, automatically re-apply Avalonia `Application.Current.RequestedThemeVariant`, update `Application.Current.Resources`, and fire `AtlasTheme.ThemeChanged` on `Dispatcher.UIThread`.
2. **Dynamic Brushes in `AtlasKitWin` Controls & `SettingsWindow`:**
   - Update `KeyBadge`, `DestinationTile`, `UpdateBanner`, `CollapsibleSection` (`src/AtlasKitWin/Controls/AtlasControls.cs`), `AboutWindow`, `LicenseAgreementWindow`, and `SettingsWindow` (`src/AtlasImage.SettingsUI/SettingsWindow.cs`) so they do **not** freeze `var isDark = AtlasTheme.IsDark;` once at construction time when `forceDark is null`.
   - Subscribe to `AtlasTheme.ThemeChanged` (detaching on `DetachedFromVisualTree` / `Closed`) or bind via Avalonia `DynamicResource` (`AtlasSurfaceBrush`, `AtlasSurfaceMutedBrush`, `AtlasChromeBrush`, `AtlasControlBrush`, `AtlasBorderBrush`, `AtlasInkBrush`, `AtlasInkMutedBrush`, `AtlasAccentBrush`, `AtlasOnAccentBrush`, `AtlasDangerBrush`, `AtlasStateBlockedBrush`) so changing **Appearance** (`System (Windows)`, `Atlas Dark`, `Atlas Light`) in `Settings › General` or `Editor › View › Appearance` immediately restyles **all** open windows, including `SettingsWindow` itself.

---

## 2. Exact `design/tokens.json` Metric & Component Parity (`src/AtlasKitWin/`)

1. **Metrics Alignment (`src/AtlasKitWin/Tokens/AtlasTokens.cs`):**
   - Align `AtlasLayout.InspectorWidth` from `276` to **`300`** to match `design/tokens.json` (`"inspector-width": "300px"`).
   - Add missing `tokens.json` constants:
     - `AtlasLayout.DocMaxWidth = 920`
     - `AtlasLayout.EditorTextInsetX = 16`
     - `AtlasLayout.EditorTextInsetY = 8`
     - `AtlasTypography.MetaStrongSize = 11`
     - `AtlasTypography.DocH1Size = 32`, `DocH2Size = 24`, `DocH3Size = 20`, `DocBodySize = 16`
2. **Terminal & Status Palettes + Controls (Suite Parity with `AtlasKit`):**
   - Expose `TerminalPalette` (`ansi-0`..`ansi-15` + `Surface`, `Ink`, `Selection` for Dark and Light) from `AtlasDesignTokens`.
   - Add `AtlasStatus` enum (`Working`, `Blocked`, `Done`, `Idle`, `Unknown`), `ElapsedFormat.Format(TimeSpan)` (`"42s"`, `"1:05"`, `"1h 05m"`), `AtlasCopy.StatusSummary(int blocked, int done)`, and lightweight Avalonia controls `StatusDot`, `StatusTimeLabel`, and `StatusCapsule` in `AtlasControls.cs` matching `dogbewX/AtlasKit`.
   - Add `RowHighlight` / `FocusBorder` helper methods on `AtlasControls` (`AtlasOpacity.RowSelected = 0.15`, `AtlasOpacity.RowActive = 0.25`, `AtlasLayout.FocusStroke = 1`, `AtlasLayout.IndicatorStroke = 2`).

---

## 3. First-Run License Agreement Activation Gate (macOS Issue `#2` / `v1.0.12`)

Reference: macOS `AtlasImage` `1.0.12` (`AtlasKit` `0.3.3` `ActivationGate.swift` & `LicenseAgreementWindow.swift`).

- On first launch (including startup via `HKCU\...\Run` login item or background activation), `LicenseAgreementWindow` must never open inactive behind other windows where clicks on **Agree** or **Quit** are ignored.
- In `LicenseAgreementWindow` (`src/AtlasKitWin/License/AtlasEula.cs`), on `Opened`:
  - Ensure the window calls `Activate()`, focuses the default **Agree** button on the next UI dispatcher turn (`DispatcherPriority.Input`), and uses `SetForegroundWindow` / brief topmost pulse if not already active (with a 2-second fallback check if launched during desktop login before Explorer shell focus settles).

---

## 4. Automated Verification (`tests/AtlasKitWin.Tests/AtlasKitTests.cs`)

- Add `Tokens_EveryMetricMatchesTokensJson` asserting **every** `AtlasSpacing`, `AtlasRadius`, `AtlasLayout`, and `AtlasOpacity` constant directly against parsed `design/tokens.json` values (mirroring `AtlasKitCoreTests/TokensTests.swift`).
- Add `Tokens_TerminalAndStatusPalettesMatchTokensJson` verifying all 16 ANSI colors in Dark and Light plus `StatusPalette` WCAG ≥ 4.5:1 contrast on `surface`, `surface-muted`, and `control`.
- Add `ElapsedFormat_And_AtlasCopy_MatchAtlasKit` unit tests.
- Add `AtlasTheme_SetAppearance_UpdatesResourceDictionaryBrushesLive` verifying `ApplyResources` updates brushes dynamically between Dark and Light.
- `pwsh -NoProfile -File scripts/check.ps1` passes with 0 warnings and 0 errors.
