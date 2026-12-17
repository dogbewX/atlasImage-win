# Changelog

All notable changes to AtlasImage for Windows. Newest first.

## 1.1.0

Parity release against macOS AtlasImage 1.0.12 and AtlasKit 0.3.3 (`docs/specs/01`–`06`).

- **AtlasKit live theming and metrics (spec 01):** live `DynamicResource` theming across AtlasKitWin and Settings, automatic switch when the Windows theme changes, `tokens.json` metric parity (300 px inspector, text insets, terminal and status palettes, `StatusTimeLabel` / `StatusCapsule`) and the first-run EULA activation gate (macOS issue #2).
- **Hotkey diagnostics and self-heal (spec 02):** per-action hotkey registration state, global hotkeys suspended while recording a shortcut, periodic and wake/unlock re-registration, and registration-failure warnings in Settings › Hotkeys and the tray menu.
- **Overlay and tray flow (spec 03):** drag inside a pre-selected region to move it (with hover cursors), tray Capture After Delay (3 s / 5 s / 10 s), Open Recent, Capture Last Region Again and a live Open Clipboard Image check.
- **IPC hand-off, HEIC and editor safety (spec 04):** single-instance named-pipe hand-off so Open With › AtlasImage reaches the running tray app, WIC `.heic` / `.heif` import, sidecar pair safety when sidecars are off, deferred inline-text teardown and an always-on UI exception guard (macOS issue #1).
- **Editor toolbar, rulers and UX (spec 05):** Save / Don't Save / Cancel prompt on dirty close, zoom to fit on open, live menu checkmarks and enablement, Brush Kind and Shapes dropdowns, graphical colour picker, scroll-synced labelled rulers and a status-bar zoom preset menu.
- **AtlasSuite sync and release (spec 06):** `scripts/sync-suite.ps1` publishes to `releases/windows/atlasimage/` in AtlasSuite and removes the legacy `release/win/` files; `scripts/release.ps1` emits aiFactory `::step` markers, skips tests when `AIFACTORY_SUITE_PASSED_SHA` matches `HEAD` and stages under `build.noindex/`; cross-module parity tests for sidecar fixtures, editor operations, editor state, settings import and the release scripts.

## 1.0.2

- The tray popup is anchored directly above the tray icon (`Shell_NotifyIconGetRect` and Win32 `SetWindowPos`).

## 1.0.1

- Fixed the clipped tray menu with a native Win32 tray host and an AtlasKit popup clamped to the work area.
- Added File › Quit (Ctrl+Q).

## 1.0.0

- First release: .NET 9 + Avalonia + SkiaSharp + AtlasKitWin tray app with area, window and screen capture, the annotation editor with layers, seven save formats with Mac-compatible `.screenshot.json` sidecars, System / Dark / Light themes, Windows Graphics Capture, the Share sheet, the Inno Setup installer and AtlasSuite sync.
