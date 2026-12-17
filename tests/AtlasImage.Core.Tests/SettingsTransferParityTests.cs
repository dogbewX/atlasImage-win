using System.Text;
using AtlasImage.Core;
using Xunit;

namespace AtlasImage.Core.Tests;

/// <summary>
/// Spec 06 parity: importing a realistic macOS AtlasImage 1.0.12 settings export on Windows.
/// </summary>
public sealed class SettingsTransferParityTests
{
    private const string MacExport = """
    {
      "appVersion" : "1.0.12",
      "format" : "com.dogbew.AtlasImage.settings",
      "formatVersion" : 1,
      "platform" : "macos",
      "settings" : {
        "autoCopyToClipboard" : true,
        "autoSaveToFolder" : false,
        "captureDelaySeconds" : 5,
        "debugMode" : true,
        "defaultDestination" : "ask",
        "fileFormat" : "png",
        "filenamePattern" : "Screenshot {date} at {time}",
        "hasCompletedOnboarding" : true,
        "includeCursor" : false,
        "includeWindowShadow" : true,
        "jpegQuality" : 0.85,
        "playSound" : true,
        "saveSidecar" : true,
        "showInDock" : false,
        "showNotification" : true,
        "skippedUpdateVersion" : "9.9.9",
        "startAtLogin" : false
      },
      "shortcuts" : {
        "captureArea" : { "keyCode" : 21, "modifiers" : 1179648 },
        "captureWindow" : { "keyCode" : 23, "modifiers" : 1179648 },
        "captureFullscreen" : null
      }
    }
    """;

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

    private static (AppSettings Settings, FakeHotkeys Hotkeys, SettingsImportSummary Summary) Import()
    {
        var settings = new AppSettings(new InMemorySettingsStore());
        settings.ShowInTaskbar = true;
        settings.HasCompletedOnboarding = false;
        settings.DebugMode = false;
        settings.SkippedUpdateVersion = null;

        var hotkeys = new FakeHotkeys();
        var summary = new SettingsTransfer(settings, hotkeys).ImportJson(Encoding.UTF8.GetBytes(MacExport));
        return (settings, hotkeys, summary);
    }

    [Fact]
    public void MacShowInDockFalse_SetsShowInTaskbarFalse()
    {
        var (settings, _, _) = Import();
        Assert.False(settings.ShowInTaskbar);
    }

    [Fact]
    public void MacCarbonKeyCodeShortcuts_AreReportedAsSkipped()
    {
        var (_, hotkeys, summary) = Import();

        Assert.Contains("captureArea", summary.SkippedShortcuts);
        Assert.Contains("captureWindow", summary.SkippedShortcuts);
        Assert.DoesNotContain("captureFullscreen", summary.SkippedShortcuts);
        Assert.Null(hotkeys.GetCombo(ShortcutAction.CaptureArea));
        Assert.Null(hotkeys.GetCombo(ShortcutAction.CaptureWindow));
    }

    [Fact]
    public void PerMachineKeys_DoNotChangeAppSettings()
    {
        var (settings, _, _) = Import();

        Assert.False(settings.HasCompletedOnboarding);
        Assert.False(settings.DebugMode);
        Assert.Null(settings.SkippedUpdateVersion);
    }

    [Fact]
    public void PortableSettings_AreAppliedFromMacExport()
    {
        var (settings, _, _) = Import();

        Assert.Equal(5, settings.CaptureDelaySeconds);
        Assert.Equal("Screenshot {date} at {time}", settings.FilenamePattern);
        Assert.True(settings.SaveSidecar);
        Assert.False(settings.IncludeCursor);
    }
}
