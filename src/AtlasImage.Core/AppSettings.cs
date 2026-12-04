using System.Text.Json;
using System.Text.Json.Serialization;

namespace AtlasImage.Core;

public interface ISettingsStore
{
    Dictionary<string, JsonElement> Load();
    void Save(Dictionary<string, JsonElement> data);
}

public sealed class InMemorySettingsStore : ISettingsStore
{
    private Dictionary<string, JsonElement> _data = new(StringComparer.Ordinal);

    public Dictionary<string, JsonElement> Load() => new(_data, StringComparer.Ordinal);
    public void Save(Dictionary<string, JsonElement> data) => _data = new(data, StringComparer.Ordinal);
}

public sealed class JsonFileSettingsStore : ISettingsStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Product.Name, "settings.json");

    public JsonFileSettingsStore(string? path = null)
    {
        _path = path ?? DefaultPath;
    }

    public Dictionary<string, JsonElement> Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return new(StringComparer.Ordinal);
            try
            {
                var json = File.ReadAllText(_path);
                return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)
                    ?? new(StringComparer.Ordinal);
            }
            catch
            {
                return new(StringComparer.Ordinal);
            }
        }
    }

    public void Save(Dictionary<string, JsonElement> data)
    {
        lock (_gate)
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _path + ".tmp";
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(tmp, json);
            File.Move(tmp, _path, overwrite: true);
        }
    }
}

/// <summary>
/// Single source of truth for all persisted settings. Every mutation writes immediately.
/// Mirrors Mac AtlasImage's AppSettings 1:1.
/// </summary>
public sealed class AppSettings
{
    public const string AskEveryTime = "ask";

    private readonly ISettingsStore _store;
    private readonly Dictionary<string, JsonElement> _raw;

    public event Action<string>? SettingChanged;

    public static AppSettings Shared { get; } = new(new JsonFileSettingsStore());

    public AppSettings(ISettingsStore store)
    {
        _store = store;
        _raw = _store.Load();

        var rawDest = GetString("defaultDestination");
        if (rawDest is null)
            _defaultDestination = DestinationId.Editor;
        else if (string.Equals(rawDest, AskEveryTime, StringComparison.OrdinalIgnoreCase))
            _defaultDestination = null;
        else if (Enum.TryParse<DestinationId>(rawDest, true, out var d))
            _defaultDestination = d;
        else
            _defaultDestination = null;

        _autoCopyToClipboard = GetBool("autoCopyToClipboard") ?? false;
        _autoSaveToFolder = GetBool("autoSaveToFolder") ?? false;
        _saveFolderPath = GetString("saveFolderPath");
        _filenamePattern = GetString("filenamePattern") ?? "AtlasImage {yyyy-MM-dd} at {HH.mm.ss}";
        _fileFormat = Enum.TryParse<ImageFormat>(GetString("fileFormat"), true, out var fmt) ? fmt : ImageFormat.Png;
        _jpegQuality = Math.Clamp(GetDouble("jpegQuality") ?? 0.9, 0.5, 1.0);
        _startAtLogin = GetBool("startAtLogin") ?? false;
        _showInTaskbar = GetBool("showInTaskbar") ?? true;
        _showTextHints = GetBool("showTextHints") ?? true;
        _autoResizeLarge = GetBool("autoResizeLarge") ?? false;
        _autoResizeMaxPx = Math.Clamp(GetInt("autoResizeMaxPx") ?? 2000, 1000, 8000);
        _expandCanvasPx = Math.Clamp(GetInt("expandCanvasPx") ?? 20, 1, 2000);
        _captureDelaySeconds = Math.Clamp(GetInt("captureDelaySeconds") ?? 0, 0, 60);
        _includeCursor = GetBool("includeCursor") ?? false;
        _includeWindowShadow = GetBool("includeWindowShadow") ?? true;
        _playSound = GetBool("playSound") ?? true;
        _showNotification = GetBool("showNotification") ?? true;
        _lastRegionRect = GetRect("lastRegionRect");
        _lastRegionDisplayId = GetString("lastRegionDisplayID");
        _editorDefaultsJson = GetString("editorDefaultsJSON");
        _recentColorsJson = GetString("recentColorsJSON");
        _hasCompletedOnboarding = GetBool("hasCompletedOnboarding") ?? false;
        _loupeEnabled = GetBool("loupeEnabled") ?? false;
        _saveSidecar = GetBool("saveSidecar") ?? false;
        _bulletsJson = GetString("bulletsJSON");
        _notifyAboutNewVersions = GetBool("notifyAboutNewVersions") ?? true;
        _skippedUpdateVersion = GetString("skippedUpdateVersion");
        _lastUpdateCheck = GetDate("lastUpdateCheck");
        _debugMode = GetBool("debugMode") ?? false;
        _acceptedEulaVersion = GetInt("atlas.eula.acceptedVersion") ?? 0;
        _acceptedEulaDate = GetDate("atlas.eula.acceptedDate");
        _recentFiles = GetStringList("recentFiles");
        _hotkeysJson = GetString("hotkeysJSON");
        _appearance = Enum.TryParse<AppearanceMode>(GetString("appearance"), true, out var appMode) ? appMode : AppearanceMode.System;
    }

    public static string DefaultSaveFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Product.Name);

    public string EffectiveSaveFolder =>
        !string.IsNullOrWhiteSpace(SaveFolderPath) ? SaveFolderPath : DefaultSaveFolder;

    private DestinationId? _defaultDestination;
    public DestinationId? DefaultDestination
    {
        get => _defaultDestination;
        set { _defaultDestination = value; Set("defaultDestination", value?.ToString().ToLowerInvariant() ?? AskEveryTime); }
    }

    private bool _autoCopyToClipboard;
    public bool AutoCopyToClipboard { get => _autoCopyToClipboard; set { _autoCopyToClipboard = value; Set("autoCopyToClipboard", value); } }

    private bool _autoSaveToFolder;
    public bool AutoSaveToFolder { get => _autoSaveToFolder; set { _autoSaveToFolder = value; Set("autoSaveToFolder", value); } }

    private string? _saveFolderPath;
    public string? SaveFolderPath { get => _saveFolderPath; set { _saveFolderPath = value; Set("saveFolderPath", value); } }

    private string _filenamePattern;
    public string FilenamePattern { get => _filenamePattern; set { _filenamePattern = value; Set("filenamePattern", value); } }

    private ImageFormat _fileFormat;
    public ImageFormat FileFormat { get => _fileFormat; set { _fileFormat = value; Set("fileFormat", value.ToString().ToLowerInvariant()); } }

    private double _jpegQuality;
    public double JpegQuality { get => _jpegQuality; set { _jpegQuality = Math.Clamp(value, 0.5, 1.0); Set("jpegQuality", _jpegQuality); } }

    private bool _startAtLogin;
    public bool StartAtLogin { get => _startAtLogin; set { _startAtLogin = value; Set("startAtLogin", value); } }

    private bool _showInTaskbar;
    public bool ShowInTaskbar { get => _showInTaskbar; set { _showInTaskbar = value; Set("showInTaskbar", value); } }

    private bool _showTextHints;
    public bool ShowTextHints { get => _showTextHints; set { _showTextHints = value; Set("showTextHints", value); } }

    private bool _autoResizeLarge;
    public bool AutoResizeLarge { get => _autoResizeLarge; set { _autoResizeLarge = value; Set("autoResizeLarge", value); } }

    private int _autoResizeMaxPx;
    public int AutoResizeMaxPx { get => _autoResizeMaxPx; set { _autoResizeMaxPx = Math.Clamp(value, 1000, 8000); Set("autoResizeMaxPx", _autoResizeMaxPx); } }

    private int _expandCanvasPx;
    public int ExpandCanvasPx { get => _expandCanvasPx; set { _expandCanvasPx = Math.Clamp(value, 1, 2000); Set("expandCanvasPx", _expandCanvasPx); } }

    private int _captureDelaySeconds;
    public int CaptureDelaySeconds { get => _captureDelaySeconds; set { _captureDelaySeconds = Math.Clamp(value, 0, 60); Set("captureDelaySeconds", _captureDelaySeconds); } }

    private bool _includeCursor;
    public bool IncludeCursor { get => _includeCursor; set { _includeCursor = value; Set("includeCursor", value); } }

    private bool _includeWindowShadow;
    public bool IncludeWindowShadow { get => _includeWindowShadow; set { _includeWindowShadow = value; Set("includeWindowShadow", value); } }

    private bool _playSound;
    public bool PlaySound { get => _playSound; set { _playSound = value; Set("playSound", value); } }

    private bool _showNotification;
    public bool ShowNotification { get => _showNotification; set { _showNotification = value; Set("showNotification", value); } }

    private RectD? _lastRegionRect;
    public RectD? LastRegionRect
    {
        get => _lastRegionRect;
        set
        {
            _lastRegionRect = value;
            Set("lastRegionRect", value is { } r ? new[] { r.X, r.Y, r.Width, r.Height } : null);
        }
    }

    private string? _lastRegionDisplayId;
    public string? LastRegionDisplayId { get => _lastRegionDisplayId; set { _lastRegionDisplayId = value; Set("lastRegionDisplayID", value); } }

    private string? _editorDefaultsJson;
    public string? EditorDefaultsJson { get => _editorDefaultsJson; set { _editorDefaultsJson = value; Set("editorDefaultsJSON", value); } }

    private string? _recentColorsJson;
    public string? RecentColorsJson { get => _recentColorsJson; set { _recentColorsJson = value; Set("recentColorsJSON", value); } }

    private bool _hasCompletedOnboarding;
    public bool HasCompletedOnboarding { get => _hasCompletedOnboarding; set { _hasCompletedOnboarding = value; Set("hasCompletedOnboarding", value); } }

    private bool _loupeEnabled;
    public bool LoupeEnabled { get => _loupeEnabled; set { _loupeEnabled = value; Set("loupeEnabled", value); } }

    private bool _saveSidecar;
    public bool SaveSidecar { get => _saveSidecar; set { _saveSidecar = value; Set("saveSidecar", value); } }

    private string? _bulletsJson;
    public string? BulletsJson { get => _bulletsJson; set { _bulletsJson = value; Set("bulletsJSON", value); } }

    private bool _notifyAboutNewVersions;
    public bool NotifyAboutNewVersions { get => _notifyAboutNewVersions; set { _notifyAboutNewVersions = value; Set("notifyAboutNewVersions", value); } }

    private string? _skippedUpdateVersion;
    public string? SkippedUpdateVersion { get => _skippedUpdateVersion; set { _skippedUpdateVersion = value; Set("skippedUpdateVersion", value); } }

    private DateTimeOffset? _lastUpdateCheck;
    public DateTimeOffset? LastUpdateCheck { get => _lastUpdateCheck; set { _lastUpdateCheck = value; Set("lastUpdateCheck", value?.ToString("O")); } }

    private bool _debugMode;
    public bool DebugMode { get => _debugMode; set { _debugMode = value; Set("debugMode", value); } }

    private int _acceptedEulaVersion;
    public int AcceptedEulaVersion { get => _acceptedEulaVersion; set { _acceptedEulaVersion = value; Set("atlas.eula.acceptedVersion", value); } }

    private DateTimeOffset? _acceptedEulaDate;
    public DateTimeOffset? AcceptedEulaDate { get => _acceptedEulaDate; set { _acceptedEulaDate = value; Set("atlas.eula.acceptedDate", value?.ToString("O")); } }

    private List<string> _recentFiles;
    public IReadOnlyList<string> RecentFiles => _recentFiles;

    public void AddRecentFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        _recentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        _recentFiles.Insert(0, path);
        if (_recentFiles.Count > 15) _recentFiles.RemoveRange(15, _recentFiles.Count - 15);
        Set("recentFiles", _recentFiles);
    }

    public void ClearRecentFiles()
    {
        _recentFiles.Clear();
        Set("recentFiles", _recentFiles);
    }

    private string? _hotkeysJson;
    public string? HotkeysJson { get => _hotkeysJson; set { _hotkeysJson = value; Set("hotkeysJSON", value); } }

    private AppearanceMode _appearance;
    public AppearanceMode Appearance { get => _appearance; set { _appearance = value; Set("appearance", value.ToString().ToLowerInvariant()); } }

    public Dictionary<string, object?> GetTransferValues() => new(StringComparer.Ordinal)
    {
        ["defaultDestination"] = DefaultDestination?.ToString().ToLowerInvariant() ?? AskEveryTime,
        ["autoCopyToClipboard"] = AutoCopyToClipboard,
        ["autoSaveToFolder"] = AutoSaveToFolder,
        ["filenamePattern"] = FilenamePattern,
        ["fileFormat"] = FileFormat.ToString().ToLowerInvariant(),
        ["jpegQuality"] = JpegQuality,
        ["startAtLogin"] = StartAtLogin,
        ["showInTaskbar"] = ShowInTaskbar,
        ["showTextHints"] = ShowTextHints,
        ["autoResizeLarge"] = AutoResizeLarge,
        ["autoResizeMaxPx"] = AutoResizeMaxPx,
        ["expandCanvasPx"] = ExpandCanvasPx,
        ["captureDelaySeconds"] = CaptureDelaySeconds,
        ["includeCursor"] = IncludeCursor,
        ["includeWindowShadow"] = IncludeWindowShadow,
        ["playSound"] = PlaySound,
        ["showNotification"] = ShowNotification,
        ["editorDefaultsJSON"] = EditorDefaultsJson,
        ["recentColorsJSON"] = RecentColorsJson,
        ["loupeEnabled"] = LoupeEnabled,
        ["saveSidecar"] = SaveSidecar,
        ["bulletsJSON"] = BulletsJson,
        ["notifyAboutNewVersions"] = NotifyAboutNewVersions,
        ["appearance"] = Appearance.ToString().ToLowerInvariant()
    };

    public List<string> ApplyTransferValues(IReadOnlyDictionary<string, JsonElement> values)
    {
        var skipped = new List<string>();
        foreach (var (key, el) in values)
        {
            switch (key)
            {
                case "defaultDestination" when el.ValueKind == JsonValueKind.String:
                    var s = el.GetString()!;
                    DefaultDestination = string.Equals(s, AskEveryTime, StringComparison.OrdinalIgnoreCase)
                        ? null
                        : Enum.TryParse<DestinationId>(s, true, out var d) ? d : null;
                    break;
                case "autoCopyToClipboard" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    AutoCopyToClipboard = el.GetBoolean(); break;
                case "autoSaveToFolder" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    AutoSaveToFolder = el.GetBoolean(); break;
                case "filenamePattern" when el.ValueKind == JsonValueKind.String:
                    FilenamePattern = el.GetString()!; break;
                case "fileFormat" when el.ValueKind == JsonValueKind.String && Enum.TryParse<ImageFormat>(el.GetString(), true, out var f):
                    FileFormat = f; break;
                case "jpegQuality" when el.ValueKind == JsonValueKind.Number:
                    JpegQuality = el.GetDouble(); break;
                case "startAtLogin" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    StartAtLogin = el.GetBoolean(); break;
                case "showInTaskbar" or "showInDock" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    ShowInTaskbar = el.GetBoolean(); break;
                case "showTextHints" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    ShowTextHints = el.GetBoolean(); break;
                case "autoResizeLarge" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    AutoResizeLarge = el.GetBoolean(); break;
                case "autoResizeMaxPx" when el.ValueKind == JsonValueKind.Number:
                    AutoResizeMaxPx = el.GetInt32(); break;
                case "expandCanvasPx" when el.ValueKind == JsonValueKind.Number:
                    ExpandCanvasPx = el.GetInt32(); break;
                case "captureDelaySeconds" when el.ValueKind == JsonValueKind.Number:
                    CaptureDelaySeconds = el.GetInt32(); break;
                case "includeCursor" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    IncludeCursor = el.GetBoolean(); break;
                case "includeWindowShadow" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    IncludeWindowShadow = el.GetBoolean(); break;
                case "playSound" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    PlaySound = el.GetBoolean(); break;
                case "showNotification" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    ShowNotification = el.GetBoolean(); break;
                case "editorDefaultsJSON" when el.ValueKind is JsonValueKind.String or JsonValueKind.Null:
                    EditorDefaultsJson = el.ValueKind == JsonValueKind.Null ? null : el.GetString(); break;
                case "recentColorsJSON" when el.ValueKind is JsonValueKind.String or JsonValueKind.Null:
                    RecentColorsJson = el.ValueKind == JsonValueKind.Null ? null : el.GetString(); break;
                case "loupeEnabled" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    LoupeEnabled = el.GetBoolean(); break;
                case "saveSidecar" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    SaveSidecar = el.GetBoolean(); break;
                case "bulletsJSON" when el.ValueKind is JsonValueKind.String or JsonValueKind.Null:
                    BulletsJson = el.ValueKind == JsonValueKind.Null ? null : el.GetString(); break;
                case "notifyAboutNewVersions" when el.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    NotifyAboutNewVersions = el.GetBoolean(); break;
                case "appearance" when el.ValueKind == JsonValueKind.String && Enum.TryParse<AppearanceMode>(el.GetString(), true, out var ap):
                    Appearance = ap; break;
                default:
                    skipped.Add(key);
                    break;
            }
        }
        skipped.Sort(StringComparer.Ordinal);
        return skipped;
    }

    private void Set<T>(string key, T value)
    {
        if (value is null)
            _raw.Remove(key);
        else
            _raw[key] = JsonSerializer.SerializeToElement(value);
        _store.Save(_raw);
        SettingChanged?.Invoke(key);
    }

    private string? GetString(string key) =>
        _raw.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private bool? GetBool(string key) =>
        _raw.TryGetValue(key, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False ? el.GetBoolean() : null;

    private int? GetInt(string key) =>
        _raw.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var v) ? v : null;

    private double? GetDouble(string key) =>
        _raw.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.Number ? el.GetDouble() : null;

    private DateTimeOffset? GetDate(string key) =>
        GetString(key) is { } s && DateTimeOffset.TryParse(s, out var dt) ? dt : null;

    private RectD? GetRect(string key)
    {
        if (!_raw.TryGetValue(key, out var el) || el.ValueKind != JsonValueKind.Array || el.GetArrayLength() != 4)
            return null;
        return new RectD(el[0].GetDouble(), el[1].GetDouble(), el[2].GetDouble(), el[3].GetDouble());
    }

    private List<string> GetStringList(string key)
    {
        var list = new List<string>();
        if (_raw.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } s)
                    list.Add(s);
        }
        return list;
    }
}
