using AtlasImage.Core;

namespace AtlasImage.Hotkeys;

public static class ShortcutConflicts
{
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
