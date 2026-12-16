using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using AtlasImage.Core;
using Microsoft.Win32;

namespace AtlasImage.Hotkeys;

/// <summary>
/// Native Win32 RegisterHotKey listener hosted on a dedicated lightweight HWND_MESSAGE thread.
/// Supports live rebinding, persistence in AppSettings, and temporary Esc interception during countdowns.
/// Tracks per-action registration state, can be suspended (e.g. while recording a shortcut), and
/// self-heals missing registrations every 60 seconds and after wake/unlock.
/// </summary>
public sealed class Win32HotkeyService : IHotkeyService, IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int WM_USER_REBIND = 0x0401;
    private const int WM_USER_ESC = 0x0402;
    private const int WM_USER_INVOKE = 0x0403;
    private const int WM_TIMER = 0x0113;
    private const int WM_QUIT = 0x0012;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int ESC_HOTKEY_ID = 9001;
    private const int VK_MENU = 0x12;
    private const int ACTION_ID_BASE = 100;
    private const uint SELF_HEAL_TIMER_ID = 1;
    private const uint SELF_HEAL_INTERVAL_MS = 60_000;

    private readonly AppSettings _settings;
    private readonly Dictionary<ShortcutAction, HotkeyCombo?> _bindings = new();
    private readonly Dictionary<ShortcutAction, HotkeyRegistrationState> _states = new();
    private readonly HashSet<int> _liveIds = new();
    private readonly ConcurrentQueue<Action> _pending = new();
    private readonly IHotkeyRegistrationBackend _backend;
    private readonly bool _useMessageLoop;
    private readonly object _lock = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly Thread? _thread;

    private IntPtr _hwnd;
    private uint _threadId;
    private bool _disposed;
    private bool _escActive;
    private bool _suspended;
    private bool _timerActive;
    private Action? _onEscapePressed;

    public event Action<ShortcutAction>? ActionTriggered;
    public event Action? RegistrationStateChanged;

    public Win32HotkeyService(AppSettings settings) : this(settings, new Win32HotkeyBackend())
    {
    }

    /// <param name="startMessageLoop">
    /// When false (tests), no thread, HWND, timer or SystemEvents subscription is created; every
    /// registration pass runs synchronously on the calling thread with hwnd 0.
    /// </param>
    public Win32HotkeyService(AppSettings settings, IHotkeyRegistrationBackend backend, bool startMessageLoop = true)
    {
        _settings = settings;
        _backend = backend;
        _useMessageLoop = startMessageLoop;
        LoadBindings();
        foreach (var action in Enum.GetValues<ShortcutAction>())
            _states[action] = new HotkeyRegistrationState(HotkeyRegistrationStatus.Unassigned);

        if (!startMessageLoop)
        {
            RegisterAllOnThread();
            return;
        }

        _thread = new Thread(MessageLoop)
        {
            Name = "AtlasImage.Hotkeys",
            IsBackground = true
        };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(3));
        SubscribeSystemEvents();
    }

    // Kept out of the constructor so test mode never loads Microsoft.Win32.SystemEvents.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SubscribeSystemEvents()
    {
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void UnsubscribeSystemEvents()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
    }

    public HotkeyRegistrationState GetRegistrationState(ShortcutAction action)
    {
        lock (_lock)
            return _states.TryGetValue(action, out var s) ? s : new HotkeyRegistrationState(HotkeyRegistrationStatus.Unassigned);
    }

    public bool HasRegistrationFailures
    {
        get
        {
            lock (_lock) return _states.Values.Any(s => s.Status == HotkeyRegistrationStatus.Failed);
        }
    }

    public void Suspend(string reason) => RunOnHotkeyThread(() => SuspendOnThread(reason));

    public void Resume(string reason) => RunOnHotkeyThread(() => ResumeOnThread(reason));

    /// <summary>
    /// Retries registration for assigned actions that failed or are not live. Never touches
    /// registrations that are already working. No-op while suspended.
    /// </summary>
    public void CheckMissing(string reason) => RunOnHotkeyThread(() => CheckMissingOnThread(reason));

    public HotkeyCombo? GetCombo(ShortcutAction action)
    {
        lock (_lock) return _bindings.TryGetValue(action, out var c) ? c : null;
    }

    public void SetCombo(ShortcutAction action, HotkeyCombo? combo)
    {
        lock (_lock)
        {
            _bindings[action] = combo is { IsEmpty: false } ? combo : null;
            SaveBindings();
        }
        RequestRebind();
    }

    public string? GetDisplayString(ShortcutAction action)
    {
        var c = GetCombo(action);
        return c is { IsEmpty: false } ? HotkeyDefaults.Format(c) : null;
    }

    public void ResetToDefault(ShortcutAction action) => SetCombo(action, HotkeyDefaults.GetDefault(action));

    public void ResetAllToDefaults()
    {
        lock (_lock)
        {
            foreach (var action in Enum.GetValues<ShortcutAction>())
                _bindings[action] = HotkeyDefaults.GetDefault(action);
            SaveBindings();
        }
        RequestRebind();
    }

    public bool IsAltCurrentlyHeld() => (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;

    /// <summary>
    /// Temporarily captures global Esc while a delayed capture countdown is running.
    /// </summary>
    public void SetEscapeCancelHandler(Action? onEscape)
    {
        lock (_lock) _onEscapePressed = onEscape;
        if (_hwnd != IntPtr.Zero)
            PostMessageW(_hwnd, WM_USER_ESC, onEscape is not null ? (IntPtr)1 : IntPtr.Zero, IntPtr.Zero);
    }

    private void RequestRebind()
    {
        if (!_useMessageLoop) RegisterAllOnThread();
        else if (_hwnd != IntPtr.Zero) PostMessageW(_hwnd, WM_USER_REBIND, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Runs synchronously in test mode, otherwise marshals to the thread owning the hotkey HWND.</summary>
    private void RunOnHotkeyThread(Action work)
    {
        if (!_useMessageLoop)
        {
            work();
            return;
        }
        if (_hwnd == IntPtr.Zero) return;
        _pending.Enqueue(work);
        PostMessageW(_hwnd, WM_USER_INVOKE, IntPtr.Zero, IntPtr.Zero);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) CheckMissing("wake");
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionUnlock) CheckMissing("unlock");
    }

    private void LoadBindings()
    {
        foreach (var action in Enum.GetValues<ShortcutAction>())
            _bindings[action] = HotkeyDefaults.GetDefault(action);

        var json = _settings.HotkeysJson;
        if (string.IsNullOrWhiteSpace(json)) return;

        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!Enum.TryParse<ShortcutAction>(prop.Name, true, out var action)) continue;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    _bindings[action] = null;
                }
                else if (prop.Value.ValueKind == JsonValueKind.Object &&
                         prop.Value.TryGetProperty("vk", out var vk) &&
                         prop.Value.TryGetProperty("mods", out var mods))
                {
                    _bindings[action] = new HotkeyCombo(vk.GetInt32(), (HotkeyModifiers)mods.GetInt32());
                }
            }
        }
        catch
        {
            // Keep defaults on corrupted hotkey JSON.
        }
    }

    private void SaveBindings()
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (action, combo) in _bindings)
        {
            dict[action.ToString()] = combo is { IsEmpty: false } c
                ? new Dictionary<string, int> { ["vk"] = c.VirtualKey, ["mods"] = (int)c.Modifiers }
                : null;
        }
        _settings.HotkeysJson = JsonSerializer.Serialize(dict);
    }

    private void MessageLoop()
    {
        _threadId = GetCurrentThreadId();
        _hwnd = CreateWindowExW(0, "STATIC", "AtlasImageHotkeys", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        RegisterAllOnThread();
        if (_hwnd != IntPtr.Zero)
            _timerActive = SetTimer(_hwnd, (nuint)SELF_HEAL_TIMER_ID, SELF_HEAL_INTERVAL_MS, IntPtr.Zero) != 0;
        _ready.Set();

        while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WM_HOTKEY)
            {
                var id = (int)msg.wParam;
                if (id == ESC_HOTKEY_ID)
                {
                    Action? cb;
                    lock (_lock) cb = _onEscapePressed;
                    cb?.Invoke();
                }
                else if (_liveIds.Contains(id))
                {
                    var action = (ShortcutAction)(id - ACTION_ID_BASE);
                    AppLogger.Info("Hotkeys", $"Hotkey fired: {action}.");
                    ActionTriggered?.Invoke(action);
                }
            }
            else if (msg.message == WM_USER_REBIND)
            {
                RegisterAllOnThread();
            }
            else if (msg.message == WM_USER_INVOKE)
            {
                while (_pending.TryDequeue(out var work)) work();
            }
            else if (msg.message == WM_TIMER && msg.wParam == (IntPtr)SELF_HEAL_TIMER_ID)
            {
                CheckMissingOnThread("timer");
            }
            else if (msg.message == WM_USER_ESC)
            {
                var enable = msg.wParam != IntPtr.Zero;
                if (enable && !_escActive)
                {
                    _escActive = RegisterHotKey(_hwnd, ESC_HOTKEY_ID, MOD_NOREPEAT, HotkeyDefaults.VK_ESCAPE);
                }
                else if (!enable && _escActive)
                {
                    UnregisterHotKey(_hwnd, ESC_HOTKEY_ID);
                    _escActive = false;
                }
            }
        }

        if (_timerActive) KillTimer(_hwnd, (nuint)SELF_HEAL_TIMER_ID);
        _timerActive = false;
        UnregisterAllOnThread();
        if (_escActive) UnregisterHotKey(_hwnd, ESC_HOTKEY_ID);
        if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
    }

    private static int IdFor(ShortcutAction action) => ACTION_ID_BASE + (int)action;

    private nint BackendHwnd => _useMessageLoop ? _hwnd : 0;

    private Dictionary<ShortcutAction, HotkeyCombo?> SnapshotBindings()
    {
        lock (_lock) return new Dictionary<ShortcutAction, HotkeyCombo?>(_bindings);
    }

    /// <summary>Sets an action's state; returns true when it changed.</summary>
    private bool SetState(ShortcutAction action, HotkeyRegistrationState state)
    {
        lock (_lock)
        {
            if (_states.TryGetValue(action, out var old) && old == state) return false;
            _states[action] = state;
            return true;
        }
    }

    private HotkeyRegistrationState TryRegisterAction(ShortcutAction action, HotkeyCombo combo)
    {
        var id = IdFor(action);
        uint mods = (uint)combo.Modifiers | MOD_NOREPEAT;
        if (_backend.TryRegister(BackendHwnd, id, mods, (uint)combo.VirtualKey, out var error))
        {
            _liveIds.Add(id);
            return new HotkeyRegistrationState(HotkeyRegistrationStatus.Registered);
        }
        return new HotkeyRegistrationState(HotkeyRegistrationStatus.Failed, error);
    }

    private static void WarnFailure(ShortcutAction action, HotkeyCombo combo, int error) =>
        AppLogger.Warn("Hotkeys", $"Could not register global hotkey {HotkeyDefaults.Format(combo)} for {action} (Win32 error {error}).");

    private void RaiseIfChanged(bool changed)
    {
        if (changed) RegistrationStateChanged?.Invoke();
    }

    private void RegisterAllOnThread()
    {
        UnregisterAllOnThread();
        if (_useMessageLoop && _hwnd == IntPtr.Zero) return;

        var snapshot = SnapshotBindings();
        bool changed = false;
        int assigned = 0, registered = 0;
        foreach (var action in Enum.GetValues<ShortcutAction>())
        {
            HotkeyRegistrationState state;
            if (!snapshot.TryGetValue(action, out var combo) || combo is not { IsEmpty: false } c)
            {
                state = new HotkeyRegistrationState(HotkeyRegistrationStatus.Unassigned);
            }
            else
            {
                assigned++;
                if (_suspended)
                {
                    state = new HotkeyRegistrationState(HotkeyRegistrationStatus.Suspended);
                }
                else
                {
                    state = TryRegisterAction(action, c);
                    if (state.Status == HotkeyRegistrationStatus.Registered) registered++;
                    else WarnFailure(action, c, state.Win32Error);
                }
            }
            changed |= SetState(action, state);
        }

        AppLogger.Info("Hotkeys", _suspended
            ? $"Hotkey bindings updated while suspended ({assigned} assigned, none registered)."
            : $"Registered {registered} of {assigned} global hotkeys.");
        RaiseIfChanged(changed);
    }

    private void UnregisterAllOnThread()
    {
        foreach (var id in _liveIds)
            _backend.Unregister(BackendHwnd, id);
        _liveIds.Clear();
    }

    private void SuspendOnThread(string reason)
    {
        if (_suspended) return;
        _suspended = true;
        UnregisterAllOnThread();

        var snapshot = SnapshotBindings();
        bool changed = false;
        foreach (var (action, combo) in snapshot)
        {
            if (combo is not { IsEmpty: false }) continue;
            changed |= SetState(action, new HotkeyRegistrationState(HotkeyRegistrationStatus.Suspended));
        }
        AppLogger.Info("Hotkeys", $"Global hotkeys suspended ({reason}).");
        RaiseIfChanged(changed);
    }

    private void ResumeOnThread(string reason)
    {
        if (!_suspended) return;
        _suspended = false;
        AppLogger.Info("Hotkeys", $"Global hotkeys resumed ({reason}).");
        RegisterAllOnThread();
    }

    private void CheckMissingOnThread(string reason)
    {
        if (_suspended) return;
        if (_useMessageLoop && _hwnd == IntPtr.Zero) return;
        if (reason != "timer") AppLogger.Info("Hotkeys", $"Checking global hotkey registrations ({reason}).");

        var snapshot = SnapshotBindings();
        bool changed = false;
        foreach (var action in Enum.GetValues<ShortcutAction>())
        {
            if (!snapshot.TryGetValue(action, out var combo) || combo is not { IsEmpty: false } c) continue;
            var current = GetRegistrationState(action);
            bool live = _liveIds.Contains(IdFor(action));
            if (current.Status != HotkeyRegistrationStatus.Failed && live) continue;

            var state = TryRegisterAction(action, c);
            bool stateChanged = SetState(action, state);
            changed |= stateChanged;
            if (state.Status == HotkeyRegistrationStatus.Registered)
                AppLogger.Info("Hotkeys", $"Recovered global hotkey {HotkeyDefaults.Format(c)} for {action} ({reason}).");
            else if (stateChanged)
                WarnFailure(action, c, state.Win32Error); // identical repeat failures are not re-logged every 60s
        }
        RaiseIfChanged(changed);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_useMessageLoop) UnsubscribeSystemEvents();
        if (_threadId != 0) PostThreadMessageW(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _ready.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint exStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern nuint SetTimer(IntPtr hWnd, nuint nIDEvent, uint uElapse, IntPtr lpTimerFunc);
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hWnd, nuint uIDEvent);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
