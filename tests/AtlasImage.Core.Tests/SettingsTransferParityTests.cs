using System.Text;
using AtlasImage.Core;
using Xunit;

namespace AtlasImage.Core.Tests;

/// <summary>
/// Parity with a realistic macOS AtlasImage 1.0.12 settings export (com.dogbew.AtlasImage.settings).
/// </summary>
public sealed class SettingsTransferParityTests
{
    private const string MacSettingsJson = """
    {
      "appVersion": "1.0.12",
      "format": "com.dogbew.AtlasImage.settings",
      "formatVersion": 1,
      "platform": "macos",
      "settings": {
        "autoCopyToClipboard": true,
        "debugMode": true,
        "fileFormat": "jpeg",
        "hasCompletedOnboarding": true,
        "jpegQuality": 0.8,
        "saveSidecar": true,
        "showInDock": false,
        "skippedUpdateVersion": "1.0.13"
      },
      "shortcuts": {
        "captureArea": { "keyCode": 21, "modifiers": 768 },
        "captureFullscreen": { "keyCode": 20, "modifiers": 768 },
        "captureWindow": null
      }
    }
    """;

    private static (AppSettings Settings, FakeHotkeys Hotkeys, SettingsImportSummary Summary) Import()
    {
        var settings = new AppSettings(new InMemorySettingsStore());
        var hotkeys = new FakeHotkeys();
        var summary = new SettingsTransfer(settings, hotkeys).ImportJson(Encoding.UTF8.GetBytes(MacSettingsJson));
        return (settings, hotkeys, summary);
    }

    [Fact]
    public void ShowInDockFalse_SetsShowInTaskbarFalse()
    {
        var settings = new AppSettings(new InMemorySettingsStore());
        Assert.True(settings.ShowInTaskbar);

        new SettingsTransfer(settings, new FakeHotkeys()).ImportJson(Encoding.UTF8.GetBytes(MacSettingsJson));

        Assert.False(settings.ShowInTaskbar);
        Assert.True(settings.SaveSidecar);
        Assert.True(settings.AutoCopyToClipboard);
    }

    [Fact]
    public void MacCarbonKeyCodeShortcuts_AreSkipped()
    {
        var (_, hotkeys, summary) = Import();

        Assert.Contains("captureArea", summary.SkippedShortcuts);
        Assert.Contains("captureFullscreen", summary.SkippedShortcuts);
        Assert.DoesNotContain("captureWindow", summary.SkippedShortcuts);
        Assert.Null(hotkeys.GetCombo(ShortcutAction.CaptureArea));
        Assert.Null(hotkeys.GetCombo(ShortcutAction.CaptureFullscreen));
    }

    [Fact]
    public void PerMachineState_IsNotImported()
    {
        var (settings, _, _) = Import();

        Assert.False(settings.HasCompletedOnboarding);
        Assert.False(settings.DebugMode);
        Assert.Null(settings.SkippedUpdateVersion);
    }

    private sealed class FakeHotkeys : IHotkeyService
    {
        private readonly Dictionary<ShortcutAction, HotkeyCombo?> _map = new();
        public event Action<ShortcutAction>? ActionTriggered { add { } remove { } }
        public HotkeyCombo? GetCombo(ShortcutAction action) => _map.TryGetValue(action, out var c) ? c : null;
        public void SetCombo(ShortcutAction action, HotkeyCombo? combo) => _map[action] = combo;
        public string? GetDisplayString(ShortcutAction action) => null;
        public void ResetToDefault(ShortcutAction action) => _map.Remove(action);
        public void ResetAllToDefaults() => _map.Clear();
        public bool IsAltCurrentlyHeld() => false;
    }
}
