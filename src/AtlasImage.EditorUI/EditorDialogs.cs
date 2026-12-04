using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasImage.Destinations;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasImage.EditorUI;

public static class EditorDialogs
{
    public const long MaxNewImagePixels = 16_384L * 16_384L;

    public static async Task<(int Width, int Height, double Scale, Rgba Background)?> ShowNewImageAsync(
        Window? owner, Rgba? secondaryColor)
    {
        var isDark = AtlasTheme.IsDark;
        var wBox = new NumericUpDown { Minimum = 1, Maximum = 16384, Value = SessionViewPrefs.LastNewWidth, Width = 120 };
        var hBox = new NumericUpDown { Minimum = 1, Maximum = 16384, Value = SessionViewPrefs.LastNewHeight, Width = 120 };
        var retinaBox = new CheckBox { Content = "HiDPI (@2x) — doubles pixel density", IsChecked = SessionViewPrefs.LastNewRetina };
        var bgCombo = new ComboBox { Width = 180 };
        bgCombo.Items.Add("White");
        bgCombo.Items.Add("Transparent");
        if (secondaryColor is not null) bgCombo.Items.Add("Colour 2");
        bgCombo.SelectedIndex = 0;

        var errText = new TextBlock
        {
            Foreground = AtlasDesignTokens.Danger.ForTheme(isDark).ToBrush(),
            FontSize = AtlasTypography.MetaSize,
            IsVisible = false
        };

        (int, int, double, Rgba)? result = null;
        var okBtn = new Button
        {
            Content = "Create",
            IsDefault = true,
            Background = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush(),
            Foreground = AtlasDesignTokens.OnAccent.ForTheme(isDark).ToBrush()
        };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };

        var dlg = new Window
        {
            Title = "New Image",
            Width = 360,
            Height = 290,
            CanResize = false,
            WindowStartupLocation = owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Content = new StackPanel
            {
                Margin = new Thickness(AtlasSpacing.S20),
                Spacing = AtlasSpacing.S10,
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "Width (px):", Width = 90, VerticalAlignment = VerticalAlignment.Center }, wBox } },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "Height (px):", Width = 90, VerticalAlignment = VerticalAlignment.Center }, hBox } },
                    retinaBox,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "Background:", Width = 90, VerticalAlignment = VerticalAlignment.Center }, bgCombo } },
                    errText,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { cancelBtn, okBtn } }
                }
            }
        };
        AtlasTheme.ApplyWindowChrome(dlg, isDark);

        cancelBtn.Click += (_, _) => dlg.Close();
        okBtn.Click += (_, _) =>
        {
            int w = (int)(wBox.Value ?? 800);
            int h = (int)(hBox.Value ?? 600);
            double scale = retinaBox.IsChecked == true ? 2.0 : 1.0;
            long pxCount = (long)(w * scale) * (long)(h * scale);
            if (pxCount > MaxNewImagePixels)
            {
                errText.Text = "Too large (exceeds 16,384 × 16,384 pixels).";
                errText.IsVisible = true;
                return;
            }
            SessionViewPrefs.LastNewWidth = w;
            SessionViewPrefs.LastNewHeight = h;
            SessionViewPrefs.LastNewRetina = scale > 1.0;
            var bg = bgCombo.SelectedIndex switch
            {
                1 => Rgba.Clear,
                2 when secondaryColor is { } c2 => c2,
                _ => Rgba.White
            };
            result = ((int)(w * scale), (int)(h * scale), scale, bg);
            dlg.Close();
        };

        if (owner is not null) await dlg.ShowDialog(owner);
        else dlg.Show();
        return result;
    }

    public static async Task<(int Width, int Height)?> ShowResizeAsync(Window owner, int curW, int curH)
    {
        var isDark = AtlasTheme.IsDark;
        bool updating = false;
        double ratio = curW > 0 && curH > 0 ? (double)curW / curH : 1.0;

        var wBox = new NumericUpDown { Minimum = 1, Maximum = 16384, Value = curW, Width = 120 };
        var hBox = new NumericUpDown { Minimum = 1, Maximum = 16384, Value = curH, Width = 120 };
        var lockBox = new CheckBox { Content = "Maintain aspect ratio", IsChecked = true };

        wBox.ValueChanged += (_, _) =>
        {
            if (updating || lockBox.IsChecked != true) return;
            updating = true;
            hBox.Value = Math.Clamp((decimal)Math.Round((double)(wBox.Value ?? 1) / ratio), 1, 16384);
            updating = false;
        };
        hBox.ValueChanged += (_, _) =>
        {
            if (updating || lockBox.IsChecked != true) return;
            updating = true;
            wBox.Value = Math.Clamp((decimal)Math.Round((double)(hBox.Value ?? 1) * ratio), 1, 16384);
            updating = false;
        };

        (int, int)? result = null;
        var okBtn = new Button { Content = "Resize", IsDefault = true, Background = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush(), Foreground = AtlasDesignTokens.OnAccent.ForTheme(isDark).ToBrush() };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };

        var dlg = new Window
        {
            Title = "Resize Image",
            Width = 320,
            Height = 220,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(AtlasSpacing.S20),
                Spacing = AtlasSpacing.S10,
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "Width (px):", Width = 90, VerticalAlignment = VerticalAlignment.Center }, wBox } },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "Height (px):", Width = 90, VerticalAlignment = VerticalAlignment.Center }, hBox } },
                    lockBox,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { cancelBtn, okBtn } }
                }
            }
        };
        AtlasTheme.ApplyWindowChrome(dlg, isDark);
        cancelBtn.Click += (_, _) => dlg.Close();
        okBtn.Click += (_, _) => { result = ((int)(wBox.Value ?? curW), (int)(hBox.Value ?? curH)); dlg.Close(); };

        await dlg.ShowDialog(owner);
        return result;
    }

    public static async Task<(int PadPx, Rgba Fill)?> ShowExpandCanvasAsync(Window owner, int defaultPad, Rgba color2)
    {
        var isDark = AtlasTheme.IsDark;
        var padBox = new NumericUpDown { Minimum = 1, Maximum = 2000, Increment = 5, Value = defaultPad, Width = 120 };
        var bgCombo = new ComboBox { Width = 160 };
        bgCombo.Items.Add("White");
        bgCombo.Items.Add("Colour 2");
        bgCombo.Items.Add("Transparent");
        bgCombo.SelectedIndex = 0;

        (int, Rgba)? result = null;
        var okBtn = new Button { Content = "Expand", IsDefault = true, Background = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush(), Foreground = AtlasDesignTokens.OnAccent.ForTheme(isDark).ToBrush() };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };

        var dlg = new Window
        {
            Title = "Expand Canvas",
            Width = 330,
            Height = 200,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(AtlasSpacing.S20),
                Spacing = AtlasSpacing.S10,
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "Border (px):", Width = 90, VerticalAlignment = VerticalAlignment.Center }, padBox } },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "Fill with:", Width = 90, VerticalAlignment = VerticalAlignment.Center }, bgCombo } },
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { cancelBtn, okBtn } }
                }
            }
        };
        AtlasTheme.ApplyWindowChrome(dlg, isDark);
        cancelBtn.Click += (_, _) => dlg.Close();
        okBtn.Click += (_, _) =>
        {
            var fill = bgCombo.SelectedIndex switch { 1 => color2, 2 => Rgba.Clear, _ => Rgba.White };
            result = ((int)(padBox.Value ?? defaultPad), fill);
            dlg.Close();
        };

        await dlg.ShowDialog(owner);
        return result;
    }

    public static async Task<(double H, double V)?> ShowSkewAsync(Window owner, Document doc, Rgba fill)
    {
        var isDark = AtlasTheme.IsDark;
        var hBox = new NumericUpDown { Minimum = -89, Maximum = 89, Value = 0, Width = 100 };
        var vBox = new NumericUpDown { Minimum = -89, Maximum = 89, Value = 0, Width = 100 };
        var previewImg = new Image { MaxWidth = 280, MaxHeight = 160, Stretch = Stretch.Uniform };

        // Downscale preview source so live preview stays instant
        using var full = Renderer.Render(doc);
        var thumbSrc = full is not null
            ? new Document(new ImageRef(full.Resize(new SkiaSharp.SKImageInfo(Math.Min(260, full.Width), Math.Max(1, (int)(full.Height * Math.Min(1.0, 260.0 / full.Width)))), SkiaSharp.SKFilterQuality.Medium) ?? full, 1.0))
            : doc;

        void UpdatePreview()
        {
            var skewed = DocumentOps.Skew(thumbSrc, (double)(hBox.Value ?? 0), (double)(vBox.Value ?? 0), fill);
            var png = ImageEncoder.EncodePng(skewed.Image.Bitmap, 1.0);
            using var ms = new MemoryStream(png);
            previewImg.Source = new Bitmap(ms);
        }

        hBox.ValueChanged += (_, _) => UpdatePreview();
        vBox.ValueChanged += (_, _) => UpdatePreview();
        UpdatePreview();

        (double, double)? result = null;
        var okBtn = new Button { Content = "Apply Skew", IsDefault = true, Background = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush(), Foreground = AtlasDesignTokens.OnAccent.ForTheme(isDark).ToBrush() };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };

        var dlg = new Window
        {
            Title = "Skew Image",
            Width = 360,
            Height = 350,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(AtlasSpacing.S20),
                Spacing = AtlasSpacing.S10,
                Children =
                {
                    new Border { Background = AtlasDesignTokens.SurfaceMuted.ForTheme(isDark).ToBrush(), CornerRadius = new CornerRadius(6), Height = 170, Child = previewImg },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "Horizontal (°):", Width = 110, VerticalAlignment = VerticalAlignment.Center }, hBox } },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "Vertical (°):", Width = 110, VerticalAlignment = VerticalAlignment.Center }, vBox } },
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancelBtn, okBtn } }
                }
            }
        };
        AtlasTheme.ApplyWindowChrome(dlg, isDark);
        cancelBtn.Click += (_, _) => dlg.Close();
        okBtn.Click += (_, _) => { result = ((double)(hBox.Value ?? 0), (double)(vBox.Value ?? 0)); dlg.Close(); };

        await dlg.ShowDialog(owner);
        return result;
    }

    public static async Task<(bool Confirmed, bool DontAskAgain)> ShowFlattenConfirmAsync(Window owner, string actionName)
    {
        var isDark = AtlasTheme.IsDark;
        var dontAsk = new CheckBox { Content = "Don't ask again in this window" };
        bool confirmed = false;

        var okBtn = new Button { Content = "Flatten & Continue", IsDefault = true, Background = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush(), Foreground = AtlasDesignTokens.OnAccent.ForTheme(isDark).ToBrush() };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };

        var dlg = new Window
        {
            Title = actionName,
            Width = 390,
            Height = 190,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(AtlasSpacing.S20),
                Spacing = AtlasSpacing.S12,
                Children =
                {
                    new TextBlock { Text = $"{actionName} will merge all layers and objects into the image first. You can still Undo this step.", TextWrapping = TextWrapping.Wrap },
                    dontAsk,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancelBtn, okBtn } }
                }
            }
        };
        AtlasTheme.ApplyWindowChrome(dlg, isDark);
        cancelBtn.Click += (_, _) => dlg.Close();
        okBtn.Click += (_, _) => { confirmed = true; dlg.Close(); };

        await dlg.ShowDialog(owner);
        return (confirmed, dontAsk.IsChecked == true);
    }

    public static async Task<(ImageFormat Format, double JpegQuality)?> ShowSaveFormatOptionsAsync(Window owner, ImageFormat initial, double initialQuality)
    {
        var isDark = AtlasTheme.IsDark;
        var formats = Enum.GetValues<ImageFormat>();
        var combo = new ComboBox { Width = 150 };
        foreach (var f in formats) combo.Items.Add(f.ToString().ToUpperInvariant());
        combo.SelectedIndex = Math.Max(0, Array.IndexOf(formats, initial));

        var qRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = initial == ImageFormat.Jpeg };
        var qSlider = new Slider { Minimum = 50, Maximum = 100, Value = Math.Round(initialQuality * 100), Width = 150 };
        var qLbl = new TextBlock { Text = $"{Math.Round(initialQuality * 100)}%", VerticalAlignment = VerticalAlignment.Center };
        qSlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) qLbl.Text = $"{Math.Round(qSlider.Value)}%"; };
        qRow.Children.Add(new TextBlock { Text = "Quality:", VerticalAlignment = VerticalAlignment.Center });
        qRow.Children.Add(qSlider);
        qRow.Children.Add(qLbl);

        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0) qRow.IsVisible = formats[combo.SelectedIndex] == ImageFormat.Jpeg;
        };

        (ImageFormat, double)? result = null;
        var okBtn = new Button { Content = "Choose File…", IsDefault = true, Background = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush(), Foreground = AtlasDesignTokens.OnAccent.ForTheme(isDark).ToBrush() };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };

        var dlg = new Window
        {
            Title = "Save As — Format",
            Width = 340,
            Height = 195,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(AtlasSpacing.S20),
                Spacing = AtlasSpacing.S12,
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new TextBlock { Text = "Format:", Width = 70, VerticalAlignment = VerticalAlignment.Center }, combo } },
                    qRow,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancelBtn, okBtn } }
                }
            }
        };
        AtlasTheme.ApplyWindowChrome(dlg, isDark);
        cancelBtn.Click += (_, _) => dlg.Close();
        okBtn.Click += (_, _) => { result = (formats[Math.Max(0, combo.SelectedIndex)], qSlider.Value / 100.0); dlg.Close(); };

        await dlg.ShowDialog(owner);
        return result;
    }

    public static async Task<bool?> ShowEnlargeCanvasPromptAsync(Window owner, int pastedW, int pastedH, int curW, int curH)
    {
        var isDark = AtlasTheme.IsDark;
        bool? choice = null;
        var enlargeBtn = new Button { Content = "Enlarge Canvas", IsDefault = true, Background = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush(), Foreground = AtlasDesignTokens.OnAccent.ForTheme(isDark).ToBrush() };
        var keepBtn = new Button { Content = "Keep Size" };
        var cancelBtn = new Button { Content = "Cancel", IsCancel = true };

        var dlg = new Window
        {
            Title = "Pasted Image Larger Than Canvas",
            Width = 420,
            Height = 185,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(AtlasSpacing.S20),
                Spacing = AtlasSpacing.S12,
                Children =
                {
                    new TextBlock { Text = $"The pasted image ({pastedW} × {pastedH} px) is larger than the current canvas ({curW} × {curH} px). Enlarge the canvas to fit?", TextWrapping = TextWrapping.Wrap },
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancelBtn, keepBtn, enlargeBtn } }
                }
            }
        };
        AtlasTheme.ApplyWindowChrome(dlg);
        enlargeBtn.Click += (_, _) => { choice = true; dlg.Close(); };
        keepBtn.Click += (_, _) => { choice = false; dlg.Close(); };
        cancelBtn.Click += (_, _) => { choice = null; dlg.Close(); };

        await dlg.ShowDialog(owner);
        return choice;
    }
}
