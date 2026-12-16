using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasImage.Destinations;
using AtlasKitWin.Controls;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;
using SkiaSharp;

namespace AtlasImage.EditorUI;

/// <summary>
/// Full multi-window AtlasImage Editor with native menus, 44px AtlasKit unified toolbar,
/// 20 Annotation + Paint tools, Inspector & Layers panel, Rulers, Gridlines, Status Bar,
/// Drag-and-drop import, Clipboard paste, and Mac↔Windows .screenshot.json sidecar support.
/// </summary>
public sealed class EditorWindow : Window
{
    private readonly EditorState _state;
    private readonly AppSettings _settings;
    private readonly IReadOnlyList<IDestination> _destinations;
    private readonly IEditorLauncher _launcher;
    private readonly INotifier _notifier;
    private bool _isDark;

    private readonly Menu _menuBar;
    private readonly Border _toolbarBar;
    private readonly Border _updateBannerHost;
    private readonly Border _hintHost;
    private readonly EditorCanvasControl _canvas;
    private readonly ScrollViewer _scrollViewer;
    private readonly InspectorPanel _inspector;
    private readonly Border _statusBar;
    private readonly TextBlock _cursorStatus;
    private readonly TextBlock _selStatus;
    private readonly TextBlock _sizeStatus;
    private readonly TextBlock _zoomStatus;
    private readonly TextBlock _hintBar;
    private readonly RulerControl _topRuler;
    private readonly RulerControl _leftRuler;
    private readonly Border _rulerCorner;
    private readonly Dictionary<EditorTool, Button> _toolButtons = new();
    private readonly Border _c1Swatch;
    private readonly Border _c2Swatch;

    public EditorWindow(
        Document document,
        AppSettings settings,
        IReadOnlyList<IDestination> destinations,
        IEditorLauncher launcher,
        INotifier notifier,
        string? sourcePath = null,
        string? subtitle = null,
        bool hasSidecarPair = false)
    {
        _settings = settings;
        _destinations = destinations;
        _launcher = launcher;
        _notifier = notifier;
        _isDark = AtlasTheme.IsDark;
        _state = new EditorState(document, settings, sourcePath, subtitle, hasSidecarPair);

        ShowInTaskbar = settings.ShowInTaskbar;
        MinWidth = 920;
        MinHeight = 600;
        Width = Math.Clamp(document.CanvasSize.Width + 360, 960, 1480);
        Height = Math.Clamp(document.CanvasSize.Height + 190, 640, 940);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        AtlasTheme.ApplyWindowChrome(this);

        // Enable Drag-and-drop of image files onto editor window
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, OnWindowDrop);

        var dock = new DockPanel();

        // 1. Top Menu Bar
        _menuBar = BuildMenuBar();
        DockPanel.SetDock(_menuBar, Dock.Top);
        dock.Children.Add(_menuBar);

        // 1b. Optional AtlasKit UpdateBanner host
        _updateBannerHost = new Border { IsVisible = false };
        DockPanel.SetDock(_updateBannerHost, Dock.Top);
        dock.Children.Add(_updateBannerHost);

        // 2. 44px AtlasKit Unified Toolbar
        (_c1Swatch, _c2Swatch) = (MakeColorChip(true), MakeColorChip(false));
        _toolbarBar = BuildToolbar();
        DockPanel.SetDock(_toolbarBar, Dock.Top);
        dock.Children.Add(_toolbarBar);

        // 3. Bottom Status Bar (28px) + Tool Hints
        _cursorStatus = MonoLabel("—");
        _selStatus = MonoLabel("");
        _sizeStatus = MonoLabel("");
        _zoomStatus = MonoLabel("100%");
        _statusBar = BuildStatusBar();
        DockPanel.SetDock(_statusBar, Dock.Bottom);
        dock.Children.Add(_statusBar);

        _hintBar = new TextBlock
        {
            FontSize = AtlasTypography.MetaSize,
            Foreground = AtlasDesignTokens.InkMuted.ForTheme(_isDark).ToBrush(),
            Margin = new Thickness(AtlasSpacing.S10, 3),
            IsVisible = _settings.ShowTextHints
        };
        _hintHost = new Border
        {
            Background = AtlasDesignTokens.SurfaceMuted.ForTheme(_isDark).ToBrush(),
            BorderBrush = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush(),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = _hintBar
        };
        DockPanel.SetDock(_hintHost, Dock.Bottom);
        dock.Children.Add(_hintHost);

        // 4. Right Inspector + Layers Panel
        _inspector = new InspectorPanel(_state) { IsVisible = SessionViewPrefs.ShowInspector };
        DockPanel.SetDock(_inspector, Dock.Right);
        dock.Children.Add(_inspector);

        // 5. Center Canvas + Rulers
        _canvas = new EditorCanvasControl(_state);
        _canvas.ContextMenu = BuildCanvasContextMenu();
        _canvas.ZoomWheelRequested += factor => _state.SetZoom(_state.Zoom * factor);

        _scrollViewer = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Background = AtlasDesignTokens.Surface.ForTheme(_isDark).ToBrush(),
            Content = new Border
            {
                Padding = new Thickness(24),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = _canvas
            }
        };

        _topRuler = new RulerControl(isHorizontal: true, _isDark) { Height = 20, IsVisible = SessionViewPrefs.ShowRulers };
        _leftRuler = new RulerControl(isHorizontal: false, _isDark) { Width = 20, IsVisible = SessionViewPrefs.ShowRulers };
        _rulerCorner = new Border
        {
            Width = 20,
            Height = 20,
            Background = AtlasDesignTokens.Chrome.ForTheme(_isDark).ToBrush(),
            IsVisible = SessionViewPrefs.ShowRulers
        };

        var canvasGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            ColumnDefinitions = new ColumnDefinitions("Auto,*")
        };
        Grid.SetRow(_rulerCorner, 0); Grid.SetColumn(_rulerCorner, 0);
        Grid.SetRow(_topRuler, 0); Grid.SetColumn(_topRuler, 1);
        Grid.SetRow(_leftRuler, 1); Grid.SetColumn(_leftRuler, 0);
        Grid.SetRow(_scrollViewer, 1); Grid.SetColumn(_scrollViewer, 1);
        canvasGrid.Children.Add(_rulerCorner);
        canvasGrid.Children.Add(_topRuler);
        canvasGrid.Children.Add(_leftRuler);
        canvasGrid.Children.Add(_scrollViewer);
        dock.Children.Add(canvasGrid);

        _canvas.PointerDocumentMoved += pt =>
        {
            if (pt is { } p)
            {
                _cursorStatus.Text = $"{(int)Math.Round(p.X)}, {(int)Math.Round(p.Y)}";
                _topRuler.SetMarker(p.X * _state.Zoom + 24);
                _leftRuler.SetMarker(p.Y * _state.Zoom + 24);
            }
            else
            {
                _cursorStatus.Text = "—";
                _topRuler.SetMarker(null);
                _leftRuler.SetMarker(null);
            }
        };

        Content = dock;

        _state.StateChanged += RefreshChrome;
        Action<bool> onTheme = dark => Dispatcher.UIThread.Post(() => ApplyTheme(dark));
        Action<string> onSetting = key =>
        {
            if (key == "showInTaskbar")
                Dispatcher.UIThread.Post(() => ShowInTaskbar = _settings.ShowInTaskbar);
        };
        AtlasTheme.ThemeChanged += onTheme;
        _settings.SettingChanged += onSetting;
        Closing += (_, e) =>
        {
            if (!e.Cancel) _canvas.DiscardActiveInlineEditOnClose();
        };
        Closed += (_, _) =>
        {
            AtlasTheme.ThemeChanged -= onTheme;
            _settings.SettingChanged -= onSetting;
            _canvas.StopTimers();
        };
        RefreshChrome();
    }

    public void ShowUpdateBanner(string version, Action onDownload)
    {
        _updateBannerHost.Child = new UpdateBanner(
            Product.Name,
            version,
            onDownload,
            onDismiss: () => _updateBannerHost.IsVisible = false,
            forceDark: _isDark);
        _updateBannerHost.IsVisible = true;
    }

    private void ApplyTheme(bool dark)
    {
        _isDark = dark;
        var chrome = AtlasDesignTokens.Chrome.ForTheme(_isDark).ToBrush();
        var border = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush();
        var surface = AtlasDesignTokens.Surface.ForTheme(_isDark).ToBrush();
        var surfaceMuted = AtlasDesignTokens.SurfaceMuted.ForTheme(_isDark).ToBrush();
        var muted = AtlasDesignTokens.InkMuted.ForTheme(_isDark).ToBrush();

        _menuBar.Background = chrome;
        _toolbarBar.Background = chrome;
        _toolbarBar.BorderBrush = border;
        _statusBar.Background = chrome;
        _statusBar.BorderBrush = border;
        _hintHost.Background = surfaceMuted;
        _hintHost.BorderBrush = border;
        _hintBar.Foreground = muted;
        _scrollViewer.Background = surface;
        _rulerCorner.Background = chrome;
        _topRuler.SetDark(_isDark);
        _leftRuler.SetDark(_isDark);
        RefreshChrome();
    }

    private Menu BuildMenuBar()
    {
        var menu = new Menu { Background = AtlasDesignTokens.Chrome.ForTheme(_isDark).ToBrush() };

        // File
        var file = new MenuItem { Header = "_File" };
        file.Items.Add(MItem("New Image…", "Ctrl+N", async () => await CreateNewImageAsync()));
        file.Items.Add(MItem("Open Image…", "Ctrl+O", async () => await OpenFileDialogAsync()));
        var recent = new MenuItem { Header = "Open Recent" };
        recent.SubmenuOpened += (_, _) => PopulateRecentMenu(recent);
        file.Items.Add(recent);
        file.Items.Add(MItem("Paste as New Image", "Ctrl+Alt+V", () => _launcher.OpenFromClipboard()));
        file.Items.Add(new Separator());
        file.Items.Add(MItem("Save", "Ctrl+S", async () => await SaveAsync(saveAs: false)));
        file.Items.Add(MItem("Save As…", "Ctrl+Shift+S", async () => await SaveAsync(saveAs: true)));
        file.Items.Add(new Separator());
        file.Items.Add(MItem("Copy Image", "Ctrl+Shift+C", () => _state.CopyToClipboard()));
        file.Items.Add(MItem("Send as Mail…", "Ctrl+Shift+M", async () => await RunDestinationAsync(DestinationId.Mail)));
        file.Items.Add(MItem("Share…", "", async () => await RunDestinationAsync(DestinationId.Share)));
        file.Items.Add(MItem("Print…", "Ctrl+P", async () => await RunDestinationAsync(DestinationId.Print)));
        file.Items.Add(new Separator());
        file.Items.Add(MItem("Close Window", "Ctrl+W", () => Close()));
        file.Items.Add(MItem("Quit AtlasImage", "Ctrl+Q", () =>
        {
            if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime d)
                d.Shutdown(0);
        }));

        // Edit
        var edit = new MenuItem { Header = "_Edit" };
        edit.Items.Add(MItem("Undo", "Ctrl+Z", () => _state.Undo()));
        edit.Items.Add(MItem("Redo", "Ctrl+Shift+Z", () => _state.Redo()));
        edit.Items.Add(new Separator());
        edit.Items.Add(MItem("Cut", "Ctrl+X", () => _state.CutPixelSelection()));
        edit.Items.Add(MItem("Copy", "Ctrl+C", () => _state.CopyToClipboard()));
        edit.Items.Add(MItem("Paste", "Ctrl+V", async () => await PasteIntoCanvasAsync()));
        edit.Items.Add(MItem("Delete", "Del", () => _state.DeleteSelectedOrPixelSelection()));
        edit.Items.Add(MItem("Duplicate", "Ctrl+D", () => _state.DuplicateSelection()));
        edit.Items.Add(new Separator());
        edit.Items.Add(MItem("Select All", "Ctrl+A", () => _state.SelectAllPixels()));
        edit.Items.Add(MItem("Select All Objects", "Ctrl+Alt+A", () => _state.SelectAllObjects()));
        edit.Items.Add(new Separator());
        edit.Items.Add(MItem("Bring Forward", "Ctrl+]", () => _state.Commit(DocumentOps.ReorderZ(_state.Document, _state.SelectedIds, 1))));
        edit.Items.Add(MItem("Send Backward", "Ctrl+[", () => _state.Commit(DocumentOps.ReorderZ(_state.Document, _state.SelectedIds, -1))));
        edit.Items.Add(MItem("Bring to Front", "Ctrl+Alt+]", () => _state.Commit(DocumentOps.ReorderZ(_state.Document, _state.SelectedIds, 2))));
        edit.Items.Add(MItem("Send to Back", "Ctrl+Alt+[", () => _state.Commit(DocumentOps.ReorderZ(_state.Document, _state.SelectedIds, -2))));

        // Image
        var img = new MenuItem { Header = "_Image" };
        img.Items.Add(MItem("Crop to Selection", "Ctrl+Shift+X", () => _state.CropToSelection()));
        img.Items.Add(MItem("Resize…", "", async () => await ResizeAsync()));
        img.Items.Add(MItem("Expand Canvas…", "", async () => await ExpandCanvasAsync()));
        img.Items.Add(new Separator());
        img.Items.Add(MItem("Rotate Right 90°", "Ctrl+R", () => ApplyRotateOrFlip("cw", DocumentOps.Rotate90CW)));
        img.Items.Add(MItem("Rotate Left 90°", "Ctrl+Shift+R", () => ApplyRotateOrFlip("ccw", DocumentOps.Rotate90CCW)));
        img.Items.Add(MItem("Rotate 180°", "", () => ApplyRotateOrFlip("180", DocumentOps.Rotate180)));
        img.Items.Add(MItem("Flip Horizontal", "", () => ApplyRotateOrFlip("fliph", DocumentOps.FlipHorizontal)));
        img.Items.Add(MItem("Flip Vertical", "", () => ApplyRotateOrFlip("flipv", DocumentOps.FlipVertical)));
        img.Items.Add(new Separator());
        img.Items.Add(MItem("Skew…", "", async () => await SkewAsync()));
        img.Items.Add(MItem("Invert Colors", "Ctrl+Shift+I", async () => await InvertColorsAsync()));
        img.Items.Add(new Separator());
        var transSel = new MenuItem { Header = "Transparent Selection" };
        transSel.Click += (_, _) => { _state.TransparentSelection = !_state.TransparentSelection; transSel.Icon = _state.TransparentSelection ? new TextBlock { Text = "✓" } : null; };
        img.Items.Add(transSel);

        // Layer
        var layer = new MenuItem { Header = "_Layer" };
        layer.Items.Add(MItem("New Layer", "Ctrl+Shift+N", () => _state.Commit(DocumentOps.AddLayer(_state.Document))));
        layer.Items.Add(MItem("Delete Layer", "", () => _state.Commit(DocumentOps.DeleteLayer(_state.Document, _state.Document.ActiveLayerId))));
        layer.Items.Add(MItem("Rename Layer…", "", PromptRenameActiveLayer));
        layer.Items.Add(MItem("Merge Down", "Ctrl+E", () => _state.Commit(DocumentOps.MergeLayerDown(_state.Document, _state.Document.ActiveLayerId))));
        layer.Items.Add(MItem("Flatten Layer", "", () => _state.Commit(DocumentOps.FlattenLayer(_state.Document, _state.Document.ActiveLayerId))));
        layer.Items.Add(MItem("Flatten All", "", () => _state.Commit(DocumentOps.FlattenAll(_state.Document))));
        layer.Items.Add(new Separator());
        var moveToLayer = new MenuItem { Header = "Move to Layer" };
        moveToLayer.SubmenuOpened += (_, _) => PopulateMoveToLayerMenu(moveToLayer);
        layer.Items.Add(moveToLayer);
        layer.Items.Add(new Separator());
        layer.Items.Add(MItem("Show / Hide Active Layer", "", () =>
        {
            if (_state.Document.ActiveLayer is { } l)
                _state.Commit(DocumentOps.SetLayerVisibility(_state.Document, l.Id, !l.IsVisible));
        }));
        layer.Items.Add(MItem("Lock / Unlock Active Layer", "", () =>
        {
            if (_state.Document.ActiveLayer is { } l)
                _state.Commit(DocumentOps.SetLayerLocked(_state.Document, l.Id, !l.IsLocked));
        }));

        // Tools
        var tools = new MenuItem { Header = "_Tools" };
        foreach (var t in Enum.GetValues<EditorTool>())
        {
            var tool = t;
            tools.Items.Add(MItem(EditorToolMeta.GetTitle(tool), "", () => _state.SetTool(tool)));
        }
        tools.Items.Add(new Separator());
        tools.Items.Add(MItem("Swap Colours", "Shift+X", () => _state.SwapColors()));
        tools.Items.Add(MItem("Reset Colours", "Shift+D", () => _state.ResetColors()));

        // View
        var view = new MenuItem { Header = "_View" };
        view.Items.Add(MItem("Zoom In", "Ctrl++", () => _state.ZoomIn()));
        view.Items.Add(MItem("Zoom Out", "Ctrl+-", () => _state.ZoomOut()));
        view.Items.Add(MItem("Actual Size (100%)", "Ctrl+0", () => _state.SetZoom(1.0)));
        view.Items.Add(MItem("Zoom to Fit", "Ctrl+9", ZoomToFit));
        view.Items.Add(new Separator());
        view.Items.Add(MItem("Show / Hide Inspector", "Ctrl+Alt+I", ToggleInspector));
        view.Items.Add(MItem("Show / Hide Rulers", "Ctrl+Alt+R", ToggleRulers));
        view.Items.Add(MItem("Show / Hide Gridlines", "Ctrl+'", ToggleGridlines));
        view.Items.Add(MItem("Show / Hide Status Bar", "Ctrl+Alt+/", ToggleStatusBar));
        view.Items.Add(new Separator());
        var appearanceMenu = new MenuItem { Header = "Appearance" };
        appearanceMenu.Items.Add(MItem("System (Windows)", "", () => SetAppearance(AppearanceMode.System)));
        appearanceMenu.Items.Add(MItem("Atlas Dark", "", () => SetAppearance(AppearanceMode.Dark)));
        appearanceMenu.Items.Add(MItem("Atlas Light", "", () => SetAppearance(AppearanceMode.Light)));
        view.Items.Add(appearanceMenu);

        menu.Items.Add(file);
        menu.Items.Add(edit);
        menu.Items.Add(img);
        menu.Items.Add(layer);
        menu.Items.Add(tools);
        menu.Items.Add(view);
        return menu;
    }

    private Border BuildToolbar()
    {
        var bar = new Border
        {
            Height = AtlasLayout.ToolbarHeight,
            Background = AtlasDesignTokens.Chrome.ForTheme(_isDark).ToBrush(),
            BorderBrush = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush(),
            BorderThickness = new Thickness(0, 1, 0, 1),
            Padding = new Thickness(AtlasSpacing.S8, 0)
        };

        var dock = new DockPanel();

        // Right quick actions
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(ActionBtn("Copy", "Copy image (Ctrl+Shift+C)", () => _state.CopyToClipboard()));
        right.Children.Add(ActionBtn("Save", "Save (Ctrl+S)", async () => await SaveAsync(saveAs: false)));
        right.Children.Add(ActionBtn("Inspector", "Toggle Inspector (Ctrl+Alt+I)", ToggleInspector));
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);

        // Scrollable tool strip on left
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        (EditorTool Tool, string Glyph)[] annTools =
        [
            (EditorTool.Select, "↖"), (EditorTool.Rect, "▭"), (EditorTool.Ellipse, "◯"),
            (EditorTool.Line, "╱"), (EditorTool.Arrow, "↗"), (EditorTool.Text, "T"),
            (EditorTool.Bullet, "①"), (EditorTool.Highlight, "🖍"), (EditorTool.Blur, "💧"),
            (EditorTool.Pixelate, "▦"), (EditorTool.Crop, "✂")
        ];
        foreach (var (t, g) in annTools) strip.Children.Add(MakeToolButton(t, g));

        strip.Children.Add(new Border { Width = 1, Height = 22, Margin = new Thickness(6, 0), Background = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush() });

        (EditorTool Tool, string Glyph)[] paintTools =
        [
            (EditorTool.Pencil, "✏"), (EditorTool.Brush, "🖌"), (EditorTool.Eraser, "⌫"),
            (EditorTool.Fill, "🪣"), (EditorTool.Eyedropper, "💉"), (EditorTool.PixelSelectRect, "⬚"),
            (EditorTool.PixelSelectFreeform, "〰"), (EditorTool.Shape, "★"), (EditorTool.Polygon, "⬠"),
            (EditorTool.Curve, "∿")
        ];
        foreach (var (t, g) in paintTools) strip.Children.Add(MakeToolButton(t, g));

        strip.Children.Add(new Border { Width = 1, Height = 22, Margin = new Thickness(6, 0), Background = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush() });

        // Colour 1 & Colour 2 chips + swap
        strip.Children.Add(_c1Swatch);
        strip.Children.Add(_c2Swatch);
        var swapBtn = new Button { Content = "⇄", Padding = new Thickness(4, 2), FontSize = 11 };
        ToolTip.SetTip(swapBtn, "Swap Colours (Shift+X)");
        swapBtn.Click += (_, _) => _state.SwapColors();
        strip.Children.Add(swapBtn);

        dock.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = strip
        });

        bar.Child = dock;
        return bar;
    }

    private Border BuildStatusBar()
    {
        var bar = new Border
        {
            Height = AtlasLayout.BarHeight,
            Background = AtlasDesignTokens.Chrome.ForTheme(_isDark).ToBrush(),
            BorderBrush = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush(),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(AtlasSpacing.S10, 0),
            IsVisible = SessionViewPrefs.ShowStatusBar
        };

        var dock = new DockPanel();
        var zoomControls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var zOut = new Button { Content = "−", Padding = new Thickness(6, 0), FontSize = 11 };
        zOut.Click += (_, _) => _state.ZoomOut();
        var zIn = new Button { Content = "+", Padding = new Thickness(6, 0), FontSize = 11 };
        zIn.Click += (_, _) => _state.ZoomIn();
        var zFit = new Button { Content = "Fit", Padding = new Thickness(6, 0), FontSize = 11 };
        zFit.Click += (_, _) => ZoomToFit();
        zoomControls.Children.Add(zOut);
        zoomControls.Children.Add(_zoomStatus);
        zoomControls.Children.Add(zIn);
        zoomControls.Children.Add(zFit);
        DockPanel.SetDock(zoomControls, Dock.Right);
        dock.Children.Add(zoomControls);

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S16, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(_cursorStatus);
        left.Children.Add(_selStatus);
        left.Children.Add(_sizeStatus);
        dock.Children.Add(left);

        bar.Child = dock;
        return bar;
    }

    private Button MakeToolButton(EditorTool tool, string glyph)
    {
        var btn = new Button
        {
            Content = glyph,
            Width = 30,
            Height = 28,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(AtlasRadius.Sm),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            FontSize = 14
        };
        ToolTip.SetTip(btn, EditorToolMeta.GetTitle(tool));
        btn.Click += (_, _) =>
        {
            if (tool == EditorTool.Shape && _state.ActiveTool == EditorTool.Shape)
                _state.CycleShapeKind();
            else
                _state.SetTool(tool);
        };
        _toolButtons[tool] = btn;
        return btn;
    }

    private Border MakeColorChip(bool isPrimary)
    {
        var chip = new Border
        {
            Width = 22,
            Height = 22,
            Margin = new Thickness(2, 0),
            CornerRadius = new CornerRadius(AtlasRadius.Sm),
            BorderBrush = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush(),
            BorderThickness = new Thickness(1.5)
        };
        ToolTip.SetTip(chip, isPrimary ? "Colour 1 (Primary)" : "Colour 2 (Secondary / Background)");
        return chip;
    }

    private void RefreshChrome()
    {
        var baseName = _state.SourcePath is not null ? Path.GetFileName(_state.SourcePath) : "Untitled";
        var dirty = _state.IsDirty ? " •" : "";
        var sub = !string.IsNullOrEmpty(_state.Subtitle) ? $" — {_state.Subtitle}" : "";
        Title = $"{baseName}{dirty}{sub} — AtlasImage";

        var accent = AtlasDesignTokens.Accent.ForTheme(_isDark).ToBrush();
        var onAccent = AtlasDesignTokens.OnAccent.ForTheme(_isDark).ToBrush();
        var control = AtlasDesignTokens.Control.ForTheme(_isDark).ToBrush();
        var ink = AtlasDesignTokens.Ink.ForTheme(_isDark).ToBrush();

        foreach (var (tool, btn) in _toolButtons)
        {
            bool active = tool == _state.ActiveTool;
            btn.Background = active ? accent : Brushes.Transparent;
            btn.Foreground = active ? onAccent : ink;
        }

        _c1Swatch.Background = ToBrush(_state.Color1);
        _c2Swatch.Background = _state.Color2.A <= 0.001 ? Brushes.Transparent : ToBrush(_state.Color2);

        _sizeStatus.Text = $"{_state.Document.Image.PixelWidth} × {_state.Document.Image.PixelHeight} px";
        _zoomStatus.Text = $"{Math.Round(_state.Zoom * 100)}%";
        _selStatus.Text = _state.PixelSelection is { } px
            ? $"Selection: {(int)Math.Round(px.Bounds.Width)} × {(int)Math.Round(px.Bounds.Height)}"
            : (_state.SelectedIds.Count > 0 ? $"{_state.SelectedIds.Count} object(s)" : "");

        _hintBar.Text = !string.IsNullOrEmpty(_state.LayerBlockedHint)
            ? _state.LayerBlockedHint
            : EditorToolMeta.GetHint(_state.ActiveTool);
        _hintBar.IsVisible = _settings.ShowTextHints || !string.IsNullOrEmpty(_state.LayerBlockedHint);

        _topRuler.SetScale(_state.Zoom);
        _leftRuler.SetScale(_state.Zoom);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_canvas.IsEditingText)
        {
            base.OnKeyDown(e);
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        // Ctrl shortcuts (work regardless of focus in window!)
        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.Z when shift: _state.Redo(); e.Handled = true; return;
                case Key.Z: _state.Undo(); e.Handled = true; return;
                case Key.Y: _state.Redo(); e.Handled = true; return;
                case Key.A when alt: _state.SelectAllObjects(); e.Handled = true; return;
                case Key.A: _state.SelectAllPixels(); e.Handled = true; return;
                case Key.C: _state.CopyToClipboard(); e.Handled = true; return;
                case Key.X when shift: _state.CropToSelection(); e.Handled = true; return;
                case Key.X: _state.CutPixelSelection(); e.Handled = true; return;
                case Key.V when alt: _launcher.OpenFromClipboard(); e.Handled = true; return;
                case Key.V: _ = PasteIntoCanvasAsync(); e.Handled = true; return;
                case Key.D: _state.DuplicateSelection(); e.Handled = true; return;
                case Key.S when shift: _ = SaveAsync(saveAs: true); e.Handled = true; return;
                case Key.S: _ = SaveAsync(saveAs: false); e.Handled = true; return;
                case Key.O: _ = OpenFileDialogAsync(); e.Handled = true; return;
                case Key.N when shift: _state.Commit(DocumentOps.AddLayer(_state.Document)); e.Handled = true; return;
                case Key.N: _ = CreateNewImageAsync(); e.Handled = true; return;
                case Key.E: _state.Commit(DocumentOps.MergeLayerDown(_state.Document, _state.Document.ActiveLayerId)); e.Handled = true; return;
                case Key.R when alt: ToggleRulers(); e.Handled = true; return;
                case Key.R when shift: ApplyRotateOrFlip("ccw", DocumentOps.Rotate90CCW); e.Handled = true; return;
                case Key.R: ApplyRotateOrFlip("cw", DocumentOps.Rotate90CW); e.Handled = true; return;
                case Key.I when alt: ToggleInspector(); e.Handled = true; return;
                case Key.I when shift: _ = InvertColorsAsync(); e.Handled = true; return;
                case Key.OemQuotes: ToggleGridlines(); e.Handled = true; return;
                case Key.OemQuestion when alt: ToggleStatusBar(); e.Handled = true; return;
                case Key.OemCloseBrackets: _state.Commit(DocumentOps.ReorderZ(_state.Document, _state.SelectedIds, alt ? 2 : 1)); e.Handled = true; return;
                case Key.OemOpenBrackets: _state.Commit(DocumentOps.ReorderZ(_state.Document, _state.SelectedIds, alt ? -2 : -1)); e.Handled = true; return;
                case Key.OemPlus or Key.Add: _state.ZoomIn(); e.Handled = true; return;
                case Key.OemMinus or Key.Subtract: _state.ZoomOut(); e.Handled = true; return;
                case Key.D0 or Key.NumPad0: _state.SetZoom(1.0); e.Handled = true; return;
                case Key.D9 or Key.NumPad9: ZoomToFit(); e.Handled = true; return;
                case Key.P: _ = RunDestinationAsync(DestinationId.Print); e.Handled = true; return;
                case Key.M when shift: _ = RunDestinationAsync(DestinationId.Mail); e.Handled = true; return;
                case Key.W: Close(); e.Handled = true; return;
                case Key.Q:
                    if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime d)
                        d.Shutdown(0);
                    e.Handled = true;
                    return;
            }
        }

        // Ignore plain tool keys if typing inside a TextBox/NumericUpDown in the Inspector
        if (FocusManager?.GetFocusedElement() is TextBox)
        {
            base.OnKeyDown(e);
            return;
        }

        // Shift+X swap colors, Shift+D reset colors
        if (shift && !ctrl && !alt)
        {
            if (e.Key == Key.X) { _state.SwapColors(); e.Handled = true; return; }
            if (e.Key == Key.D) { _state.ResetColors(); e.Handled = true; return; }
        }

        // Brush size [ / ]
        if (!ctrl && !alt)
        {
            if (e.Key == Key.OemOpenBrackets) { _state.AdjustBrushSize(shift ? -5 : -1); e.Handled = true; return; }
            if (e.Key == Key.OemCloseBrackets) { _state.AdjustBrushSize(shift ? 5 : 1); e.Handled = true; return; }
        }

        // Confirm / Cancel / Delete / Nudge
        if (e.Key == Key.Enter) { _canvas.ConfirmActiveDraft(); e.Handled = true; return; }
        if (e.Key == Key.Escape) { _canvas.CancelActiveDraft(); e.Handled = true; return; }
        if (e.Key is Key.Back or Key.Delete)
        {
            if (e.Key == Key.Back && _canvas.HandleBackspaceInDraft()) { e.Handled = true; return; }
            _state.DeleteSelectedOrPixelSelection();
            e.Handled = true;
            return;
        }

        double step = shift ? 10 : 1;
        switch (e.Key)
        {
            case Key.Left: _state.Nudge(-step, 0, alt); e.Handled = true; return;
            case Key.Right: _state.Nudge(step, 0, alt); e.Handled = true; return;
            case Key.Up: _state.Nudge(0, -step, alt); e.Handled = true; return;
            case Key.Down: _state.Nudge(0, step, alt); e.Handled = true; return;
        }

        // Plain single-key tool shortcuts
        if (!ctrl && !alt && !shift)
        {
            EditorTool? mapped = e.Key switch
            {
                Key.V => EditorTool.Select,
                Key.R => EditorTool.Rect,
                Key.E => EditorTool.Ellipse,
                Key.L => EditorTool.Line,
                Key.A => EditorTool.Arrow,
                Key.T => EditorTool.Text,
                Key.N => EditorTool.Bullet,
                Key.H => EditorTool.Highlight,
                Key.B => EditorTool.Blur,
                Key.P => EditorTool.Pixelate,
                Key.C => EditorTool.Crop,
                Key.D => EditorTool.Pencil,
                Key.K => EditorTool.Brush,
                Key.X => EditorTool.Eraser,
                Key.G => EditorTool.Fill,
                Key.I => EditorTool.Eyedropper,
                Key.M => EditorTool.PixelSelectRect,
                Key.F => EditorTool.PixelSelectFreeform,
                Key.S => EditorTool.Shape,
                Key.Y => EditorTool.Polygon,
                Key.U => EditorTool.Curve,
                _ => null
            };
            if (mapped is { } tool)
            {
                if (tool == EditorTool.Shape && _state.ActiveTool == EditorTool.Shape) _state.CycleShapeKind();
                else _state.SetTool(tool);
                e.Handled = true;
                return;
            }
        }

        base.OnKeyDown(e);
    }

    private async Task SaveAsync(bool saveAs)
    {
        var path = _state.SourcePath;
        var format = _state.SourceFormat ?? _settings.FileFormat;
        var quality = _settings.JpegQuality;

        if (saveAs || string.IsNullOrWhiteSpace(path))
        {
            if (saveAs)
            {
                var fmtPick = await EditorDialogs.ShowSaveFormatOptionsAsync(this, format, quality);
                if (fmtPick is null) return;
                (format, quality) = fmtPick.Value;
            }

            var ext = ImageEncoder.GetExtension(format);
            var suggested = path is not null
                ? Path.GetFileNameWithoutExtension(path)
                : FilenamePattern.Render(_settings.FilenamePattern, DateTimeOffset.Now, null, 1);

            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Image",
                SuggestedFileName = $"{suggested}.{ext}",
                DefaultExtension = ext,
                FileTypeChoices =
                [
                    new FilePickerFileType($"{format.ToString().ToUpperInvariant()} (*.{ext})") { Patterns = [$"*.{ext}"] },
                    new FilePickerFileType("PNG (*.png)") { Patterns = ["*.png"] },
                    new FilePickerFileType("JPEG (*.jpg)") { Patterns = ["*.jpg", "*.jpeg"] },
                    new FilePickerFileType("TIFF (*.tiff)") { Patterns = ["*.tiff", "*.tif"] },
                    new FilePickerFileType("GIF (*.gif)") { Patterns = ["*.gif"] },
                    new FilePickerFileType("BMP (*.bmp)") { Patterns = ["*.bmp"] },
                    new FilePickerFileType("PDF (*.pdf)") { Patterns = ["*.pdf"] }
                ]
            });
            path = file?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!saveAs && ImageEncoder.FromExtension(Path.GetExtension(path)) is { } detected)
                format = detected;
        }

        using var rendered = Renderer.Render(_state.Document);
        if (rendered is null) return;
        var export = new ExportedImage(rendered, _state.Document.Image.Scale, Path.GetFileNameWithoutExtension(path), format, quality);
        var encoded = ImageEncoder.Encode(export);
        var tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, encoded.Data);
        File.Move(tmp, path, overwrite: true);

        if (_state.ShouldWriteSidecarOnSave())
        {
            SidecarStore.SaveSidecar(path, _state.Document);
            _state.MarkSidecarWritten();
        }

        _state.MarkSaved(path, encoded.Format);
        _notifier.Notify("AtlasImage", $"Saved to {Path.GetFileName(path)}", path);
    }

    private async Task OpenFileDialogAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Image",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.tif", "*.tiff", "*.webp"] }
            ]
        });
        foreach (var f in files)
            if (f.TryGetLocalPath() is { } p) _launcher.OpenFile(p);
    }

    private async Task CreateNewImageAsync()
    {
        var spec = await EditorDialogs.ShowNewImageAsync(this, _state.Color2);
        if (spec is null) return;
        var (w, h, scale, bg) = spec.Value;
        var img = ImageRef.Blank(w, h, scale, bg);
        _launcher.Open(img.Bitmap, scale, null);
    }

    private async Task PasteIntoCanvasAsync()
    {
        var clip = Win32Clipboard.TryGetImage();
        if (clip is null) return;
        using var bmp = clip.Value.Bitmap;
        var scale = _state.Document.Image.Scale > 0 ? _state.Document.Image.Scale : 1.0;
        bool larger = bmp.Width / scale > _state.Document.CanvasSize.Width || bmp.Height / scale > _state.Document.CanvasSize.Height;
        bool enlarge = false;
        if (larger)
        {
            var choice = await EditorDialogs.ShowEnlargeCanvasPromptAsync(
                this, bmp.Width, bmp.Height, _state.Document.Image.PixelWidth, _state.Document.Image.PixelHeight);
            if (choice is null) return;
            enlarge = choice.Value;
        }
        _state.PasteIntoActiveLayer(bmp, enlargeCanvasIfLarger: enlarge);
    }

    private void SetAppearance(AppearanceMode mode)
    {
        _settings.Appearance = mode;
        AtlasTheme.SetAppearance(mode switch { AppearanceMode.Dark => true, AppearanceMode.Light => false, _ => null });
    }

    private void PromptRenameActiveLayer()
    {
        var active = _state.Document.ActiveLayer;
        if (active is null) return;
        var box = new TextBox { Text = active.Name, MinWidth = 220 };
        var ok = new Button { Content = "Rename", IsDefault = true };
        var dlg = new Window
        {
            Title = "Rename Layer",
            Width = 300,
            Height = 130,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(16), Spacing = 10, Children = { box, ok } }
        };
        AtlasTheme.ApplyWindowChrome(dlg);
        ok.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(box.Text))
                _state.Commit(DocumentOps.RenameLayer(_state.Document, active.Id, box.Text));
            dlg.Close();
        };
        dlg.ShowDialog(this);
    }

    private void PopulateMoveToLayerMenu(MenuItem parent)
    {
        parent.Items.Clear();
        bool hasSel = _state.SelectedIds.Count > 0;
        for (int i = _state.Document.Layers.Count - 1; i >= 0; i--)
        {
            var l = _state.Document.Layers[i];
            var mi = new MenuItem { Header = l.Name, IsEnabled = hasSel };
            mi.Click += (_, _) => _state.Commit(DocumentOps.MoveItemsToLayer(_state.Document, _state.SelectedIds, l.Id));
            parent.Items.Add(mi);
        }
    }

    private ContextMenu BuildCanvasContextMenu()
    {
        var cm = new ContextMenu();
        var moveTo = new MenuItem { Header = "Move to Layer" };
        moveTo.SubmenuOpened += (_, _) => PopulateMoveToLayerMenu(moveTo);
        cm.Items.Add(moveTo);
        cm.Items.Add(new Separator());
        cm.Items.Add(MItem("Duplicate", "Ctrl+D", () => _state.DuplicateSelection()));
        cm.Items.Add(MItem("Bring Forward", "Ctrl+]", () => _state.Commit(DocumentOps.ReorderZ(_state.Document, _state.SelectedIds, 1))));
        cm.Items.Add(MItem("Send Backward", "Ctrl+[", () => _state.Commit(DocumentOps.ReorderZ(_state.Document, _state.SelectedIds, -1))));
        cm.Items.Add(MItem("Delete", "Del", () => _state.DeleteSelectedOrPixelSelection()));
        cm.Opening += (_, e) =>
        {
            // Only show object context menu when Select tool is active and objects are selected
            if (_state.ActiveTool != EditorTool.Select || _state.SelectedIds.Count == 0)
                e.Cancel = true;
        };
        return cm;
    }

    private async Task ResizeAsync()
    {
        var res = await EditorDialogs.ShowResizeAsync(this, _state.Document.Image.PixelWidth, _state.Document.Image.PixelHeight);
        if (res is { } r) _state.Commit(DocumentOps.ResizeImage(_state.Document, r.Width, r.Height), clearPixelSelection: true);
    }

    private async Task ExpandCanvasAsync()
    {
        var res = await EditorDialogs.ShowExpandCanvasAsync(this, _settings.ExpandCanvasPx, _state.Color2);
        if (res is { } r) _state.Commit(DocumentOps.ExpandCanvas(_state.Document, r.PadPx, r.Fill), clearPixelSelection: true);
    }

    private void ApplyRotateOrFlip(string opName, Func<Document, Document> wholeDocOp)
    {
        if (_state.SelectedOnlyImages)
            _state.Commit(DocumentOps.TransformSelectedImageItems(_state.Document, _state.SelectedIds, opName));
        else
            _state.Commit(wholeDocOp(_state.Document), clearPixelSelection: true);
    }

    private async Task SkewAsync()
    {
        if (_state.Document.Items.Count > 0 && !_state.SkipFlattenPrompt)
        {
            var (ok, dontAsk) = await EditorDialogs.ShowFlattenConfirmAsync(this, "Skew Image");
            if (!ok) return;
            if (dontAsk) _state.SkipFlattenPrompt = true;
        }
        var res = await EditorDialogs.ShowSkewAsync(this, _state.Document, _state.Color2);
        if (res is { } r && (r.H != 0 || r.V != 0))
            _state.Commit(DocumentOps.Skew(_state.Document, r.H, r.V, _state.Color2), clearPixelSelection: true);
    }

    private async Task InvertColorsAsync()
    {
        if (_state.SelectedOnlyImages && _state.PixelSelection is null)
        {
            _state.Commit(DocumentOps.TransformSelectedImageItems(_state.Document, _state.SelectedIds, "invert"));
            return;
        }
        if (_state.Document.Items.Count > 0 && !_state.SkipFlattenPrompt)
        {
            var (ok, dontAsk) = await EditorDialogs.ShowFlattenConfirmAsync(this, "Invert Colors");
            if (!ok) return;
            if (dontAsk) _state.SkipFlattenPrompt = true;
        }
        _state.Commit(DocumentOps.InvertColors(_state.Document, _state.PixelSelection));
    }

    private async Task RunDestinationAsync(DestinationId id)
    {
        var dest = _destinations.FirstOrDefault(d => d.Id == id);
        if (dest is null) return;
        using var rendered = Renderer.Render(_state.Document);
        if (rendered is null) return;
        var name = _state.SourcePath is not null
            ? Path.GetFileNameWithoutExtension(_state.SourcePath)
            : FilenamePattern.Render(_settings.FilenamePattern, DateTimeOffset.Now, null, 1);
        var export = new ExportedImage(rendered, _state.Document.Image.Scale, name, _settings.FileFormat, _settings.JpegQuality);
        var res = await dest.PerformAsync(export);
        if (!res.Cancelled && !string.IsNullOrEmpty(res.Message))
            _notifier.Notify("AtlasImage", res.Message, res.FilePath);
    }

    private void OnWindowDrop(object? sender, DragEventArgs e)
    {
#pragma warning disable CS0618
        var files = e.Data.GetFiles();
#pragma warning restore CS0618
        if (files is null) return;
        foreach (var item in files)
        {
            if (item.TryGetLocalPath() is { } p && ImageImporter.IsSupportedImageFile(p))
                _launcher.OpenFile(p);
        }
    }

    private void PopulateRecentMenu(MenuItem recentMenu)
    {
        recentMenu.Items.Clear();
        if (_settings.RecentFiles.Count == 0)
        {
            recentMenu.Items.Add(new MenuItem { Header = "(Empty)", IsEnabled = false });
            return;
        }
        foreach (var path in _settings.RecentFiles)
        {
            var p = path;
            var mi = new MenuItem { Header = Path.GetFileName(p) };
            ToolTip.SetTip(mi, p);
            mi.Click += (_, _) => { if (File.Exists(p)) _launcher.OpenFile(p); };
            recentMenu.Items.Add(mi);
        }
        recentMenu.Items.Add(new Separator());
        var clear = new MenuItem { Header = "Clear Menu" };
        clear.Click += (_, _) => _settings.ClearRecentFiles();
        recentMenu.Items.Add(clear);
    }

    private void ToggleInspector()
    {
        SessionViewPrefs.ShowInspector = !SessionViewPrefs.ShowInspector;
        _inspector.IsVisible = SessionViewPrefs.ShowInspector;
    }

    private void ToggleRulers()
    {
        SessionViewPrefs.ShowRulers = !SessionViewPrefs.ShowRulers;
        _topRuler.IsVisible = SessionViewPrefs.ShowRulers;
        _leftRuler.IsVisible = SessionViewPrefs.ShowRulers;
        _rulerCorner.IsVisible = SessionViewPrefs.ShowRulers;
    }

    private void ToggleGridlines()
    {
        SessionViewPrefs.ShowGridlines = !SessionViewPrefs.ShowGridlines;
        _state.NotifyChanged();
    }

    private void ToggleStatusBar()
    {
        SessionViewPrefs.ShowStatusBar = !SessionViewPrefs.ShowStatusBar;
        _statusBar.IsVisible = SessionViewPrefs.ShowStatusBar;
    }

    private void ZoomToFit()
    {
        var vw = Math.Max(100, _scrollViewer.Bounds.Width - 64);
        var vh = Math.Max(100, _scrollViewer.Bounds.Height - 64);
        var fit = Math.Min(vw / Math.Max(1, _state.Document.CanvasSize.Width), vh / Math.Max(1, _state.Document.CanvasSize.Height));
        _state.SetZoom(Math.Min(fit, 1.0));
    }

    private static MenuItem MItem(string header, string gestureText, Action onClick)
    {
        var mi = new MenuItem { Header = string.IsNullOrEmpty(gestureText) ? header : $"{header}    {gestureText}" };
        mi.Click += (_, _) => onClick();
        return mi;
    }

    private static Button ActionBtn(string text, string tip, Action onClick)
    {
        var btn = new Button { Content = text, FontSize = AtlasTypography.MetaSize, Padding = new Thickness(8, 3) };
        ToolTip.SetTip(btn, tip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private TextBlock MonoLabel(string text) => new()
    {
        Text = text,
        FontFamily = new FontFamily(AtlasTypography.MonoFamily),
        FontSize = AtlasTypography.MonoMetaSize,
        Foreground = AtlasDesignTokens.InkMuted.ForTheme(_isDark).ToBrush(),
        VerticalAlignment = VerticalAlignment.Center
    };

    private static IBrush ToBrush(Rgba c) => new SolidColorBrush(Color.FromArgb(
        (byte)Math.Round(c.A * 255), (byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255)));
}

internal sealed class RulerControl(bool isHorizontal, bool isDark) : Control
{
    private double _zoom = 1.0;
    private double? _marker;
    private bool _isDark = isDark;

    public void SetDark(bool dark) { _isDark = dark; InvalidateVisual(); }
    public void SetScale(double zoom) { _zoom = Math.Max(0.1, zoom); InvalidateVisual(); }
    public void SetMarker(double? pos) { _marker = pos; InvalidateVisual(); }

    public override void Render(DrawingContext context)
    {
        var bg = AtlasDesignTokens.Chrome.ForTheme(_isDark).ToBrush();
        var pen = new Pen(AtlasDesignTokens.InkMuted.ForTheme(_isDark).ToBrush(), 1);
        context.FillRectangle(bg, new Rect(0, 0, Bounds.Width, Bounds.Height));

        double step = _zoom >= 2 ? 25 : _zoom >= 0.5 ? 50 : 100;
        double max = isHorizontal ? Bounds.Width : Bounds.Height;
        for (double doc = 0; doc * _zoom + 24 < max; doc += step)
        {
            double p = doc * _zoom + 24;
            if (isHorizontal) context.DrawLine(pen, new Point(p, 10), new Point(p, 20));
            else context.DrawLine(pen, new Point(10, p), new Point(20, p));
        }

        if (_marker is { } m)
        {
            var accentPen = new Pen(AtlasDesignTokens.Accent.ForTheme(_isDark).ToBrush(), 1.5);
            if (isHorizontal) context.DrawLine(accentPen, new Point(m, 0), new Point(m, 20));
            else context.DrawLine(accentPen, new Point(0, m), new Point(20, m));
        }
    }
}

public sealed class EditorLauncherImpl : IEditorLauncher
{
    private readonly AppSettings _settings;
    private readonly INotifier _notifier;
    private IReadOnlyList<IDestination> _destinations = [];
    private readonly List<EditorWindow> _openWindows = [];

    public EditorLauncherImpl(AppSettings settings, INotifier notifier)
    {
        _settings = settings;
        _notifier = notifier;
    }

    public void AttachDestinations(IReadOnlyList<IDestination> destinations) => _destinations = destinations;

    public void Open(Capture capture) => Open(capture.Image, capture.Scale, null);

    public void Open(SKBitmap image, double scale, string? sourcePath = null)
    {
        var copy = image.Copy();
        Dispatcher.UIThread.Post(() =>
        {
            var doc = new Document(new ImageRef(copy, scale));
            copy.Dispose();
            LaunchWindow(doc, sourcePath, null);
        });
    }

    public void OpenFile(string filePath)
    {
        if (!File.Exists(filePath)) return;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                var res = SidecarStore.OpenImageWithOptionalSidecar(filePath);
                _settings.AddRecentFile(filePath);
                if (!string.IsNullOrEmpty(res.WarningNotification))
                    _notifier.Notify("AtlasImage", res.WarningNotification);
                LaunchWindow(res.Document, filePath, res.Subtitle, res.LoadedFromSidecar);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Editor", $"Could not open {filePath}", ex);
                _notifier.Notify("AtlasImage", $"Could not open {Path.GetFileName(filePath)}: {ex.Message}");
            }
        });
    }

    public void OpenNewBlank(int width = 0, int height = 0)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            if (width > 0 && height > 0)
            {
                var img = ImageRef.Blank(width, height, 1.0, Rgba.White);
                LaunchWindow(new Document(img), null, null);
                return;
            }
            var spec = await EditorDialogs.ShowNewImageAsync(_openWindows.LastOrDefault(), null);
            if (spec is null) return;
            var blank = ImageRef.Blank(spec.Value.Width, spec.Value.Height, spec.Value.Scale, spec.Value.Background);
            LaunchWindow(new Document(blank), null, null);
        });
    }

    public bool OpenFromClipboard()
    {
        var clip = Win32Clipboard.TryGetImage();
        if (clip is null)
        {
            _notifier.Notify("AtlasImage", "No image on the clipboard.");
            return false;
        }
        using var bmp = clip.Value.Bitmap;
        Open(bmp, 1.0, clip.Value.SourcePath);
        return true;
    }

    private string? _bannerVersion;
    private Action? _bannerDownload;

    public void ShowUpdateBanner(string version, Action onDownload)
    {
        _bannerVersion = version;
        _bannerDownload = onDownload;
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var w in _openWindows)
                w.ShowUpdateBanner(version, onDownload);
        });
    }

    private void LaunchWindow(Document doc, string? sourcePath, string? subtitle, bool hasSidecarPair = false)
    {
        var win = new EditorWindow(doc, _settings, _destinations, this, _notifier, sourcePath, subtitle, hasSidecarPair);
        if (_bannerVersion is not null && _bannerDownload is not null)
            win.ShowUpdateBanner(_bannerVersion, _bannerDownload);
        _openWindows.Add(win);
        win.Closed += (_, _) => _openWindows.Remove(win);
        win.Show();
        win.Activate();
    }
}
