namespace AtlasImage.Core;

[Flags]
public enum TrayClickModifiers
{
    None = 0,
    Alt = 1,
    Shift = 2,
    Control = 4
}

public sealed record TrayMenuEntry(
    string Title,
    string? Shortcut,
    Action? Action,
    bool Enabled = true,
    bool IsSeparator = false,
    bool IsDanger = false,
    bool IsAccent = false,
    IReadOnlyList<TrayMenuEntry>? Children = null,
    Action<TrayClickModifiers>? ActionWithModifiers = null)
{
    public void Invoke(TrayClickModifiers mods = TrayClickModifiers.None)
    {
        if (ActionWithModifiers is not null)
            ActionWithModifiers(mods);
        else
            Action?.Invoke();
    }
}

public interface ITrayMenuCommands
{
    void Trigger(ShortcutAction action, bool adjustLastRegionRequested = false);
    void OpenNewImage();
    void OpenImage();
    void OpenClipboardImage();
    void OpenRecentFile(string path);
    void ShowSettings();
    void ShowUpdate();
    void CheckForUpdates();
    void ShowAbout();
    void Quit();
}

public static class TrayMenuBuilder
{
    public const string HotkeyFailureTitle = "Some hotkeys could not be registered. Open Settings…";
    public static readonly int[] DelayPresets = [3, 5, 10];

    public static IReadOnlyList<TrayMenuEntry> Build(
        AppSettings settings,
        ITrayMenuCommands commands,
        Func<ShortcutAction, string?> shortcutDisplay,
        bool hasHotkeyFailures,
        string? updateVersion,
        bool clipboardHasImage,
        Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(shortcutDisplay);

        var exists = fileExists ?? File.Exists;
        var items = new List<TrayMenuEntry>();

        static TrayMenuEntry Separator() => new("", null, null, Enabled: true, IsSeparator: true);

        if (hasHotkeyFailures)
        {
            items.Add(new TrayMenuEntry(HotkeyFailureTitle, null, commands.ShowSettings, IsAccent: true));
            items.Add(Separator());
        }

        if (!string.IsNullOrWhiteSpace(updateVersion))
        {
            items.Add(new TrayMenuEntry($"Update Available: {updateVersion}…", null, commands.ShowUpdate, IsAccent: true));
            items.Add(Separator());
        }

        items.Add(new TrayMenuEntry("Capture Area", shortcutDisplay(ShortcutAction.CaptureArea), () => commands.Trigger(ShortcutAction.CaptureArea)));
        items.Add(new TrayMenuEntry("Capture Window", shortcutDisplay(ShortcutAction.CaptureWindow), () => commands.Trigger(ShortcutAction.CaptureWindow)));
        items.Add(new TrayMenuEntry("Capture Full Screen", shortcutDisplay(ShortcutAction.CaptureFullscreen), () => commands.Trigger(ShortcutAction.CaptureFullscreen)));
        items.Add(new TrayMenuEntry("Capture All Displays", shortcutDisplay(ShortcutAction.CaptureAllDisplays), () => commands.Trigger(ShortcutAction.CaptureAllDisplays)));

        bool hasLastRegion = settings.LastRegionRect is not null;
        items.Add(new TrayMenuEntry(
            "Capture Last Region Again",
            shortcutDisplay(ShortcutAction.CaptureLastRegion),
            () => commands.Trigger(ShortcutAction.CaptureLastRegion),
            Enabled: hasLastRegion,
            ActionWithModifiers: mods => commands.Trigger(
                ShortcutAction.CaptureLastRegion,
                adjustLastRegionRequested: (mods & TrayClickModifiers.Alt) != 0)));

        items.Add(new TrayMenuEntry(
            "Adjust Last Region…",
            null,
            () => commands.Trigger(ShortcutAction.CaptureLastRegion, adjustLastRegionRequested: true),
            Enabled: hasLastRegion));

        var delayChildren = new List<TrayMenuEntry>(DelayPresets.Length);
        foreach (var seconds in DelayPresets)
        {
            var secs = seconds;
            delayChildren.Add(new TrayMenuEntry(
                $"{secs} s",
                null,
                () =>
                {
                    settings.CaptureDelaySeconds = secs;
                    commands.Trigger(ShortcutAction.CaptureWithDelay);
                }));
        }

        items.Add(new TrayMenuEntry(
            "Capture After Delay",
            shortcutDisplay(ShortcutAction.CaptureWithDelay),
            () => commands.Trigger(ShortcutAction.CaptureWithDelay),
            Children: delayChildren));

        items.Add(Separator());

        items.Add(new TrayMenuEntry("New Image…", null, commands.OpenNewImage));
        items.Add(new TrayMenuEntry("Open Image…", null, commands.OpenImage));

        var recentChildren = new List<TrayMenuEntry>();
        foreach (var path in settings.RecentFiles)
        {
            if (!exists(path)) continue;
            var filePath = path;
            var fileName = Path.GetFileName(filePath);
            recentChildren.Add(new TrayMenuEntry(
                string.IsNullOrEmpty(fileName) ? filePath : fileName,
                null,
                () => commands.OpenRecentFile(filePath)));
        }

        if (recentChildren.Count == 0)
            recentChildren.Add(new TrayMenuEntry("(Empty)", null, null, Enabled: false));

        recentChildren.Add(Separator());
        recentChildren.Add(new TrayMenuEntry(
            "Clear Menu",
            null,
            settings.ClearRecentFiles,
            Enabled: settings.RecentFiles.Count > 0));

        items.Add(new TrayMenuEntry("Open Recent", null, null, Children: recentChildren));

        items.Add(new TrayMenuEntry(
            "Open Clipboard Image",
            shortcutDisplay(ShortcutAction.OpenEditorFromClipboard),
            commands.OpenClipboardImage,
            Enabled: clipboardHasImage));

        items.Add(Separator());
        items.Add(new TrayMenuEntry("Settings…", null, commands.ShowSettings));
        items.Add(new TrayMenuEntry("Check for Updates…", null, commands.CheckForUpdates));
        items.Add(new TrayMenuEntry("About AtlasImage", null, commands.ShowAbout));
        items.Add(Separator());
        items.Add(new TrayMenuEntry("Quit AtlasImage", null, commands.Quit, IsDanger: true));

        return items;
    }
}

public static class TrayMenuLayout
{
    public static PointD PlaceSubmenu(
        RectD parentPopup,
        RectD parentRow,
        double submenuWidth,
        double submenuHeight,
        RectD workArea,
        double pad = 10)
    {
        var rightCandidate = parentPopup.Right;
        double x = rightCandidate + submenuWidth <= workArea.Right - pad
            ? rightCandidate
            : parentPopup.Left - submenuWidth;

        double y = parentRow.Top;

        double minX = workArea.Left + pad;
        double maxX = Math.Max(minX, workArea.Right - pad - submenuWidth);
        double minY = workArea.Top + pad;
        double maxY = Math.Max(minY, workArea.Bottom - pad - submenuHeight);

        x = Math.Clamp(x, minX, maxX);
        y = Math.Clamp(y, minY, maxY);
        return new PointD(x, y);
    }
}
