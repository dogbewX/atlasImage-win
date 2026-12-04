using System.Text.Json;

namespace AtlasImage.Core;

public sealed record SettingsImportSummary(IReadOnlyList<string> SkippedSettings, IReadOnlyList<string> SkippedShortcuts)
{
    public bool IsClean => SkippedSettings.Count == 0 && SkippedShortcuts.Count == 0;
}

/// <summary>
/// Exports and imports settings + hotkeys JSON compatible with AtlasImage Mac/Windows format.
/// Never exports/imports per-machine state (hasCompletedOnboarding, skippedUpdateVersion, lastUpdateCheck, debugMode).
/// </summary>
public sealed class SettingsTransfer
{
    public const string FormatId = "com.dogbew.AtlasImage.settings";
    public const int FormatVersion = 1;

    private static readonly HashSet<string> AcceptedFormats = new(StringComparer.Ordinal)
    {
        FormatId,
        "com.dogbew.ScreenShot.settings",
        "com.dogbew.XScreenShot.settings"
    };

    private readonly AppSettings _settings;
    private readonly IHotkeyService _hotkeys;

    public SettingsTransfer(AppSettings settings, IHotkeyService hotkeys)
    {
        _settings = settings;
        _hotkeys = hotkeys;
    }

    public byte[] ExportJson()
    {
        var shortcuts = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var action in Enum.GetValues<ShortcutAction>())
        {
            var key = ToCamel(action.ToString());
            var combo = _hotkeys.GetCombo(action);
            shortcuts[key] = combo is { IsEmpty: false } c
                ? new Dictionary<string, object> { ["platform"] = "windows", ["virtualKey"] = c.VirtualKey, ["modifiers"] = (int)c.Modifiers }
                : null;
        }

        var root = new SortedDictionary<string, object?>(StringComparer.Ordinal)
        {
            ["appVersion"] = Product.Version,
            ["format"] = FormatId,
            ["formatVersion"] = FormatVersion,
            ["platform"] = "windows",
            ["settings"] = _settings.GetTransferValues(),
            ["shortcuts"] = shortcuts
        };

        return JsonSerializer.SerializeToUtf8Bytes(root, new JsonSerializerOptions { WriteIndented = true });
    }

    public SettingsImportSummary ImportJson(byte[] data)
    {
        using var doc = JsonDocument.Parse(data);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("format", out var fmtEl) ||
            fmtEl.ValueKind != JsonValueKind.String ||
            !AcceptedFormats.Contains(fmtEl.GetString()!))
        {
            throw new InvalidDataException("This file is not an AtlasImage settings export.");
        }

        var skippedSettings = new List<string>();
        if (root.TryGetProperty("settings", out var settingsEl) && settingsEl.ValueKind == JsonValueKind.Object)
        {
            var dict = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var prop in settingsEl.EnumerateObject())
                dict[prop.Name] = prop.Value;
            skippedSettings = _settings.ApplyTransferValues(dict);
        }

        var skippedShortcuts = new List<string>();
        if (root.TryGetProperty("shortcuts", out var shortcutsEl) && shortcutsEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in shortcutsEl.EnumerateObject())
            {
                if (!Enum.TryParse<ShortcutAction>(prop.Name, true, out var action))
                {
                    skippedShortcuts.Add(prop.Name);
                    continue;
                }

                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    _hotkeys.SetCombo(action, null);
                }
                else if (prop.Value.ValueKind == JsonValueKind.Object &&
                         prop.Value.TryGetProperty("virtualKey", out var vk) && vk.TryGetInt32(out var vkVal) &&
                         prop.Value.TryGetProperty("modifiers", out var mod) && mod.TryGetInt32(out var modVal))
                {
                    _hotkeys.SetCombo(action, new HotkeyCombo(vkVal, (HotkeyModifiers)modVal));
                }
                else
                {
                    // Mac keyCode-based shortcuts are skipped cleanly on Windows
                    skippedShortcuts.Add(prop.Name);
                }
            }
        }

        skippedShortcuts.Sort(StringComparer.Ordinal);
        return new SettingsImportSummary(skippedSettings, skippedShortcuts);
    }

    private static string ToCamel(string pascal) =>
        string.IsNullOrEmpty(pascal) ? pascal : char.ToLowerInvariant(pascal[0]) + pascal[1..];
}
