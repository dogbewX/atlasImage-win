using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AtlasImage.Core;
using AtlasKitWin.Controls;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasImage.Destinations;

/// <summary>
/// Keyboard-driven AtlasKit floating destination picker panel with draggable PNG thumbnail.
/// </summary>
public sealed class WindowsDestinationPicker : IDestinationPicker
{
    public Task<(DestinationId Id, bool Remember)?> PickAsync(
        Capture capture,
        IReadOnlyList<IDestination> destinations,
        CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<(DestinationId Id, bool Remember)?>();
        Dispatcher.UIThread.Post(() =>
        {
            var win = new DestinationPickerWindow(capture, destinations);
            win.Closed += (_, _) => tcs.TrySetResult(win.Result);
            win.Show();
            win.Activate();
        });
        if (ct.CanBeCanceled)
            ct.Register(() => Dispatcher.UIThread.Post(() => tcs.TrySetResult(null)));
        return tcs.Task;
    }
}

internal sealed class DestinationPickerWindow : Window
{
    private readonly IReadOnlyList<IDestination> _destinations;
    private readonly CheckBox _rememberBox;
    private readonly Capture _capture;
    private string? _dragTempFile;

    public (DestinationId Id, bool Remember)? Result { get; private set; }

    public DestinationPickerWindow(Capture capture, IReadOnlyList<IDestination> destinations)
    {
        _capture = capture;
        _destinations = destinations;

        Title = "Choose destination";
        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

        var isDark = AtlasTheme.IsSystemDarkMode();
        var surface = AtlasDesignTokens.Surface.ForTheme(isDark).ToBrush();
        var border = AtlasDesignTokens.Border.ForTheme(isDark).ToBrush();
        var ink = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush();
        var muted = AtlasDesignTokens.InkMuted.ForTheme(isDark).ToBrush();

        var rootStack = new StackPanel
        {
            Spacing = AtlasSpacing.S16,
            Margin = new Thickness(AtlasSpacing.S20)
        };

        // Header
        var headerRow = new DockPanel();
        var closeBtn = new Button
        {
            Content = "✕",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = muted,
            Padding = new Thickness(4, 0)
        };
        closeBtn.Click += (_, _) => Close();
        DockPanel.SetDock(closeBtn, Dock.Right);
        headerRow.Children.Add(closeBtn);
        headerRow.Children.Add(new TextBlock
        {
            Text = "Choose destination",
            FontSize = AtlasTypography.HeadlineSize,
            FontWeight = FontWeight.Bold,
            Foreground = ink,
            VerticalAlignment = VerticalAlignment.Center
        });
        rootStack.Children.Add(headerRow);

        // Draggable thumbnail preview
        var thumbBytes = ImageEncoder.EncodePng(capture.Image, capture.Scale);
        using var ms = new MemoryStream(thumbBytes);
        var avaloniaBmp = new Bitmap(ms);

        var thumbImage = new Image
        {
            Source = avaloniaBmp,
            MaxWidth = 340,
            MaxHeight = 180,
            Stretch = Stretch.Uniform
        };
        var thumbWell = new Border
        {
            Background = AtlasDesignTokens.SurfaceMuted.ForTheme(isDark).ToBrush(),
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(AtlasRadius.Md),
            Padding = new Thickness(AtlasSpacing.S8),
            HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = thumbImage
        };
        ToolTip.SetTip(thumbWell, "Drag thumbnail to Explorer or another app as PNG");
        thumbWell.PointerPressed += OnThumbPointerPressed;
        rootStack.Children.Add(thumbWell);

        rootStack.Children.Add(new TextBlock
        {
            Text = $"{capture.Image.Width} × {capture.Image.Height} px · Drag preview to drop as PNG",
            FontFamily = new FontFamily(AtlasTypography.MonoFamily),
            FontSize = AtlasTypography.MonoMetaSize,
            Foreground = muted,
            HorizontalAlignment = HorizontalAlignment.Center
        });

        // Destination tiles grid (3 x 2)
        var tilesWrap = new WrapPanel
        {
            MaxWidth = (AtlasLayout.DestinationTileWidth + AtlasSpacing.S10) * 3,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        foreach (var dest in destinations)
        {
            var keyStr = dest.KeyEquivalent?.ToString().ToUpperInvariant();
            var d = dest;
            var tile = new DestinationTile(d.Title, d.Glyph, keyStr, () => Pick(d.Id), isDark)
            {
                Margin = new Thickness(AtlasSpacing.S4)
            };
            tilesWrap.Children.Add(tile);
        }
        rootStack.Children.Add(tilesWrap);

        // Remember checkbox
        _rememberBox = new CheckBox
        {
            Content = "Always use this destination",
            FontSize = AtlasTypography.CalloutSize,
            Foreground = ink,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        rootStack.Children.Add(_rememberBox);

        Content = new Border
        {
            Background = surface,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(AtlasRadius.Xl),
            Child = rootStack
        };
    }

    private async void OnThumbPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        try
        {
            _dragTempFile ??= ImageEncoder.WriteTemporaryFile(
                new ExportedImage(_capture.Image, _capture.Scale, "AtlasImage", ImageFormat.Png, 0.9));
            var file = await StorageProvider.TryGetFileFromPathAsync(_dragTempFile);
            if (file is null) return;
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateFile(file));
            await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Copy);
        }
        catch { }
    }

    private void Pick(DestinationId id)
    {
        Result = (id, _rememberBox.IsChecked == true);
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            Result = null;
            e.Handled = true;
            Close();
            return;
        }
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Pick(DestinationId.Editor);
            return;
        }

        var ch = KeyToChar(e.Key);
        if (ch is null) return;
        var match = _destinations.FirstOrDefault(d => d.KeyEquivalent.HasValue && char.ToLowerInvariant(d.KeyEquivalent.Value) == ch.Value);
        if (match is not null)
        {
            e.Handled = true;
            Pick(match.Id);
        }
    }

    private static char? KeyToChar(Key k) => k is >= Key.A and <= Key.Z ? (char)('a' + (k - Key.A)) : null;
}
