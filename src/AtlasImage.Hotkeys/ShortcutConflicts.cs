using AtlasImage.Core;

namespace AtlasImage.Hotkeys;

public static class ShortcutConflicts
{
    public const string RegistrationFailureRowMessage = "In use by another app or could not be registered";
    public const string RegistrationFailureMenuLabel = "Some hotkeys could not be registered. Open Settings\u2026";

    /// <summary>Existing conflict warnings, plus a registration-failure message when the assigned combo failed to register.</summary>
    public static IReadOnlyList<string> GetWarnings(
        ShortcutAction action,
        HotkeyCombo? combo,
        Func<ShortcutAction, HotkeyCombo?> lookup,
        HotkeyRegistrationState state)
    {
        var warnings = GetWarnings(action, combo, lookup);
        if (state.Status != HotkeyRegistrationStatus.Failed || combo is not { IsEmpty: false }) return warnings;
        return [.. warnings, RegistrationFailureRowMessage];
    }

    public static IReadOnlyList<string> GetWarnings(
        ShortcutAction action,
        HotkeyCombo? combo,
        Func<ShortcutAction, HotkeyCombo?> lookup)
    {
        if (combo is null || combo.Value.IsEmpty) return [];
        var c = combo.Value;
        var warnings = new List<string>();

        foreach (var other in Enum.GetValues<ShortcutAction>())
        {
            if (other == action) continue;
            if (lookup(other) is { } oc && oc == c)
                warnings.Add($"Also used by {HotkeyDefaults.GetActionTitle(other)}");
        }

        if (GetWindowsReservedReason(c) is { } reserved)
            warnings.Add($"Reserved by Windows ({reserved})");

        return warnings;
    }

    public static string? GetWindowsReservedReason(HotkeyCombo combo)
    {
        var vk = combo.VirtualKey;
        var m = combo.Modifiers;

        // No modifier (except PrintScreen and F1-F12)
        if (m == HotkeyModifiers.None && vk != HotkeyDefaults.VK_SNAPSHOT && vk is < 0x70 or > 0x87)
            return "no modifier key";

        if (m == (HotkeyModifiers.Win | HotkeyModifiers.Shift) && vk == 0x53) return "Snipping Tool";
        if (m == HotkeyModifiers.Win && vk == 0x4C) return "Lock screen";
        if (m == HotkeyModifiers.Win && vk == 0x44) return "Show desktop";
        if (m == HotkeyModifiers.Win && vk == 0x45) return "File Explorer";
        if (m == HotkeyModifiers.Win && vk == 0x52) return "Run dialog";
        if (m == HotkeyModifiers.Alt && vk == 0x09) return "Task switcher";
        if (m == HotkeyModifiers.Alt && vk == 0x73) return "Close window";
        if (m == (HotkeyModifiers.Control | HotkeyModifiers.Alt) && vk == 0x2E) return "Security screen";
        if (m == (HotkeyModifiers.Control | HotkeyModifiers.Shift) && vk == 0x1B) return "Task Manager";
        return null;
    }
}
