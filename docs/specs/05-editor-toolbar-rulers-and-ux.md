# 05 — Editor Dirty-Close Prompt, Toolbar Menus, Color Picker, Scroll-Synced Rulers & Dynamic Menus

**Goal:** Complete all remaining `EditorWindow`, `InspectorPanel`, `EditorDialogs`, and `App.cs` tray/editor integration items for 100% UI & workflow parity with macOS `AtlasImage` `v1.0.12`.

**Depends on:** `01-atlaskit-live-theming-and-metrics`, `02-hotkey-diagnostics-and-self-heal`, `03-overlay-and-tray-flow-parity`, `04-ipc-handoff-heic-and-editor-safety`.

---

## 1. Unsaved Changes Confirmation on Editor Close (`EditorWindow.cs` & `EditorDialogs.cs`)

Reference: macOS `EditorWindowController.windowShouldClose` (Spec `09`):
- Override `OnClosing(WindowClosingEventArgs e)` in `EditorWindow`:
  - If `!_closeConfirmed && _state.IsDirty`:
    - Cancel the synchronous close (`e.Cancel = true`), commit any active inline text edit, and show a modal `AtlasKit`-styled prompt (`EditorDialogs.ShowUnsavedChangesPromptAsync(this)`):
      - Title / heading: `"Do you want to save your screenshot?"`
      - Detail: `"Your changes will be lost if you don't save them."`
      - Buttons: **`Save`** (default, accent), **`Don't Save`**, **`Cancel`** (`Esc`).
    - If **`Save`**: run `await SaveAsync(saveAs: false)`; if the save completed (`!_state.IsDirty`), set `_closeConfirmed = true` and `Close()`.
    - If **`Don't Save`**: call `_canvas.DiscardActiveInlineEditOnClose()`, set `_closeConfirmed = true`, and `Close()`.
    - If **`Cancel`**: stay open.

---

## 2. Initial `ZoomToFit` & Dynamic Menu Validation (`EditorWindow.cs`)

1. **Initial Fit Zoom:**
   - Compute `EditorState.ComputeFitZoom(SizeD canvasSize, SizeD viewportSize)` (`Math.Min(1.0, Math.Min(vw / w, vh / h))`) when opening an `EditorWindow` so 4K or multi-display captures open fitted cleanly inside the window rather than clipped at 100%, while small captures still open at `100%` (`1.0`) centered in a roomy window wide enough (`MinWidth = 960`) for the full unified toolbar.
2. **Dynamic Menu Item State & Checkmarks:**
   - Update `Edit`, `Image`, `Layer`, `Tools`, and `View` menus dynamically on `SubmenuOpened` / `RefreshChrome`:
     - `Undo` / `Redo`: enabled only when `_state.CanUndo` / `_state.CanRedo`.
     - `Cut` / `Crop to Selection`: enabled only when `_state.PixelSelection is not null`.
     - `Paste` / `Paste as New Image`: enabled when `Win32Clipboard.HasImage()`.
     - `Delete Layer` / `Merge Down`: enabled only when valid (`Layers.Count > 1` for Delete; active layer index `> 0` for Merge Down).
     - Checkmarks (`✓`) on active `Tools` item, `Image › Transparent Selection`, `View › Show / Hide Inspector`, `Rulers`, `Gridlines`, `Status Bar`, and the active `View › Appearance` mode (`System (Windows)`, `Atlas Dark`, `Atlas Light`).
   - Add `.heic` / `*.heic` to the `Open Image` file picker filter in both `EditorWindow.OpenFileDialogAsync` and `App.OpenImageFromTrayAsync`, and use `_state.ShouldWriteSidecarOnSave()` in `EditorWindow.SaveAsync`.

---

## 3. Toolbar Brush/Shape Dropdowns & Graphical Color Picker (`EditorWindow.cs`, `InspectorAndLayersPanel.cs`, `EditorDialogs.cs`)

1. **Toolbar Brush & Shapes Quick Menus:**
   - Attach a dropdown chevron or right-click / split menu to the **Brush (`K`)** toolbar button (`Brush`, `Marker`, `Calligraphy`, `Airbrush` with checkmark on active kind) and the **Shapes (`S`)** toolbar button (all 8 gallery shapes: `Rounded Rectangle`, `Triangle`, `Right Triangle`, `Diamond`, `Pentagon`, `Hexagon`, `Star`, `Callout`), matching macOS `EditorToolbar`.
2. **Graphical Color Picker Dialog (`…` Button in Palette):**
   - In `InspectorPanel` (next to the `#RRGGBB` box and `C1`/`C2` buttons) and on double-clicking the toolbar's `Colour 1` / `Colour 2` chips, add a **`…`** button opening `EditorDialogs.ShowColorPickerAsync` (an `AtlasKit`-styled HSV/RGB + Alpha slider & hex dialog with live preview swatch, or native Win32 `ChooseColorW`, applying to Colour 1 or Colour 2 and recording in Recent Colors).

---

## 4. Scroll-Synced Labeled Rulers & Status Bar Zoom Dropdown (`EditorWindow.cs`)

1. **Scroll-Synced `RulerControl` with Attachment Guard (Mac Issue `#1` + Spec `20`):**
   - Track `_scrollViewer.Offset` (`ScrollChanged` event) in `RulerControl` (`SetViewportOffset(double offset)`): tick marks and pointer marker draw at `docCoord * _zoom + 24 - _scrollOffset` so rulers stay pixel-aligned with the image even when zoomed in and scrolled!
   - Draw monospaced `9px` numeric pixel labels (`0`, `50`, `100`, `200`…) next to major ticks.
   - Guard all pointer-marker updates in `RulerControl` with `IsAttachedToVisualTree` / finite-coordinate checks so detached or hidden rulers never throw during rapid tool/text transitions.
2. **Status Bar Zoom Preset Dropdown:**
   - Replace the static `_zoomStatus` label in `BuildStatusBar()` with a compact zoom dropdown button (`25%`, `50%`, `75%`, `100%`, `150%`, `200%`, `400%`, `800%`, `Zoom to Fit`) displaying the current zoom percentage (`mono-meta`), flanked by `−` and `+` buttons (matching macOS Spec `20`).

---

## 5. `App.cs` Wiring of Hotkey Diagnostics, IPC & Tray Builder

- In `src/AtlasImage.App/App.cs`:
  - Wire `SingleInstanceIpc.StartServer` to `_editorLauncher.OpenFile` on launch and dispose on `desktop.Exit`.
  - Wire `TrayMenuBuilder` into `ShowTrayPopup` so the tray menu displays:
    - Hotkey failure banner row (opening Settings on the Hotkeys tab),
    - Top Update Available row,
    - `Capture After Delay ▸ (3 s / 5 s / 10 s)`,
    - `Open Recent ▸`,
    - `Alt`-click `Capture Last Region Again`,
    - Dynamic `Open Clipboard Image` enabled state.
  - Connect `HotkeyRecorderControl` recording state in `SettingsWindow` to `_hotkeys.Suspend` / `_hotkeys.Resume`, and `SettingsWindow.Closed` to `_hotkeys.Resume("settingsClosed")`.

---

## 6. Automated Verification

- Unit tests for `EditorState.ComputeFitZoom`, ruler coordinate-to-screen math with non-zero scroll offsets and zoom levels, and menu enablement predicates.
- `pwsh -NoProfile -File scripts/check.ps1` passes with 0 warnings and 0 errors.
