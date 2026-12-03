# AtlasImage for Windows

A fast, lightweight, full-featured Windows screenshot capture and image annotation/paint tool — the Windows counterpart to [`dogbewX/AtlasImage`](https://github.com/dogbewX/AtlasImage), styled with the [`dogbewX/AtlasKit`](https://github.com/dogbewX/AtlasKit) design system.

## Status

**Planning & Architecture Complete** — awaiting final selection of the build stack before starting Phase 0 implementation.

- **[Build Options & Technology Stack Analysis](docs/BUILD_OPTIONS.md)** — side-by-side evaluation of native Windows build stacks (`.NET 9 NativeAOT + Avalonia + SkiaSharp`, `.NET 9 + WPF + SkiaSharp`, `C++20 + Win32 + Direct2D/WIC`, `Tauri 2 + Rust + Native Overlay + WebView2`, and `WinUI 3 + Win2D`).
- **[Implementation Plan](IMPLEMENTATION_PLAN.md)** — full feature-parity roadmap across all 22 Mac AtlasImage specs, `AtlasKitWin` design token mapping, macOS → Windows API translation matrix, cross-platform `.screenshot.json` v2 sidecar compatibility, and phased delivery milestones.

## Key Planned Features (100% Parity with Mac AtlasImage)

- **System Tray & Global Hotkeys:** User-defined hotkeys for Area, Window, Full Screen, All Displays, Last Region (plus Adjust Last Region), Capture After Delay (countdown HUD + tray badge), and Open Clipboard Image in Editor.
- **Mixed-DPI Multi-Monitor Capture & Overlay:** `Windows.Graphics.Capture` with automatic DXGI/GDI fallback, rubber-band selection (`Space` move, `Shift` square), 8× magnifier loupe (`M`), and window picking with `Tab` cycling.
- **Keyboard-Driven Destination Picker & 7 Formats:** Edit, Copy to Clipboard, Save, Mail, Windows Share, Print, draggable PNG thumbnail, auto-copy/auto-save, filename patterns, and PNG / JPEG / HEIC (with PNG fallback) / TIFF (LZW) / GIF / BMP / PDF export.
- **Full Annotation & Paint Editor:** Multi-window editor with 9 annotation tools (Rectangle, Ellipse, Line, Arrow, Text, Numbered/Letter/Roman/Symbol Bullets, Highlighter, Blur, Pixelate, Crop), 10 MS Paint–style tools (Pencil, Brush/Marker/Calligraphy/Airbrush, Eraser, Flood Fill, Eyedropper, Rect & Free-form Pixel Select + Lift, Shapes Gallery, Polygon, Bezier Curve), Layers panel, Transforms (Rotate, Flip, Skew, Invert, Resize, Expand Canvas), Rulers, Adaptive Gridlines, Status Bar, Undo/Redo, and Mac↔Windows-compatible `.screenshot.json` sidecars.
- **AtlasKit Design System:** Dark & Light themes driven directly from [`design/tokens.json`](design/tokens.json), plus the Atlas Suite EULA v1 ([`LICENSE.md`](LICENSE.md)) and in-app AtlasSuite update notices.

## License

AtlasImage for Windows is covered by the Atlas Suite End User License Agreement (EULA version 1, © 2026 Gary Howe). See [`LICENSE.md`](LICENSE.md).
