using System.Text;
using AtlasKitWin.License;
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

    private sealed class FakeFetcher(byte[] data, int status) : IUpdateFetcher
    {
        public Task<(byte[] Data, int StatusCode)> FetchAsync(Uri url, CancellationToken ct = default) =>
            Task.FromResult((data, status));
    }
}
