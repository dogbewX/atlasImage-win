using AtlasImage.Core;
using Xunit;

namespace AtlasImage.Core.Tests;

public sealed class TrayMenuBuilderTests
{
    private static AppSettings CreateSettings() => new(new InMemorySettingsStore());

    private static string? ShortcutText(ShortcutAction action) => $"Key:{action}";

    [Fact]
    public void Build_PlacesHotkeyFailureAndUpdateRowsAtTopWithSeparators()
    {
        var settings = CreateSettings();
        var commands = new FakeCommands();

        var withBoth = TrayMenuBuilder.Build(
            settings,
            commands,
            ShortcutText,
            hasHotkeyFailures: true,
            updateVersion: "1.2.3",
            clipboardHasImage: false);

        Assert.Equal(TrayMenuBuilder.HotkeyFailureTitle, withBoth[0].Title);
        Assert.True(withBoth[0].IsAccent);
        Assert.True(withBoth[1].IsSeparator);

        Assert.Equal("Update Available: 1.2.3…", withBoth[2].Title);
        Assert.True(withBoth[2].IsAccent);
        Assert.True(withBoth[3].IsSeparator);

        Assert.Equal("Capture Area", withBoth[4].Title);

        withBoth[0].Invoke(TrayClickModifiers.None);
        withBoth[2].Invoke(TrayClickModifiers.None);
        Assert.Equal(["ShowSettings", "ShowUpdate"], commands.Calls);

        var withoutEither = TrayMenuBuilder.Build(
            settings,
            commands,
            ShortcutText,
            hasHotkeyFailures: false,
            updateVersion: null,
            clipboardHasImage: false);

        Assert.Equal("Capture Area", withoutEither[0].Title);
    }

    [Fact]
    public void Build_CaptureAfterDelayHasPresetChildrenAndParentUsesCurrentSetting()
    {
        var settings = CreateSettings();
        settings.CaptureDelaySeconds = 8;
        var commands = new FakeCommands();

        var items = TrayMenuBuilder.Build(
            settings,
            commands,
            ShortcutText,
            hasHotkeyFailures: false,
            updateVersion: null,
            clipboardHasImage: false);

        var delay = Assert.Single(items, e => e.Title == "Capture After Delay");
        Assert.Equal("Key:CaptureWithDelay", delay.Shortcut);
        Assert.NotNull(delay.Children);
        Assert.Equal(["3 s", "5 s", "10 s"], delay.Children.Select(c => c.Title).ToArray());

        delay.Invoke(TrayClickModifiers.None);
        Assert.Equal(8, settings.CaptureDelaySeconds);
        Assert.Single(commands.Triggers);
        Assert.Equal((ShortcutAction.CaptureWithDelay, false), commands.Triggers[0]);

        delay.Children[1].Invoke(TrayClickModifiers.None);
        Assert.Equal(5, settings.CaptureDelaySeconds);
        Assert.Equal(2, commands.Triggers.Count);
        Assert.Equal((ShortcutAction.CaptureWithDelay, false), commands.Triggers[1]);
    }

    [Fact]
    public void Build_OpenRecentFiltersMissingFilesAndHandlesClearAndEmptyStates()
    {
        var settings = CreateSettings();
        settings.AddRecentFile(@"C:\x\missing.png");
        settings.AddRecentFile(@"C:\x\a.png");
        var commands = new FakeCommands();

        var items = TrayMenuBuilder.Build(
            settings,
            commands,
            ShortcutText,
            hasHotkeyFailures: false,
            updateVersion: null,
            clipboardHasImage: false,
            fileExists: p => string.Equals(p, @"C:\x\a.png", StringComparison.OrdinalIgnoreCase));

        var openRecent = Assert.Single(items, e => e.Title == "Open Recent");
        Assert.Null(openRecent.Action);
        Assert.NotNull(openRecent.Children);
        Assert.Equal(3, openRecent.Children.Count);

        Assert.Equal("a.png", openRecent.Children[0].Title);
        Assert.True(openRecent.Children[0].Enabled);
        Assert.True(openRecent.Children[1].IsSeparator);
        Assert.Equal("Clear Menu", openRecent.Children[2].Title);
        Assert.True(openRecent.Children[2].Enabled);

        openRecent.Children[0].Invoke(TrayClickModifiers.None);
        Assert.Equal([@"C:\x\a.png"], commands.OpenedRecentFiles);

        openRecent.Children[2].Invoke(TrayClickModifiers.None);
        Assert.Empty(settings.RecentFiles);

        var emptyItems = TrayMenuBuilder.Build(
            settings,
            commands,
            ShortcutText,
            hasHotkeyFailures: false,
            updateVersion: null,
            clipboardHasImage: false,
            fileExists: _ => true);

        var emptyRecent = Assert.Single(emptyItems, e => e.Title == "Open Recent");
        Assert.NotNull(emptyRecent.Children);
        Assert.Equal(3, emptyRecent.Children.Count);
        Assert.Equal("(Empty)", emptyRecent.Children[0].Title);
        Assert.False(emptyRecent.Children[0].Enabled);
        Assert.True(emptyRecent.Children[1].IsSeparator);
        Assert.Equal("Clear Menu", emptyRecent.Children[2].Title);
        Assert.False(emptyRecent.Children[2].Enabled);
    }

    [Fact]
    public void Build_OpenRecentKeepsClearMenuEnabledWhenAllStoredFilesAreMissing()
    {
        var settings = CreateSettings();
        settings.AddRecentFile(@"C:\x\gone.png");
        var commands = new FakeCommands();

        var items = TrayMenuBuilder.Build(
            settings,
            commands,
            ShortcutText,
            hasHotkeyFailures: false,
            updateVersion: null,
            clipboardHasImage: false,
            fileExists: _ => false);

        var openRecent = Assert.Single(items, e => e.Title == "Open Recent");
        Assert.NotNull(openRecent.Children);
        Assert.Equal("(Empty)", openRecent.Children[0].Title);
        Assert.False(openRecent.Children[0].Enabled);
        Assert.True(openRecent.Children[1].IsSeparator);
        Assert.Equal("Clear Menu", openRecent.Children[2].Title);
        Assert.True(openRecent.Children[2].Enabled);
    }

    [Fact]
    public void Build_LastRegionEntriesRespectAvailabilityAndAltModifier()
    {
        var settings = CreateSettings();
        var commands = new FakeCommands();

        var disabledItems = TrayMenuBuilder.Build(
            settings,
            commands,
            ShortcutText,
            hasHotkeyFailures: false,
            updateVersion: null,
            clipboardHasImage: false);

        var disabledLast = Assert.Single(disabledItems, e => e.Title == "Capture Last Region Again");
        var disabledAdjust = Assert.Single(disabledItems, e => e.Title == "Adjust Last Region…");
        Assert.False(disabledLast.Enabled);
        Assert.False(disabledAdjust.Enabled);
        Assert.Null(disabledAdjust.Shortcut);

        settings.LastRegionRect = new RectD(10, 20, 300, 200);

        var enabledItems = TrayMenuBuilder.Build(
            settings,
            commands,
            ShortcutText,
            hasHotkeyFailures: false,
            updateVersion: null,
            clipboardHasImage: false);

        var enabledLast = Assert.Single(enabledItems, e => e.Title == "Capture Last Region Again");
        var enabledAdjust = Assert.Single(enabledItems, e => e.Title == "Adjust Last Region…");
        Assert.True(enabledLast.Enabled);
        Assert.True(enabledAdjust.Enabled);
        Assert.Equal("Key:CaptureLastRegion", enabledLast.Shortcut);

        enabledLast.Invoke(TrayClickModifiers.Alt);
        enabledLast.Invoke(TrayClickModifiers.None);
        enabledAdjust.Invoke(TrayClickModifiers.None);

        Assert.Equal(
            [
                (ShortcutAction.CaptureLastRegion, true),
                (ShortcutAction.CaptureLastRegion, false),
                (ShortcutAction.CaptureLastRegion, true)
            ],
            commands.Triggers);
    }

    [Fact]
    public void Build_ClipboardEnabledStateAndFullOrderAndQuitDanger()
    {
        var settings = CreateSettings();
        var commands = new FakeCommands();

        var withoutClipboard = TrayMenuBuilder.Build(
            settings,
            commands,
            ShortcutText,
            hasHotkeyFailures: false,
            updateVersion: null,
            clipboardHasImage: false);

        var clipDisabled = Assert.Single(withoutClipboard, e => e.Title == "Open Clipboard Image");
        Assert.False(clipDisabled.Enabled);
        Assert.Equal("Key:OpenEditorFromClipboard", clipDisabled.Shortcut);

        var withClipboard = TrayMenuBuilder.Build(
            settings,
            commands,
            ShortcutText,
            hasHotkeyFailures: false,
            updateVersion: null,
            clipboardHasImage: true);

        var clipEnabled = Assert.Single(withClipboard, e => e.Title == "Open Clipboard Image");
        Assert.True(clipEnabled.Enabled);

        var last = withClipboard[^1];
        Assert.Equal("Quit AtlasImage", last.Title);
        Assert.True(last.IsDanger);

        Assert.Equal(
            [
                "Capture Area",
                "Capture Window",
                "Capture Full Screen",
                "Capture All Displays",
                "Capture Last Region Again",
                "Adjust Last Region…",
                "Capture After Delay",
                "---",
                "New Image…",
                "Open Image…",
                "Open Recent",
                "Open Clipboard Image",
                "---",
                "Settings…",
                "Check for Updates…",
                "About AtlasImage",
                "---",
                "Quit AtlasImage"
            ],
            withClipboard.Select(e => e.IsSeparator ? "---" : e.Title).ToArray());

        clipEnabled.Invoke(TrayClickModifiers.None);
        last.Invoke(TrayClickModifiers.None);
        Assert.Equal(["OpenClipboardImage", "Quit"], commands.Calls);
    }

    private sealed class FakeCommands : ITrayMenuCommands
    {
        public List<(ShortcutAction Action, bool Adjust)> Triggers { get; } = [];
        public List<string> OpenedRecentFiles { get; } = [];
        public List<string> Calls { get; } = [];

        public void Trigger(ShortcutAction action, bool adjustLastRegionRequested = false) =>
            Triggers.Add((action, adjustLastRegionRequested));

        public void OpenNewImage() => Calls.Add(nameof(OpenNewImage));
        public void OpenImage() => Calls.Add(nameof(OpenImage));
        public void OpenClipboardImage() => Calls.Add(nameof(OpenClipboardImage));
        public void OpenRecentFile(string path) => OpenedRecentFiles.Add(path);
        public void ShowSettings() => Calls.Add(nameof(ShowSettings));
        public void ShowUpdate() => Calls.Add(nameof(ShowUpdate));
        public void CheckForUpdates() => Calls.Add(nameof(CheckForUpdates));
        public void ShowAbout() => Calls.Add(nameof(ShowAbout));
        public void Quit() => Calls.Add(nameof(Quit));
    }
}
