using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using AtlasImage.Core;
using AtlasImage.Hotkeys;
using Xunit;

namespace AtlasImage.Integration.Tests;

/// <summary>
/// Hosts a HotkeyRecorderControl next to a second focusable control in a headless window
/// and records every RecordingStateChanged / ComboChanged invocation.
/// </summary>
internal sealed class RecorderHarness
{
    public Window Window { get; }
    public HotkeyRecorderControl Recorder { get; }
    public TextBox Other { get; }
    public StackPanel Panel { get; }
    public List<bool> States { get; } = new();
    public List<HotkeyCombo?> Combos { get; } = new();

    public RecorderHarness()
    {
        Recorder = new HotkeyRecorderControl(null);
        Other = new TextBox();
        Panel = new StackPanel();
        Panel.Children.Add(Recorder);
        Panel.Children.Add(Other);
        Window = new Window { Content = Panel, Width = 400, Height = 200 };
        Window.Show();
        Recorder.RecordingStateChanged += States.Add;
        Recorder.ComboChanged += Combos.Add;
    }

    public void Click() => Recorder.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    public void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None) =>
        Window.KeyPress(key, modifiers, PhysicalKey.None, null);

    /// <summary>Starts recording and clears the recorded start event.</summary>
    public void StartRecording()
    {
        Click();
        Assert.Equal(new[] { true }, States);
        Assert.True(Recorder.IsFocused);
        States.Clear();
    }
}

public class HotkeyRecorderControlTests
{
    [AvaloniaFact]
    public void HotkeyRecorder_ClickWhileIdle_RaisesTrueOnce()
    {
        var h = new RecorderHarness();

        h.Click();

        Assert.Equal(new[] { true }, h.States);
    }

    [AvaloniaFact]
    public void HotkeyRecorder_ClickWhileRecording_RaisesFalseOnce()
    {
        var h = new RecorderHarness();
        h.StartRecording();

        h.Click();

        Assert.Equal(new[] { false }, h.States);
    }

    [AvaloniaFact]
    public void HotkeyRecorder_FocusMovesAwayWhileRecording_RaisesFalseOnce()
    {
        var h = new RecorderHarness();
        h.StartRecording();

        h.Other.Focus();

        Assert.Equal(new[] { false }, h.States);
    }

    [AvaloniaFact]
    public void HotkeyRecorder_EscWhileRecording_RaisesFalseOnceWithoutComboChanged()
    {
        var h = new RecorderHarness();
        h.StartRecording();

        h.Press(Key.Escape);

        Assert.Equal(new[] { false }, h.States);
        Assert.Empty(h.Combos);
        Assert.Null(h.Recorder.Combo);
    }

    [AvaloniaFact]
    public void HotkeyRecorder_KeyCapturedWhileRecording_RaisesFalseOnceAndComboChangedOnce()
    {
        var h = new RecorderHarness();
        h.StartRecording();

        h.Press(Key.A, RawInputModifiers.Control | RawInputModifiers.Shift);

        var expected = new HotkeyCombo(0x41, HotkeyModifiers.Control | HotkeyModifiers.Shift);
        Assert.Equal(new[] { false }, h.States);
        Assert.Equal(new HotkeyCombo?[] { expected }, h.Combos);
        Assert.Equal(expected, h.Recorder.Combo);
    }

    [AvaloniaFact]
    public void HotkeyRecorder_DetachedWhileRecording_RaisesFalseOnce()
    {
        var h = new RecorderHarness();
        h.StartRecording();

        h.Window.Content = null;

        Assert.Equal(new[] { false }, h.States);
    }

    [AvaloniaFact]
    public void HotkeyRecorder_LostFocusWhileIdle_RaisesNothing()
    {
        var h = new RecorderHarness();
        h.Recorder.Focus();
        Assert.True(h.Recorder.IsFocused);

        h.Other.Focus();

        Assert.False(h.Recorder.IsFocused);
        Assert.Empty(h.States);
    }

    [AvaloniaFact]
    public void HotkeyRecorder_EscWhileIdle_RaisesNothing()
    {
        var h = new RecorderHarness();
        h.Recorder.Focus();

        h.Press(Key.Escape);

        Assert.Empty(h.States);
        Assert.Empty(h.Combos);
    }

    [AvaloniaFact]
    public void HotkeyRecorder_DetachedWhileIdle_RaisesNothing()
    {
        var h = new RecorderHarness();

        h.Window.Content = null;

        Assert.Empty(h.States);
    }

    [AvaloniaFact]
    public void HotkeyRecorder_BareModifierWhileRecording_RaisesNothingAndKeepsRecording()
    {
        var h = new RecorderHarness();
        h.StartRecording();

        h.Press(Key.LeftCtrl, RawInputModifiers.Control);

        Assert.Empty(h.States);
        Assert.Empty(h.Combos);

        // Still recording: the next click ends it.
        h.Click();
        Assert.Equal(new[] { false }, h.States);
    }

    [AvaloniaFact]
    public void HotkeyRecorder_UnmappedKeyWhileRecording_RaisesNothingAndKeepsRecording()
    {
        var h = new RecorderHarness();
        h.StartRecording();
        Assert.Equal(0, HotkeyDefaults.KeyToVirtualKey(Key.Pause));

        h.Press(Key.Pause);

        Assert.Empty(h.States);
        Assert.Empty(h.Combos);

        // Still recording: the next click ends it.
        h.Click();
        Assert.Equal(new[] { false }, h.States);
    }
}
