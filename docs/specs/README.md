# Parity Specifications (`atlasImage-win` ↔ macOS `AtlasImage` `v1.0.12` & `AtlasKit` `v0.3.3`)

One spec per `aiFactory` job, closing every remaining feature, bug-fix, UX, design-system, and release gap between `atlasImage-win` (`v1.0.2` baseline) and macOS `dogbewX/AtlasImage` `v1.0.12` (including macOS GitHub Issues `#1` and `#2`, `CHANGELOG.md` `1.0.4`–`1.0.12`, `dogbewX/AtlasKit` `v0.3.3`, and `dogbewX/AtlasSuite` `#1`).

> **Note:** The macOS repository (`dogbewX/AtlasImage`) is a read-only upstream reference and is never modified by these jobs.

## Dependency Graph & File Ownership

Jobs `01`–`04` own disjoint modules so `aiFactory` can build them in parallel; `05` runs after `01` and `04` merge (`EditorUI` + `App`); `06` runs last for suite sync & release readiness.

```text
01-atlaskit-live-theming-and-metrics ──┐
02-hotkey-diagnostics-and-self-heal ───┼──► 05-editor-toolbar-rulers-and-ux ──► 06-atlassuite-sync-and-test-parity
03-overlay-and-tray-flow-parity ───────┤
04-ipc-handoff-heic-and-editor-safety ─┘
```

| Spec | Scope | macOS / AtlasKit Parity Targets | Primary Owned Paths |
|---|---|---|---|
| [`01-atlaskit-live-theming-and-metrics.md`](01-atlaskit-live-theming-and-metrics.md) | Live `DynamicResource` theming across `AtlasKitWin` & `SettingsWindow`, OS `WM_SETTINGCHANGE` / `UserPreferenceChanged` auto-switch, `tokens.json` metric parity (`InspectorWidth = 300`, text insets, terminal & status palettes/controls), EULA activation gate (Mac Issue `#2`) | `AtlasKit` `0.3.3`, Mac Issue `#2` (`1.0.12`) | `src/AtlasKitWin/**`, `src/AtlasImage.SettingsUI/SettingsWindow.cs`, `tests/AtlasKitWin.Tests/**` |
| [`02-hotkey-diagnostics-and-self-heal.md`](02-hotkey-diagnostics-and-self-heal.md) | Per-action `HotkeyRegistrationState`, recorder global-hotkey suspension, 60s + wake/session-unlock self-heal, per-row registration failure warning in `Settings › Hotkeys` & top warning row in `TrayPopupWindow` | Mac `1.0.8` (`GlobalHotkeyService`, `MenuBarMenu`), Spec `04` | `src/AtlasImage.Core/Contracts.cs` (additive defaults), `src/AtlasImage.Hotkeys/**`, `tests/AtlasImage.Hotkeys.Tests/**` |
| [`03-overlay-and-tray-flow-parity.md`](03-overlay-and-tray-flow-parity.md) | Drag-inside-to-move pre-selected region in `SelectionOverlayWindow`, Tray `Capture After Delay ▸ (3 s / 5 s / 10 s)`, Tray `Open Recent ▸`, `Alt`-click `Capture Last Region Again` in Tray, dynamic `Open Clipboard Image` enabled check | Mac Specs `03`, `04`, `11`, `MenuBarMenu.swift` | `src/AtlasImage.CaptureWin/**`, `src/AtlasImage.App/TrayPopupWindow.cs` |
| [`04-ipc-handoff-heic-and-editor-safety.md`](04-ipc-handoff-heic-and-editor-safety.md) | Single-instance Named Pipe CLI forwarding (`Open With › AtlasImage` while tray app runs), WIC `BitmapDecoder` `.heic` import, `PairPath` sidecar overwrite when `SaveSidecar` is off, dirty-close `Save / Don't Save / Cancel` prompt, deferred inline-text teardown & UI exception guard (Mac Issue `#1`) | Mac Issue `#1` (`1.0.9`), Specs `09`, `12` | `src/AtlasImage.App/Program.cs`, `src/AtlasImage.App/SingleInstanceIpc.cs`, `src/AtlasImage.EditorUI/SidecarStore.cs`, `src/AtlasImage.EditorUI/EditorState.cs`, `src/AtlasImage.EditorUI/EditorCanvasControl.cs` |
| [`05-editor-toolbar-rulers-and-ux.md`](05-editor-toolbar-rulers-and-ux.md) | Initial `ZoomToFit` on editor open, dynamic Menu validation & checkmarks, Toolbar dropdowns for Brush Kind & Shapes Gallery, graphical Color Picker dialog (`…`), scroll-synced labeled Rulers, Status Bar zoom preset menu | Mac Specs `09`, `10`, `14`–`21`, Issue `#1` ruler guards | `src/AtlasImage.EditorUI/EditorWindow.cs`, `src/AtlasImage.EditorUI/InspectorAndLayersPanel.cs`, `src/AtlasImage.EditorUI/EditorDialogs.cs`, `src/AtlasImage.App/App.cs` |
| [`06-atlassuite-sync-and-test-parity.md`](06-atlassuite-sync-and-test-parity.md) | Align `scripts/sync-suite.ps1` with `AtlasSuite` `releases/windows/atlasimage/` layout (cleaning legacy `release/win/`), release step markers (`::step`), `CHANGELOG.md`, and comprehensive module unit tests | Mac `1.0.6`, `AtlasSuite` Issue `#1`, `1.0.10`–`1.0.12` | `scripts/sync-suite.ps1`, `scripts/release.ps1`, `CHANGELOG.md`, `docs/RELEASING.md`, `tests/**` |
