using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AtlasKitWin.Controls;
using AtlasKitWin.License;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;
using AtlasKitWin.Updates;
using Xunit;

namespace AtlasKitWin.Tests;

public sealed class AtlasKitTests
{
    [Fact]
    public void DesignTokens_LoadsAllCoreTokensAndAnnotationSwatches()
    {
        Assert.Equal("#0d1117", AtlasDesignTokens.Surface.Dark.ToHex());
        Assert.Equal("#ffffff", AtlasDesignTokens.Surface.Light.ToHex());
        Assert.Equal("#e6edf3", AtlasDesignTokens.Ink.Dark.ToHex());
        Assert.Equal("#1f2328", AtlasDesignTokens.Ink.Light.ToHex());
        Assert.Equal("#0a84ff", AtlasDesignTokens.Accent.Dark.ToHex());
        Assert.Equal("#007aff", AtlasDesignTokens.Accent.Light.ToHex());
        Assert.Equal(12, AtlasDesignTokens.AnnotationSwatches.Count);
        Assert.Equal("#f44336", AtlasDesignTokens.AnnotationSwatches[0].Color.ToHex());
        Assert.Equal("#ffffff", AtlasDesignTokens.AnnotationSwatches[11].Color.ToHex());
    }

    [Fact]
    public void DesignTokens_MeetWcagContrastPromises()
    {
        Assert.True(AtlasRgb.ContrastRatio(AtlasDesignTokens.Ink.Dark, AtlasDesignTokens.Surface.Dark) >= 10.0);
        Assert.True(AtlasRgb.ContrastRatio(AtlasDesignTokens.Ink.Light, AtlasDesignTokens.Surface.Light) >= 10.0);
        Assert.True(AtlasRgb.ContrastRatio(AtlasDesignTokens.InkMuted.Dark, AtlasDesignTokens.Surface.Dark) >= 4.5);
        Assert.True(AtlasRgb.ContrastRatio(AtlasDesignTokens.InkMuted.Light, AtlasDesignTokens.Surface.Light) >= 4.5);
        Assert.True(AtlasRgb.ContrastRatio(AtlasDesignTokens.StateWorking.Dark, AtlasDesignTokens.Surface.Dark) >= 4.8);
        Assert.True(AtlasRgb.ContrastRatio(AtlasDesignTokens.StateDone.Light, AtlasDesignTokens.Surface.Light) >= 4.8);
    }

    [Fact]
    public void Eula_LoadsVersion1AndSupportsCliOverride()
    {
        var text = AtlasEula.GetText();
        Assert.Contains("Atlas Suite", text);
        Assert.Contains("Gary Howe", text);
        Assert.False(AtlasEula.IsAccepted(0));
        Assert.True(AtlasEula.IsAccepted(1));
        Assert.True(AtlasEula.IsAccepted(0, ["-atlas.eula.acceptedVersion", "1"]));
    }

    [Fact]
    public void AppVersion_ParsesAndComparesCorrectly()
    {
        Assert.True(AppVersion.TryParse("v1.0.5", out var v105));
        Assert.True(AppVersion.TryParse("1.1.0", out var v110));
        Assert.True(v110 > v105);
        Assert.False(AppVersion.TryParse("invalid", out _));
    }

    [Fact]
    public void UpdateManifest_ValidatesUrlAndParsesWindowsEntry()
    {
        const string json = """
        {
          "schema": 1,
          "apps": {
            "atlasimage-win": {
              "version": "1.2.0",
              "released": "2026-12-03",
              "installer": "https://github.com/dogbewX/AtlasSuite/raw/main/releases/windows/atlasimage/AtlasImage-1.2.0-setup-x64.exe",
              "zip": "https://github.com/dogbewX/AtlasSuite/raw/main/releases/windows/atlasimage/AtlasImage-1.2.0-win-x64.zip"
            }
          }
        }
        """;
        var info = UpdateManifest.Parse(Encoding.UTF8.GetBytes(json), "atlasimage-win");
        Assert.NotNull(info);
        Assert.Equal("1.2.0", info!.Version);
        Assert.True(UpdateManifest.IsAllowedDownloadUrl(info.DownloadUrl));
        Assert.False(UpdateManifest.IsAllowedDownloadUrl(new Uri("https://evil.example.com/dogbewX/AtlasSuite/x.exe")));
        Assert.False(UpdateManifest.IsAllowedDownloadUrl(new Uri("https://github.com/dogbewX/AtlasSuite/../other/x.exe")));
    }

    [Fact]
    public async Task UpdateChecker_PresentsDialogOnLaunchBannerOnScheduledAndRespectsSkip()
    {
        const string json = """
        {
          "schema": 1,
          "apps": {
            "atlasimage-win": {
              "version": "1.2.0",
              "installer": "https://github.com/dogbewX/AtlasSuite/raw/main/releases/windows/atlasimage/AtlasImage-1.2.0-setup-x64.exe"
            }
          }
        }
        """;
        var checker = new UpdateChecker("AtlasImage", "atlasimage-win", "1.0.0", new FakeFetcher(Encoding.UTF8.GetBytes(json), 200));
        var (outcome, _) = await checker.CheckAsync();
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, outcome.Status);

        Assert.Equal(UpdatePresentationKind.Dialog, checker.ResolvePresentation(UpdateCheckTrigger.Launch, outcome, null).Kind);
        Assert.Equal(UpdatePresentationKind.BannerOnly, checker.ResolvePresentation(UpdateCheckTrigger.Scheduled, outcome, null).Kind);
        Assert.Equal(UpdatePresentationKind.Nothing, checker.ResolvePresentation(UpdateCheckTrigger.Launch, outcome, "1.2.0").Kind);
        Assert.Equal(UpdatePresentationKind.Dialog, checker.ResolvePresentation(UpdateCheckTrigger.Manual, outcome, "1.2.0").Kind);
    }

    [Fact]
    public void Tokens_EveryMetricMatchesTokensJson()
    {
        using var doc = JsonDocument.Parse(AtlasDesignTokens.RawJson);
        var root = doc.RootElement;

        static double Px(string value) => double.Parse(value.EndsWith("px", StringComparison.Ordinal) ? value[..^2] : value, CultureInfo.InvariantCulture);

        static string Pascal(string kebab) => string.Concat(kebab.Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

        static Dictionary<string, double> Constants(Type type) => type
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(double))
            .ToDictionary(f => f.Name, f => (double)f.GetRawConstantValue()!);

        static void AssertBothWays(string group, Dictionary<string, double> expected, Type type, params string[] allowedWithoutToken)
        {
            var constants = Constants(type);
            foreach (var (name, value) in expected)
            {
                Assert.True(constants.TryGetValue(name, out var actual), $"{group}: {type.Name}.{name} is missing.");
                Assert.True(Math.Abs(actual - value) < 1e-9, $"{group}: {type.Name}.{name} = {actual}, tokens.json says {value}.");
            }
            foreach (var name in constants.Keys)
            {
                if (allowedWithoutToken.Contains(name)) continue;
                Assert.True(expected.ContainsKey(name), $"{group}: {type.Name}.{name} has no tokens.json entry.");
            }
        }

        IEnumerable<(string Name, string Value)> Tokens(string group) => root.GetProperty(group).GetProperty("tokens").EnumerateArray()
            .Select(t => (t.GetProperty("name").GetString()!, t.GetProperty("value").GetString()!));

        var spacing = Tokens("spacing").ToDictionary(t => "S" + t.Name["space-".Length..], t => Px(t.Value));
        AssertBothWays("spacing", spacing, typeof(AtlasSpacing));

        var radius = Tokens("radius").Where(t => t.Name != "radius-icon")
            .ToDictionary(t => Pascal(t.Name["radius-".Length..]), t => Px(t.Value));
        AssertBothWays("radius", radius, typeof(AtlasRadius));

        var layout = Tokens("layout").ToDictionary(t => Pascal(t.Name), t => Px(t.Value));
        AssertBothWays("layout", layout, typeof(AtlasLayout), nameof(AtlasLayout.DestinationTileWidth), nameof(AtlasLayout.DestinationTileHeight));

        var opacity = Tokens("opacity").ToDictionary(t => Pascal(t.Name["opacity-".Length..]), t => Px(t.Value));
        AssertBothWays("opacity", opacity, typeof(AtlasOpacity));

        var type = new Dictionary<string, double>();
        foreach (var group in root.GetProperty("type").GetProperty("groups").EnumerateArray())
        {
            foreach (var style in group.GetProperty("styles").EnumerateArray())
                type[Pascal(style.GetProperty("name").GetString()!) + "Size"] = Px(style.GetProperty("fontSize").GetString()!);
        }
        Assert.Contains("MetaStrongSize", type.Keys);
        Assert.Contains("DocH1Size", type.Keys);
        AssertBothWays("type", type, typeof(AtlasTypography));

        Assert.Equal(300, AtlasLayout.InspectorWidth);
        Assert.Equal(16, AtlasLayout.EditorTextInsetX);
        Assert.Equal(8, AtlasLayout.EditorTextInsetY);
    }

    [Fact]
    public void Tokens_TerminalAndStatusPalettesMatchTokensJson()
    {
        using var doc = JsonDocument.Parse(AtlasDesignTokens.RawJson);
        var raw = doc.RootElement.GetProperty("color").GetProperty("tokens").EnumerateArray()
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("value").Clone());

        string RawHex(string name, bool dark)
        {
            var value = raw[name];
            var hex = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetProperty(dark ? "dark" : "light").GetString()!;
            return hex.ToLowerInvariant();
        }

        foreach (var dark in new[] { true, false })
        {
            var palette = AtlasDesignTokens.GetTerminalPalette(dark);
            Assert.Equal(16, palette.Ansi.Count);
            for (var i = 0; i < 16; i++)
                Assert.Equal(RawHex($"ansi-{i}", dark), palette.Ansi[i].ToHex());
            Assert.Equal(RawHex("surface", dark), palette.Surface.ToHex());
            Assert.Equal(RawHex("ink", dark), palette.Ink.ToHex());
            Assert.Equal(AtlasDesignTokens.Selection.ForTheme(dark), palette.Selection);

            foreach (var status in new[] { AtlasStatus.Working, AtlasStatus.Blocked, AtlasStatus.Done, AtlasStatus.Idle })
            {
                var fg = AtlasStatusPalette.ColorFor(status, dark);
                foreach (var bg in new[] { AtlasDesignTokens.Surface, AtlasDesignTokens.SurfaceMuted, AtlasDesignTokens.Control })
                {
                    var ratio = AtlasRgb.ContrastRatio(fg, bg.ForTheme(dark));
                    Assert.True(ratio >= 4.5, $"{status} ({(dark ? "dark" : "light")}) contrast {ratio:F2} < 4.5");
                }
            }
        }

        Assert.Equal(AtlasDesignTokens.TerminalDark.Ansi, AtlasDesignTokens.GetTerminalPalette(true).Ansi);
        Assert.Equal(AtlasDesignTokens.TerminalLight.Ink, AtlasDesignTokens.Ink.Light);
        Assert.Equal(AtlasDesignTokens.StateBlocked.Dark, AtlasStatusPalette.ColorFor(AtlasStatus.Blocked, true));
        Assert.Equal(AtlasDesignTokens.StateIdle.Light, AtlasStatusPalette.ColorFor(AtlasStatus.Unknown, false));
        Assert.Equal(0.60, AtlasStatusPalette.OpacityFor(AtlasStatus.Unknown));
        Assert.Equal(1.0, AtlasStatusPalette.OpacityFor(AtlasStatus.Working));
        Assert.Equal("unknown", AtlasStatusPalette.Label(AtlasStatus.Unknown));
    }

    [Fact]
    public void ElapsedFormat_And_AtlasCopy_MatchAtlasKit()
    {
        Assert.Equal("0s", ElapsedFormat.Format(TimeSpan.FromSeconds(0)));
        Assert.Equal("42s", ElapsedFormat.Format(TimeSpan.FromSeconds(42)));
        Assert.Equal("59s", ElapsedFormat.Format(TimeSpan.FromSeconds(59)));
        Assert.Equal("59s", ElapsedFormat.Format(TimeSpan.FromSeconds(59.9)));
        Assert.Equal("1:00", ElapsedFormat.Format(TimeSpan.FromSeconds(60)));
        Assert.Equal("1:05", ElapsedFormat.Format(TimeSpan.FromSeconds(65)));
        Assert.Equal("59:59", ElapsedFormat.Format(TimeSpan.FromSeconds(3599)));
        Assert.Equal("1h 00m", ElapsedFormat.Format(TimeSpan.FromSeconds(3600)));
        Assert.Equal("1h 05m", ElapsedFormat.Format(TimeSpan.FromSeconds(3900)));
        Assert.Equal("25h 00m", ElapsedFormat.Format(TimeSpan.FromSeconds(90000)));
        Assert.Equal("0s", ElapsedFormat.Format(TimeSpan.FromSeconds(-5)));

        Assert.Equal("2 blocked \u00b7 1 done", AtlasCopy.StatusSummary(2, 1));
        Assert.Equal("2 blocked", AtlasCopy.StatusSummary(2, 0));
        Assert.Equal("1 done", AtlasCopy.StatusSummary(0, 1));
        Assert.Equal("", AtlasCopy.StatusSummary(0, 0));
        Assert.Equal("3 done", AtlasCopy.StatusSummary(-1, 3));
        Assert.Equal("", AtlasCopy.StatusSummary(-2, -2));
    }

    [Fact]
    public void AtlasTheme_SetAppearance_UpdatesResourceDictionaryBrushesLive()
    {
        var keys = new (string Key, ThemedRgb Token)[]
        {
            ("AtlasSurfaceBrush", AtlasDesignTokens.Surface),
            ("AtlasSurfaceMutedBrush", AtlasDesignTokens.SurfaceMuted),
            ("AtlasChromeBrush", AtlasDesignTokens.Chrome),
            ("AtlasControlBrush", AtlasDesignTokens.Control),
            ("AtlasBorderBrush", AtlasDesignTokens.Border),
            ("AtlasInkBrush", AtlasDesignTokens.Ink),
            ("AtlasInkMutedBrush", AtlasDesignTokens.InkMuted),
            ("AtlasAccentBrush", AtlasDesignTokens.Accent),
            ("AtlasOnAccentBrush", AtlasDesignTokens.OnAccent),
            ("AtlasDangerBrush", AtlasDesignTokens.Danger),
            ("AtlasStateBlockedBrush", AtlasDesignTokens.StateBlocked),
            ("AtlasStateIdleBrush", AtlasDesignTokens.StateIdle),
        };

        var rd = new ResourceDictionary();
        foreach (var dark in new[] { true, false })
        {
            AtlasTheme.ApplyResources(rd, dark);
            foreach (var (key, token) in keys)
            {
                Assert.True(rd.TryGetResource(key, null, out var value), $"{key} missing");
                var brush = Assert.IsType<SolidColorBrush>(value);
                Assert.Equal(token.ForTheme(dark).ToAvaloniaColor(), brush.Color);
            }
        }
    }

    [Fact]
    public void AtlasTheme_RefreshFromSystem_FollowsOsOnlyInSystemMode()
    {
        var received = new List<bool>();
        void OnChanged(bool dark) => received.Add(dark);
        try
        {
            AtlasTheme.SystemDarkProvider = () => true;
            AtlasTheme.SetAppearance(null);
            AtlasTheme.ThemeChanged += OnChanged;

            AtlasTheme.SystemDarkProvider = () => false;
            Assert.True(AtlasTheme.RefreshFromSystem());
            Assert.Equal([false], received);
            Assert.False(AtlasTheme.RefreshFromSystem());
            Assert.Single(received);

            AtlasTheme.ThemeChanged -= OnChanged;
            AtlasTheme.SystemDarkProvider = () => true;
            AtlasTheme.SetAppearance(true);
            received.Clear();
            AtlasTheme.ThemeChanged += OnChanged;
            AtlasTheme.SystemDarkProvider = () => false;
            Assert.False(AtlasTheme.RefreshFromSystem());
            Assert.Empty(received);
        }
        finally
        {
            AtlasTheme.ThemeChanged -= OnChanged;
            AtlasTheme.SystemDarkProvider = AtlasTheme.IsSystemDarkMode;
            AtlasTheme.SetAppearance(null);
        }
    }

    [Fact]
    public void AtlasControls_RowHighlightAndFocusBorder_UseTokens()
    {
        var selected = Assert.IsType<SolidColorBrush>(AtlasControls.RowHighlight(false, true));
        Assert.Equal(AtlasDesignTokens.Accent.Dark.ToAvaloniaColor(), selected.Color);
        Assert.Equal(0.15, selected.Opacity, 3);

        var active = Assert.IsType<SolidColorBrush>(AtlasControls.RowHighlight(true, false));
        Assert.Equal(AtlasDesignTokens.Accent.Light.ToAvaloniaColor(), active.Color);
        Assert.Equal(0.25, active.Opacity, 3);

        var (unfocusedBrush, unfocusedThickness) = AtlasControls.FocusBorder(false);
        Assert.Equal(new Thickness(1), unfocusedThickness);
        Assert.Same(Brushes.Transparent, unfocusedBrush);

        var (focusedBrush, focusedThickness) = AtlasControls.FocusBorder(true, indicator: true, forceDark: true);
        Assert.Equal(new Thickness(2), focusedThickness);
        Assert.Equal(AtlasDesignTokens.Accent.Dark.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(focusedBrush).Color);
    }

    [Fact]
    public void Controls_ApplyTheme_RestylesKeyBadgeAndStatusDot()
    {
        var badge = new KeyBadge("Ctrl+A", forceDark: true);
        var text = Assert.IsType<TextBlock>(badge.Child);
        Assert.Equal(AtlasDesignTokens.Ink.Dark.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color);
        badge.ApplyTheme(false);
        Assert.Equal(AtlasDesignTokens.Ink.Light.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color);

        var dot = new StatusDot(AtlasStatus.Blocked, forceDark: true);
        Assert.Equal(AtlasDesignTokens.StateBlocked.Dark.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(dot.Background).Color);
        dot.ApplyTheme(false);
        Assert.Equal(AtlasDesignTokens.StateBlocked.Light.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(dot.Background).Color);
        dot.Status = AtlasStatus.Unknown;
        Assert.Equal(0.60, dot.Opacity, 3);
    }

    [Fact]
    public void Controls_StatusTimeLabel_FollowsElapsedStatusAndTheme()
    {
        var label = new StatusTimeLabel(AtlasStatus.Working, TimeSpan.FromSeconds(65), forceDark: true);
        Assert.Equal("1:05", label.Text);
        label.Elapsed = TimeSpan.FromSeconds(3900);
        Assert.Equal("1h 05m", label.Text);

        Assert.Equal(AtlasStatusPalette.ColorFor(AtlasStatus.Working, true).ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color);
        label.Status = AtlasStatus.Blocked;
        Assert.Equal(AtlasDesignTokens.StateBlocked.Dark.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color);
        label.ApplyTheme(false);
        Assert.Equal(AtlasDesignTokens.StateBlocked.Light.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color);
    }

    [Fact]
    public void Controls_StatusCapsule_UpdateAndApplyTheme()
    {
        var capsule = new StatusCapsule(0, 0, forceDark: true);
        var row = Assert.IsType<StackPanel>(capsule.Child);
        var dot = Assert.IsType<StatusDot>(row.Children[0]);
        var text = Assert.IsType<TextBlock>(row.Children[1]);

        capsule.Update(0, 0);
        Assert.False(capsule.IsVisible);
        capsule.Update(2, 0);
        Assert.True(capsule.IsVisible);
        Assert.Equal(AtlasStatus.Blocked, dot.Status);
        Assert.Equal("2 blocked", text.Text);

        Assert.Equal(AtlasDesignTokens.Control.Dark.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(capsule.Background).Color);
        Assert.Equal(AtlasDesignTokens.Border.Dark.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(capsule.BorderBrush).Color);
        Assert.Equal(AtlasDesignTokens.Ink.Dark.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color);
        capsule.ApplyTheme(false);
        Assert.Equal(AtlasDesignTokens.Control.Light.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(capsule.Background).Color);
        Assert.Equal(AtlasDesignTokens.Border.Light.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(capsule.BorderBrush).Color);
        Assert.Equal(AtlasDesignTokens.Ink.Light.ToAvaloniaColor(), Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color);
    }

    private sealed class FakeFetcher(byte[] data, int status) : IUpdateFetcher
    {
        public Task<(byte[] Data, int StatusCode)> FetchAsync(Uri url, CancellationToken ct = default) =>
            Task.FromResult((data, status));
    }
}
