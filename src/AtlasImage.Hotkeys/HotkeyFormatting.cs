using Avalonia.Input;
using AtlasImage.Core;

namespace AtlasImage.Hotkeys;

public static class HotkeyDefaults
{
    public const int VK_A = 0x41;
    public const int VK_F = 0x46;
    public const int VK_R = 0x52;
    public const int VK_W = 0x57;
    public const int VK_ESCAPE = 0x1B;
    public const int VK_SNAPSHOT = 0x2C;

    public static HotkeyCombo? GetDefault(ShortcutAction action) => action switch
    {
        ShortcutAction.CaptureArea => new HotkeyCombo(VK_A, HotkeyModifiers.Control | HotkeyModifiers.Shift),
        ShortcutAction.CaptureWindow => new HotkeyCombo(VK_W, HotkeyModifiers.Control | HotkeyModifiers.Shift),
        ShortcutAction.CaptureFullscreen => new HotkeyCombo(VK_F, HotkeyModifiers.Control | HotkeyModifiers.Shift),
        ShortcutAction.CaptureLastRegion => new HotkeyCombo(VK_R, HotkeyModifiers.Control | HotkeyModifiers.Shift),
        ShortcutAction.CaptureWithDelay => null,
        ShortcutAction.OpenEditorFromClipboard => null,
        ShortcutAction.CaptureAllDisplays => null,
        _ => null
    };

    public static string GetActionTitle(ShortcutAction action) => action switch
    {
        ShortcutAction.CaptureArea => "Capture area",
        ShortcutAction.CaptureWindow => "Capture window",
        ShortcutAction.CaptureFullscreen => "Capture full screen",
        ShortcutAction.CaptureLastRegion => "Capture last region again",
        ShortcutAction.CaptureWithDelay => "Capture after delay",
        ShortcutAction.OpenEditorFromClipboard => "Open clipboard image in editor",
        ShortcutAction.CaptureAllDisplays => "Capture all displays",
        _ => action.ToString()
    };

    public static string Format(HotkeyCombo? combo)
    {
        if (combo is null || combo.Value.IsEmpty) return string.Empty;
        var c = combo.Value;
        var parts = new List<string>(5);
        if (c.Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (c.Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (c.Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (c.Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(FormatVirtualKey(c.VirtualKey));
        return string.Join("+", parts);
    }

    public static string FormatVirtualKey(int vk) => vk switch
    {
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        0x2C => "PrtSc",
        0x20 => "Space",
        0x0D => "Enter",
        0x09 => "Tab",
        0x1B => "Esc",
        0x2E => "Del",
        0x2D => "Ins",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PgUp",
        0x22 => "PgDn",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0xBC => ",",
        0xBE => ".",
        0xBF => "/",
        0xBA => ";",
        0xDE => "'",
        0xDB => "[",
        0xDD => "]",
        0xBD => "-",
        0xBB => "=",
        0xC0 => "`",
        0xDC => "\\",
        _ => $"0x{vk:X2}"
    };

    public static int KeyToVirtualKey(Key key) => key switch
    {
        >= Key.A and <= Key.Z => 0x41 + (key - Key.A),
        >= Key.D0 and <= Key.D9 => 0x30 + (key - Key.D0),
        >= Key.F1 and <= Key.F24 => 0x70 + (key - Key.F1),
        Key.Snapshot => 0x2C,
        Key.Space => 0x20,
        Key.Enter => 0x0D,
        Key.Tab => 0x09,
        Key.Delete => 0x2E,
        Key.Insert => 0x2D,
        Key.Home => 0x24,
        Key.End => 0x23,
        Key.PageUp => 0x21,
        Key.PageDown => 0x22,
        Key.Left => 0x25,
        Key.Up => 0x26,
        Key.Right => 0x27,
        Key.Down => 0x28,
        Key.OemComma => 0xBC,
        Key.OemPeriod => 0xBE,
        Key.OemQuestion => 0xBF,
        Key.OemSemicolon => 0xBA,
        Key.OemQuotes => 0xDE,
        Key.OemOpenBrackets => 0xDB,
        Key.OemCloseBrackets => 0xDD,
        Key.OemMinus => 0xBD,
        Key.OemPlus => 0xBB,
        Key.OemTilde => 0xC0,
        Key.OemPipe => 0xDC,
        _ => 0
    };

    public static HotkeyModifiers ToHotkeyModifiers(KeyModifiers mods)
    {
        var result = HotkeyModifiers.None;
        if (mods.HasFlag(KeyModifiers.Control)) result |= HotkeyModifiers.Control;
        if (mods.HasFlag(KeyModifiers.Alt)) result |= HotkeyModifiers.Alt;
        if (mods.HasFlag(KeyModifiers.Shift)) result |= HotkeyModifiers.Shift;
        if (mods.HasFlag(KeyModifiers.Meta)) result |= HotkeyModifiers.Win;
        return result;
    }
}
