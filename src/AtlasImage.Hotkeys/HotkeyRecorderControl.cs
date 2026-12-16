using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AtlasImage.Core;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasImage.Hotkeys;

/// <summary>
/// Interactive shortcut recorder button: click to record a new HotkeyCombo, Esc cancels recording.
/// </summary>
public sealed class HotkeyRecorderControl : Button
{
    private readonly bool _isDark;
    private readonly TextBlock _label;
    private HotkeyCombo? _combo;
    private bool _recording;

    public event Action<HotkeyCombo?>? ComboChanged;

    /// <summary>Raised once per real transition of the recording state (true = started, false = ended).</summary>
    public event Action<bool>? RecordingStateChanged;

    public HotkeyCombo? Combo
    {
        get => _combo;
        set
        {
            _combo = value;
            UpdateVisual();
        }
    }

    public HotkeyRecorderControl(HotkeyCombo? initial)
    {
        _isDark = AtlasTheme.IsDark;
        _combo = initial;
        MinWidth = 148;
        Height = 28;
        Padding = new Thickness(AtlasSpacing.S8, AtlasSpacing.S2);
        CornerRadius = new CornerRadius(AtlasRadius.Sm);
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        BorderThickness = new Thickness(1);

        _label = new TextBlock
        {
            FontFamily = new FontFamily(AtlasTypography.MonoFamily),
            FontSize = AtlasTypography.MetaSize,
            FontWeight = FontWeight.SemiBold
        };
        Content = _label;

        Click += (_, _) =>
        {
            SetRecording(!_recording);
            if (_recording) Focus();
        };

        LostFocus += (_, _) =>
        {
            SetRecording(false);
        };

        UpdateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!_recording)
        {
            base.OnKeyDown(e);
            return;
        }

        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            SetRecording(false);
            return;
        }

        // Ignore bare modifier presses
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        var vk = HotkeyDefaults.KeyToVirtualKey(e.Key);
        if (vk == 0) return;

        var mods = HotkeyDefaults.ToHotkeyModifiers(e.KeyModifiers);
        _combo = new HotkeyCombo(vk, mods);
        SetRecording(false);
        ComboChanged?.Invoke(_combo);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        SetRecording(false);
        base.OnDetachedFromVisualTree(e);
    }

    private void SetRecording(bool recording)
    {
        if (_recording == recording)
        {
            UpdateVisual();
            return;
        }
        _recording = recording;
        UpdateVisual();
        RecordingStateChanged?.Invoke(recording);
    }

    private void UpdateVisual()
    {
        var accent = AtlasDesignTokens.Accent.ForTheme(_isDark).ToBrush();
        var border = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush();
        var control = AtlasDesignTokens.Control.ForTheme(_isDark).ToBrush();
        var ink = AtlasDesignTokens.Ink.ForTheme(_isDark).ToBrush();
        var muted = AtlasDesignTokens.InkMuted.ForTheme(_isDark).ToBrush();

        Background = control;
        BorderBrush = _recording ? accent : border;
        if (_recording)
        {
            _label.Text = "Press shortcut…";
            _label.Foreground = accent;
        }
        else if (_combo is { IsEmpty: false } c)
        {
            _label.Text = HotkeyDefaults.Format(c);
            _label.Foreground = ink;
        }
        else
        {
            _label.Text = "Record shortcut";
            _label.Foreground = muted;
        }
    }
}
