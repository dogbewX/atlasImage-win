# AtlasImage for Windows

A fast, lightweight, full-featured Windows screenshot capture and image annotation/paint tool — the native Windows port of [`dogbewX/AtlasImage`](https://github.com/dogbewX/AtlasImage), styled with the [`dogbewX/AtlasKit`](https://github.com/dogbewX/AtlasKit) design system (`design/tokens.json`).

Built on **.NET 9 + Avalonia UI + SkiaSharp + Native Win32** (Option A). See [`docs/BUILD_OPTIONS.md`](docs/BUILD_OPTIONS.md) and [`IMPLEMENTATION_PLAN.md`](IMPLEMENTATION_PLAN.md).

## Features (100% Parity with Mac AtlasImage)

- **System Tray & Global Hotkeys:** Lives quietly in the Windows system tray with user-defined global hotkeys (conflict & Windows-reserved shortcut warnings). Initial defaults: `Ctrl+Shift+A` (Area), `Ctrl+Shift+W` (Window), `Ctrl+Shift+F` (Full Screen), `Ctrl+Shift+R` (Last Region).
- **Mixed-DPI Multi-Monitor Capture & Overlay:** Instant frozen-screen overlay with rubber-band area selection (`Space+drag` move, `Shift+drag` square, 8 resize handles for pre-selected Last Region, drag inside a pre-selected region to move it, then `Return` to confirm, `Esc` cancel), toggleable **8× Magnifier Loupe** (`M`), window picking with DWM bounds & `Tab` cycling, **Capture All Displays** (stitched with transparent gaps), and **Capture After Delay** (non-focus-stealing countdown HUD + tray countdown badge `3`/`2`/`1`). Tray menu: `Capture After Delay ▸ 3 s / 5 s / 10 s`, `Open Recent ▸`, and `Alt`-click *Capture Last Region Again* to adjust.
- **Keyboard-Driven Destination Picker & 7 Formats:** Edit (`E`), Copy to Clipboard (`C` — PNG + DIBV5), Save (`S`), Send as Mail (`M` — MAPI), Share…, Print… (`P`), draggable PNG thumbnail, auto-copy & auto-save, filename patterns with live preview, and PNG (with DPI) / JPEG / HEIC (with PNG fallback) / TIFF / GIF / BMP / single-page PDF export.
- **Full Annotation & MS Paint–Style Editor:** Multi-window Skia-powered editor with:
  - **9 Annotation Tools:** Select (`V`), Rectangle (`R`), Ellipse (`E`), Line (`L`), Arrow (`A`), Text (`T` inline editor), Bullets (`N` — numbers, A–Z, a–z, Roman, custom symbols), Highlighter (`H` multiply blend), Blur (`B`), Pixelate (`P`), Crop (`C`).
  - **10 Paint Tools:** Pencil (`D`), Brush (`K` — Brush, Marker, Calligraphy 45° nib, seeded Airbrush), Eraser (`X` — Colour 2 or `Alt` transparent), Flood Fill (`G` — tolerance + 1px antialiased fringe + `Alt` global fill), Eyedropper (`I`), Rect & Free-form Pixel Select (`M`, `F`) with animated marching ants & Lift, Shapes Gallery (`S`), Polygon (`Y`), Bezier Curve (`U`).
  - **Layers Panel:** Show/hide, lock/unlock, rename, reorder, active layer opacity (transparency-group compositing), New Layer (`Ctrl+Shift+N`), Merge Down (`Ctrl+E`), Flatten Layer, Flatten All.
  - **Transforms & View Aids:** Rotate 90° CW/CCW/180°, Flip H/V (keeps text & bullets upright), Skew (live preview), Invert Colors, Resize, Expand Canvas, New Image dialog (`Ctrl+N`), Pixel Rulers (`Ctrl+Alt+R`), Adaptive Gridlines (`Ctrl+'`), Status Bar (`Ctrl+Alt+/`), Drag-and-Drop import, and Mac↔Windows-compatible `.screenshot.json` schema v2 sidecars.
    Closing an edited window asks Save / Don't Save / Cancel, captures open fitted to the window, the status-bar zoom menu offers 25–800 % presets and Zoom to Fit, rulers are labelled and stay aligned while scrolling, and a graphical colour picker (Inspector `…` or double-click a colour chip) sets Colour 1 or 2.
- **Settings & AtlasKit:** 5-tab Settings window (General, Hotkeys, Capture, Destinations, Editor) with immediate persistence, live **Appearance** selector (**System (Windows)**, **Atlas Dark**, **Atlas Light** in Settings › General and Editor View › Appearance), Export/Import settings JSON, Atlas Suite EULA v1 on first launch, and AtlasSuite update notices.

## Building & Testing from Source

Requires the **.NET 9 SDK** on Windows 10/11:

```powershell
# Full Release build + all automated unit & integration tests
.\scripts\check.ps1

# Run locally
dotnet run --project src\AtlasImage.App\AtlasImage.App.csproj

# Launch with EULA pre-accepted (for UI automation)
dotnet run --project src\AtlasImage.App\AtlasImage.App.csproj -- -atlas.eula.acceptedVersion 1

# Package Inno Setup installer (.exe) + self-contained single-file portable zip
.\scripts\release.ps1 -Version 1.1.0 -Runtime win-x64

# Sync Windows release into dogbewX/AtlasSuite (releases/windows/atlasimage/; removes legacy release/win/ AtlasImage files)
.\scripts\sync-suite.ps1 -Version 1.1.0
```

`release.ps1` emits aiFactory `::step` markers (tests, build, sign, package), skips the tests step when `AIFACTORY_SUITE_PASSED_SHA` equals `HEAD`, and stages the publish output under `build.noindex/` (artifacts land in `dist/`).

See [`docs/RELEASING.md`](docs/RELEASING.md) for signing, NativeAOT, and release details, and [`CHANGELOG.md`](CHANGELOG.md) for release history.

## Solution Layout

| Project | Purpose |
| --- | --- |
| `src/AtlasKitWin` | `AtlasKit` design tokens (`design/tokens.json`), Dark/Light theming, DWM titlebars, EULA v1, About, UpdateChecker, shared controls |
| `src/AtlasImage.Core` | Shared contracts, atomic JSON `AppSettings`, `BulletOptions`, `FilenamePattern`, `FlowPolicy`, `ExportBuilder`, `SettingsTransfer` |
| `src/AtlasImage.Annotations` | Pure Document/Layer/Annotation model, transforms, filters, flood fill, pixel lift, unified Skia `Renderer`, Mac↔Windows `DocumentCodec` |
| `src/AtlasImage.CaptureWin` | Multi-DPI `DisplayGeometry`, `WindowsCapturer`, `SelectionOverlayWindow` + 8× loupe, `CountdownHudWindow` |
| `src/AtlasImage.Hotkeys` | Win32 `RegisterHotKey` service with per-action registration diagnostics, global hotkey suspension while `HotkeyRecorderControl` is recording, and 60 s + wake/unlock self-heal; conflict & Windows-reserved detection |
| `src/AtlasImage.Destinations` | 7-format `ImageEncoder`, Win32 Clipboard/File/Mail/Share/Print destinations, `DestinationPickerWindow` |
| `src/AtlasImage.SettingsUI` | 5-tab `SettingsWindow`, `LoginItemManager` |
| `src/AtlasImage.EditorUI` | Multi-window `EditorWindow`, 20-tool `EditorCanvasControl`, `InspectorPanel` + Layers, Dialogs, `SidecarStore` |
| `src/AtlasImage.App` | Composition root, single-instance host with named-pipe file handoff, Tray icon + countdown badge, `CaptureCoordinator`, `WelcomeWindow`, Toast notifications |

## License

AtlasImage for Windows is covered by the Atlas Suite End User License Agreement (EULA version 1, © 2026 Gary Howe). See [`LICENSE.md`](LICENSE.md).
