# 03 — Selection Overlay Pre-Selected Region Drag-Move & Tray Menu Flow Parity

**Goal:** Close every remaining capture overlay and system tray menu interaction gap against macOS `AtlasImage` Specs `03`, `04`, `11`, and `MenuBarMenu.swift`.

**Depends on:** nothing.

---

## 1. Selection Overlay: Drag-Inside-to-Move Pre-Selected Region (`src/AtlasImage.CaptureWin/`)

Reference: macOS `README.md` ("Overlay keys") and Spec `11`:
> *"With a pre-selected region, drag one of its 8 handles to resize it, drag inside it to move it, or drag outside it to start a new selection."*

1. **`SelectionGeometry.cs`:**
   - Add `ResizeHandle.MoveInterior` (or `SelectionHitKind` with `Handle`, `Inside`, `Outside`).
   - When an existing selection `rect` (`Width >= MinSelectionSize && Height >= MinSelectionSize`) is present (e.g. from *Adjust Last Region…* or after a handle adjustment):
     - Hit-test the 8 resize handles first (within handle tolerance).
     - Next, if `rect.Standardized().Contains(point)`, report an **interior move hit**.
     - Otherwise report `None` (outside → starts a new rubber-band selection).
2. **`SelectionOverlayWindow.cs` (`OverlayCanvas`):**
   - When pointer-down hits inside an existing pre-selected region:
     - Enter interior-drag move mode (saving `_dragInitialRect`), moving `_selection` by `(cursor - _dragStart)` clamped to `_virtualBounds` as the pointer moves.
     - On pointer release after an interior move (just like releasing a handle resize on line 268), **keep the overlay open** with the adjusted region selected so the user can fine-tune handles or press `Enter` (`Return`) to confirm!
     - Update cursor feedback on hover when not dragging: resize cursors (`SizeNWSE`, `SizeNESW`, `SizeWE`, `SizeNS`) over the 8 handles, `SizeAll` inside a pre-selected region, and `Cross` outside.
   - Dragging a brand-new selection outside (≥ 2 × 2 px) continues to confirm immediately on pointer release, and a click without drag (< 2 × 2 px) outside clears/does nothing as required by Spec `03`.

---

## 2. Nested Submenus & Modifiers in `TrayPopupWindow` (`src/AtlasImage.App/TrayPopupWindow.cs`)

1. **Submenu Support (`TrayMenuEntry`):**
   - Extend `TrayMenuEntry` with optional `IReadOnlyList<TrayMenuEntry>? Children = null` and optional `Action<KeyModifiers>? ActionWithModifiers = null`.
   - When `Children` is non-empty, render a trailing `"▸"` chevron on the row; hovering or clicking that row opens a secondary clamped `AtlasKit`-styled submenu flyout window positioned adjacent to the parent row (left or right depending on monitor work-area space) and dismissing cleanly with the parent popup.
   - Pass active pointer `KeyModifiers` (or `Win32 GetAsyncKeyState(VK_MENU)`) when clicking a `TrayMenuEntry` so **Alt-clicking** `"Capture Last Region Again"` in the tray menu opens the adjustment overlay (`adjustLastRegionRequested: true`), matching macOS *"⌥-click the menu item… opens the overlay with the region pre-selected"*.
2. **Tray Menu Items Parity (ready for `App.cs` wiring or wired via a static builder):**
   - Provide a clean testable menu-model builder (e.g. `TrayMenuBuilder.Build(...)`) supporting:
     - Top warning item `"Some hotkeys could not be registered. Open Settings…"` (accent/blocked styling) when `hasHotkeyFailures` is true, followed by a separator.
     - Top `"Update Available: <version>…"` item when an update is available, followed by a separator (matching `MenuBarMenu.swift` lines 25–31).
     - `"Capture After Delay"` with submenu children **`3 s`**, **`5 s`**, **`10 s`** (each sets `Settings.CaptureDelaySeconds` to `3`/`5`/`10` and triggers `CaptureWithDelay`, while clicking the parent item triggers `CaptureWithDelay` with current setting).
     - `"Open Recent"` submenu listing `Settings.RecentFiles` (existing files, or disabled `"(Empty)"`) plus `"Clear Menu"`.
     - `"Open Clipboard Image"` enabled state driven by `Win32Clipboard.HasImage()` (fast format check without decoding full bitmap bytes!).

---

## 3. Fast Clipboard Image Presence Check

- Add `Win32Clipboard.HasImage()` (or a helper in `CaptureWin`/`Destinations` if owned, or callback `Func<bool> clipboardHasImage` passed into `TrayMenuBuilder`) checking `CF_PNG`, `CF_DIBV5`, `CF_DIB`, or `CF_HDROP` with an image extension without allocating an `SKBitmap`.

---

## 4. Automated Verification

- Extend `SelectionGeometry` unit tests:
  - Hit-testing a pre-selected region returns handle hits on all 8 handles, interior move hit inside the rect, and `None` outside.
  - Interior move translates and clamps accurately across negative multi-monitor coordinates.
- Add unit tests for `TrayMenuBuilder` verifying:
  - Hotkey-failure banner row placement, Update row placement, `Capture After Delay` (`3 s`, `5 s`, `10 s`) children, `Open Recent` population & `Clear Menu`, `Last Region` disabled when `LastRegionRect` is null, and `Alt`-click forwarding `adjustLastRegion: true`.
- `pwsh -NoProfile -File scripts/check.ps1` passes with 0 warnings and 0 errors.
