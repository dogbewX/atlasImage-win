using System.Text.RegularExpressions;
using Xunit;

namespace AtlasImage.Integration.Tests;

/// <summary>
/// Source-level acceptance checks for docs/specs/05 criterion 2 (mirrors the Select-String checks).
/// </summary>
public sealed class EditorWindowSourceTests
{
    private static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AtlasImage.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var path = Path.Combine(dir!.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(path), $"missing {relative}");
        return File.ReadAllText(path);
    }

    private const string EditorWindowPath = "src/AtlasImage.EditorUI/EditorWindow.cs";

    [Fact]
    public void OpenFilters_IncludeHeic()
    {
        Assert.Contains("\"*.heic\"", RepoFile(EditorWindowPath));
        Assert.Contains("\"*.heic\"", RepoFile("src/AtlasImage.App/App.cs"));
    }

    [Theory]
    [InlineData(@"ShouldWriteSidecarOnSave\(\)")]
    [InlineData(@"override void OnClosing")]
    [InlineData(@"ShowUnsavedChangesPromptAsync")]
    [InlineData(@"ScrollChanged")]
    public void EditorWindow_ContainsRequiredWiring(string pattern) =>
        Assert.Matches(new Regex(pattern), RepoFile(EditorWindowPath));

    [Fact]
    public void EditorWindow_NoLongerGatesSidecarOnSetting() =>
        Assert.DoesNotMatch(new Regex(@"_settings\.SaveSidecar\)"), RepoFile(EditorWindowPath));
}
