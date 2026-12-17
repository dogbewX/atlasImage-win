using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasImage.EditorUI;

/// <summary>
/// AtlasKit 276px trailing Inspector containing LayersPanel, contextual tool/object controls,
/// and the 12-swatch + 8-recent ColorPalette.
/// </summary>
public sealed class InspectorPanel : Border
{
    private readonly EditorState _state;
    private bool _isDark;
    private readonly StackPanel _layersList;
    private readonly Slider _layerOpacitySlider;
    private readonly TextBlock _layerOpacityLabel;
    private readonly StackPanel _toolControlsHost;
    private readonly WrapPanel _recentSwatches;
    private readonly TextBox _customHexBox;
    private bool _suppressEvents;

    public InspectorPanel(EditorState state)
    {
        _state = state;
        _isDark = AtlasTheme.IsDark;

        Width = AtlasLayout.InspectorWidth;
        ApplyThemeBrushes();
        AtlasTheme.ThemeChanged += dark =>
        {
            _isDark = dark;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                ApplyThemeBrushes();
                Refresh();
            });
        };

        var root = new StackPanel
        {
            Margin = new Thickness(AtlasSpacing.S12),
            Spacing = AtlasSpacing.S12
        };

        // --- LAYERS SECTION ---
        var layersHeader = new DockPanel();
        var addLayerBtn = SmallIconButton("+", "New Layer (Ctrl+Shift+N)", () => _state.Commit(DocumentOps.AddLayer(_state.Document)));
        var delLayerBtn = SmallIconButton("−", "Delete Active Layer", () => _state.Commit(DocumentOps.DeleteLayer(_state.Document, _state.Document.ActiveLayerId)));
        var layerBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        layerBtns.Children.Add(addLayerBtn);
        layerBtns.Children.Add(delLayerBtn);
        DockPanel.SetDock(layerBtns, Dock.Right);
        layersHeader.Children.Add(layerBtns);
        layersHeader.Children.Add(SectionTitle("LAYERS"));
        root.Children.Add(layersHeader);

        _layersList = new StackPanel { Spacing = 3 };
        root.Children.Add(_layersList);

        var layerOpRow = new DockPanel();
        _layerOpacityLabel = new TextBlock
        {
            Text = "100%",
            FontFamily = new FontFamily(AtlasTypography.MonoFamily),
            FontSize = AtlasTypography.MonoMetaSize,
            Foreground = MutedBrush(),
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(_layerOpacityLabel, Dock.Right);
        layerOpRow.Children.Add(_layerOpacityLabel);
        layerOpRow.Children.Add(new TextBlock { Text = "Layer opacity", FontSize = AtlasTypography.MetaSize, Foreground = MutedBrush(), VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(layerOpRow);

        _layerOpacitySlider = new Slider { Minimum = 0, Maximum = 100, Value = 100 };
        _layerOpacitySlider.PropertyChanged += (_, e) =>
        {
            if (_suppressEvents || e.Property != Slider.ValueProperty) return;
            var pct = Math.Round(_layerOpacitySlider.Value);
            _layerOpacityLabel.Text = $"{pct}%";
            _state.ReplaceDocumentWithoutUndo(DocumentOps.SetLayerOpacity(_state.Document, _state.Document.ActiveLayerId, pct / 100.0));
        };
        _layerOpacitySlider.PointerPressed += (_, _) => _state.PushUndoCheckpoint();
        root.Children.Add(_layerOpacitySlider);

        root.Children.Add(Divider());

        // --- CONTEXTUAL TOOL / STYLE CONTROLS ---
        root.Children.Add(SectionTitle("STYLE & TOOL"));
        _toolControlsHost = new StackPanel { Spacing = AtlasSpacing.S8 };
        root.Children.Add(_toolControlsHost);

        root.Children.Add(Divider());

        // --- COLOR PALETTE (12 AtlasKit swatches + 8 recent) ---
        root.Children.Add(SectionTitle("PALETTE  (Click=C1 · Right=C2 · Alt=Fill)"));
        var swatchGrid = new WrapPanel { MaxWidth = 246 };
        foreach (var (name, rgb) in AtlasDesignTokens.AnnotationSwatches)
        {
            var rgba = new Rgba(rgb.R / 255.0, rgb.G / 255.0, rgb.B / 255.0, 1.0);
            swatchGrid.Children.Add(MakeSwatch(name, rgba));
        }
        root.Children.Add(swatchGrid);

        _recentSwatches = new WrapPanel { MaxWidth = 246 };
        root.Children.Add(_recentSwatches);

        var customRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        _customHexBox = new TextBox { Watermark = "#RRGGBB", Width = 84, FontSize = AtlasTypography.MetaSize, FontFamily = new FontFamily(AtlasTypography.MonoFamily) };
        var applyC1 = new Button { Content = "C1", FontSize = AtlasTypography.MetaSize, Padding = new Thickness(6, 2) };
        applyC1.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(_customHexBox.Text)) _state.SetColor1(Rgba.FromHex(_customHexBox.Text)); };
        var applyC2 = new Button { Content = "C2", FontSize = AtlasTypography.MetaSize, Padding = new Thickness(6, 2) };
        applyC2.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(_customHexBox.Text)) _state.SetColor2(Rgba.FromHex(_customHexBox.Text)); };
        var clearC2 = new Button { Content = "Clear C2", FontSize = AtlasTypography.MetaSize, Padding = new Thickness(6, 2) };
        clearC2.Click += (_, _) => _state.SetColor2(Rgba.Clear, addRecent: false);
        customRow.Children.Add(_customHexBox);
        customRow.Children.Add(applyC1);
        customRow.Children.Add(applyC2);
        var pickerBtn = new Button { Content = "…", FontSize = AtlasTypography.MetaSize, Padding = new Thickness(6, 2) };
        ToolTip.SetTip(pickerBtn, "Colour picker…");
        pickerBtn.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            var result = await EditorDialogs.ShowColorPickerAsync(owner, _state.Color1, targetColor2: false);
            if (result is not { } r) return;
            if (r.ApplyToColor2) _state.SetColor2(r.Color);
            else _state.SetColor1(r.Color);
        };
        customRow.Children.Add(clearC2);
        customRow.Children.Add(pickerBtn);
        root.Children.Add(customRow);

        Child = new ScrollViewer { Content = root };

        _state.StateChanged += Refresh;
        Refresh();
    }

    private void ApplyThemeBrushes()
    {
        Background = AtlasDesignTokens.Chrome.ForTheme(_isDark).ToBrush();
        BorderBrush = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush();
        BorderThickness = new Thickness(1, 0, 0, 0);
    }

    public void Refresh()
    {
        _suppressEvents = true;
        try
        {
            RebuildLayersList();
            RebuildToolControls();
            RebuildRecentSwatches();
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void RebuildLayersList()
    {
        _layersList.Children.Clear();
        var doc = _state.Document;
        var active = doc.ActiveLayer;
        if (active is not null)
        {
            var pct = Math.Round(active.Opacity * 100);
            _layerOpacitySlider.Value = pct;
            _layerOpacityLabel.Text = $"{pct}%";
        }

        // Top-most layer first
        for (int i = doc.Layers.Count - 1; i >= 0; i--)
        {
            var layer = doc.Layers[i];
            int idx = i;
            bool isActive = layer.Id == doc.ActiveLayerId;

            var row = new Border
            {
                CornerRadius = new CornerRadius(AtlasRadius.Sm),
                Padding = new Thickness(6, 4),
                Background = isActive
                    ? new SolidColorBrush(AtlasDesignTokens.Accent.ForTheme(_isDark).ToAvaloniaColor(), AtlasOpacity.RowActive)
                    : AtlasDesignTokens.Control.ForTheme(_isDark).ToBrush()
            };

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto") };

            var eyeBtn = TinyToggle(layer.IsVisible ? "👁" : "◌", "Show / Hide layer", () =>
                _state.Commit(DocumentOps.SetLayerVisibility(_state.Document, layer.Id, !layer.IsVisible)));
            var lockBtn = TinyToggle(layer.IsLocked ? "🔒" : "🔓", "Lock / Unlock layer", () =>
                _state.Commit(DocumentOps.SetLayerLocked(_state.Document, layer.Id, !layer.IsLocked)));

            var nameBox = new TextBlock
            {
                Text = layer.Name,
                FontSize = AtlasTypography.CalloutSize,
                FontWeight = isActive ? FontWeight.SemiBold : FontWeight.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            nameBox.PointerPressed += (_, e) =>
            {
                if (e.ClickCount >= 2)
                {
                    PromptRenameLayer(layer);
                }
                else
                {
                    _state.ReplaceDocumentWithoutUndo(_state.Document with { ActiveLayerId = layer.Id });
                }
            };

            var upBtn = TinyToggle("↑", "Move layer up", () =>
                _state.Commit(DocumentOps.ReorderLayer(_state.Document, layer.Id, idx + 1)));
            upBtn.IsEnabled = idx < doc.Layers.Count - 1;

            var dnBtn = TinyToggle("↓", "Move layer down", () =>
                _state.Commit(DocumentOps.ReorderLayer(_state.Document, layer.Id, idx - 1)));
            dnBtn.IsEnabled = idx > 0;

            Grid.SetColumn(eyeBtn, 0);
            Grid.SetColumn(lockBtn, 1);
            Grid.SetColumn(nameBox, 2);
            Grid.SetColumn(upBtn, 3);
            Grid.SetColumn(dnBtn, 4);
            grid.Children.Add(eyeBtn);
            grid.Children.Add(lockBtn);
            grid.Children.Add(nameBox);
            grid.Children.Add(upBtn);
            grid.Children.Add(dnBtn);

            row.Child = grid;
            _layersList.Children.Add(row);
        }

        // Fixed Background row
        _layersList.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(AtlasRadius.Sm),
            Padding = new Thickness(8, 4),
            Background = AtlasDesignTokens.SurfaceMuted.ForTheme(_isDark).ToBrush(),
            Child = new TextBlock { Text = "Background (Screenshot)", FontSize = AtlasTypography.MetaSize, Foreground = MutedBrush() }
        });
    }

    private void PromptRenameLayer(Layer layer)
    {
        var box = new TextBox { Text = layer.Name, MinWidth = 220 };
        var ok = new Button { Content = "Rename", IsDefault = true };
        var dlg = new Window
        {
            Title = "Rename Layer",
            Width = 300,
            Height = 130,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 10,
                Children = { box, ok }
            }
        };
        AtlasTheme.ApplyWindowChrome(dlg, _isDark);
        ok.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(box.Text))
                _state.Commit(DocumentOps.RenameLayer(_state.Document, layer.Id, box.Text));
            dlg.Close();
        };
        if (TopLevel.GetTopLevel(this) is Window owner) dlg.ShowDialog(owner);
        else dlg.Show();
    }

    private void RebuildToolControls()
    {
        _toolControlsHost.Children.Clear();
        var tool = _state.ActiveTool;

        // Brush kind selector when Brush is active
        if (tool == EditorTool.Brush)
        {
            var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            BrushKind[] kinds = [BrushKind.Brush, BrushKind.Marker, BrushKind.Calligraphy, BrushKind.Airbrush];
            foreach (var k in kinds) combo.Items.Add(k.ToString());
            combo.SelectedIndex = Math.Max(0, Array.IndexOf(kinds, _state.ActiveBrush));
            combo.SelectionChanged += (_, _) =>
            {
                if (_suppressEvents || combo.SelectedIndex < 0) return;
                _state.ActiveBrush = kinds[combo.SelectedIndex];
                _state.NotifyChanged();
            };
            _toolControlsHost.Children.Add(LabelRow("Brush kind", combo));
        }

        // Shape gallery + Outline/Fill when Shape is active
        if (tool == EditorTool.Shape)
        {
            ShapeKind[] gallery =
            [
                ShapeKind.RoundedRect, ShapeKind.Triangle, ShapeKind.RightTriangle,
                ShapeKind.Diamond, ShapeKind.Pentagon, ShapeKind.Hexagon, ShapeKind.Star, ShapeKind.Callout
            ];
            var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var s in gallery) combo.Items.Add(s.ToString());
            combo.SelectedIndex = Math.Max(0, Array.IndexOf(gallery, _state.ActiveShape));
            combo.SelectionChanged += (_, _) =>
            {
                if (_suppressEvents || combo.SelectedIndex < 0) return;
                _state.ActiveShape = gallery[combo.SelectedIndex];
                _state.NotifyChanged();
            };
            _toolControlsHost.Children.Add(LabelRow("Shape", combo));

            var outlineBox = new CheckBox { Content = "Solid Outline (C1)", IsChecked = _state.DefaultStyle.DrawsOutline };
            var fillBox = new CheckBox { Content = "Solid Fill (C2)", IsChecked = _state.DefaultStyle.Fill is not null };
            outlineBox.IsCheckedChanged += (_, _) => { if (!_suppressEvents) _state.SetShapeOutlineFill(outlineBox.IsChecked == true, fillBox.IsChecked == true); };
            fillBox.IsCheckedChanged += (_, _) => { if (!_suppressEvents) _state.SetShapeOutlineFill(outlineBox.IsChecked == true, fillBox.IsChecked == true); };
            _toolControlsHost.Children.Add(outlineBox);
            _toolControlsHost.Children.Add(fillBox);
        }

        // Line width / Brush size slider
        bool isBrushTool = tool is EditorTool.Pencil or EditorTool.Brush or EditorTool.Eraser;
        double curWidth = isBrushTool ? _state.CurrentBrushSize() : _state.DefaultStyle.LineWidth;
        var widthSlider = new Slider { Minimum = 1, Maximum = isBrushTool ? 100 : 24, Value = Math.Clamp(curWidth, 1, isBrushTool ? 100 : 24) };
        var widthLbl = new TextBlock { Text = $"{Math.Round(curWidth)} px", FontFamily = new FontFamily(AtlasTypography.MonoFamily), FontSize = AtlasTypography.MonoMetaSize };
        widthSlider.PointerPressed += (_, _) => _state.PushUndoCheckpoint();
        widthSlider.PropertyChanged += (_, e) =>
        {
            if (_suppressEvents || e.Property != Slider.ValueProperty) return;
            var v = Math.Round(widthSlider.Value);
            widthLbl.Text = $"{v} px";
            _state.SetLineWidth(v, recordUndo: false);
        };
        _toolControlsHost.Children.Add(SliderGroup(isBrushTool ? "Brush size" : "Line width", widthLbl, widthSlider));

        // Opacity slider
        var opSlider = new Slider { Minimum = 10, Maximum = 100, Value = Math.Round(_state.DefaultStyle.Opacity * 100) };
        var opLbl = new TextBlock { Text = $"{Math.Round(_state.DefaultStyle.Opacity * 100)}%", FontFamily = new FontFamily(AtlasTypography.MonoFamily), FontSize = AtlasTypography.MonoMetaSize };
        opSlider.PointerPressed += (_, _) => _state.PushUndoCheckpoint();
        opSlider.PropertyChanged += (_, e) =>
        {
            if (_suppressEvents || e.Property != Slider.ValueProperty) return;
            var pct = Math.Round(opSlider.Value);
            opLbl.Text = $"{pct}%";
            _state.SetOpacity(pct / 100.0, recordUndo: false);
        };
        _toolControlsHost.Children.Add(SliderGroup("Opacity", opLbl, opSlider));

        // Shadow toggle & Clear Fill
        var shadowRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var shadowBox = new CheckBox { Content = "Drop shadow", IsChecked = _state.DefaultStyle.Shadow };
        shadowBox.IsCheckedChanged += (_, _) => { if (!_suppressEvents) _state.SetShadow(shadowBox.IsChecked == true); };
        var noFillBtn = new Button { Content = "No Fill", FontSize = AtlasTypography.MetaSize, Padding = new Thickness(6, 2) };
        noFillBtn.Click += (_, _) => _state.SetFillColor(null);
        shadowRow.Children.Add(shadowBox);
        shadowRow.Children.Add(noFillBtn);
        _toolControlsHost.Children.Add(shadowRow);

        // Blur / Pixelate / Airbrush intensity
        if (tool is EditorTool.Blur or EditorTool.Pixelate || (tool == EditorTool.Brush && _state.ActiveBrush == BrushKind.Airbrush))
        {
            var intSlider = new Slider { Minimum = 0, Maximum = 100, Value = Math.Round(_state.BlurIntensity * 100) };
            var intLbl = new TextBlock { Text = $"{Math.Round(_state.BlurIntensity * 100)}%", FontFamily = new FontFamily(AtlasTypography.MonoFamily), FontSize = AtlasTypography.MonoMetaSize };
            intSlider.PointerPressed += (_, _) => _state.PushUndoCheckpoint();
            intSlider.PropertyChanged += (_, e) =>
            {
                if (_suppressEvents || e.Property != Slider.ValueProperty) return;
                var pct = Math.Round(intSlider.Value);
                intLbl.Text = $"{pct}%";
                _state.SetIntensity(pct / 100.0, recordUndo: false);
            };
            _toolControlsHost.Children.Add(SliderGroup("Intensity", intLbl, intSlider));
        }

        // Fill tolerance
        if (tool == EditorTool.Fill)
        {
            var tolSlider = new Slider { Minimum = 0, Maximum = 100, Value = Math.Round(_state.FillTolerance * 100) };
            var tolLbl = new TextBlock { Text = $"{Math.Round(_state.FillTolerance * 100)}%", FontFamily = new FontFamily(AtlasTypography.MonoFamily), FontSize = AtlasTypography.MonoMetaSize };
            tolSlider.PropertyChanged += (_, e) =>
            {
                if (_suppressEvents || e.Property != Slider.ValueProperty) return;
                var pct = Math.Round(tolSlider.Value);
                tolLbl.Text = $"{pct}%";
                _state.FillTolerance = pct / 100.0;
            };
            _toolControlsHost.Children.Add(SliderGroup("Fill tolerance", tolLbl, tolSlider));
        }

        // Text controls
        if (tool == EditorTool.Text || _state.Document.Items.Any(i => _state.SelectedIds.Contains(i.Id) && i.Kind == AnnotationKind.Text))
        {
            var sizeBox = new NumericUpDown { Minimum = 8, Maximum = 144, Increment = 2, Value = (decimal)_state.DefaultTextStyle.FontSize, Width = 96 };
            sizeBox.ValueChanged += (_, _) => { if (!_suppressEvents) _state.UpdateTextStyle(ts => ts with { FontSize = (double)(sizeBox.Value ?? 16) }); };
            var boldBox = new CheckBox { Content = "B", FontWeight = FontWeight.Bold, IsChecked = _state.DefaultTextStyle.Bold };
            boldBox.IsCheckedChanged += (_, _) => { if (!_suppressEvents) _state.UpdateTextStyle(ts => ts with { Bold = boldBox.IsChecked == true }); };
            var italicBox = new CheckBox { Content = "I", FontStyle = FontStyle.Italic, IsChecked = _state.DefaultTextStyle.Italic };
            italicBox.IsCheckedChanged += (_, _) => { if (!_suppressEvents) _state.UpdateTextStyle(ts => ts with { Italic = italicBox.IsChecked == true }); };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(sizeBox);
            row.Children.Add(boldBox);
            row.Children.Add(italicBox);
            _toolControlsHost.Children.Add(LabelRow("Text", row));
        }

        // Bullet controls
        if (tool == EditorTool.Bullet)
        {
            var styleCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            var styles = Enum.GetValues<BulletStyle>();
            foreach (var st in styles) styleCombo.Items.Add(st.GetTitle());
            styleCombo.SelectedIndex = Math.Max(0, Array.IndexOf(styles, _state.BulletOptions.Style));
            styleCombo.SelectionChanged += (_, _) =>
            {
                if (_suppressEvents || styleCombo.SelectedIndex < 0) return;
                _state.BulletOptions.Style = styles[styleCombo.SelectedIndex];
                _state.NotifyChanged();
            };
            _toolControlsHost.Children.Add(LabelRow("Bullet style", styleCombo));

            if (_state.BulletOptions.Style == BulletStyle.Symbol)
            {
                var symWrap = new WrapPanel();
                foreach (var sym in _state.BulletOptions.Symbols)
                {
                    var s = sym;
                    var btn = new Button { Content = s, Padding = new Thickness(6, 2), Margin = new Thickness(2) };
                    btn.Click += (_, _) => { _state.BulletOptions.Symbol = s; _state.NotifyChanged(); };
                    symWrap.Children.Add(btn);
                }
                _toolControlsHost.Children.Add(symWrap);
            }
            else
            {
                var nextRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                var nextNum = new NumericUpDown { Minimum = 1, Maximum = 999, Value = _state.Document.NextBullet, Width = 90 };
                nextNum.ValueChanged += (_, _) =>
                {
                    if (_suppressEvents) return;
                    _state.ReplaceDocumentWithoutUndo(_state.Document with { NextBullet = (int)(nextNum.Value ?? 1) });
                };
                var resetBtn = new Button { Content = "Reset", FontSize = AtlasTypography.MetaSize };
                resetBtn.Click += (_, _) => _state.ReplaceDocumentWithoutUndo(_state.Document with { NextBullet = 1 });
                nextRow.Children.Add(nextNum);
                nextRow.Children.Add(resetBtn);
                _toolControlsHost.Children.Add(LabelRow("Next bullet", nextRow));
            }
        }
    }

    private void RebuildRecentSwatches()
    {
        _recentSwatches.Children.Clear();
        foreach (var c in _state.RecentColors)
            _recentSwatches.Children.Add(MakeSwatch(c.ToHex(), c));
    }

    private Border MakeSwatch(string tip, Rgba color)
    {
        var avColor = Color.FromArgb(
            (byte)Math.Round(color.A * 255),
            (byte)Math.Round(color.R * 255),
            (byte)Math.Round(color.G * 255),
            (byte)Math.Round(color.B * 255));
        var b = new Border
        {
            Width = AtlasLayout.SwatchSize,
            Height = AtlasLayout.SwatchSize,
            Margin = new Thickness(2),
            CornerRadius = new CornerRadius(AtlasRadius.Xs),
            Background = new SolidColorBrush(avColor),
            BorderBrush = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush(),
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(b, $"{tip} ({color.ToHex()})");
        b.PointerPressed += (_, e) =>
        {
            var props = e.GetCurrentPoint(b).Properties;
            if (props.IsRightButtonPressed) _state.SetColor2(color);
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) _state.SetFillColor(color);
            else _state.SetColor1(color);
        };
        return b;
    }

    private static StackPanel SliderGroup(string title, TextBlock readout, Slider slider)
    {
        var dock = new DockPanel();
        DockPanel.SetDock(readout, Dock.Right);
        dock.Children.Add(readout);
        dock.Children.Add(new TextBlock { Text = title, FontSize = AtlasTypography.MetaSize, VerticalAlignment = VerticalAlignment.Center });
        return new StackPanel { Spacing = 2, Children = { dock, slider } };
    }

    private static StackPanel LabelRow(string label, Control control) => new()
    {
        Spacing = 3,
        Children =
        {
            new TextBlock { Text = label, FontSize = AtlasTypography.MetaSize },
            control
        }
    };

    private Button SmallIconButton(string text, string tip, Action onClick)
    {
        var btn = new Button { Content = text, Padding = new Thickness(6, 1), FontSize = 12, MinWidth = 24 };
        ToolTip.SetTip(btn, tip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static Button TinyToggle(string text, string tip, Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(3, 1),
            FontSize = 11
        };
        ToolTip.SetTip(btn, tip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private TextBlock SectionTitle(string title) => new()
    {
        Text = title,
        FontSize = AtlasTypography.SectionLabelSize,
        FontWeight = FontWeight.Bold,
        Foreground = MutedBrush(),
        VerticalAlignment = VerticalAlignment.Center
    };

    private Border Divider() => new() { Height = 1, Background = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush() };
    private IBrush MutedBrush() => AtlasDesignTokens.InkMuted.ForTheme(_isDark).ToBrush();
}
