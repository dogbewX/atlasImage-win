using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AtlasImage.Core;
using AtlasImage.Hotkeys;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasImage.SettingsUI;

/// <summary>
/// Full 5-tab AtlasKit-styled Settings window (General, Hotkeys, Capture, Destinations, Editor).
/// Every change persists immediately with no Save button.
/// </summary>
public sealed class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly IHotkeyService _hotkeys;
    private readonly Action? _onOpenAbout;
    private bool _isDark;
    private Action? _refreshHotkeyWarnings;

    public SettingsWindow(AppSettings settings, IHotkeyService hotkeys, Action? onOpenAbout = null)
    {
        _settings = settings;
        _hotkeys = hotkeys;
        _onOpenAbout = onOpenAbout;
        _isDark = AtlasTheme.IsDark;

        Title = "AtlasImage Settings";
        Width = 640;
        Height = 580;
        MinWidth = 560;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        AtlasTheme.ApplyWindowChrome(this);

        Content = BuildTabs();

        // Restyle live: rebuild the tabs (every setting is already persisted) on the next UI tick,
        // never synchronously inside the Appearance combo's SelectionChanged.
        Action<bool> onThemeChanged = dark => Dispatcher.UIThread.Post(() => Restyle(dark));
        AtlasTheme.ThemeChanged += onThemeChanged;
        Closed += (_, _) => AtlasTheme.ThemeChanged -= onThemeChanged;

        _hotkeys.RegistrationStateChanged += OnRegistrationStateChanged;
        Closed += (_, _) =>
        {
            _hotkeys.RegistrationStateChanged -= OnRegistrationStateChanged;
            _hotkeys.Resume("settingsClosed");
        };
    }

    private TabControl BuildTabs()
    {
        var tabs = new TabControl
        {
            Margin = new Thickness(AtlasSpacing.S12)
        };
        tabs.Items.Add(new TabItem { Header = "General", Content = BuildGeneralTab() });
        tabs.Items.Add(new TabItem { Header = "Hotkeys", Content = BuildHotkeysTab() });
        tabs.Items.Add(new TabItem { Header = "Capture", Content = BuildCaptureTab() });
        tabs.Items.Add(new TabItem { Header = "Destinations", Content = BuildDestinationsTab() });
        tabs.Items.Add(new TabItem { Header = "Editor", Content = BuildEditorTab() });
        return tabs;
    }

    /// <summary>Selects the tab whose header equals <paramref name="header"/>; does nothing when no tab matches.</summary>
    public void SelectTab(string header)
    {
        if (Content is not TabControl tabs) return;
        for (var i = 0; i < tabs.Items.Count; i++)
        {
            if (tabs.Items[i] is TabItem { Header: string h } && h == header)
            {
                tabs.SelectedIndex = i;
                return;
            }
        }
    }

    private void Restyle(bool dark)
    {
        _isDark = dark;
        var selected = (Content as TabControl)?.SelectedIndex ?? 0;
        var tabs = BuildTabs();
        Content = tabs;
        tabs.SelectedIndex = Math.Max(0, selected);
    }

    private void OnRegistrationStateChanged() =>
        Dispatcher.UIThread.Post(() => _refreshHotkeyWarnings?.Invoke());

    private Control BuildGeneralTab()
    {
        var panel = NewTabPanel();

        var loginError = new TextBlock
        {
            FontSize = AtlasTypography.MetaSize,
            Foreground = AtlasDesignTokens.Danger.ForTheme(_isDark).ToBrush(),
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap
        };
        var startAtLogin = new CheckBox { Content = "Start AtlasImage at Windows login", IsChecked = _settings.StartAtLogin };
        startAtLogin.IsCheckedChanged += (_, _) =>
        {
            var want = startAtLogin.IsChecked == true;
            var (ok, err) = LoginItemManager.SetEnabled(want);
            if (ok)
            {
                _settings.StartAtLogin = want;
                loginError.IsVisible = false;
            }
            else
            {
                loginError.Text = err ?? "Failed to update login item.";
                loginError.IsVisible = true;
                startAtLogin.IsChecked = !want;
            }
        };
        panel.Children.Add(startAtLogin);
        panel.Children.Add(loginError);

        var showTaskbar = new CheckBox { Content = "Show open editor windows in Taskbar", IsChecked = _settings.ShowInTaskbar };
        showTaskbar.IsCheckedChanged += (_, _) => _settings.ShowInTaskbar = showTaskbar.IsChecked == true;
        panel.Children.Add(showTaskbar);

        var themeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S8 };
        themeRow.Children.Add(new TextBlock { Text = "Appearance:", VerticalAlignment = VerticalAlignment.Center });
        var modes = Enum.GetValues<AppearanceMode>();
        var themeCombo = new ComboBox { Width = 160 };
        foreach (var m in modes) themeCombo.Items.Add(m switch { AppearanceMode.System => "System (Windows)", AppearanceMode.Dark => "Atlas Dark", _ => "Atlas Light" });
        themeCombo.SelectedIndex = Math.Max(0, Array.IndexOf(modes, _settings.Appearance));
        themeCombo.SelectionChanged += (_, _) =>
        {
            if (themeCombo.SelectedIndex < 0 || themeCombo.SelectedIndex >= modes.Length) return;
            var chosen = modes[themeCombo.SelectedIndex];
            _settings.Appearance = chosen;
            AtlasTheme.SetAppearance(chosen switch { AppearanceMode.Dark => true, AppearanceMode.Light => false, _ => null });
        };
        themeRow.Children.Add(themeCombo);
        panel.Children.Add(themeRow);

        var playSound = new CheckBox { Content = "Play sound on capture and countdown ticks", IsChecked = _settings.PlaySound };
        playSound.IsCheckedChanged += (_, _) => _settings.PlaySound = playSound.IsChecked == true;
        panel.Children.Add(playSound);

        var showNotif = new CheckBox { Content = "Show notification after capture", IsChecked = _settings.ShowNotification };
        showNotif.IsCheckedChanged += (_, _) => _settings.ShowNotification = showNotif.IsChecked == true;
        panel.Children.Add(showNotif);

        var autoUpdate = new CheckBox { Content = "Automatically check for new versions", IsChecked = _settings.NotifyAboutNewVersions };
        autoUpdate.IsCheckedChanged += (_, _) => _settings.NotifyAboutNewVersions = autoUpdate.IsChecked == true;
        panel.Children.Add(autoUpdate);

        panel.Children.Add(Divider());
        panel.Children.Add(SectionHeading("MOVING SETTINGS BETWEEN PCS"));

        var transferRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S8 };
        var exportBtn = new Button { Content = "Export settings…" };
        exportBtn.Click += async (_, _) => await ExportSettingsAsync();
        var importBtn = new Button { Content = "Import settings…" };
        importBtn.Click += async (_, _) => await ImportSettingsAsync();
        transferRow.Children.Add(exportBtn);
        transferRow.Children.Add(importBtn);
        panel.Children.Add(transferRow);

        var transferStatus = new TextBlock
        {
            Name = "TransferStatus",
            FontSize = AtlasTypography.MetaSize,
            Foreground = MutedBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        panel.Children.Add(transferStatus);

        panel.Children.Add(Divider());
        panel.Children.Add(SectionHeading("ADVANCED"));

        var debugBox = new CheckBox
        {
            Content = "Debug mode (write crash report on uncaught errors; takes effect on next launch)",
            IsChecked = _settings.DebugMode
        };
        debugBox.IsCheckedChanged += (_, _) => _settings.DebugMode = debugBox.IsChecked == true;
        panel.Children.Add(debugBox);

        panel.Children.Add(Divider());
        var aboutRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S12 };
        aboutRow.Children.Add(new TextBlock
        {
            Text = $"AtlasImage {Product.Version}",
            FontSize = AtlasTypography.CalloutSize,
            Foreground = MutedBrush(),
            VerticalAlignment = VerticalAlignment.Center
        });
        var aboutBtn = new Button { Content = "About AtlasImage…" };
        aboutBtn.Click += (_, _) => _onOpenAbout?.Invoke();
        aboutRow.Children.Add(aboutBtn);
        var ghBtn = new Button { Content = "GitHub" };
        ghBtn.Click += (_, _) => Process.Start(new ProcessStartInfo(Product.RepoUrl) { UseShellExecute = true });
        aboutRow.Children.Add(ghBtn);
        panel.Children.Add(aboutRow);

        return new ScrollViewer { Content = panel };
    }

    private Control BuildHotkeysTab()
    {
        var panel = NewTabPanel();
        panel.Children.Add(new TextBlock
        {
            Text = "Click a field and press any key combination. Conflicts and Windows-reserved shortcuts are warned about, not blocked.",
            FontSize = AtlasTypography.CalloutSize,
            Foreground = MutedBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        var rows = new Dictionary<ShortcutAction, (HotkeyRecorderControl Recorder, TextBlock Warning)>();

        void RefreshWarnings()
        {
            foreach (var (action, (_, warnLabel)) in rows)
            {
                var warnings = ShortcutConflicts.GetWarnings(
                    action, _hotkeys.GetCombo(action), _hotkeys.GetCombo, _hotkeys.GetRegistrationState(action));
                warnLabel.Text = string.Join(" · ", warnings);
                warnLabel.IsVisible = warnings.Count > 0;
            }
        }

        foreach (var action in Enum.GetValues<ShortcutAction>())
        {
            var act = action;
            var outer = new StackPanel { Spacing = 2 };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };

            grid.Children.Add(new TextBlock
            {
                Text = HotkeyDefaults.GetActionTitle(act),
                FontSize = AtlasTypography.BodySize,
                VerticalAlignment = VerticalAlignment.Center
            });

            var recorder = new HotkeyRecorderControl(_hotkeys.GetCombo(act));
            Grid.SetColumn(recorder, 1);
            recorder.Margin = new Thickness(0, 0, AtlasSpacing.S6, 0);
            recorder.RecordingStateChanged += recording =>
            {
                if (recording) _hotkeys.Suspend("recorderStarted");
                else _hotkeys.Resume("recorderEnded");
            };
            recorder.ComboChanged += combo =>
            {
                _hotkeys.SetCombo(act, combo);
                RefreshWarnings();
            };
            grid.Children.Add(recorder);

            var clearBtn = new Button { Content = "Clear", FontSize = AtlasTypography.MetaSize, Margin = new Thickness(0, 0, AtlasSpacing.S4, 0) };
            Grid.SetColumn(clearBtn, 2);
            clearBtn.Click += (_, _) =>
            {
                _hotkeys.SetCombo(act, null);
                recorder.Combo = null;
                RefreshWarnings();
            };
            grid.Children.Add(clearBtn);

            var resetBtn = new Button { Content = "Reset", FontSize = AtlasTypography.MetaSize };
            Grid.SetColumn(resetBtn, 3);
            resetBtn.Click += (_, _) =>
            {
                _hotkeys.ResetToDefault(act);
                recorder.Combo = _hotkeys.GetCombo(act);
                RefreshWarnings();
            };
            grid.Children.Add(resetBtn);

            var warn = new TextBlock
            {
                FontSize = AtlasTypography.MetaSize,
                Foreground = AtlasDesignTokens.StateBlocked.ForTheme(_isDark).ToBrush(),
                IsVisible = false
            };

            outer.Children.Add(grid);
            outer.Children.Add(warn);
            panel.Children.Add(outer);
            rows[act] = (recorder, warn);
        }

        RefreshWarnings();
        _refreshHotkeyWarnings = RefreshWarnings;

        panel.Children.Add(Divider());
        var resetAllBtn = new Button { Content = "Reset all to defaults", HorizontalAlignment = HorizontalAlignment.Left };
        resetAllBtn.Click += async (_, _) =>
        {
            bool confirmed = false;
            var yesBtn = new Button { Content = "Reset All", IsDefault = true, Background = AtlasDesignTokens.Danger.ForTheme(_isDark).ToBrush(), Foreground = Brushes.White };
            var noBtn = new Button { Content = "Cancel", IsCancel = true };
            var confirmDlg = new Window
            {
                Title = "Reset All Hotkeys",
                Width = 360,
                Height = 160,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel
                {
                    Margin = new Thickness(AtlasSpacing.S20),
                    Spacing = AtlasSpacing.S12,
                    Children =
                    {
                        new TextBlock { Text = "Restore every capture hotkey to its initial default?", TextWrapping = TextWrapping.Wrap },
                        new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { noBtn, yesBtn } }
                    }
                }
            };
            AtlasTheme.ApplyWindowChrome(confirmDlg);
            noBtn.Click += (_, _) => confirmDlg.Close();
            yesBtn.Click += (_, _) => { confirmed = true; confirmDlg.Close(); };
            await confirmDlg.ShowDialog(this);
            if (!confirmed) return;

            _hotkeys.ResetAllToDefaults();
            foreach (var (act, (rec, _)) in rows)
                rec.Combo = _hotkeys.GetCombo(act);
            RefreshWarnings();
        };
        panel.Children.Add(resetAllBtn);

        return new ScrollViewer { Content = panel };
    }

    private Control BuildCaptureTab()
    {
        var panel = NewTabPanel();

        var delayRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S8 };
        delayRow.Children.Add(new TextBlock { Text = "Capture after delay (seconds):", VerticalAlignment = VerticalAlignment.Center });
        var delayBox = new NumericUpDown { Minimum = 0, Maximum = 60, Increment = 1, Value = _settings.CaptureDelaySeconds, Width = 110 };
        delayBox.ValueChanged += (_, _) => _settings.CaptureDelaySeconds = (int)(delayBox.Value ?? 0);
        delayRow.Children.Add(delayBox);
        delayRow.Children.Add(new TextBlock { Text = "(0 uses 3 s when triggered)", FontSize = AtlasTypography.MetaSize, Foreground = MutedBrush(), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(delayRow);

        var cursorBox = new CheckBox { Content = "Include mouse pointer (area and full-screen captures)", IsChecked = _settings.IncludeCursor };
        cursorBox.IsCheckedChanged += (_, _) => _settings.IncludeCursor = cursorBox.IsChecked == true;
        panel.Children.Add(cursorBox);

        var shadowBox = new CheckBox { Content = "Include window shadow", IsChecked = _settings.IncludeWindowShadow };
        shadowBox.IsCheckedChanged += (_, _) => _settings.IncludeWindowShadow = shadowBox.IsChecked == true;
        panel.Children.Add(shadowBox);

        var loupeBox = new CheckBox { Content = "Show 8× magnifier loupe while selecting (press M in overlay to toggle)", IsChecked = _settings.LoupeEnabled };
        loupeBox.IsCheckedChanged += (_, _) => _settings.LoupeEnabled = loupeBox.IsChecked == true;
        panel.Children.Add(loupeBox);

        panel.Children.Add(Divider());

        var resizeBox = new CheckBox { Content = "Automatically shrink very large captures", IsChecked = _settings.AutoResizeLarge };
        var maxPxRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S8, IsEnabled = _settings.AutoResizeLarge };
        maxPxRow.Children.Add(new TextBlock { Text = "Longest side (px):", VerticalAlignment = VerticalAlignment.Center });
        var maxPxSlider = new Slider { Minimum = 1000, Maximum = 8000, Value = _settings.AutoResizeMaxPx, Width = 220, TickFrequency = 250, IsSnapToTickEnabled = true };
        var maxPxLabel = new TextBlock { Text = $"{_settings.AutoResizeMaxPx} px", FontFamily = new FontFamily(AtlasTypography.MonoFamily), VerticalAlignment = VerticalAlignment.Center };
        maxPxSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                var v = (int)Math.Round(maxPxSlider.Value);
                _settings.AutoResizeMaxPx = v;
                maxPxLabel.Text = $"{v} px";
            }
        };
        maxPxRow.Children.Add(maxPxSlider);
        maxPxRow.Children.Add(maxPxLabel);

        resizeBox.IsCheckedChanged += (_, _) =>
        {
            var on = resizeBox.IsChecked == true;
            _settings.AutoResizeLarge = on;
            maxPxRow.IsEnabled = on;
        };

        panel.Children.Add(resizeBox);
        panel.Children.Add(maxPxRow);

        return new ScrollViewer { Content = panel };
    }

    private Control BuildDestinationsTab()
    {
        var panel = NewTabPanel();

        // Default destination picker
        var destRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S8 };
        destRow.Children.Add(new TextBlock { Text = "After capturing:", VerticalAlignment = VerticalAlignment.Center });
        var destItems = new List<(string Label, DestinationId? Id)>
        {
            ("Ask every time", null),
            ("Open in Editor", DestinationId.Editor),
            ("Copy to clipboard", DestinationId.Clipboard),
            ("Save to folder", DestinationId.File),
            ("Send as mail", DestinationId.Mail),
            ("Share…", DestinationId.Share),
            ("Print…", DestinationId.Print)
        };
        var destCombo = new ComboBox { Width = 200 };
        foreach (var item in destItems) destCombo.Items.Add(item.Label);
        destCombo.SelectedIndex = Math.Max(0, destItems.FindIndex(d => d.Id == _settings.DefaultDestination));
        destCombo.SelectionChanged += (_, _) =>
        {
            if (destCombo.SelectedIndex >= 0 && destCombo.SelectedIndex < destItems.Count)
                _settings.DefaultDestination = destItems[destCombo.SelectedIndex].Id;
        };
        destRow.Children.Add(destCombo);
        panel.Children.Add(destRow);

        var autoCopy = new CheckBox { Content = "Always copy to clipboard", IsChecked = _settings.AutoCopyToClipboard };
        autoCopy.IsCheckedChanged += (_, _) => _settings.AutoCopyToClipboard = autoCopy.IsChecked == true;
        panel.Children.Add(autoCopy);

        var autoSave = new CheckBox { Content = "Always save to folder", IsChecked = _settings.AutoSaveToFolder };
        autoSave.IsCheckedChanged += (_, _) => _settings.AutoSaveToFolder = autoSave.IsChecked == true;
        panel.Children.Add(autoSave);

        panel.Children.Add(Divider());

        // Save folder
        var folderRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        var folderBox = new TextBox { Text = _settings.EffectiveSaveFolder, IsReadOnly = true, Margin = new Thickness(0, 0, AtlasSpacing.S6, 0) };
        var chooseBtn = new Button { Content = "Choose…", Margin = new Thickness(0, 0, AtlasSpacing.S4, 0) };
        chooseBtn.Click += async (_, _) =>
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose save folder", AllowMultiple = false });
            if (picked.FirstOrDefault()?.TryGetLocalPath() is { } local)
            {
                _settings.SaveFolderPath = local;
                folderBox.Text = local;
            }
        };
        var revealBtn = new Button { Content = "Reveal in Explorer" };
        revealBtn.Click += (_, _) =>
        {
            Directory.CreateDirectory(_settings.EffectiveSaveFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_settings.EffectiveSaveFolder}\"") { UseShellExecute = true });
        };
        Grid.SetColumn(chooseBtn, 1);
        Grid.SetColumn(revealBtn, 2);
        folderRow.Children.Add(folderBox);
        folderRow.Children.Add(chooseBtn);
        folderRow.Children.Add(revealBtn);
        panel.Children.Add(new TextBlock { Text = "Save folder:", FontSize = AtlasTypography.CalloutSize });
        panel.Children.Add(folderRow);

        // Filename pattern + live preview
        panel.Children.Add(new TextBlock { Text = "Filename pattern:", FontSize = AtlasTypography.CalloutSize });
        var patternBox = new TextBox { Text = _settings.FilenamePattern };
        var previewLabel = new TextBlock { FontFamily = new FontFamily(AtlasTypography.MonoFamily), FontSize = AtlasTypography.MonoMetaSize, Foreground = MutedBrush() };
        var patternWarn = new TextBlock { FontSize = AtlasTypography.MetaSize, Foreground = AtlasDesignTokens.StateBlocked.ForTheme(_isDark).ToBrush(), IsVisible = false };

        void UpdatePreview()
        {
            var p = patternBox.Text ?? string.Empty;
            var ext = _settings.FileFormat.ToString().ToLowerInvariant();
            if (ext == "jpeg") ext = "jpg";
            previewLabel.Text = "Preview: " + FilenamePattern.Render(p, DateTimeOffset.Now, "Notepad", 1) + "." + ext;
            patternWarn.IsVisible = !FilenamePattern.IsValid(p);
            patternWarn.Text = "Pattern contains unbalanced { } braces.";
        }

        patternBox.TextChanged += (_, _) =>
        {
            _settings.FilenamePattern = patternBox.Text ?? "AtlasImage {yyyy-MM-dd} at {HH.mm.ss}";
            UpdatePreview();
        };
        panel.Children.Add(patternBox);
        panel.Children.Add(previewLabel);
        panel.Children.Add(patternWarn);
        panel.Children.Add(new TextBlock
        {
            Text = "Tokens: {yyyy-MM-dd}, {HH.mm.ss}, {app}, {counter}",
            FontSize = AtlasTypography.MetaSize,
            Foreground = MutedBrush()
        });

        // Format + JPEG quality
        var fmtRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S8 };
        fmtRow.Children.Add(new TextBlock { Text = "Image format:", VerticalAlignment = VerticalAlignment.Center });
        var formats = Enum.GetValues<ImageFormat>();
        var fmtCombo = new ComboBox { Width = 140 };
        foreach (var f in formats) fmtCombo.Items.Add(f.ToString().ToUpperInvariant());
        fmtCombo.SelectedIndex = Array.IndexOf(formats, _settings.FileFormat);

        var jpegRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S8, IsVisible = _settings.FileFormat == ImageFormat.Jpeg };
        jpegRow.Children.Add(new TextBlock { Text = "JPEG quality:", VerticalAlignment = VerticalAlignment.Center });
        var qSlider = new Slider { Minimum = 50, Maximum = 100, Value = Math.Round(_settings.JpegQuality * 100), Width = 180 };
        var qLabel = new TextBlock { Text = $"{Math.Round(_settings.JpegQuality * 100)}%", FontFamily = new FontFamily(AtlasTypography.MonoFamily), VerticalAlignment = VerticalAlignment.Center };
        qSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
            {
                var pct = Math.Round(qSlider.Value);
                _settings.JpegQuality = pct / 100.0;
                qLabel.Text = $"{pct}%";
            }
        };
        jpegRow.Children.Add(qSlider);
        jpegRow.Children.Add(qLabel);

        fmtCombo.SelectionChanged += (_, _) =>
        {
            if (fmtCombo.SelectedIndex >= 0 && fmtCombo.SelectedIndex < formats.Length)
            {
                _settings.FileFormat = formats[fmtCombo.SelectedIndex];
                jpegRow.IsVisible = _settings.FileFormat == ImageFormat.Jpeg;
                UpdatePreview();
            }
        };
        fmtRow.Children.Add(fmtCombo);
        panel.Children.Add(fmtRow);
        panel.Children.Add(jpegRow);
        UpdatePreview();

        var sidecarBox = new CheckBox
        {
            Content = "Keep annotations editable (saves a .screenshot.json next to editor saves)",
            IsChecked = _settings.SaveSidecar
        };
        sidecarBox.IsCheckedChanged += (_, _) => _settings.SaveSidecar = sidecarBox.IsChecked == true;
        panel.Children.Add(sidecarBox);

        return new ScrollViewer { Content = panel };
    }

    private Control BuildEditorTab()
    {
        var panel = NewTabPanel();

        var hintsBox = new CheckBox { Content = "Show hints on editor tools", IsChecked = _settings.ShowTextHints };
        hintsBox.IsCheckedChanged += (_, _) => _settings.ShowTextHints = hintsBox.IsChecked == true;
        panel.Children.Add(hintsBox);

        var expandRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S8 };
        expandRow.Children.Add(new TextBlock { Text = "Pixels added by Expand Canvas:", VerticalAlignment = VerticalAlignment.Center });
        var expandBox = new NumericUpDown { Minimum = 1, Maximum = 1000, Increment = 5, Value = _settings.ExpandCanvasPx, Width = 110 };
        expandBox.ValueChanged += (_, _) => _settings.ExpandCanvasPx = (int)(expandBox.Value ?? 20);
        expandRow.Children.Add(expandBox);
        panel.Children.Add(expandRow);

        panel.Children.Add(Divider());
        panel.Children.Add(SectionHeading("DEFAULT STYLE FOR NEW OBJECTS"));

        string defStroke = "#F44336";
        double defLineWidth = 2.0;
        bool defShadow = false;
        string defFontFamily = "Segoe UI";
        double defFontSize = 16;
        if (!string.IsNullOrWhiteSpace(_settings.EditorDefaultsJson))
        {
            try
            {
                using var jdoc = JsonDocument.Parse(_settings.EditorDefaultsJson);
                var r = jdoc.RootElement;
                if (r.TryGetProperty("stroke", out var st) && st.GetString() is { } s) defStroke = s;
                if (r.TryGetProperty("lineWidth", out var lw)) defLineWidth = lw.GetDouble();
                if (r.TryGetProperty("shadow", out var sh)) defShadow = sh.GetBoolean();
                if (r.TryGetProperty("fontFamily", out var ff) && ff.GetString() is { } fam) defFontFamily = fam;
                if (r.TryGetProperty("fontSize", out var fs)) defFontSize = fs.GetDouble();
            }
            catch { }
        }

        void SaveDefaults()
        {
            _settings.EditorDefaultsJson = JsonSerializer.Serialize(new
            {
                stroke = defStroke,
                lineWidth = defLineWidth,
                shadow = defShadow,
                fontSize = defFontSize,
                fontFamily = defFontFamily
            });
        }

        var styleRow1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S8 };
        styleRow1.Children.Add(new TextBlock { Text = "Color:", VerticalAlignment = VerticalAlignment.Center });
        var colorBox = new TextBox { Text = defStroke, Width = 88, FontFamily = new FontFamily(AtlasTypography.MonoFamily) };
        colorBox.TextChanged += (_, _) => { if (!string.IsNullOrWhiteSpace(colorBox.Text)) { defStroke = colorBox.Text.Trim(); SaveDefaults(); } };
        styleRow1.Children.Add(colorBox);
        styleRow1.Children.Add(new TextBlock { Text = "Line width:", VerticalAlignment = VerticalAlignment.Center });
        var lwBox = new NumericUpDown { Minimum = 1, Maximum = 24, Increment = 1, Value = (decimal)defLineWidth, Width = 92 };
        lwBox.ValueChanged += (_, _) => { defLineWidth = (double)(lwBox.Value ?? 2); SaveDefaults(); };
        styleRow1.Children.Add(lwBox);
        var shBox = new CheckBox { Content = "Drop shadow", IsChecked = defShadow, VerticalAlignment = VerticalAlignment.Center };
        shBox.IsCheckedChanged += (_, _) => { defShadow = shBox.IsChecked == true; SaveDefaults(); };
        styleRow1.Children.Add(shBox);
        panel.Children.Add(styleRow1);

        var styleRow2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S8 };
        styleRow2.Children.Add(new TextBlock { Text = "Font:", VerticalAlignment = VerticalAlignment.Center });
        var fontCombo = new ComboBox { Width = 160 };
        string[] fontChoices = ["Segoe UI", "Arial", "Calibri", "Consolas", "Cascadia Mono", "Georgia", "Times New Roman"];
        foreach (var f in fontChoices) fontCombo.Items.Add(f);
        fontCombo.SelectedIndex = Math.Max(0, Array.IndexOf(fontChoices, defFontFamily));
        fontCombo.SelectionChanged += (_, _) => { if (fontCombo.SelectedIndex >= 0) { defFontFamily = fontChoices[fontCombo.SelectedIndex]; SaveDefaults(); } };
        styleRow2.Children.Add(fontCombo);
        styleRow2.Children.Add(new TextBlock { Text = "Size:", VerticalAlignment = VerticalAlignment.Center });
        var fsBox = new NumericUpDown { Minimum = 8, Maximum = 96, Increment = 2, Value = (decimal)defFontSize, Width = 92 };
        fsBox.ValueChanged += (_, _) => { defFontSize = (double)(fsBox.Value ?? 16); SaveDefaults(); };
        styleRow2.Children.Add(fsBox);
        panel.Children.Add(styleRow2);

        panel.Children.Add(Divider());
        panel.Children.Add(SectionHeading("BULLET SYMBOLS (TOGGLE & ORDER)"));
        panel.Children.Add(new TextBlock
        {
            Text = "Choose symbols and reorder them with ← / →:",
            FontSize = AtlasTypography.CalloutSize,
            Foreground = MutedBrush()
        });

        var bulletOpts = BulletOptions.Load(_settings.BulletsJson);
        var orderHost = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        void RebuildOrderStrip()
        {
            orderHost.Children.Clear();
            for (int i = 0; i < bulletOpts.Symbols.Count; i++)
            {
                int idx = i;
                var sym = bulletOpts.Symbols[idx];
                var pill = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
                var left = new Button { Content = "‹", Padding = new Thickness(3, 0), FontSize = 11, IsEnabled = idx > 0 };
                left.Click += (_, _) =>
                {
                    (bulletOpts.Symbols[idx - 1], bulletOpts.Symbols[idx]) = (bulletOpts.Symbols[idx], bulletOpts.Symbols[idx - 1]);
                    _settings.BulletsJson = bulletOpts.ToJson();
                    RebuildOrderStrip();
                };
                var right = new Button { Content = "›", Padding = new Thickness(3, 0), FontSize = 11, IsEnabled = idx < bulletOpts.Symbols.Count - 1 };
                right.Click += (_, _) =>
                {
                    (bulletOpts.Symbols[idx + 1], bulletOpts.Symbols[idx]) = (bulletOpts.Symbols[idx], bulletOpts.Symbols[idx + 1]);
                    _settings.BulletsJson = bulletOpts.ToJson();
                    RebuildOrderStrip();
                };
                pill.Children.Add(left);
                pill.Children.Add(new TextBlock { Text = sym, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0) });
                pill.Children.Add(right);
                orderHost.Children.Add(new Border
                {
                    BorderBrush = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush(),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(2),
                    Child = pill
                });
            }
        }
        RebuildOrderStrip();
        panel.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = orderHost });

        var wrap = new WrapPanel { MaxWidth = 520 };
        foreach (var sym in BulletOptions.Catalog)
        {
            var s = sym;
            var toggle = new CheckBox
            {
                Content = s,
                IsChecked = bulletOpts.Symbols.Contains(s),
                Margin = new Thickness(0, 0, AtlasSpacing.S12, AtlasSpacing.S6)
            };
            toggle.IsCheckedChanged += (_, _) =>
            {
                if (toggle.IsChecked == true)
                {
                    if (!bulletOpts.Symbols.Contains(s)) bulletOpts.Symbols.Add(s);
                }
                else if (bulletOpts.Symbols.Count > 1)
                {
                    bulletOpts.Symbols.Remove(s);
                }
                else
                {
                    toggle.IsChecked = true;
                }
                _settings.BulletsJson = bulletOpts.ToJson();
                RebuildOrderStrip();
            };
            wrap.Children.Add(toggle);
        }
        panel.Children.Add(wrap);

        return new ScrollViewer { Content = panel };
    }

    private async Task ExportSettingsAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export AtlasImage Settings",
            SuggestedFileName = "AtlasImage-Settings.json",
            DefaultExtension = "json",
            FileTypeChoices = [new FilePickerFileType("JSON files") { Patterns = ["*.json"] }]
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        var data = new SettingsTransfer(_settings, _hotkeys).ExportJson();
        await File.WriteAllBytesAsync(path, data);
    }

    private async Task ImportSettingsAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import AtlasImage Settings",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("JSON files") { Patterns = ["*.json"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            var summary = new SettingsTransfer(_settings, _hotkeys).ImportJson(bytes);
            var msg = summary.IsClean
                ? "Settings imported cleanly."
                : $"Imported with skipped items:\nSettings: {string.Join(", ", summary.SkippedSettings)}\nShortcuts: {string.Join(", ", summary.SkippedShortcuts)}";
            var dlg = new Window
            {
                Title = "Import Settings",
                Width = 400,
                Height = 190,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel
                {
                    Margin = new Thickness(AtlasSpacing.S20),
                    Spacing = AtlasSpacing.S12,
                    Children =
                    {
                        new TextBlock { Text = msg, TextWrapping = TextWrapping.Wrap },
                        new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right }
                    }
                }
            };
            AtlasTheme.ApplyWindowChrome(dlg, _isDark);
            ((Button)((StackPanel)dlg.Content).Children[1]).Click += (_, _) => dlg.Close();
            await dlg.ShowDialog(this);
        }
        catch (Exception ex)
        {
            AppLogger.Error("SettingsUI", "Import failed", ex);
        }
    }

    private StackPanel NewTabPanel() => new()
    {
        Margin = new Thickness(AtlasSpacing.S16),
        Spacing = AtlasSpacing.S10
    };

    private Border Divider() => new()
    {
        Height = 1,
        Background = AtlasDesignTokens.Border.ForTheme(_isDark).ToBrush(),
        Margin = new Thickness(0, AtlasSpacing.S6)
    };

    private TextBlock SectionHeading(string text) => new()
    {
        Text = text,
        FontSize = AtlasTypography.SectionLabelSize,
        FontWeight = FontWeight.Bold,
        Foreground = MutedBrush()
    };

    private IBrush MutedBrush() => AtlasDesignTokens.InkMuted.ForTheme(_isDark).ToBrush();
}
