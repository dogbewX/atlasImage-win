using SkiaSharp;

namespace AtlasImage.Core;

public static class Product
{
    public const string Name = "AtlasImage";
    public const string Slug = "atlasimage-win";
    public const string LogSubsystem = "com.dogbew.AtlasImage";
    public const string RepoUrl = "https://github.com/dogbewX/atlasImage-win";
    public const string SuiteUrl = "https://github.com/dogbewX/AtlasSuite";
    public const string SidecarExtension = ".screenshot.json";
    public const string Version = "1.1.0";
}

public readonly record struct PointD(double X, double Y)
{
    public static PointD Zero => new(0, 0);
}

public readonly record struct SizeD(double Width, double Height)
{
    public static SizeD Zero => new(0, 0);
}

public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public static RectD Zero => new(0, 0, 0, 0);
    public double Left => Math.Min(X, X + Width);
    public double Top => Math.Min(Y, Y + Height);
    public double Right => Math.Max(X, X + Width);
    public double Bottom => Math.Max(Y, Y + Height);
    public double AbsWidth => Math.Abs(Width);
    public double AbsHeight => Math.Abs(Height);
    public bool IsEmpty => AbsWidth <= 0 || AbsHeight <= 0;

    public RectD Standardized() => new(Left, Top, AbsWidth, AbsHeight);

    public bool Contains(PointD p)
    {
        var r = Standardized();
        return p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;
    }

    public RectD Intersect(RectD other)
    {
        var a = Standardized();
        var b = other.Standardized();
        var x1 = Math.Max(a.X, b.X);
        var y1 = Math.Max(a.Y, b.Y);
        var x2 = Math.Min(a.X + a.Width, b.X + b.Width);
        var y2 = Math.Min(a.Y + a.Height, b.Y + b.Height);
        return x2 > x1 && y2 > y1 ? new RectD(x1, y1, x2 - x1, y2 - y1) : Zero;
    }

    public RectD Union(RectD other)
    {
        if (IsEmpty) return other.Standardized();
        if (other.IsEmpty) return Standardized();
        var a = Standardized();
        var b = other.Standardized();
        var x1 = Math.Min(a.X, b.X);
        var y1 = Math.Min(a.Y, b.Y);
        var x2 = Math.Max(a.X + a.Width, b.X + b.Width);
        var y2 = Math.Max(a.Y + a.Height, b.Y + b.Height);
        return new RectD(x1, y1, x2 - x1, y2 - y1);
    }

    public static RectD Spanning(PointD a, PointD b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
}

public sealed record Capture(
    SKBitmap Image,
    double Scale,
    RectD SourceRect,
    string DisplayId,
    string? WindowTitle,
    string? AppName,
    DateTimeOffset Timestamp);

public enum CaptureMode { Area, Window, Fullscreen, LastRegion }

public sealed record CapturableWindow(
    nint Handle,
    RectD Frame,
    string? Title,
    string? AppName,
    int ProcessId,
    string DisplayId);

public abstract record CaptureSelection
{
    public sealed record FullDisplay(string DisplayId) : CaptureSelection;
    public sealed record Area(RectD Rect, string DisplayId) : CaptureSelection;
    public sealed record Window(CapturableWindow Target) : CaptureSelection;
    public sealed record AllDisplays : CaptureSelection;
}

public readonly record struct CaptureOptions(bool IncludeCursor, bool IncludeWindowShadow);

public enum CaptureErrorKind { PermissionDenied, NothingToCapture, Cancelled, Underlying }

public sealed class CaptureException : Exception
{
    public CaptureErrorKind Kind { get; }

    public CaptureException(CaptureErrorKind kind, string? message = null)
        : base(message ?? kind.ToString())
    {
        Kind = kind;
    }
}

public interface IScreenCapturer
{
    bool HasPermission();
    Task<IReadOnlyList<CapturableWindow>> GetCapturableWindowsAsync(CancellationToken ct = default);
    Task<Capture> CaptureAsync(CaptureSelection selection, CaptureOptions options, CancellationToken ct = default);
    IReadOnlyList<(string DisplayId, RectD Bounds, double Scale, bool IsPrimary)> GetDisplays();
    PointD GetCursorPosition();
}

public interface ISelectionOverlay
{
    Task<CaptureSelection?> PickAreaAsync(RectD? initial = null, CancellationToken ct = default);
    Task<CaptureSelection?> PickWindowAsync(IReadOnlyList<CapturableWindow> windows, CancellationToken ct = default);
}

public enum ShortcutAction
{
    CaptureArea,
    CaptureWindow,
    CaptureFullscreen,
    CaptureLastRegion,
    CaptureWithDelay,
    OpenEditorFromClipboard,
    CaptureAllDisplays
}

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8
}

public readonly record struct HotkeyCombo(int VirtualKey, HotkeyModifiers Modifiers)
{
    public bool IsEmpty => VirtualKey == 0;
}

public interface IHotkeyService
{
    event Action<ShortcutAction>? ActionTriggered;
    HotkeyCombo? GetCombo(ShortcutAction action);
    void SetCombo(ShortcutAction action, HotkeyCombo? combo);
    string? GetDisplayString(ShortcutAction action);
    void ResetToDefault(ShortcutAction action);
    void ResetAllToDefaults();
    bool IsAltCurrentlyHeld();

    /// <summary>Raised after a registration pass changed at least one action's state.</summary>
    event Action? RegistrationStateChanged { add { } remove { } }

    HotkeyRegistrationState GetRegistrationState(ShortcutAction action) =>
        GetCombo(action) is { IsEmpty: false }
            ? new HotkeyRegistrationState(HotkeyRegistrationStatus.Registered)
            : new HotkeyRegistrationState(HotkeyRegistrationStatus.Unassigned);

    bool HasRegistrationFailures => false;

    /// <summary>Temporarily unregisters all global action hotkeys (e.g. while recording a new shortcut).</summary>
    void Suspend(string reason) { }

    /// <summary>Re-registers global action hotkeys after <see cref="Suspend"/>.</summary>
    void Resume(string reason) { }
}

public enum HotkeyRegistrationStatus
{
    Unassigned,
    Registered,
    Suspended,
    Failed
}

public readonly record struct HotkeyRegistrationState(HotkeyRegistrationStatus Status, int Win32Error = 0);

public enum ImageFormat
{
    Png,
    Jpeg,
    Heic,
    Tiff,
    Gif,
    Bmp,
    Pdf
}

public enum AppearanceMode
{
    System,
    Dark,
    Light
}

public sealed record ExportedImage(
    SKBitmap Image,
    double Scale,
    string SuggestedFilename,
    ImageFormat Format,
    double JpegQuality);

public enum DestinationId
{
    Editor,
    Clipboard,
    File,
    Mail,
    Share,
    Print
}

public sealed record DestinationResult(bool Cancelled, string? Message = null, string? FilePath = null)
{
    public static DestinationResult Done(string? message = null, string? filePath = null) => new(false, message, filePath);
    public static DestinationResult Cancel() => new(true);
}

public interface IDestination
{
    DestinationId Id { get; }
    string Title { get; }
    string Glyph { get; }
    char? KeyEquivalent { get; }
    Task<DestinationResult> PerformAsync(ExportedImage export, CancellationToken ct = default);
}

public interface IEditorLauncher
{
    void Open(Capture capture);
    void Open(SKBitmap image, double scale, string? sourcePath = null);
    void OpenFile(string filePath);
    void OpenNewBlank(int width = 0, int height = 0);
    bool OpenFromClipboard();
}

public interface IDestinationPicker
{
    Task<(DestinationId Id, bool Remember)?> PickAsync(Capture capture, IReadOnlyList<IDestination> destinations, CancellationToken ct = default);
}

public interface INotifier
{
    void Notify(string title, string body, string? revealFilePath = null);
    void PlayCaptureSound();
    void PlayTickSound();
}

public sealed class Services
{
    public required AppSettings Settings { get; init; }
    public required IScreenCapturer Capturer { get; init; }
    public required ISelectionOverlay Overlay { get; init; }
    public required IHotkeyService Hotkeys { get; init; }
    public required IReadOnlyList<IDestination> Destinations { get; init; }
    public required IDestinationPicker Picker { get; init; }
    public required IEditorLauncher Editor { get; init; }
    public required INotifier Notifier { get; init; }
}
