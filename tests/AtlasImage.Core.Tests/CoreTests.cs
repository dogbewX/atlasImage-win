using System.Text;
using AtlasImage.Core;
using SkiaSharp;
using Xunit;

namespace AtlasImage.Core.Tests;

public sealed class CoreTests
{
    [Fact]
    public void FilenamePattern_RendersTokensAndSanitizesWindowsChars()
    {
        var dt = new DateTimeOffset(2026, 12, 3, 9, 5, 42, TimeSpan.Zero);
        var rendered = FilenamePattern.Render("AtlasImage {yyyy-MM-dd} at {HH.mm.ss} {app} #{counter}", dt, "Code:IDE/Win", 7, TimeZoneInfo.Utc);
        Assert.Equal("AtlasImage 2026-12-03 at 09.05.42 Code-IDE-Win #007", rendered);
        Assert.True(FilenamePattern.IsValid("AtlasImage {yyyy-MM-dd}"));
        Assert.False(FilenamePattern.IsValid("AtlasImage {yyyy"));
        Assert.False(FilenamePattern.IsValid("AtlasImage }"));
    }

    [Fact]
    public void BulletOptions_FormatsAllStyles()
    {
        Assert.Equal("1", BulletStyle.Numbers.LabelFor(1, "✓"));
        Assert.Equal("A", BulletStyle.UpperLetters.LabelFor(1, "✓"));
        Assert.Equal("AA", BulletStyle.UpperLetters.LabelFor(27, "✓"));
        Assert.Equal("c", BulletStyle.LowerLetters.LabelFor(3, "✓"));
        Assert.Equal("XIV", BulletStyle.Roman.LabelFor(14, "✓"));
        Assert.Equal("★", BulletStyle.Symbol.LabelFor(9, "★"));
        Assert.False(BulletStyle.Symbol.Counts());
        Assert.True(BulletStyle.Numbers.Counts());
    }

    [Fact]
    public void AppSettings_PersistsAndReloadsAllFields()
    {
        var store = new InMemorySettingsStore();
        var s1 = new AppSettings(store)
        {
            DefaultDestination = null,
            AutoCopyToClipboard = true,
            FileFormat = ImageFormat.Tiff,
            JpegQuality = 0.75,
            SaveSidecar = true,
            Appearance = AppearanceMode.Dark,
            LastRegionRect = new RectD(10, 20, 300, 200),
            LastRegionDisplayId = "DISPLAY1"
        };

        var s2 = new AppSettings(store);
        Assert.Null(s2.DefaultDestination);
        Assert.True(s2.AutoCopyToClipboard);
        Assert.Equal(ImageFormat.Tiff, s2.FileFormat);
        Assert.Equal(0.75, s2.JpegQuality, 3);
        Assert.True(s2.SaveSidecar);
        Assert.Equal(AppearanceMode.Dark, s2.Appearance);
        Assert.Equal(new RectD(10, 20, 300, 200), s2.LastRegionRect);
        Assert.Equal("DISPLAY1", s2.LastRegionDisplayId);
    }

    [Fact]
    public void FlowPolicy_HandlesBusyCountdownAndLastRegion()
    {
        Assert.Equal(FlowPolicy.TriggerDecision.Start, FlowPolicy.GetTriggerDecision(false, false));
        Assert.Equal(FlowPolicy.TriggerDecision.Ignore, FlowPolicy.GetTriggerDecision(true, false));
        Assert.Equal(FlowPolicy.TriggerDecision.CancelCountdown, FlowPolicy.GetTriggerDecision(true, true));
        Assert.Equal(3, FlowPolicy.DelaySeconds(ShortcutAction.CaptureWithDelay, 0));
        Assert.Equal(5, FlowPolicy.DelaySeconds(ShortcutAction.CaptureWithDelay, 5));
        Assert.Equal(0, FlowPolicy.DelaySeconds(ShortcutAction.CaptureArea, 5));

        var connected = new HashSet<string> { "D1" };
        Assert.IsType<FlowPolicy.SelectionPlan.LastRegion>(
            FlowPolicy.GetSelectionPlan(ShortcutAction.CaptureLastRegion, new RectD(0, 0, 100, 100), "D1", connected));
        Assert.IsType<FlowPolicy.SelectionPlan.PickAreaClearingLastRegion>(
            FlowPolicy.GetSelectionPlan(ShortcutAction.CaptureLastRegion, new RectD(0, 0, 100, 100), "D2", connected));
    }

    [Fact]
    public void ExportBuilder_DownscalesLargeCaptureKeepingAspectAndAdjustingScale()
    {
        using var bmp = new SKBitmap(4000, 2000);
        var cap = new Capture(bmp, 2.0, new RectD(0, 0, 2000, 1000), "D1", null, null, DateTimeOffset.UtcNow);
        var shrunk = ExportBuilder.Downscaled(cap, 2000);
        Assert.Equal(2000, shrunk.Image.Width);
        Assert.Equal(1000, shrunk.Image.Height);
        Assert.Equal(1.0, shrunk.Scale, 3);
        shrunk.Image.Dispose();
    }

    [Fact]
    public void SettingsTransfer_RoundTripsAndImportsLegacyMacExport()
    {
        var storeA = new InMemorySettingsStore();
        var sA = new AppSettings(storeA)
        {
            FileFormat = ImageFormat.Pdf,
            AutoCopyToClipboard = true,
            HasCompletedOnboarding = true
        };
        var hkA = new FakeHotkeys();
        hkA.SetCombo(ShortcutAction.CaptureArea, new HotkeyCombo(0x41, HotkeyModifiers.Control | HotkeyModifiers.Shift));

        var json = new SettingsTransfer(sA, hkA).ExportJson();

        var storeB = new InMemorySettingsStore();
        var sB = new AppSettings(storeB);
        var hkB = new FakeHotkeys();
        var summary = new SettingsTransfer(sB, hkB).ImportJson(json);

        Assert.True(summary.IsClean);
        Assert.Equal(ImageFormat.Pdf, sB.FileFormat);
        Assert.True(sB.AutoCopyToClipboard);
        Assert.False(sB.HasCompletedOnboarding); // never imported
        Assert.Equal(new HotkeyCombo(0x41, HotkeyModifiers.Control | HotkeyModifiers.Shift), hkB.GetCombo(ShortcutAction.CaptureArea));

        // Legacy Mac XScreenShot settings export imports cleanly and skips Mac keyCode shortcuts
        const string macJson = """
        {
          "format": "com.dogbew.XScreenShot.settings",
          "formatVersion": 1,
          "settings": { "showInDock": false, "saveSidecar": true, "futureKey": 42 },
          "shortcuts": { "captureArea": { "keyCode": 0, "modifiers": 123 } }
        }
        """;
        var macSummary = new SettingsTransfer(sB, hkB).ImportJson(Encoding.UTF8.GetBytes(macJson));
        Assert.False(sB.ShowInTaskbar);
        Assert.True(sB.SaveSidecar);
        Assert.Contains("futureKey", macSummary.SkippedSettings);
        Assert.Contains("captureArea", macSummary.SkippedShortcuts);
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
