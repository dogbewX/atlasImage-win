using System.Text.Json;
using AtlasImage.Core;
using AtlasImage.Hotkeys;
using Xunit;

namespace AtlasImage.Integration.Tests;

/// <summary>
/// Records every TryRegister/Unregister call and can fail chosen IDs with chosen Win32 errors.
/// </summary>
internal sealed class FakeHotkeyBackend : IHotkeyRegistrationBackend
{
    public sealed record RegisterCall(nint Hwnd, int Id, uint Modifiers, uint Vk);

    public List<RegisterCall> RegisterCalls { get; } = new();
    public List<int> UnregisterCalls { get; } = new();
    public HashSet<int> Live { get; } = new();
    public Dictionary<int, int> Failures { get; } = new();

    public bool TryRegister(nint hwnd, int id, uint modifiers, uint vk, out int win32Error)
    {
        RegisterCalls.Add(new RegisterCall(hwnd, id, modifiers, vk));
        if (Failures.TryGetValue(id, out var err))
        {
            win32Error = err;
            return false;
        }
        Live.Add(id);
        win32Error = 0;
        return true;
    }

    public bool Unregister(nint hwnd, int id)
    {
        UnregisterCalls.Add(id);
        return Live.Remove(id);
    }

    public void ClearCalls()
    {
        RegisterCalls.Clear();
        UnregisterCalls.Clear();
    }
}

public sealed class HotkeyRegistrationTests
{
    private const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;

    private static readonly HotkeyCombo ComboArea = new(0x41, HotkeyModifiers.Control | HotkeyModifiers.Alt);       // Ctrl+Alt+A
    private static readonly HotkeyCombo ComboWindow = new(0x57, HotkeyModifiers.Control | HotkeyModifiers.Alt);     // Ctrl+Alt+W
    private static readonly HotkeyCombo ComboFullscreen = new(0x46, HotkeyModifiers.Control | HotkeyModifiers.Alt); // Ctrl+Alt+F
    private static readonly HotkeyCombo ComboNew = new(0x4E, HotkeyModifiers.Control | HotkeyModifiers.Alt);        // Ctrl+Alt+N

    /// <summary>Explicit bindings for every action: three assigned, the rest null.</summary>
    private static Dictionary<ShortcutAction, HotkeyCombo?> ExplicitBindings() => new()
    {
        [ShortcutAction.CaptureArea] = ComboArea,
        [ShortcutAction.CaptureWindow] = ComboWindow,
        [ShortcutAction.CaptureFullscreen] = ComboFullscreen,
        [ShortcutAction.CaptureLastRegion] = null,
        [ShortcutAction.CaptureWithDelay] = null,
        [ShortcutAction.OpenEditorFromClipboard] = null,
        [ShortcutAction.CaptureAllDisplays] = null,
    };

    private static readonly ShortcutAction[] Assigned =
    [
        ShortcutAction.CaptureArea,
        ShortcutAction.CaptureWindow,
        ShortcutAction.CaptureFullscreen,
    ];

    private static int IdOf(ShortcutAction action) => 100 + (int)action;

    private static string ToJson(Dictionary<ShortcutAction, HotkeyCombo?> bindings)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (action, combo) in bindings)
        {
            dict[action.ToString()] = combo is { IsEmpty: false } c
                ? new Dictionary<string, int> { ["vk"] = c.VirtualKey, ["mods"] = (int)c.Modifiers }
                : null;
        }
        return JsonSerializer.Serialize(dict);
    }

    private static AppSettings NewSettings(Dictionary<ShortcutAction, HotkeyCombo?>? bindings = null)
    {
        var settings = new AppSettings(new InMemorySettingsStore());
        settings.HotkeysJson = ToJson(bindings ?? ExplicitBindings());
        return settings;
    }

    private static Win32HotkeyService NewService(FakeHotkeyBackend fake, AppSettings? settings = null) =>
        new(settings ?? NewSettings(), fake, startMessageLoop: false);

    // Criterion 1
    [Fact]
    public void Construction_RegistersAssignedActionsWithStableIds()
    {
        var fake = new FakeHotkeyBackend();
        using var svc = NewService(fake);

        foreach (var action in Assigned)
        {
            Assert.Equal(HotkeyRegistrationStatus.Registered, svc.GetRegistrationState(action).Status);
            Assert.Equal(0, svc.GetRegistrationState(action).Win32Error);
            Assert.Contains(fake.RegisterCalls, c => c.Id == IdOf(action));
        }

        // The combo for each ID is the one bound to the matching action.
        Assert.Equal((uint)ComboArea.VirtualKey, fake.RegisterCalls.Last(c => c.Id == IdOf(ShortcutAction.CaptureArea)).Vk);
        Assert.Equal((uint)ComboWindow.VirtualKey, fake.RegisterCalls.Last(c => c.Id == IdOf(ShortcutAction.CaptureWindow)).Vk);
        Assert.Equal((uint)ComboFullscreen.VirtualKey, fake.RegisterCalls.Last(c => c.Id == IdOf(ShortcutAction.CaptureFullscreen)).Vk);

        // Test mode passes hwnd = 0, and every registered ID belongs to an assigned action.
        Assert.All(fake.RegisterCalls, c => Assert.Equal((nint)0, c.Hwnd));
        Assert.Equal(Assigned.Select(IdOf).OrderBy(i => i), fake.RegisterCalls.Select(c => c.Id).Distinct().OrderBy(i => i));

        foreach (var action in new[] { ShortcutAction.CaptureLastRegion, ShortcutAction.CaptureWithDelay,
                     ShortcutAction.OpenEditorFromClipboard, ShortcutAction.CaptureAllDisplays })
            Assert.Equal(HotkeyRegistrationStatus.Unassigned, svc.GetRegistrationState(action).Status);

        Assert.False(svc.HasRegistrationFailures);
    }

    // Criterion 1
    [Fact]
    public void SetComboNull_ReportsUnassigned()
    {
        var fake = new FakeHotkeyBackend();
        using var svc = NewService(fake);

        svc.SetCombo(ShortcutAction.CaptureWindow, null);

        Assert.Equal(HotkeyRegistrationStatus.Unassigned, svc.GetRegistrationState(ShortcutAction.CaptureWindow).Status);
        Assert.DoesNotContain(IdOf(ShortcutAction.CaptureWindow), fake.Live);
        Assert.Equal(HotkeyRegistrationStatus.Registered, svc.GetRegistrationState(ShortcutAction.CaptureArea).Status);
        Assert.Equal(HotkeyRegistrationStatus.Registered, svc.GetRegistrationState(ShortcutAction.CaptureFullscreen).Status);
        Assert.False(svc.HasRegistrationFailures);
    }

    // Criterion 1: SetCombo on an action registers it with its stable ID.
    [Fact]
    public void SetCombo_RegistersWithStableId()
    {
        var fake = new FakeHotkeyBackend();
        using var svc = NewService(fake);
        fake.ClearCalls();

        svc.SetCombo(ShortcutAction.CaptureAllDisplays, ComboNew);

        Assert.Contains(fake.RegisterCalls, c => c.Id == IdOf(ShortcutAction.CaptureAllDisplays) && c.Vk == (uint)ComboNew.VirtualKey);
        Assert.Equal(HotkeyRegistrationStatus.Registered, svc.GetRegistrationState(ShortcutAction.CaptureAllDisplays).Status);
    }

    // Criterion 2
    [Fact]
    public void FailedRegistration_ReportsFailedWithWin32Error()
    {
        var fake = new FakeHotkeyBackend();
        fake.Failures[IdOf(ShortcutAction.CaptureWindow)] = ERROR_HOTKEY_ALREADY_REGISTERED;
        using var svc = NewService(fake);

        var state = svc.GetRegistrationState(ShortcutAction.CaptureWindow);
        Assert.Equal(HotkeyRegistrationStatus.Failed, state.Status);
        Assert.Equal(ERROR_HOTKEY_ALREADY_REGISTERED, state.Win32Error);
        Assert.True(svc.HasRegistrationFailures);

        Assert.Equal(HotkeyRegistrationStatus.Registered, svc.GetRegistrationState(ShortcutAction.CaptureArea).Status);
        Assert.Equal(HotkeyRegistrationStatus.Registered, svc.GetRegistrationState(ShortcutAction.CaptureFullscreen).Status);
        Assert.Equal(HotkeyRegistrationStatus.Unassigned, svc.GetRegistrationState(ShortcutAction.CaptureLastRegion).Status);
    }

    // Criterion 2: clearing the failing action's combo clears the failure flag.
    [Fact]
    public void FailedAction_ClearedCombo_NoLongerCountsAsFailure()
    {
        var fake = new FakeHotkeyBackend();
        fake.Failures[IdOf(ShortcutAction.CaptureWindow)] = ERROR_HOTKEY_ALREADY_REGISTERED;
        using var svc = NewService(fake);
        Assert.True(svc.HasRegistrationFailures);

        svc.SetCombo(ShortcutAction.CaptureWindow, null);

        Assert.Equal(HotkeyRegistrationStatus.Unassigned, svc.GetRegistrationState(ShortcutAction.CaptureWindow).Status);
        Assert.False(svc.HasRegistrationFailures);
    }

    // Criterion 3
    [Fact]
    public void SuspendAndResume_UnregistersAndReregistersIdempotently()
    {
        var fake = new FakeHotkeyBackend();
        using var svc = NewService(fake);
        var liveBefore = fake.Live.OrderBy(i => i).ToArray();
        Assert.Equal(Assigned.Select(IdOf).OrderBy(i => i), liveBefore);
        fake.ClearCalls();

        svc.Suspend("test");

        Assert.Equal(liveBefore, fake.UnregisterCalls.OrderBy(i => i).ToArray());
        Assert.Empty(fake.RegisterCalls);
        Assert.Empty(fake.Live);
        foreach (var action in Assigned)
            Assert.Equal(HotkeyRegistrationStatus.Suspended, svc.GetRegistrationState(action).Status);
        Assert.Equal(HotkeyRegistrationStatus.Unassigned, svc.GetRegistrationState(ShortcutAction.CaptureWithDelay).Status);
        Assert.False(svc.HasRegistrationFailures);

        fake.ClearCalls();
        svc.Suspend("test");
        Assert.Empty(fake.UnregisterCalls);
        Assert.Empty(fake.RegisterCalls);

        svc.Resume("test");
        Assert.Equal(Assigned.Select(IdOf).OrderBy(i => i), fake.RegisterCalls.Select(c => c.Id).OrderBy(i => i));
        foreach (var action in Assigned)
            Assert.Equal(HotkeyRegistrationStatus.Registered, svc.GetRegistrationState(action).Status);
        Assert.Equal(HotkeyRegistrationStatus.Unassigned, svc.GetRegistrationState(ShortcutAction.CaptureWithDelay).Status);

        // Resume while not suspended does nothing.
        fake.ClearCalls();
        svc.Resume("test");
        Assert.Empty(fake.RegisterCalls);
        Assert.Empty(fake.UnregisterCalls);
    }

    // Criterion 3 / requirement 5: state-change event fires once per changing pass.
    [Fact]
    public void SuspendAndResume_RaiseRegistrationStateChangedOncePerPass()
    {
        var fake = new FakeHotkeyBackend();
        using var svc = NewService(fake);
        var raised = 0;
        svc.RegistrationStateChanged += () => raised++;

        svc.Suspend("test");
        Assert.Equal(1, raised);

        svc.Suspend("test");
        Assert.Equal(1, raised);

        svc.Resume("test");
        Assert.Equal(2, raised);

        svc.Resume("test");
        Assert.Equal(2, raised);
    }

    // Criterion 4
    [Fact]
    public void SetComboWhileSuspended_PersistsButRegistersOnlyOnResume()
    {
        var fake = new FakeHotkeyBackend();
        var settings = NewSettings();
        using var svc = NewService(fake, settings);

        svc.Suspend("recorderStarted");
        fake.ClearCalls();

        svc.SetCombo(ShortcutAction.CaptureArea, ComboNew);

        Assert.Empty(fake.RegisterCalls);
        Assert.Equal(ComboNew, svc.GetCombo(ShortcutAction.CaptureArea));

        using (var doc = JsonDocument.Parse(settings.HotkeysJson!))
        {
            var area = doc.RootElement.GetProperty(nameof(ShortcutAction.CaptureArea));
            Assert.Equal(ComboNew.VirtualKey, area.GetProperty("vk").GetInt32());
            Assert.Equal((int)ComboNew.Modifiers, area.GetProperty("mods").GetInt32());
        }

        Assert.Equal(HotkeyRegistrationStatus.Suspended, svc.GetRegistrationState(ShortcutAction.CaptureArea).Status);

        svc.Resume("recorderEnded");

        var areaCall = Assert.Single(fake.RegisterCalls, c => c.Id == IdOf(ShortcutAction.CaptureArea));
        Assert.Equal((uint)ComboNew.VirtualKey, areaCall.Vk);
        Assert.Equal(HotkeyRegistrationStatus.Registered, svc.GetRegistrationState(ShortcutAction.CaptureArea).Status);
    }

    // Criterion 4: reset paths while suspended also make no register calls.
    [Fact]
    public void ResetWhileSuspended_MakesNoRegisterCalls()
    {
        var fake = new FakeHotkeyBackend();
        var settings = NewSettings();
        using var svc = NewService(fake, settings);

        svc.Suspend("recorderStarted");
        fake.ClearCalls();

        svc.ResetToDefault(ShortcutAction.CaptureArea);
        svc.ResetAllToDefaults();

        Assert.Empty(fake.RegisterCalls);
        Assert.Equal(HotkeyDefaults.GetDefault(ShortcutAction.CaptureArea), svc.GetCombo(ShortcutAction.CaptureArea));

        svc.Resume("recorderEnded");
        Assert.Contains(fake.RegisterCalls, c => c.Id == IdOf(ShortcutAction.CaptureArea));
    }

    // Criterion 5
    [Fact]
    public void CheckMissing_RetriesOnlyFailedActionsAndRaisesOnRecovery()
    {
        var fake = new FakeHotkeyBackend();
        var failingId = IdOf(ShortcutAction.CaptureWindow);
        fake.Failures[failingId] = ERROR_HOTKEY_ALREADY_REGISTERED;
        using var svc = NewService(fake);
        Assert.Equal(HotkeyRegistrationStatus.Failed, svc.GetRegistrationState(ShortcutAction.CaptureWindow).Status);

        var raised = 0;
        svc.RegistrationStateChanged += () => raised++;

        // Still failing: only the failed ID is retried, nothing is unregistered, no state changed.
        fake.ClearCalls();
        svc.CheckMissing("timer");
        Assert.All(fake.RegisterCalls, c => Assert.Equal(failingId, c.Id));
        Assert.Single(fake.RegisterCalls);
        Assert.Empty(fake.UnregisterCalls);
        Assert.Equal(HotkeyRegistrationStatus.Failed, svc.GetRegistrationState(ShortcutAction.CaptureWindow).Status);
        Assert.Equal(0, raised);

        // The other app releases the shortcut: the retry recovers.
        fake.Failures.Remove(failingId);
        fake.ClearCalls();
        svc.CheckMissing("timer");
        var call = Assert.Single(fake.RegisterCalls);
        Assert.Equal(failingId, call.Id);
        Assert.Equal((uint)ComboWindow.VirtualKey, call.Vk);
        Assert.Empty(fake.UnregisterCalls);
        Assert.Equal(HotkeyRegistrationStatus.Registered, svc.GetRegistrationState(ShortcutAction.CaptureWindow).Status);
        Assert.False(svc.HasRegistrationFailures);
        Assert.Equal(1, raised);

        // No failures: no backend calls and no event.
        fake.ClearCalls();
        svc.CheckMissing("timer");
        Assert.Empty(fake.RegisterCalls);
        Assert.Empty(fake.UnregisterCalls);
        Assert.Equal(1, raised);
    }

    // Criterion 5
    [Fact]
    public void CheckMissing_WithNoFailures_RaisesNoEvent()
    {
        var fake = new FakeHotkeyBackend();
        using var svc = NewService(fake);
        var raised = 0;
        svc.RegistrationStateChanged += () => raised++;
        fake.ClearCalls();

        svc.CheckMissing("wake");
        svc.CheckMissing("unlock");

        Assert.Equal(0, raised);
        Assert.Empty(fake.RegisterCalls);
        Assert.Empty(fake.UnregisterCalls);
    }

    // Criterion 5
    [Fact]
    public void CheckMissing_WhileSuspended_MakesNoBackendCalls()
    {
        var fake = new FakeHotkeyBackend();
        fake.Failures[IdOf(ShortcutAction.CaptureWindow)] = ERROR_HOTKEY_ALREADY_REGISTERED;
        using var svc = NewService(fake);
        svc.Suspend("test");
        fake.Failures.Clear();
        var raised = 0;
        svc.RegistrationStateChanged += () => raised++;
        fake.ClearCalls();

        svc.CheckMissing("timer");

        Assert.Empty(fake.RegisterCalls);
        Assert.Empty(fake.UnregisterCalls);
        Assert.Equal(0, raised);
        foreach (var action in Assigned)
            Assert.Equal(HotkeyRegistrationStatus.Suspended, svc.GetRegistrationState(action).Status);
    }

    // Criterion 6
    [Fact]
    public void GetWarnings_AppendsRegistrationFailureMessageOnlyWhenFailed()
    {
        var map = new Dictionary<ShortcutAction, HotkeyCombo?> { [ShortcutAction.CaptureArea] = ComboArea };
        Func<ShortcutAction, HotkeyCombo?> lookup = a => map.GetValueOrDefault(a);

        var failed = ShortcutConflicts.GetWarnings(ShortcutAction.CaptureArea, ComboArea, lookup,
            new HotkeyRegistrationState(HotkeyRegistrationStatus.Failed, ERROR_HOTKEY_ALREADY_REGISTERED));
        Assert.Contains("In use by another app or could not be registered", failed);
        Assert.Equal(ShortcutConflicts.RegistrationFailureRowMessage, failed[^1]);

        var registered = ShortcutConflicts.GetWarnings(ShortcutAction.CaptureArea, ComboArea, lookup,
            new HotkeyRegistrationState(HotkeyRegistrationStatus.Registered));
        Assert.DoesNotContain("In use by another app or could not be registered", registered);

        // Unassigned combo never gets the failure message.
        var unassigned = ShortcutConflicts.GetWarnings(ShortcutAction.CaptureArea, null, lookup,
            new HotkeyRegistrationState(HotkeyRegistrationStatus.Failed, ERROR_HOTKEY_ALREADY_REGISTERED));
        Assert.DoesNotContain(ShortcutConflicts.RegistrationFailureRowMessage, unassigned);
    }

    // Criterion 6: the failure message comes after existing conflict warnings.
    [Fact]
    public void GetWarnings_KeepsExistingWarningsBeforeFailureMessage()
    {
        var map = new Dictionary<ShortcutAction, HotkeyCombo?>
        {
            [ShortcutAction.CaptureArea] = ComboArea,
            [ShortcutAction.CaptureWindow] = ComboArea,
        };
        var warnings = ShortcutConflicts.GetWarnings(ShortcutAction.CaptureArea, ComboArea, a => map.GetValueOrDefault(a),
            new HotkeyRegistrationState(HotkeyRegistrationStatus.Failed, ERROR_HOTKEY_ALREADY_REGISTERED));

        Assert.Equal(2, warnings.Count);
        Assert.Contains("Also used by", warnings[0]);
        Assert.Equal(ShortcutConflicts.RegistrationFailureRowMessage, warnings[1]);
    }

    // Criterion 7
    [Fact]
    public void RegistrationFailureMenuLabel_MatchesSpec()
    {
        Assert.Equal("Some hotkeys could not be registered. Open Settings\u2026", ShortcutConflicts.RegistrationFailureMenuLabel);
        Assert.Equal("In use by another app or could not be registered", ShortcutConflicts.RegistrationFailureRowMessage);
    }

    // Requirement 1: default interface members keep legacy implementers working.
    [Fact]
    public void DefaultInterfaceMembers_DeriveStateFromCombos()
    {
        IHotkeyService svc = new MinimalHotkeys();
        Assert.Equal(HotkeyRegistrationStatus.Registered, svc.GetRegistrationState(ShortcutAction.CaptureArea).Status);
        Assert.Equal(HotkeyRegistrationStatus.Unassigned, svc.GetRegistrationState(ShortcutAction.CaptureWindow).Status);
        Assert.False(svc.HasRegistrationFailures);
        svc.Suspend("x");
        svc.Resume("x");
        Action handler = () => { };
        svc.RegistrationStateChanged += handler;
        svc.RegistrationStateChanged -= handler;
    }

    private sealed class MinimalHotkeys : IHotkeyService
    {
        public event Action<ShortcutAction>? ActionTriggered { add { } remove { } }
        public HotkeyCombo? GetCombo(ShortcutAction action) =>
            action == ShortcutAction.CaptureArea ? ComboArea : null;
        public void SetCombo(ShortcutAction action, HotkeyCombo? combo) { }
        public string? GetDisplayString(ShortcutAction action) => null;
        public void ResetToDefault(ShortcutAction action) { }
        public void ResetAllToDefaults() { }
        public bool IsAltCurrentlyHeld() => false;
    }
}
