# Changelog

All notable changes to AtlasImage for Windows. Newest first.

## 1.1.0

Parity release against macOS AtlasImage 1.0.12 and AtlasKit 0.3.3 (`docs/specs/01`–`06`).

- **AtlasKit live theming and metrics (spec 01):** `DynamicResource` theming across AtlasKitWin and Settings, automatic switching when the Windows theme changes, `tokens.json` metric parity, terminal and status palettes and controls, and the first-run EULA activation gate (macOS issue #2).
- **Hotkey diagnostics and self-heal (spec 02):** per-action hotkey registration state, global hotkeys suspended while recording a shortcut, periodic and wake/unlock self-heal, and registration warnings in Settings › Hotkeys and the tray menu.
- **Overlay and tray flow (spec 03):** drag inside a pre-selected region to move it, nested tray submenus (Capture After Delay, Open Recent), Alt-click Capture Last Region Again and a live Open Clipboard Image check.
- **IPC handoff, HEIC and editor safety (spec 04):** single-instance named-pipe file handoff for Open With while the tray app runs, WIC `.heic` import, sidecar pair safety when sidecars are off, and hardened inline-text teardown with a UI exception guard (macOS issue #1).
- **Editor toolbar, rulers and UX (spec 05):** unsaved-changes prompt on close, zoom to fit on open, live menu validation and checkmarks, brush-kind and shapes dropdowns, a graphical colour picker, scroll-synced labelled rulers and a status-bar zoom menu.
- **AtlasSuite sync and release readiness (spec 06):** releases publish to `releases/windows/atlasimage/` in AtlasSuite and clean up the legacy `release/win/` files; `scripts/release.ps1` emits aiFactory `::step` markers and stages in `build.noindex/`; cross-module parity tests; this changelog.

## 1.0.2

- The tray popup is anchored directly above the tray icon (`Shell_NotifyIconGetRect` and Win32 `SetWindowPos`).

## 1.0.1

- Fixed the clipped tray menu with a native Win32 tray host and an AtlasKit popup clamped to the work area.
- Added File › Quit (Ctrl+Q) to the editor.

## 1.0.0

- First Windows release: .NET 9, Avalonia, SkiaSharp and AtlasKitWin.
- Region, window and screen capture with a multi-DPI selection overlay and loupe; annotation editor with layers and a Mac-compatible sidecar format.
- System, Dark and Light themes, Windows Graphics Capture, TIFF LZW, WIC HEIF, Share, Inno Setup installer and AtlasSuite sync.
