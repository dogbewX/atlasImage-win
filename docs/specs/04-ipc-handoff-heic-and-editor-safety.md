# 04 — Single-Instance CLI Handoff, WIC HEIC Import, Sidecar Pair Safety & Inline-Text Hardening

**Goal:** Close the four highest-impact data-safety and platform lifecycle gaps against macOS `AtlasImage` `v1.0.9` (GitHub Issue `#1`) and Specs `09` & `12`:
1. Forward file arguments from secondary launches (`Open With › AtlasImage`) to the running tray instance.
2. Decode `.heic` / `.heif` images via WIC `BitmapDecoder` when opening files in the editor.
3. Preserve sidecar pair overwrites (`PairPath`) on `Save` even when `Settings › Keep annotations editable` is off.
4. Harden inline text editing & UI exception handling for all 5 Windows parity items noted in macOS GitHub Issue `#1`.

**Depends on:** nothing.

---

## 1. Single-Instance Named Pipe Argument Forwarding (`src/AtlasImage.App/Program.cs` & `SingleInstanceIpc.cs`)

1. **`SingleInstanceIpc` (`src/AtlasImage.App/SingleInstanceIpc.cs`):**
   - Pipe name: `$"com.dogbew.AtlasImage.win.{Environment.UserName}"` (per-user local Named Pipe).
   - When `Program.Main` sees `createdNew == false` on the single-instance Mutex:
     - Connect to the Named Pipe (timeout 1,500 ms), send any existing file paths from `args` (UTF-8 JSON array or newline-delimited absolute paths resolved via `Path.GetFullPath`), and exit `0`.
   - In the primary running instance (`SingleInstanceIpc.StartServer(onFilesReceived)`), listen asynchronously in the background and marshal received file paths onto `Dispatcher.UIThread` to open each supported image in `IEditorLauncher.OpenFile(path)` (and if no file args were sent, e.g. user launched `AtlasImage.exe` from Start Menu a second time, optionally show a subtle toast or open Settings/Welcome if onboarding wasn't finished).
   - Cleanly cancel and dispose the pipe listener on `desktop.Exit`.

---

## 2. WIC `.heic` / `.heif` Image Decoding (`src/AtlasImage.EditorUI/SidecarStore.cs`)

1. **`ImageImporter.LoadImage(string path)`:**
   - First try `SKBitmap.Decode(bytes)`.
   - If `SKBitmap.Decode(bytes)` returns `null` (common on Windows for `.heic` / `.heif` and certain TIFF/ICO sub-formats), fall back to **WinRT / WIC `Windows.Graphics.Imaging.BitmapDecoder`**:
     - Open bytes in `InMemoryRandomAccessStream`, call `BitmapDecoder.CreateAsync(stream)`, read `DpiX` (if `DpiX >= 120`, compute `scale = Math.Round(DpiX / 72.0, 2)`), call `GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)`, copy pixels into an `SKBitmap`, and return `(bmp, scale)`.
   - If WIC lacks the HEIF codec for a `.heic` file, throw a clear, actionable `InvalidDataException("HEIC decoding requires Microsoft's HEIF Image Extensions from the Microsoft Store.")`.

---

## 3. Sidecar `PairPath` Tracking (`src/AtlasImage.EditorUI/SidecarStore.cs` & `EditorState.cs`)

Reference: macOS `EditorWindowController.pairURL` & Spec `12`:
- Extend `SidecarLoadResult` with `bool LoadedFromSidecar` (`true` when a valid `.screenshot.json` sidecar was loaded or rebased onto changed pixels).
- Add `public bool HasSidecarPair { get; private set; }` to `EditorState` (initialized to `true` when opened from an image that had a sidecar, and set to `true` whenever a save writes a sidecar).
- Expose `EditorState.ShouldWriteSidecarOnSave()` returning `_settings.SaveSidecar || HasSidecarPair`, so `Ctrl+S` on an image that already has a `.screenshot.json` sidecar **always** updates both the image and its sidecar in place (never leaving a stale sidecar behind when `Settings › Keep annotations editable` is off).

---

## 4. Inline Text Editor & Exception Guard Hardening (macOS Issue `#1` Windows Parity)

Reference: macOS GitHub Issue `#1` root-cause comment (*"Windows parity — what to review"* items 1–5) and `v1.0.9` commits `07ed509` & `d7ac8cb`:

1. **Deferred Focus & Hide Outside `LostFocus` (`src/AtlasImage.EditorUI/EditorCanvasControl.cs`):**
   - Prevent re-entrancy when finishing inline text/bullet editing: add a `_committingInlineEdit` guard flag so `CommitInlineEdit()` / `CancelActiveDraft()` commits or discards the text **at most once** per edit session.
   - Never call `Focus()` synchronously from inside `_inlineEditor.LostFocus` or during a tool switch! Commit the text mutation to `_state` immediately, then defer hiding/resetting focus back to the canvas (`Dispatcher.UIThread.Post(..., DispatcherPriority.Input)`) only if the window is still open and focus hasn't deliberately moved to another control (such as an Inspector `TextBox` or toolbar button).
   - Add `DiscardActiveInlineEditOnClose()` called when the editor window is closing without saving so half-typed uncommitted text is cleanly discarded without touching detached views.
   - Switching tools (`_state.ActiveTool` changing while `_inlineEditor.IsVisible`) commits the open inline text box cleanly before activating the new tool.
2. **UI Callback Exception Guard (`src/AtlasImage.Core/AppLogger.cs` & `Program.cs`):**
   - Hook `TaskScheduler.UnobservedTaskException` and `Dispatcher.UIThread.UnhandledException`:
     - Always log full exception type, message, and stack trace via `AppLogger.Error("Exceptions", ...)` (and write a `crash-*.txt` report to `AppLogger.LogDirectory` when `DebugMode` is on).
     - When `AppSettings.Shared.DebugMode` is **`false`**, mark recoverable UI dispatcher exceptions `e.Handled = true` after logging so a transient UI callback error does not silently kill the tray process; when `DebugMode` is **`true`**, let it fail fast after writing the crash report (matching macOS `ObjCExceptionGuard`).

---

## 5. Automated Verification

- Unit tests covering:
  - `SingleInstanceIpc` round-trip: server receives multiple file paths sent by a client over a test pipe name.
  - `ImageImporter.LoadImage` decoding standard formats via Skia + WIC fallback path (e.g. BMP/PNG/TIFF via WIC decoder helper directly tested, plus clear error on invalid bytes).
  - `SidecarStore` & `EditorState.ShouldWriteSidecarOnSave()` returning `true` when loaded from an existing `.screenshot.json` even while `settings.SaveSidecar == false`.
  - Inline text commit idempotency & tool-switch commit behavior on `EditorState`.
- `pwsh -NoProfile -File scripts/check.ps1` passes with 0 warnings and 0 errors.
