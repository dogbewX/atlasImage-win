# AtlasImage for Windows — Build Options & Technology Stack Analysis

This document evaluates the viable architecture and technology stacks for converting [`dogbewX/AtlasImage`](https://github.com/dogbewX/AtlasImage) (macOS, Swift 6 / AppKit / SwiftUI / Core Graphics / ScreenCaptureKit) into a full-featured, fast, and lightweight native Windows 10/11 application styled with [`dogbewX/AtlasKit`](https://github.com/dogbewX/AtlasKit).

---

## Core Engineering Requirements

To preserve 100% of Mac AtlasImage's capabilities without bloating the user's machine, the chosen Windows stack must excel at six things simultaneously:

1. **Low Idle Footprint (Tray-Resident All Day):** Like Greenshot and Mac AtlasImage, the app runs silently in the system tray waiting for global hotkeys. Idle RAM and CPU should stay minimal.
2. **Instant Capture Latency & Mixed-DPI Multi-Monitor Fidelity:** Pressing a capture hotkey must bring up a tear-free, DPI-accurate overlay with an 8× magnifier loupe in under ~30 ms across heterogeneous displays (e.g., 100% 1080p + 150% 4K + 125% laptop).
3. **Single Unified 2D Rendering Pipeline:** Mac AtlasImage uses one Core Graphics `Renderer` for both live canvas interaction and headless export across all 19 annotation/paint tools, multi-layer transparency groups, shadows, Gaussian blur, pixelate, multiply highlighter, flood fill, and PDF export. Avoiding split renderers prevents visual drift.
4. **Faithful `AtlasKit` Design System Styling:** Must consume `design/tokens.json` (Dark & Light palettes, 12 annotation swatches, typography, spacing, radii, layout metrics, opacities) cleanly without fighting rigid OS control chrome.
5. **Deep Windows OS Integration:** `Windows.Graphics.Capture` (WGC) + DXGI/GDI fallback, global hotkeys (`RegisterHotKey`), system tray icon with dynamic countdown badges (`3`/`2`/`1`), 7 image formats (PNG, JPEG, HEIC via WIC with PNG fallback, LZW TIFF, GIF, BMP, single-page PDF), Clipboard (`PNG` + `CF_DIBV5`), Explorer Reveal, MAPI/Mail, Windows Share Sheet, Print, Toast notifications, and Start at Login.
6. **Proprietary EULA Compatibility:** AtlasImage ships under the Atlas Suite EULA v1 (`LICENSE.md`). Every UI framework, graphics library, and dependency must be MIT / Apache-2.0 / BSD / MS-PL compatible (no GPL/AGPL or paid commercial UI runtimes).

---

## Side-by-Side Comparison

| Criterion | **Option A (Recommended)**<br>C# (.NET 9 NativeAOT) + Avalonia UI + SkiaSharp | **Option B**<br>C# (.NET 9) + WPF + SkiaSharp | **Option C**<br>Pure Native C++20 (or Rust) + Win32 + Direct2D/WIC | **Option D**<br>Tauri 2 (Rust + Win32/D2D Overlay + WebView2) | **Option E**<br>C# (.NET 9) + WinUI 3 + Win2D |
| --- | --- | --- | --- | --- | --- |
| **Installer / Binary Size** | ~25–35 MB standalone (NativeAOT, zero runtime prerequisite)<br>~15 MB compressed installer | ~15–20 MB (needs .NET Desktop Runtime)<br>~55–65 MB self-contained | **~3–8 MB** standalone `.exe` (zero dependencies) | **~6–12 MB** installer (uses OS WebView2) | ~80–120 MB unpackaged self-contained (or MSIX + Windows App Runtime) |
| **Idle Tray RAM** | **~20–35 MB** | ~30–45 MB | **~6–12 MB** | **~6–12 MB** (zero WebView2 when no window is open) | ~45–70 MB |
| **Active Editor RAM (4K image)** | **~55–90 MB** | ~70–110 MB | **~30–55 MB** | ~95–150 MB (Edge WebView2 process) | ~90–140 MB |
| **Cold Start / Hotkey-to-Overlay** | ~100–180 ms / **<25 ms** | ~250–400 ms / **<30 ms** | **<30 ms** / **<15 ms** | ~40 ms tray / **<20 ms** native overlay (~200 ms first editor open) | ~350–500 ms / ~40 ms (needs Win32 overlay anyway) |
| **Single Canvas + Export Renderer** | **Yes** (`SkiaSharp` for both live GPU canvas & export) | **Yes** (`SkiaSharp` for both live canvas & export) | **Yes** (Direct2D for both live GPU canvas & export) | **Split** (HTML5 Canvas2D/Skia in JS + Rust encoder; requires care to keep export parity) | **Yes** (Win2D / Direct2D) |
| **AtlasKit Look & Feel Fidelity** | **Excellent** (full custom styling directly from `tokens.json`) | **Good** (full custom control templates, slightly more XAML boilerplate) | **Total control**, but every widget must be hand-built | **Excellent** (`tokens.json` maps 1:1 to CSS custom properties) | **Fair** (Fluent templates resist custom token overrides) |
| **Windows OS API Access** | Excellent (`CsWin32` + `Microsoft.Windows.SDK.NET`) | Excellent (first-party Win32/WinRT + native `PrintDialog` & OLE DnD) | Direct (zero interop layer) | Excellent (`windows-rs` in Rust backend) | First-party WinRT, weak tray/overlay ergonomics |
| **UI Engineering Effort (all 22 specs)** | **Fast & clean** | **Fast & clean** | **Very high (2–3× effort)** — custom controls, IME, accessibility | **Fast** for UI, extra glue for Rust↔JS IPC & multi-window menus | **Medium** (hit by WinUI 3 tray/overlay workarounds) |
| **Automated Testability** | `dotnet test` (unit + headless Skia snapshot tests) | `dotnet test` (unit + headless Skia snapshot tests) | GoogleTest / `cargo test` | `cargo test` + Vitest/Playwright | `dotnet test` (WinRT COM init caveats) |
| **License Compatibility** | MIT (Avalonia, SkiaSharp, .NET) | MIT (WPF, SkiaSharp, .NET) | MIT / BSD / OS SDKs *(avoid Slint: GPL/commercial)* | MIT / Apache-2.0 | MIT (Windows App SDK, Win2D) |

> **Explicitly Excluded — Electron:** ~150+ MB installer, ~180–250 MB idle RAM even with no editor window open, and slow startup. Directly contradicts the lightweight requirement.
>
> **Note on Rust UI Toolkits:** **Slint** uses GPLv3 / paid commercial licensing (incompatible with a proprietary EULA without purchasing a commercial license). **egui** lacks native Windows IME, text editing polish, and UI Automation accessibility. If Rust is chosen, pairing a Rust native core with either **Tauri 2 (Option D)** or direct **Win32 + Direct2D (Option C)** avoids those blockers.

---

## Detailed Evaluation of Each Option

### Option A (Primary Recommendation): C# (.NET 9 NativeAOT) + Avalonia UI + SkiaSharp + Native Win32/WGC

**Best overall balance of lightweight native performance, 100% feature parity, single-renderer accuracy, and `AtlasKit` fidelity.**

- **Architecture:**
  - Compiles with **.NET 9 NativeAOT** into native x64/ARM64 machine code — end users never have to install a `.NET` runtime.
  - **UI (`Avalonia UI` + `AtlasKitWin`):** Avalonia renders directly through Skia and lets us bind every token in `design/tokens.json` (`surface`, `surface-muted`, `chrome`, `control`, `border`, `ink`, `ink-muted`, `accent`, `danger`, `annot-*`, spacing, radii, typography) into a clean Dark/Light theme that follows Windows system theme automatically.
  - **Unified Canvas & Export (`SkiaSharp`):** Maps 1:1 to Mac AtlasImage's Core Graphics `Renderer`:
    - Layer opacity compositing → `SKCanvas.SaveLayer`
    - Highlighter → `SKBlendMode.Multiply`
    - Gaussian blur → `SKImageFilter.CreateBlur`
    - Pixelate, deterministic Airbrush, Calligraphy 45° nib, antialiased Flood Fill → pure deterministic Skia/pixel ops
    - Single-page bitmap PDF → `SKDocument.CreatePdf`
  - **Windows Platform Layer (`PlatformWin32` via `CsWin32` + WinRT):**
    - Capture: `Windows.Graphics.Capture` (WGC) with 8 s timeout and automatic DXGI Desktop Duplication / GDI `BitBlt` fallback.
    - Selection Overlay & 8× Loupe: Per-monitor-V2 DPI-aware borderless topmost transparent overlay window spanning the virtual screen, drawn with Skia at monitor refresh rate.
    - Tray, Hotkeys, Shell: Native `Shell_NotifyIconW` (with dynamic `3`/`2`/`1` countdown icons), `RegisterHotKey`, WIC HEIC/TIFF/PNG/JPEG/GIF/BMP encoding, Win32 Clipboard (`PNG` + `CF_DIBV5`), Explorer Reveal, MAPI Mail, Windows Share (`IDataTransferManagerInterop`), native Win32 Print, Windows Toast notifications, and Startup registration.
- **Why it's #1:** It preserves the exact modular structure of Mac `AtlasImage` (7 clean libraries + app shell), delivers true native AOT binaries with low RAM (~20–35 MB idle, ~60–90 MB editing 4K), guarantees zero visual drift between editor and exported files, and lets us deliver all 22 specs cleanly and reliably with full automated unit and image-snapshot tests.

---

### Option B: C# (.NET 9) + WPF + SkiaSharp + Native Win32/WGC

**Best choice if you strictly prefer Microsoft's first-party Windows desktop UI framework over Avalonia.**

- **Architecture:** Identical `Core`, `Annotations` (`SkiaSharp`), `CaptureWin`, `Hotkeys`, and `Destinations` libraries as Option A; swaps Avalonia for WPF in `AtlasKitWin`, `SettingsUI`, and `EditorUI`.
- **Strengths:**
  - Native Windows `PrintDialog`, built-in OLE drag-and-drop (dragging thumbnail from Destination Picker straight into Explorer/Slack/Outlook), rock-solid inline `TextBox` with full Windows IME support, and battle-tested multi-window focus handling.
- **Tradeoffs vs. Option A:**
  - WPF does not support NativeAOT: either distribute a ~55–65 MB self-contained build or require the .NET 9 Desktop Runtime (~15–20 MB app installer).
  - Slightly higher idle memory (~30–45 MB vs. ~20–35 MB) and more XAML control-template boilerplate to theme dark/light `AtlasKit` controls cleanly.

---

### Option C: Pure Native C++20 (or Rust) + Win32 + Direct2D / DirectWrite / WIC

**Best choice if absolute minimum binary size (<8 MB) and lowest possible RAM (~8 MB idle / ~40 MB editing) outweigh development speed.**

- **Architecture:**
  - Zero managed runtime, zero browser runtime. Pure Win32 message loop + Direct2D (`ID2D1DeviceContext`) + DirectWrite + Direct2D Effects (`CLSID_D2D1GaussianBlur`, custom pixelate HLSL effect, `ID2D1Layer`, multiply blend) + WIC (PNG/JPEG/HEIC/TIFF/GIF/BMP) + lightweight custom 1-page bitmap PDF writer + `ID2D1PrintControl`.
  - All UI (Editor toolbar, Inspector, Layers drag-and-drop list, Color Palette, 5 Settings tabs, Destination Picker HUD, Welcome, EULA, New Image / Resize / Skew / Expand Canvas dialogs) is built with custom Direct2D/Win32 controls styled directly from `tokens.json`.
- **Strengths:**
  - Unbeatable hardware efficiency: feels instantaneous even on low-end laptops; ~3–8 MB single `.exe`.
- **Tradeoffs:**
  - **2–3× higher build and maintenance cost.** Implementing full keyboard navigation, UI Automation accessibility, complex inline multiline text editing with IME/selection/undo, drag-and-drop layer reordering, sliders, and scrollable forms from scratch in Win32/Direct2D is dramatically more code than Avalonia/WPF/Tauri.

---

### Option D: Tauri 2 (Rust Native Backend + Native Win32/D2D Overlay + WebView2 UI)

**Best choice if minimizing installer size (~8 MB) and tray-only idle RAM (~8 MB) are your top priorities and ~100–140 MB RAM while actively editing is acceptable.**

- **Architecture:**
  - **Always-on Rust Core (`windows-rs`):** Runs in the tray at ~6–12 MB RAM with **no WebView2 process alive**. Handles global hotkeys, tray icon + countdown badge, `Windows.Graphics.Capture` / DXGI / GDI capture, and a **pure native Win32 + Direct2D selection overlay & 8× loupe** (so capture stays <20 ms and handles mixed DPI natively).
  - **On-Demand WebView2 UI (TypeScript + SolidJS/React + `AtlasKit` CSS tokens):** Editor windows, Settings, Destination Picker, Welcome, and EULA open on demand and tear down WebView2 when all windows close. `design/tokens.json` maps almost verbatim to CSS variables.
  - **Canvas Rendering:** GPU-accelerated HTML5 Canvas2D / OffscreenCanvas (powered by Chromium's Skia) for interactive editing, sending rendered RGBA/PNG buffers to Rust for WIC encoding (HEIC/TIFF/PNG/JPEG/GIF/BMP), PDF generation, Clipboard, Mail, Share, and Print.
- **Strengths:**
  - Tiny ~8 MB installer (Edge WebView2 is preinstalled on Windows 10/11).
  - Near-zero tray RAM when idle.
  - Fast iteration on complex UI (Inspector, Layers panel, Settings tabs, color swatches) with exact `AtlasKit` CSS tokens.
- **Tradeoffs:**
  - Active editor windows use ~95–150 MB RAM (WebView2 renderer + GPU process).
  - Requires maintaining two languages (Rust + TypeScript) and an IPC boundary for large 4K+ image buffers, native Windows menus, and multi-window editor state.
  - Headless `.screenshot.json` export without opening an editor window requires either a second Rust renderer (risking subtle font/blur/shadow drift) or a hidden OffscreenCanvas render pass.

---

### Option E: C# (.NET 9) + WinUI 3 (Windows App SDK) + Win2D

**Not recommended as first choice**, included for completeness.

- **Strengths:** Native Windows 11 Mica/Fluent chrome, GPU-accelerated Direct2D via Win2D, first-party WinRT APIs.
- **Why it trails Options A–D for AtlasImage:** Heaviest native footprint (~80–120 MB unpackaged or Windows App Runtime dependency, ~45–70 MB idle RAM), awkward tray-only lifecycle without a visible main window, still requires a raw Win32/Direct2D window for the mixed-DPI transparent capture overlay, and Fluent templates fight custom `AtlasKit` token styling.

---

## Recommendation Summary

| If your #1 priority is… | Recommended Stack |
| --- | --- |
| **Best overall balance:** fast, lightweight, zero runtime install, single Skia renderer, exact `AtlasKit` look, full feature parity & maintainability | **Option A:** C# (.NET 9 NativeAOT) + Avalonia UI + SkiaSharp + Win32/WGC |
| **Smallest installer (~8 MB) & lowest idle tray RAM (~8 MB)**, okay with ~110 MB RAM while editor is open | **Option D:** Tauri 2 (Rust + Native Win32/D2D Overlay + WebView2 UI) |
| **Absolute smallest binary (<6 MB) & lowest RAM everywhere (<12 MB idle, <45 MB active)**, accepting longer build time | **Option C:** Pure Native C++20 + Win32 + Direct2D / DirectWrite / WIC |
| **First-party Microsoft XAML** (native `PrintDialog` / OLE DnD / IME), okay with .NET Desktop Runtime or larger self-contained build | **Option B:** C# (.NET 9) + WPF + SkiaSharp + Win32/WGC |

### Local Toolchain Note

The current Windows workspace currently has **Node.js v24**, **Git**, and **winget** installed. Once you select an option, we will install the corresponding toolchain cleanly via `winget`:
- **Option A / B / E:** `.NET 9 SDK` (`Microsoft.DotNet.SDK.9`) + C++ Build Tools (for NativeAOT linker in Option A).
- **Option C:** Visual Studio Build Tools 2022 (C++ Desktop workload + Windows 11 SDK) + CMake/Ninja.
- **Option D:** Rust (`Rustlang.Rustup`) + Visual Studio C++ Build Tools + `Node.js` (already installed).
