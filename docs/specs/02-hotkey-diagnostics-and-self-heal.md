# 02 — Global Hotkey Registration Diagnostics, Recorder Suspension & Self-Heal (macOS `v1.0.8` Parity)

**Goal:** Bring `src/AtlasImage.Hotkeys` into full behavioral parity with macOS `AtlasImage` `v1.0.8` (`GlobalHotkeyService.swift` & Spec `04`): track per-action registration success/failure, suspend global hotkeys while a shortcut field is actively recording, self-heal missing registrations on a 60-second timer and after system wake/unlock, and surface registration failures in `Settings › Hotkeys` and the system tray menu.

**Depends on:** nothing.

---

## 1. Shared Contracts (`src/AtlasImage.Core/Contracts.cs`)

Add registration state reporting to `AtlasImage.Core` using **additive members (with default interface implementations where appropriate so other modules keep compiling cleanly)**:

```csharp
public enum HotkeyRegistrationStatus
{
    Unassigned,
    Registered,
    Suspended,
    Failed
}

public readonly record struct HotkeyRegistrationState(HotkeyRegistrationStatus Status, int Win32Error = 0);
```

Extend `IHotkeyService`:
- `event Action? RegistrationStateChanged;`
- `HotkeyRegistrationState GetRegistrationState(ShortcutAction action)` (default returns `Unassigned` or `Registered`)
- `bool HasRegistrationFailures { get; }` (true when any assigned action has `Status == Failed`)
- `void Suspend(string reason)` / `void Resume(string reason)`

---

## 2. Injectable Backend, Suspension & Self-Heal (`src/AtlasImage.Hotkeys/Win32HotkeyService.cs`)

1. **Testable Registration Backend:**
   - Extract `IHotkeyRegistrationBackend` (`bool TryRegister(nint hwnd, int id, uint modifiers, uint vk, out int win32Error)` and `bool Unregister(nint hwnd, int id)`) with a default `Win32HotkeyBackend` calling `RegisterHotKey` + `Marshal.GetLastWin32Error()`. This allows deterministic unit testing of registration failures, suspension, and self-heal without colliding with real OS shortcuts.
2. **Recorder Suspension (`Suspend` / `Resume`):**
   - While `HotkeyRecorderControl` enters recording mode (`_recording == true`), call `Suspend("recorderStarted")`: unregister all live global hotkeys and mark assigned actions as `Suspended` so pressing an already-assigned shortcut records that combination instead of firing a capture!
   - When recording finishes, cancels (`Esc`), loses focus, or the `SettingsWindow` closes, call `Resume("recorderEnded")` to immediately re-register all assigned shortcuts.
3. **Self-Heal & Wake/Session Recovery:**
   - Check missing/failed registrations (`CheckMissing("timer")`) once every **60 seconds** (while not suspended): never touch already-registered shortcuts, only retry assigned shortcuts whose state is `Failed` or missing; once another app releases the shortcut and `RegisterHotKey` succeeds, clear the failure state and raise `RegistrationStateChanged`.
   - Listen for `WM_WTSSESSION_CHANGE` / `SystemEvents.PowerModeChanged` (Resume) and `SystemEvents.SessionSwitch` (SessionUnlock) to re-verify registrations after sleep/lock.
   - Log registration setup, failures (with Win32 error code), suspensions, self-heal recoveries, and hotkey fires via `AppLogger.Info` / `AppLogger.Warn` under category `"Hotkeys"`.

---

## 3. Recorder & Settings UI Warnings (`HotkeyRecorderControl.cs` & `SettingsWindow.cs` / Hotkeys Tab)

1. **`HotkeyRecorderControl`:**
   - Expose `event Action<bool>? RecordingStateChanged;` fired whenever `_recording` transitions between `true` and `false` (including `DetachedFromVisualTree`).
2. **Per-Row Registration Failure Message:**
   - When `IHotkeyService.GetRegistrationState(action).Status == HotkeyRegistrationStatus.Failed`, include `"In use by another app or could not be registered"` in that row's warning text (styled with `Danger` / `StateBlocked`), and subscribe to `IHotkeyService.RegistrationStateChanged` while the Hotkeys tab is open so warnings clear automatically when self-heal succeeds.
3. **Top-of-Menu Warning Helper:**
   - Expose a constant/helper `ShortcutConflicts.RegistrationFailureMenuLabel = "Some hotkeys could not be registered. Open Settings…"` (wired into the tray popup when `HasRegistrationFailures` is true).

---

## 4. Automated Verification (`tests/AtlasImage.Integration.Tests/` or `tests/AtlasImage.Hotkeys.Tests/`)

- Unit tests with a fake `IHotkeyRegistrationBackend`:
  1. Assigned shortcuts register on startup; unassigned actions report `Unassigned`.
  2. When backend fails for one action (e.g. `ERROR_HOTKEY_ALREADY_REGISTERED = 1409`), `GetRegistrationState` is `Failed`, `HasRegistrationFailures` is `true`, and other actions remain `Registered`.
  3. `Suspend` unregisters all live hotkeys and marks assigned ones `Suspended`; `Resume` re-registers them.
  4. `CheckMissing` retries only failed/missing actions without unregistering working ones, and clears `HasRegistrationFailures` once the backend succeeds.
- `pwsh -NoProfile -File scripts/check.ps1` passes with 0 warnings and 0 errors.
