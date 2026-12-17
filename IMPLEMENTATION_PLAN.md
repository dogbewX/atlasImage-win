# AtlasImage for Windows — Implementation Plan

> **Source Reference:** [`dogbewX/AtlasImage`](https://github.com/dogbewX/AtlasImage) (macOS v1.0.5+, specs `01`–`22`)
> **Design System:** [`dogbewX/AtlasKit`](https://github.com/dogbewX/AtlasKit) (`design/tokens.json` v1, EULA v1)
> **Target Repository:** [`dogbewX/atlasImage-win`](https://github.com/dogbewX/atlasImage-win)
> **Build Options:** See [`docs/BUILD_OPTIONS.md`](docs/BUILD_OPTIONS.md) (Primary recommendation: **Option A — C# .NET 9 NativeAOT + Avalonia UI + SkiaSharp + Native Win32/WGC**)

---

## 1. Goals & Non-Negotiables

1. **100% Feature Parity (Zero Sacrifices):** Every capability from Mac AtlasImage specs `01`–`22` ships on Windows — capture modes, mixed-DPI multi-monitor overlay with 8× loupe, user-defined global hotkeys, keyboard-driven destination picker, 7 image export formats, `.screenshot.json` v2 sidecars, all 9 annotation tools, all 10 MS Paint–style tools, full layer management, pixel selection & lift, transforms, rulers/gridlines/status bar, settings export/import, EULA, and update notices.
2. **Fast & Lightweight:** Instant hotkey-to-overlay response (<30 ms), smooth 60–120 fps canvas interaction on 4K+ captures, low tray-idle RAM, and zero heavyweight browser-shell bloat (no Electron).
3. **`AtlasKit` Look & Feel:** Unlike the Mac build (which used AtlasKit only for the EULA), AtlasImage for Windows implements the full `AtlasKit` design system (`AtlasKitWin`) directly from `design/tokens.json`, adapting automatically to Windows Dark and Light themes while honoring every color, spacing, corner-radius, layout, opacity, and typography token.
4. **Cross-Platform File Interoperability:** `.screenshot.json` sidecar files (schema v2 and legacy v1) are 100% interchangeable between Mac `AtlasImage` and Windows `AtlasImage`. Settings export JSON files accept Mac/Windows schemas gracefully.
5. **Clean Modular Architecture & Automated Verification:** Mirrors Mac AtlasImage's strict separation of pure domain/rendering modules from OS UI/platform code, with automated unit tests, token-contrast tests, and deterministic rendering snapshot tests running on every commit.

---

## 2. Recommended Technology Stack (Option A)

*(See [`docs/BUILD_OPTIONS.md`](docs/BUILD_OPTIONS.md) for Options B–E; the module layout and phased roadmap below preserve the same boundaries regardless of which UI stack is selected.)*

| Layer | Technology | Role |
| --- | --- | --- |
| **Runtime & Compiler** | **.NET 9 (C# 13) + NativeAOT** (`win-x64`, `win-arm64`) | Compiles to native machine code; zero `.NET` runtime prerequisite for end users; fast startup & low idle RAM. |
| **UI & Design System** | **Avalonia UI 11** + **`AtlasKitWin`** | Cross-DPI GPU-accelerated Skia UI fully styled from `design/tokens.json` (Dark & Light themes). |
| **2D Canvas & Export Renderer** | **SkiaSharp** (`SKCanvas`, `SKImageFilter`, `SKDocument`) | Single unified 2D renderer shared by the live editor canvas and headless export (1:1 architectural match to Mac Core Graphics `Renderer`). |
| **Windows Interop** | **`Microsoft.Windows.CsWin32`** + **`Microsoft.Windows.SDK.NET`** | Source-generated zero-overhead P/Invoke & WinRT bindings for WGC, DXGI, GDI, WIC, DWM, Shell, Clipboard, Print, Share, and Toast APIs. |
| **Screen Capture** | **Windows.Graphics.Capture (WGC)** + **DXGI / GDI `BitBlt` fallback** | Modern GPU capture with 8 s timeout and automatic fallback (mirrors Mac ScreenCaptureKit → Quartz fallback). |
| **Image Encoding** | **SkiaSharp + Windows Imaging Component (WIC)** | PNG (with DPI chunks), JPEG (50–100%), HEIC (WIC HEIF codec with automatic PNG fallback), TIFF (LZW), GIF & BMP (flattened on white), PDF (1-page bitmap via `SKDocument.CreatePdf`). |
| **Packaging & Releases** | **Inno Setup** (`AtlasImage-<ver>-setup-x64.exe`) + **Portable `.zip`** | Compact native installer (~15 MB) + portable zip published to `AtlasSuite/releases/windows/atlasimage/`. |
| **CI & Testing** | **xUnit** (`dotnet test`) + **GitHub Actions (`windows-latest`)** | Unit tests for Core/Hotkeys/Annotations/Settings, AtlasKit token/contrast tests, and headless Skia snapshot tests. |

---

## 3. macOS → Windows Platform Translation Matrix

| Subsystem | macOS Implementation (`AtlasImage`) | Windows Implementation (`atlasImage-win`) |
| --- | --- | --- |
| **App Lifecycle & Tray** | `LSUIElement` + SwiftUI `MenuBarExtra` + optional Dock icon | Single-instance named Mutex; Win32 `Shell_NotifyIconW` system tray icon with dynamic countdown icons (`3`/`2`/`1`), tray context menu, optional taskbar visibility toggle. |
| **First-Run License & Welcome** | `AtlasKit` `LicenseAgreementWindow` (EULA v1) → `WelcomeWindow` | `AtlasKitWin` `LicenseAgreementWindow` (EULA v1 from `LICENSE.md`, Agree/Quit; `-atlas.eula.acceptedVersion 1` CLI flag for UI automation) → `WelcomeWindow` (hotkeys summary, Start at Login toggle, Done). |
| **Capture Engine** | `ScreenCaptureKit` (`SCScreenshotManager`) with 8 s timeout → `CGWindowListCreateImage` Quartz fallback; 30 s hard guard | `Windows.Graphics.Capture` (`GraphicsCaptureItem` single-frame grab) with 8 s timeout → DXGI Desktop Duplication / GDI `BitBlt` (`PrintWindow` for occluded windows) fallback; 30 s hard guard. No TCC permission prompt required on Windows (still handles UAC-elevated window fallback gracefully). |
| **Display & Coordinate Space** | `NSScreen` / `CGDirectDisplayID` (bottom-left origin, points × backingScale) | `EnumDisplayMonitors` + `GetDpiForMonitor` (PerMonitorV2 DPI awareness, top-left virtual screen origin, physical pixels + per-monitor DPI scale factor). Multi-display stitching preserves physical layout with transparent gaps. |
| **Selection Overlay & 8× Loupe** | Borderless AppKit `NSWindow` per screen + `LoupeView` | Per-monitor / virtual-screen topmost borderless `WS_EX_TOOLWINDOW | WS_EX_TOPMOST` layered/Skia overlay capturing frozen frame snapshot; 8× pixel-exact magnifier loupe with crosshair, global `x, y` & `W × H` readout, auto-flip/clamp, `M` toggle; window enumeration via `EnumWindows` + `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)` + `DWMWA_CLOAKED` filtering + `Tab` cycling. |
| **Global Hotkeys** | `KeyboardShortcuts` (Carbon `RegisterEventHotKey`) | Win32 `RegisterHotKey` on a hidden message-only `HWND` (`HWND_MESSAGE`), plus conflict checks and Windows-reserved warnings (`Win+Shift+S`, `Alt+Tab`, `Win+L`, `Ctrl+Alt+Del`, `Win+D`, `PrintScreen` collision guidance). Default shortcuts: `Ctrl+Shift+A` (Area), `Ctrl+Shift+W` (Window), `Ctrl+Shift+F` (Full Screen), `Ctrl+Shift+R` (Last Region). |
| **Clipboard** | `NSPasteboard` (PNG + TIFF + file URLs) | Win32 Clipboard (`RegisterClipboardFormat("PNG")` + `CF_DIBV5` + `CF_HDROP` read support for pasted file paths). |
| **File Save & Explorer** | Security-scoped bookmark + `~/Pictures/AtlasImage` + Reveal in Finder | `%USERPROFILE%\Pictures\AtlasImage` (via `SHGetKnownFolderPath(FOLDERID_Pictures)`), atomic writes, collision suffixing (` 2`, ` 3`…), `explorer.exe /select,"<path>"` for Show in Explorer. |
| **Mail Destination** | `NSSharingService(.composeEmail)` | Simple MAPI (`MAPISendMailW` with temp attachment) with fallback to default `mailto:` handler or clear inline error if no mail client is configured. |
| **Share Destination** | `NSSharingServicePicker` | Windows Share Sheet via `IDataTransferManagerInterop.ShowShareUIForWindow` (passes `StorageFile` bitmap stream). |
| **Print Destination** | `NSPrintOperation` (fit to 1 page, centered) | Native Win32 `PrintDlgExW` + `StartDocW`/`StartPage`/`StretchDIBits` (or Direct2D Print), fitted proportionally and centered on 1 page. |
| **Notifications & Sound** | `UNUserNotificationCenter` + system Tink sound | Windows Toast Notifications (`Microsoft.Windows.AppNotifications` with "Show in Explorer" button) + subtle bundled WAV / Windows system sound (`PlaySoundW`). |
| **Start at Login** | `SMAppService.mainApp` | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`AtlasImage`), with inline error reporting in Settings › General. |
| **Settings Storage** | `UserDefaults` via `AppSettings` | `%APPDATA%\AtlasImage\settings.json` (atomic temp-file + rename write on every property change; injectable in-memory store for tests). |
| **Keyboard Shortcuts (Editor)** | `⌘` Command shortcuts | Idiomatic Windows `Ctrl` equivalents (`Ctrl+S`, `Ctrl+Shift+S`, `Ctrl+Z`, `Ctrl+Y`/`Ctrl+Shift+Z`, `Ctrl+C/X/V/A`, `Ctrl+Alt+A` Select All Objects, `Ctrl+Alt+V` Paste as New Image, `Ctrl+Alt+I` Inspector, `Ctrl+Alt+R` Rulers, `Ctrl+'` Gridlines, `Ctrl+Alt+/` Status Bar, `Ctrl+]`/`[` Z-order, `Alt+drag` duplicate/erase-transparent/global-fill). |
| **In-App Update Check** | `AtlasKit` `UpdateChecker` reading `AtlasSuite/versions.json` | Reads `AtlasSuite/versions.json` (extended with optional `windows` platform block or `atlasimage-win` slug), 5 s after launch + daily; validates download URL prefix `https://github.com/dogbewX/AtlasSuite/`; offers Download (browser), Later, Skip This Version — never auto-installs. |
| **Logging & Debug Mode** | `os.Logger` + uncaught exception crash toggle | Structured rolling log file in `%LOCALAPPDATA%\AtlasImage\Logs\atlasimage.log` (never logs image bytes); Settings › General › Advanced › Debug mode writes full minidump/stack crash report on unhandled exceptions. |

---

## 4. `AtlasKit` Design System on Windows (`AtlasKitWin`)

`design/tokens.json` (copied verbatim from `dogbewX/AtlasKit`) is the single source of truth for look and feel. A build-time or startup loader + automated unit test suite (`AtlasKitWin.Tests`) verifies every color constant and WCAG contrast invariant against `design/tokens.json`.

### 4.1 Token Mapping

- **Theme Resolution:** Automatically follows Windows Dark/Light app mode (`AppsUseLightTheme` registry key + `WM_SETTINGCHANGE` live updates), plus Windows DWM dark titlebar synchronization (`DWMWA_USE_IMMERSIVE_DARK_MODE`).
- **Color Palette (`design/tokens.json`):**
  - `surface`: `#0d1117` (Dark) / `#ffffff` (Light) — editor canvas backdrop, welcome/EULA ground
  - `surface-muted`: `#151b23` (Dark) / `#f6f8fa` (Light) — quiet wells, inspector sub-cards
  - `chrome`: `#323232` (Dark) / `#ececec` (Light) — unified 44 px toolbar, 28 px status/update bars
  - `control`: `#1e1e1e` (Dark) / `#ffffff` (Light) — input fields, active tabs, pills
  - `border`: `#3d444d` (Dark) / `#d1d9e0` (Light) — 1 px dividers and pane hairlines
  - `ink` / `ink-muted`: `#e6edf3` / `#9198a1` (Dark) · `#1f2328` / `#59636e` (Light)
  - `accent` / `on-accent`: `#0a84ff` (Dark) / `#007aff` (Light) · `#ffffff` (optional follow Windows accent color)
  - `danger`: `#ff453a` (Dark) / `#ff3b30` (Light)
  - `state-working`, `state-blocked`, `state-done`, `state-idle`
  - **Annotation Swatches (exact 12-swatch order):** `#f44336`, `#ff9800`, `#ffeb3b`, `#4caf50`, `#009688`, `#2196f3`, `#9c27b0`, `#e91e63`, `#000000`, `#555555`, `#bbbbbb`, `#ffffff`.
- **Typography Scale (Windows native fonts):**
  - `sans`: `"Segoe UI Variable Text", "Segoe UI", sans-serif`
  - `mono`: `"Cascadia Mono", "Consolas", monospace`
  - Exact sizes & weights: `title2` (17px Bold), `headline` (13px Bold), `body` (13px Regular), `callout` (12px Regular), `subheadline-strong` (11px SemiBold), `meta` (11px Regular), `meta-strong` (11px SemiBold), `section-label` (10px Bold CAPS), `caption` (10px Regular), `mono-command` (12px Mono), `mono-meta` (11px Mono tabular numerals), `key-badge` (10px Bold Mono); document styles `doc-h1` (32px), `doc-h2` (24px), `doc-h3` (20px), `doc-body` (16px).
- **Spacing, Radii, Layout & Opacity:**
  - Spacing: `2, 4, 6, 8, 10, 12, 16, 20, 24 px`
  - Radii: `xs=3, sm=4, md=6, lg=10, xl=14, pill=9999 px`
  - Layout: `toolbar-height=44px`, `bar-height=28px`, `sidebar-width=220px`, `inspector-width=300px`, `editor-text-inset-x=16px`, `editor-text-inset-y=8px`, `doc-max-width=920px`, `sheet-width=460px`, `status-dot=7px`, `unread-dot=6px`, `swatch-size=20px`, `destinationTile=92×76px`, `focus-stroke=1px`, `indicator-stroke=2px`
  - Opacity: `row-selected=0.15`, `row-active=0.25`, `unknown=0.60`.

### 4.2 Reusable `AtlasKitWin` Controls

Ported directly from `dogbewX/AtlasKit`:
- `DestinationTile` (92×76 rounded-10 button with icon, label, top-right `KeyBadge`)
- `KeyBadge` (monospaced bold `10px` badge or muted `"not set"`)
- `CollapsibleSection` (10px bold CAPS header + chevron + persisted expanded state)
- `UpdateBanner` (28px non-focusable top bar: `"AtlasImage X.Y.Z is available." · Download · ×`)
- `AtlasControls.RowHighlight` (`accent` at `0.15` selected / `0.25` active layer row) and `AtlasControls.FocusBorder` (`accent` stroke, constant `focus-stroke`/`indicator-stroke` thickness so focus never shifts layout)
- `StatusDot` (7px pill in `state-*` colour; unknown at `0.60` opacity), `StatusTimeLabel` (11px mono `ElapsedFormat` time: `42s`, `1:05`, `1h 05m`), `StatusCapsule` (toolbar pill: dot + meta-strong `"2 blocked · 1 done"`)
- `TerminalPalette` (`ansi-0..15` + surface/ink/selection) and `AtlasStatusPalette`
- **Live theme following:** every control without an explicit `forceDark` restyles on `AtlasTheme.ThemeChanged` (`ApplyTheme(bool)`), and System mode follows Windows Dark/Light switches live via `Microsoft.Win32.SystemEvents.UserPreferenceChanged`.
- `LicenseAgreementWindow` & `LicenseAgreementView` (Atlas Suite EULA v1 + third-party acknowledgements)
- `AboutWindow` (app icon from `design/app-icon-1024.png`, version, GitHub link, EULA, acknowledgements)

---

## 5. Cross-Platform Data & Sidecar Compatibility

### 5.1 `.screenshot.json` Sidecar (Schema v2 + v1 Read Support)

Windows AtlasImage will read and write the **exact JSON structure** produced by Mac `DocumentCodec`:

```json
{
  "schemaVersion": 2,
  "activeLayerID": "<UUID>",
  "canvasSize": [width, height],
  "image": { "png": "<base64 PNG>", "scale": 2.0 },
  "items": [
    {
      "id": "<UUID>",
      "kind": "rect|ellipse|line|arrow|text|bullet|highlight|blur|pixelate|stroke|shape|fill|image",
      "frame": [[x, y], [w, h]],
      "start": [x, y],
      "end": [x, y],
      "style": { "stroke": { "r": 1, "g": 0, "b": 0, "a": 1 }, "fill": null, "lineWidth": 2, "opacity": 1, "shadow": false, "outline": true },
      "text": "...",
      "textStyle": { "fontFamily": "Segoe UI", "fontSize": 16, "bold": false, "italic": false, "color": {...}, "background": null },
      "number": 1,
      "intensity": 0.5,
      "points": [[x, y], ...],
      "brush": "pencil|brush|marker|calligraphy|airbrush|eraser",
      "shape": "roundedRect|triangle|rightTriangle|diamond|pentagon|hexagon|star|callout|polygon|curve",
      "mask": { "png": "<base64>", "scale": 1.0 },
      "seed": 12345,
      "layerID": "<UUID>"
    }
  ],
  "layers": [
    { "id": "<UUID>", "name": "Layer 1", "isVisible": true, "isLocked": false, "opacity": 1.0 }
  ],
  "nextBullet": 2
}
```

> **Important serialization detail:** Swift's default `Codable` encodes `CGPoint` as `[x, y]`, `CGSize` as `[w, h]`, and `CGRect` as `[[x, y], [w, h]]`. Our custom JSON converters in `Annotations/DocumentCodec` will emit and accept this exact tuple format so a `.screenshot.json` saved on Mac opens losslessly on Windows and vice versa! Unknown annotation kinds are skipped lossily with a warning; v1 sidecars without `layers` auto-wrap into `"Layer 1"`; newer `schemaVersion > 2` gracefully opens the plain image with a subtitle & notification.

### 5.2 Settings Export / Import JSON

- Uses `"format": "com.dogbew.AtlasImage.settings"`, `"formatVersion": 1` (also accepts legacy Mac ids on import).
- Imports compatible settings keys, skips platform-specific hotkey keycodes with a clear summary alert, and never imports `hasCompletedOnboarding`, `skippedUpdateVersion`, `lastUpdateCheck`, or `debugMode`.

---

## 6. Modular Repository Layout (Option A)

Mirrors Mac `AtlasImage`'s strict target boundaries so every module compiles and tests independently:

```text
atlasImage-win/
├── AtlasImage.sln
├── README.md
├── IMPLEMENTATION_PLAN.md
├── LICENSE.md                           # Atlas Suite EULA v1
├── design/
│   ├── tokens.json                      # AtlasKit v1 design tokens (source of truth)
│   └── app-icon-1024.png                # Shared AtlasImage artwork → generated .ico & tray PNGs
├── docs/
│   ├── BUILD_OPTIONS.md                 # Technology stack analysis
│   └── RELEASING.md                     # Windows build, signing, installer & AtlasSuite sync
├── src/
│   ├── AtlasKitWin/                     # Design tokens, Dark/Light themes, EULA, UpdateChecker, shared UI controls
│   ├── AtlasImage.Core/                 # Contracts, AppSettings, BulletOptions, FilenamePattern, FlowPolicy, Services
│   ├── AtlasImage.Annotations/          # Document model, Layers, DocumentOps, Geometry, Filters, FloodFill, PixelLift, Skia Renderer, DocumentCodec
│   ├── AtlasImage.CaptureWin/           # WGC capturer, DXGI/GDI fallback, 8s timeout, MultiDisplayComposer, Overlay, 8× Loupe, WindowHitTest
│   ├── AtlasImage.Hotkeys/              # Win32 RegisterHotKey service, HotkeyRecorder, conflict & Windows-reserved detection
│   ├── AtlasImage.Destinations/         # ImageEncoder (7 formats via Skia/WIC), Clipboard, File, Mail, Share, Print, Notifier, DestinationPicker HUD
│   ├── AtlasImage.SettingsUI/           # Settings window (General, Hotkeys, Capture, Destinations, Editor), SettingsTransfer, BulletSymbolsEditor
│   ├── AtlasImage.EditorUI/             # Multi-window Editor, Canvas, 19 Tools, Inspector, LayersPanel, ColorPalette, Dialogs, Rulers/Grid/StatusBar, Sidecar/Drop/Paste
│   └── AtlasImage.App/                  # Composition root, Single-instance host, Tray icon, CaptureCoordinator, CountdownHUD, WelcomeWindow, UpdateController
├── tests/
│   ├── AtlasKitWin.Tests/               # Token parity & WCAG contrast checks, UpdateChecker, EULA tests
│   ├── AtlasImage.Core.Tests/
│   ├── AtlasImage.Annotations.Tests/    # Pure ops + deterministic Skia snapshot tests
│   ├── AtlasImage.CaptureWin.Tests/
│   ├── AtlasImage.Hotkeys.Tests/
│   ├── AtlasImage.Destinations.Tests/
│   ├── AtlasImage.SettingsUI.Tests/
│   └── AtlasImage.EditorUI.Tests/
├── scripts/
│   ├── check.ps1                        # Build + full test suite gate
│   ├── make-icons.ps1                   # Generate Windows .ico & tray icons from design/app-icon-1024.png
│   ├── release.ps1                      # NativeAOT publish + Inno Setup installer + portable zip
│   └── sync-suite.ps1                   # Sync Windows release into AtlasSuite/releases/windows/atlasimage/
└── .github/workflows/
    ├── ci.yml                           # Build + dotnet test on windows-latest
    └── release.yml                      # Tagged release packaging
```

---

## 7. Phased Implementation Plan (Full Parity Across All 22 Mac Specs)

### Phase 0 — Solution Scaffold, Contracts & `AtlasKitWin` (Mac Specs 01, 22, EULA)
- Install toolchain (`.NET 9 SDK` + NativeAOT build tools), create `AtlasImage.sln` and all module & test projects.
- Implement **`AtlasKitWin`**: load `design/tokens.json`, Dark/Light dynamic theme dictionaries, Windows DWM dark titlebar helper, typography/spacing/radius resources, `DestinationTile`, `KeyBadge`, `CollapsibleSection`, `UpdateBanner`, `RowHighlight`, `LicenseAgreementWindow` (EULA v1), `AboutWindow`, and `UpdateChecker` (`AtlasSuite/versions.json`).
- Implement **`AtlasImage.Core`**: all shared contracts (`Capture`, `CapturableWindow`, `CaptureSelection`, `IScreenCapturer`, `ISelectionOverlay`, `IHotkeyService`, `IDestination`, `IDestinationPicker`, `IEditorLauncher`), `AppSettings` (atomic JSON persistence), `BulletOptions`, `FilenamePattern`, `FlowPolicy`, `ExportBuilder`.
- Generate Windows `.ico` (16/24/32/48/64/128/256 px) and tray icons (`16`/`32` px + monochrome dark/light variants) from `design/app-icon-1024.png`.
- **Gate:** `dotnet build` & `dotnet test` green; app launches with EULA v1 gate → Welcome window → Tray icon.

### Phase 1 — Capture Engine, Mixed-DPI Selection Overlay & Capture Extras (Mac Specs 02, 03, 11)
- **Capture Engine (`CaptureWin`):**
  - PerMonitorV2 DPI geometry (`DisplayGeometry`), monitor-under-cursor detection, `MultiDisplayComposer` (stitched all-displays canvas with transparent gaps).
  - `WgcCapturer` (`Windows.Graphics.Capture` single-frame capture for monitor, area, and window with optional shadow & cursor) wrapped in an 8 s timeout + automatic fallback to `GdiCapturer` (`BitBlt` / `PrintWindow`) + 30 s hard safety timeout.
  - Auto-shrink very large captures (1000–8000 px longest side).
- **Selection Overlay (`CaptureWin`):**
  - Instant topmost full-virtual-screen overlay showing frozen desktop bitmap.
  - **Area mode:** rubber-band drag (≥2×2 confirm), `Space+drag` move, `Shift+drag` square lock, `Esc` cancel, pre-selected Last Region with 8 resize handles + drag-move + `Return` confirm.
  - **8× Magnifier Loupe:** follows pointer, crosshair, global `x, y` & `W × H` readout, edge flip & screen clamping, `M` toggles & persists setting.
  - **Window mode:** DWM extended-bounds hit testing (excluding cloaked/invisible/overlay windows), animated highlight outline, `Tab` cycling through overlapping windows, click confirm.
- **Countdown HUD:** Bottom-center non-focus-stealing floating pill (`"Capturing in 3… press Esc to cancel"`), dynamic tray countdown icon (`3`/`2`/`1`), tick sound, `Esc` or any capture hotkey cancels cleanly.
- **Gate:** Verified on single & multi-monitor mixed-DPI layouts; unit tests for geometry, hit-testing, timeout fallback, and multi-display stitching.

### Phase 2 — Global Hotkeys, System Tray, Destinations & Capture Flow Wiring (Mac Specs 04, 05, 08)
- **Global Hotkeys (`Hotkeys`):** Win32 `RegisterHotKey` message loop; configurable shortcuts for Area (`Ctrl+Shift+A`), Window (`Ctrl+Shift+W`), Full Screen (`Ctrl+Shift+F`), Last Region (`Ctrl+Shift+R`), Capture After Delay, Open Clipboard Image in Editor, Capture All Displays. Conflict detection & Windows-reserved warnings; hotkey recorder control.
- **System Tray Menu (`App`):** Capture Area / Window / Full Screen / All Displays / Last Region (`Alt`-click adjusts) / Adjust Last Region… / Capture After Delay, New Image…, Open Image…, Open Recent ▸, Settings…, Check for Updates… / Update available…, About AtlasImage, Quit.
- **7-Format Image Encoder & Destinations (`Destinations`):**
  - Encoders: PNG (with DPI), JPEG (quality 50–100%), HEIC (WIC HEIF + PNG fallback notice), TIFF (LZW), GIF & BMP (white-flattened), PDF (1-page bitmap sized to points).
  - Destinations: **Edit (`E`)**, **Copy to Clipboard (`C` — PNG + DIBV5)**, **Save (`S` — pattern tokens + collision suffix ` 2`, ` 3`…)**, **Send as Mail (`M` — MAPI attachment)**, **Share… (Windows Share Sheet)**, **Print… (`P` — fit-to-page centered)**.
  - **Destination Picker HUD:** `AtlasKit` floating rounded-14 panel with draggable PNG thumbnail (drag straight into Explorer/browsers/Slack), `DestinationTile` grid with `KeyBadge`, `Return` = Edit, `Esc` = Discard, "Always use this destination" checkbox.
- **Coordinator Wiring (`App`):** Full hotkey → delay → overlay → capture → auto-shrink → auto-copy/auto-save → picker/default destination → Toast notification ("Show in Explorer") + sound pipeline, ignoring re-entrant hotkeys while overlay/picker is open.
- **Gate:** End-to-end capture flows work cleanly from tray and global hotkeys across all 6 destinations and 7 formats.

### Phase 3 — Settings UI & Settings Transfer (Mac Specs 06, 13)
- Implement `AtlasKit`-styled tabbed Settings window (immediate save, no Save button):
  - **General:** Start at login, Show in Taskbar, Play sound, Show notification, Automatically check for updates, Export/Import settings JSON (with skipped-items summary alert), Advanced › Debug mode, About button.
  - **Hotkeys:** Full shortcut recorder rows with Clear, Reset, Reset All to Defaults, inline conflict & Windows-reserved badges.
  - **Capture:** Delay seconds, Include mouse pointer, Include window shadow, Show magnifier loupe, Auto-shrink large captures + max px slider (1000–8000 px).
  - **Destinations:** Default destination ("Ask every time" or fixed destination), Always copy / Always save toggles, Save folder picker + Reveal in Explorer, Filename pattern with live preview & token help, Default format (7 formats) + JPEG quality slider, Keep annotations editable (`.screenshot.json` sidecar toggle).
  - **Editor:** Show tool hints, Expand canvas px, Default style (stroke color, line width, shadow, font & size), Bullet symbols catalog & ordering editor.
- **Gate:** Full Settings round-trip + Mac/Windows SettingsTransfer unit tests pass.

### Phase 4 — Annotation Model, Layers & Unified Skia Renderer (Mac Specs 07, 14, 17, 21)
- Pure, zero-UI **`AtlasImage.Annotations`** library:
  - Models: `Document`, `Layer`, `Annotation` (all 13 `AnnotationKind`s), `BrushKind` (6), `ShapeKind` (10), `Style`, `TextStyle`, `RGBA`, `ImageRef`.
  - Pure operations: `DocumentOps` (add, remove, move, resize, z-order, crop, expand canvas, resize image, bullet numbering), `DocumentOps.Layers` (new, delete, rename, reorder, show/hide, lock/unlock, opacity, merge down, flatten layer, flatten all, move item to layer), `DocumentOps.Transform` (rotate 90° CW/CCW, 180°, flip H/V keeping text/bullets upright, skew -89°..89° with canvas growth, invert colors selection-aware).
  - Algorithms: `Geometry` (bounds, hit-testing, 8 handles, arrowheads), `ShapePaths` (all 10 shapes + callout tail), `StrokeSmoothing`, `Filters` (Gaussian blur + pixelate mosaic), `FloodFill` (tolerance 0–100%, 1 px antialiased fringe, connected & global modes, selection clipping), `PixelLift` (composite lift across visible layers, Colour 2 / transparent hole directly underneath, Transparent Selection chroma-key).
  - **Single Skia `Renderer`:** Draws base image + visible layers (using `SKCanvas.SaveLayer` when `layer.opacity < 1` so items never double-blend), all 13 annotation kinds, multiply highlight, shadows, deterministic seeded airbrush, calligraphy 45° nib, and high-DPI offscreen rendering.
  - **`DocumentCodec`:** Full schema v2 read/write + v1 read compatibility with Mac `.screenshot.json`.
- **Gate:** Comprehensive unit tests + deterministic Skia pixel-snapshot tests matching Mac `AtlasImage` behavior.

### Phase 5 — Annotation Editor, Inspector, Layers Panel & File/Sidecar I/O (Mac Specs 09, 10, 12, 21)
- Multi-window **Editor** (`EditorUI`):
  - Window chrome: native top Menu bar (`File`, `Edit`, `Image`, `Layer`, `Tools`, `View`), 44 px `AtlasKit` unified toolbar (Annotation group + Paint group + Colour 1 / Colour 2 pair + Zoom + Inspector toggle), collapsible 240–300 px right **Inspector** (`LayersPanel` on top + contextual tool/selection controls + 12-swatch `AtlasKit` `ColorPalette` + 8 recent colors + custom color picker), tool hints bar.
  - **Core Annotation Tools:** Select (`V`), Rectangle (`R`), Ellipse (`E`), Line (`L`), Arrow (`A`), Text (`T` with inline editor & double-click edit), Bullets (`N` with Numbers/A-Z/a-z/Roman/Symbol + Next counter/Reset + double-click edit), Highlighter (`H`), Blur (`B`), Pixelate (`P`), Crop (`C`).
  - Full object manipulation: multi-select (`Shift+click`, rubber-band), drag move, 8-handle resize (`Shift` aspect), `Alt+drag` duplicate, `Ctrl+D`, `Delete`, arrow/Shift+arrow nudge (1/10 px), z-order (`Ctrl+]`/`[`, `Ctrl+Alt+]`/`[`), Undo/Redo stack (single step per edit/slider drag/layer op).
  - **Layers Panel:** Top-first list, eye visibility toggle, lock toggle, double-click rename, drag-to-reorder, active layer opacity slider, `Layer` menu & canvas context menu (`Move to Layer ▸`).
  - **Open / Recent / Drop / Paste / Sidecar:** File › Open (`Ctrl+O`), Open Recent + Clear Menu, drag-and-drop image files onto editor (opens new windows), `Ctrl+V` pastes image into active layer (prompts if larger than canvas), `Ctrl+Alt+V` pastes as new image, Save (`Ctrl+S`) & Save As (`Ctrl+Shift+S` with inline Format dropdown & JPEG quality slider), `.screenshot.json` sidecar read/write with mismatch/schema warnings in window subtitle, Windows file-association registration ("Open With › AtlasImage", never default).
- **Gate:** Full interactive editing, multi-window lifecycle, undo/redo, layers, and Mac↔Windows sidecar round-trip verified.

### Phase 6 — MS Paint Tools, Pixel Selection, Transforms & View Aids (Mac Specs 15, 16, 17, 18, 19, 20)
- **Brushes (`D`, `K`, `X`):** Pencil, Brush, Marker, Calligraphy 45° nib, deterministic Airbrush, Eraser (Colour 2 or `Alt`-erase to transparency); `[`/`]` (±1) and `Shift+[`/`]` (±5) size 1–100; right-drag draws Colour 2; `Shift+drag` straight line; `Shift+click` connects from previous stroke; per-brush session size memory.
- **Fill (`G`) & Eyedropper (`I`):** Flood fill (left=Colour 1, right=Colour 2, `Alt`=global, tolerance slider, pixel-selection clipped); Eyedropper with live color swatch + hex tooltip, adds to recent colors, auto-returns to previous tool.
- **Shapes (`S`), Polygon (`Y`), Curve (`U`):** Gallery shapes (press `S` repeatedly to cycle, `Shift` regular, Outline/Fill Solid/None, right-drag swaps Colour 1/2), Polygon multi-vertex + handle reshape, 3-step cubic Bezier Curve + control-point reshape.
- **Pixel Selection & Lift (`M`, `F`):** Rectangular & free-form selection with animated marching ants + size badge; `Ctrl+A` selects all pixels (`Ctrl+Alt+A` selects all objects); `Ctrl+C` copies selection or full composite; `Ctrl+X`, `Delete`, `Ctrl+Shift+X` crop to selection; drag/arrow lifts visible pixels across all visible layers (`Alt` lifts copy); Transparent Selection toggle.
- **Transforms & Dialogs:** Rotate 90° CW/CCW, 180°, Flip H/V, Skew sheet (live preview + flatten prompt with "Don't ask again"), Invert Colors (selection-aware), Resize sheet (aspect lock), Expand Canvas sheet, New Image dialog (`Ctrl+N`, 1–16384 px, HiDPI `@2x` toggle, max 16384² pixel guard, White / Transparent / Colour 2 background).
- **View Aids:** Pixel Rulers (`Ctrl+Alt+R`) with pointer tracking marker, Adaptive Gridlines (`Ctrl+'`, 10/50 pt + pixel grid at ≥600%), Status Bar (`Ctrl+Alt+/`, cursor coords, selection size, image size, zoom dropdown & -/+), persisted across new editor windows per session.
- **Gate:** Every single tool, shortcut, dialog, and view aid matches Mac AtlasImage behavior.

### Phase 7 — Performance Tuning, Packaging, CI & AtlasSuite Release (Mac Specs 13, 22)
- Profile cold start, idle tray RAM, 4K canvas pan/zoom FPS, and NativeAOT trimming size.
- Configure GitHub Actions CI (`.github/workflows/ci.yml`) and tagged Release workflow (`.github/workflows/release.yml`) on `windows-latest`.
- Build Inno Setup installer (`AtlasImage-<ver>-setup-x64.exe` / `arm64`) + portable `.zip` + Authenticode code-signing hook (`signtool.exe` when cert is provided).
- Write `scripts/sync-suite.ps1` to publish into `dogbewX/AtlasSuite/releases/windows/atlasimage/` without touching `releases/mac/`.
- Full UI automation & accessibility smoke test pass (`-atlas.eula.acceptedVersion 1`).

---

## 8. Performance Budgets (Target Metrics)

| Metric | Target (Option A — .NET 9 NativeAOT + Avalonia + Skia) |
| --- | --- |
| Cold launch to tray ready | < 200 ms |
| Global hotkey → capture overlay visible | < 30 ms |
| Idle memory (tray-resident, no editor windows) | < 35 MB |
| Active editor memory (1× 4K PNG with 20 annotations & 3 layers) | < 90 MB |
| Live canvas pan / zoom / brush draw framerate | 60–120 fps |
| Installer size (Inno Setup, x64 NativeAOT) | < 20 MB |
| Portable self-contained folder (uncompressed) | < 40 MB |
