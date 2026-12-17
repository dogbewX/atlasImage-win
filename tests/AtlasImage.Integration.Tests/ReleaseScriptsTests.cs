using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace AtlasImage.Integration.Tests;

/// <summary>
/// Spec 06: scripts/sync-suite.ps1 migration to releases/windows/atlasimage/ (local git sandbox, no network)
/// and scripts/release.ps1 aiFactory ::step markers + build.noindex staging.
/// </summary>
public sealed class ReleaseScriptsTests
{
    private readonly ITestOutputHelper _output;

    public ReleaseScriptsTests(ITestOutputHelper output) => _output = output;

    private const string NewRawBase = "https://github.com/dogbewX/AtlasSuite/raw/main/releases/windows/atlasimage";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AtlasImage.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Could not locate repo root (AtlasImage.sln).");
    }

    private static string ReadScript(string name) => File.ReadAllText(Path.Combine(RepoRoot(), "scripts", name));

    // ---------------------------------------------------------------- release.ps1 text checks

    private static readonly string[] OrderedMarkers =
    [
        "::step tests",
        "::step build",
        "::step-done build",
        "::step sign",
        "::step package",
        "::step-done package",
    ];

    [Fact]
    public void ReleaseScript_EmitsAllTenStepMarkers()
    {
        var text = ReadScript("release.ps1");
        var found = Regex.Matches(text, @"::step(-done|-skipped)? (tests|build|sign|package)\b")
            .Select(m => m.Value)
            .ToHashSet(StringComparer.Ordinal);

        string[] expected =
        [
            "::step tests", "::step-skipped tests", "::step-done tests",
            "::step build", "::step-done build",
            "::step sign", "::step-done sign", "::step-skipped sign",
            "::step package", "::step-done package",
        ];
        foreach (var marker in expected)
            Assert.Contains(marker, found);
        Assert.Equal(10, found.Count);
    }

    [Fact]
    public void ReleaseScript_StepMarkersAppearInOrder()
    {
        var text = ReadScript("release.ps1");

        int last = -1;
        foreach (var marker in OrderedMarkers)
        {
            var idx = text.IndexOf(marker, last + 1, StringComparison.Ordinal);
            Assert.True(idx > last, $"Marker '{marker}' missing or out of order in scripts/release.ps1");
            last = idx;
        }

        int stepTests = text.IndexOf("::step tests", StringComparison.Ordinal);
        int stepBuild = text.IndexOf("::step build", StringComparison.Ordinal);
        int stepSign = text.IndexOf("::step sign", StringComparison.Ordinal);
        int stepPackage = text.IndexOf("::step package", StringComparison.Ordinal);

        foreach (var m in new[] { "::step-skipped tests", "::step-done tests" })
        {
            var i = text.IndexOf(m, StringComparison.Ordinal);
            Assert.True(i > stepTests && i < stepBuild, $"'{m}' must sit between '::step tests' and '::step build'");
        }
        foreach (var m in new[] { "::step-done sign", "::step-skipped sign" })
        {
            var i = text.IndexOf(m, StringComparison.Ordinal);
            Assert.True(i > stepSign && i < stepPackage, $"'{m}' must sit between '::step sign' and '::step package'");
        }

        // The publish happens between ::step build and ::step-done build.
        int buildDone = text.IndexOf("::step-done build", StringComparison.Ordinal);
        Assert.Contains("dotnet", text.Substring(stepBuild, buildDone - stepBuild));
    }

    [Fact]
    public void ReleaseScript_TestsStepUsesSuitePassedShaAndCheckScript()
    {
        var text = ReadScript("release.ps1");
        Assert.Contains("AIFACTORY_SUITE_PASSED_SHA", text);
        Assert.Contains("rev-parse HEAD", text);
        Assert.Contains("check.ps1", text);
    }

    [Fact]
    public void ReleaseScript_StagesUnderBuildNoindexAndCleansUpInFinally()
    {
        var text = ReadScript("release.ps1");
        Assert.Contains("build.noindex", text);
        Assert.Matches(@"publish-", text);
        Assert.DoesNotContain("\"staging-\"", text);
        Assert.Matches(@"(?s)finally\s*\{.*Remove-Item", text);
        Assert.Matches(@"\[string\]\$Version\s*=\s*""1\.1\.0""", text);
    }

    [Fact]
    public void GitIgnore_KeepsBuildNoindexAndDist()
    {
        var lines = File.ReadAllLines(Path.Combine(RepoRoot(), ".gitignore")).Select(l => l.Trim()).ToList();
        Assert.Contains("build.noindex/", lines);
        Assert.Contains("dist/", lines);
    }

    [Fact]
    public void SyncSuiteScript_UsesNewReleasesPathAndSandboxParameters()
    {
        var text = ReadScript("sync-suite.ps1");
        Assert.Contains("raw/main/releases/windows/atlasimage", text);
        Assert.DoesNotContain("raw/main/release/win", text);
        Assert.Matches(@"\$DistDir\b", text);
        Assert.Matches(@"\$WorkDir\b", text);
        Assert.Matches(@"\[string\]\$Version\s*=\s*""1\.1\.0""", text);
        Assert.Contains("releases/windows/atlasimage", text);
    }

    // ---------------------------------------------------------------- sync-suite.ps1 sandbox

    private sealed record ProcResult(int ExitCode, string StdOut, string StdErr);

    private sealed class Sandbox : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "AtlasSuiteSyncTest_" + Guid.NewGuid().ToString("N")[..12]);
        public Dictionary<string, string> Env { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Sandbox()
        {
            Directory.CreateDirectory(Root);
            var globalCfg = Path.Combine(Root, "empty.gitconfig");
            File.WriteAllText(globalCfg, "");
            Env["GIT_AUTHOR_NAME"] = "Sandbox Tester";
            Env["GIT_AUTHOR_EMAIL"] = "sandbox@example.invalid";
            Env["GIT_COMMITTER_NAME"] = "Sandbox Tester";
            Env["GIT_COMMITTER_EMAIL"] = "sandbox@example.invalid";
            Env["GIT_TERMINAL_PROMPT"] = "0";
            Env["GIT_CONFIG_GLOBAL"] = globalCfg;
            Env["GIT_CONFIG_NOSYSTEM"] = "1";
            Env["GIT_CONFIG_COUNT"] = "2";
            Env["GIT_CONFIG_KEY_0"] = "core.autocrlf";
            Env["GIT_CONFIG_VALUE_0"] = "false";
            Env["GIT_CONFIG_KEY_1"] = "init.defaultBranch";
            Env["GIT_CONFIG_VALUE_1"] = "main";
        }

        public string P(params string[] parts) => Path.Combine([Root, .. parts]);

        public void Dispose()
        {
            try
            {
                if (!Directory.Exists(Root)) return;
                foreach (var f in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal); // git object files are read-only
                Directory.Delete(Root, recursive: true);
            }
            catch
            {
                // Best effort; temp dir cleanup must not fail the test.
            }
        }
    }

    private static ProcResult Run(string exe, IEnumerable<string> args, IReadOnlyDictionary<string, string>? env = null, string? cwd = null, int timeoutMs = 180_000)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (cwd is not null) psi.WorkingDirectory = cwd;
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (env is not null)
            foreach (var (k, v) in env) psi.Environment[k] = v;

        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{exe} {string.Join(' ', args)} timed out");
        }
        p.WaitForExit();
        return new ProcResult(p.ExitCode, stdout.Result, stderr.Result);
    }

    private static bool ToolAvailable(string exe, params string[] args)
    {
        try
        {
            return Run(exe, args, timeoutMs: 60_000).ExitCode == 0;
        }
        catch (Win32Exception) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (TimeoutException) { return false; }
    }

    private static ProcResult Git(Sandbox sb, params string[] args)
    {
        var r = Run("git", args, sb.Env);
        Assert.True(r.ExitCode == 0, $"git {string.Join(' ', args)} failed ({r.ExitCode}):\n{r.StdOut}\n{r.StdErr}");
        return r;
    }

    private static readonly byte[] DmgBytes = [0x78, 0x01, 0x00, 0xFF, 0x0D, 0x0A, 0x00, 0x42, 0x41, 0x44, 0x4D, 0x47, 0x00, 0x0A, 0x0D, 0x7F];

    private const string OriginalVersionsJson = """
    {
      "updated": "2026-11-30",
      "apps": {
        "atlasimage": {
          "name": "AtlasImage",
          "version": "1.0.12",
          "released": "2026-11-30",
          "installer": "https://github.com/dogbewX/AtlasSuite/raw/main/releases/mac/atlasimage/AtlasImage-1.0.12.dmg",
          "requires": "macOS 14 Sonoma or later",
          "size": 12345678,
          "tags": ["screenshot", "annotate"],
          "repo": "dogbewX/atlasImage"
        },
        "atlasdux": {
          "name": "AtlasDux",
          "version": "0.4.1",
          "released": "2026-10-02",
          "installer": "https://github.com/dogbewX/AtlasSuite/raw/main/releases/mac/atlasdux/AtlasDux-0.4.1.dmg",
          "requires": "macOS 14 Sonoma or later",
          "beta": true,
          "repo": "dogbewX/atlasDux"
        },
        "atlasimage-win": {
          "name": "AtlasImage (Windows)",
          "version": "1.0.2",
          "released": "2026-11-01",
          "installer": "https://github.com/dogbewX/AtlasSuite/raw/main/release/win/AtlasImage-1.0.2-setup-x64.exe",
          "requires": "Windows 10 or Windows 11 (x64)",
          "repo": "dogbewX/atlasImage-win"
        }
      }
    }
    """;

    private const string AtlasDuxRow = "| AtlasDux | Duplicate finder for macOS. | 0.4.1 | 2026-10-02 | [Download (.dmg)](https://github.com/dogbewX/AtlasSuite/raw/main/releases/mac/atlasdux/AtlasDux-0.4.1.dmg) |";
    private const string AtlasImageMacRow = "| AtlasImage | Screenshot capture and annotation for macOS. | 1.0.12 | 2026-11-30 | [Download (.dmg)](https://github.com/dogbewX/AtlasSuite/raw/main/releases/mac/atlasimage/AtlasImage-1.0.12.dmg) |";

    private const string AtlasImageMacSection = """
    ## AtlasImage

    Screenshot capture and annotation for macOS.

    - Version 1.0.12, released 2026-11-30
    - Download: [Download (.dmg)](https://github.com/dogbewX/AtlasSuite/raw/main/releases/mac/atlasimage/AtlasImage-1.0.12.dmg)
    """;

    private const string AtlasDuxSection = """
    ## AtlasDux

    Duplicate finder for macOS.

    - Version 0.4.1, released 2026-10-02
    """;

    private static string OriginalReadme() =>
        "# AtlasSuite\n\n" +
        "| App | Description | Version | Released | Download |\n" +
        "| --- | --- | --- | --- | --- |\n" +
        AtlasImageMacRow + "\n" +
        AtlasDuxRow + "\n" +
        "| AtlasImage (Windows) | Old description. | 1.0.2 | 2026-11-01 | [Installer (.exe)](https://github.com/dogbewX/AtlasSuite/raw/main/release/win/AtlasImage-1.0.2-setup-x64.exe) |\n\n" +
        AtlasImageMacSection.Replace("\r\n", "\n") + "\n\n" +
        "## AtlasImage (Windows)\n\nOld Windows section.\n\n- Download: [Installer (.exe)](https://github.com/dogbewX/AtlasSuite/raw/main/release/win/AtlasImage-1.0.2-setup-x64.exe)\n\n" +
        AtlasDuxSection.Replace("\r\n", "\n") + "\n";

    private static void WriteUtf8(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    private static void WriteBytes(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>Creates the bare suite repo (branch main) seeded from a temp working clone, plus a fake dist folder.</summary>
    private static (string Bare, string Dist) BuildFixture(Sandbox sb)
    {
        var bare = sb.P("suite.git");
        Git(sb, "init", "--bare", bare);
        Git(sb, "-C", bare, "symbolic-ref", "HEAD", "refs/heads/main");

        var seed = sb.P("seed");
        Git(sb, "init", seed);
        Git(sb, "-C", seed, "checkout", "-B", "main");
        Git(sb, "-C", seed, "config", "core.autocrlf", "false");

        WriteUtf8(Path.Combine(seed, "versions.json"), OriginalVersionsJson.Replace("\r\n", "\n") + "\n");
        WriteUtf8(Path.Combine(seed, "README.md"), OriginalReadme());
        WriteBytes(Path.Combine(seed, "releases", "mac", "atlasimage", "AtlasImage-1.0.12.dmg"), DmgBytes);
        WriteBytes(Path.Combine(seed, "release", "win", "AtlasImage-1.0.2-setup-x64.exe"), [0x4D, 0x5A, 0x00, 0x01, 0x02]);
        WriteUtf8(Path.Combine(seed, "downloads", "notes.txt"), "keep me\n");

        Git(sb, "-C", seed, "add", "-A");
        Git(sb, "-C", seed, "commit", "-m", "Seed suite");
        Git(sb, "-C", seed, "push", bare, "main:main");

        var dist = sb.P("dist");
        WriteBytes(Path.Combine(dist, "AtlasImage-9.9.9-setup-x64.exe"), [0x4D, 0x5A, 0x90, 0x00, 0x09, 0x09, 0x09]);
        WriteBytes(Path.Combine(dist, "AtlasImage-9.9.9-win-x64.zip"), [0x50, 0x4B, 0x03, 0x04, 0x09, 0x09, 0x09]);
        return (bare, dist);
    }

    private ProcResult RunSync(Sandbox sb, string bare, string dist, string workDir, bool dryRun)
    {
        var script = Path.Combine(RepoRoot(), "scripts", "sync-suite.ps1");
        var args = new List<string>
        {
            "-NoProfile", "-NonInteractive", "-File", script,
            "-Version", "9.9.9",
            "-ReleaseDate", "2026-12-16",
            "-SuiteRepoUrl", bare,
            "-DistDir", dist,
            "-WorkDir", workDir,
        };
        if (dryRun) args.Add("-DryRun");
        var r = Run("pwsh", args, sb.Env, cwd: sb.Root);
        _output.WriteLine($"sync-suite (dryRun={dryRun}) exit {r.ExitCode}\nSTDOUT:\n{r.StdOut}\nSTDERR:\n{r.StdErr}");
        Assert.True(r.ExitCode == 0, $"sync-suite.ps1 failed ({r.ExitCode}):\n{r.StdOut}\n{r.StdErr}");
        return r;
    }

    private static void AssertMigrated(string suiteDir, bool expectVersionsUpdated = true)
    {
        var winDir = Path.Combine(suiteDir, "releases", "windows", "atlasimage");
        Assert.True(File.Exists(Path.Combine(winDir, "AtlasImage-9.9.9-setup-x64.exe")), "installer missing in releases/windows/atlasimage");
        Assert.True(File.Exists(Path.Combine(winDir, "AtlasImage-9.9.9-win-x64.zip")), "zip missing in releases/windows/atlasimage");
        Assert.Equal(2, Directory.GetFiles(winDir, "AtlasImage-*").Length);
        Assert.False(Directory.Exists(Path.Combine(suiteDir, "release")), "legacy release/ directory should be removed");

        var dmg = Path.Combine(suiteDir, "releases", "mac", "atlasimage", "AtlasImage-1.0.12.dmg");
        Assert.True(File.Exists(dmg));
        Assert.Equal(DmgBytes, File.ReadAllBytes(dmg));
        Assert.Equal("keep me\n", File.ReadAllText(Path.Combine(suiteDir, "downloads", "notes.txt")));

        if (expectVersionsUpdated)
            AssertVersionsAndReadme(suiteDir);
    }

    private static void AssertVersionsAndReadme(string suiteDir)
    {
        var bytes = File.ReadAllBytes(Path.Combine(suiteDir, "versions.json"));
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "versions.json must not start with a BOM");
        var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);

        var root = JsonNode.Parse(text)!;
        var original = JsonNode.Parse(OriginalVersionsJson)!;
        var apps = root["apps"]!.AsObject();

        Assert.True(JsonNode.DeepEquals(original["apps"]!["atlasimage"], apps["atlasimage"]),
            $"atlasimage entry changed:\n{apps["atlasimage"]?.ToJsonString()}");
        Assert.True(JsonNode.DeepEquals(original["apps"]!["atlasdux"], apps["atlasdux"]),
            $"atlasdux entry changed:\n{apps["atlasdux"]?.ToJsonString()}");

        var win = apps["atlasimage-win"]!;
        Assert.Equal("9.9.9", (string?)win["version"]);
        Assert.Equal($"{NewRawBase}/AtlasImage-9.9.9-setup-x64.exe", (string?)win["installer"]);
        Assert.Equal($"{NewRawBase}/AtlasImage-9.9.9-win-x64.zip", (string?)win["zip"]);
        Assert.DoesNotContain("raw/main/release/win", text);

        var readme = File.ReadAllText(Path.Combine(suiteDir, "README.md")).Replace("\r\n", "\n");
        var lines = readme.Split('\n');
        Assert.Contains(AtlasDuxRow, lines);
        Assert.Contains(AtlasImageMacRow, lines);
        Assert.Contains(AtlasImageMacSection.Replace("\r\n", "\n"), readme);
        Assert.Contains(AtlasDuxSection.Replace("\r\n", "\n"), readme);

        var winRow = Assert.Single(lines, l => l.StartsWith("| AtlasImage (Windows) |", StringComparison.Ordinal));
        Assert.Contains($"{NewRawBase}/AtlasImage-9.9.9-setup-x64.exe", winRow);
        Assert.Contains($"{NewRawBase}/AtlasImage-9.9.9-win-x64.zip", winRow);

        var sectionMatch = Regex.Match(readme, @"(?ms)^## AtlasImage \(Windows\).*?(?=^## |\z)");
        Assert.True(sectionMatch.Success, "README is missing the ## AtlasImage (Windows) section");
        Assert.Contains($"{NewRawBase}/AtlasImage-9.9.9-setup-x64.exe", sectionMatch.Value);
        Assert.Contains($"{NewRawBase}/AtlasImage-9.9.9-win-x64.zip", sectionMatch.Value);
        Assert.Single(Regex.Matches(readme, @"(?m)^## AtlasImage \(Windows\)"));
        Assert.DoesNotContain("release/win", readme);
    }

    [Fact]
    public void SyncSuite_SandboxDryRunThenRealRun_MigratesToReleasesWindowsAtlasimage()
    {
        if (!ToolAvailable("pwsh", "-NoProfile", "-NonInteractive", "-Command", "exit 0"))
        {
            _output.WriteLine("NOTE: pwsh is not on PATH; sync-suite sandbox test skipped (xunit 2 has no dynamic skip).");
            return;
        }
        if (!ToolAvailable("git", "--version"))
        {
            _output.WriteLine("NOTE: git is not on PATH; sync-suite sandbox test skipped (xunit 2 has no dynamic skip).");
            return;
        }

        using var sb = new Sandbox();
        var (bare, dist) = BuildFixture(sb);
        var originalMain = Git(sb, "-C", bare, "rev-parse", "main").StdOut.Trim();

        // (a) Dry run with -WorkDir: bare main unchanged, work dir shows the migration.
        var dryWork = sb.P("work-dry");
        RunSync(sb, bare, dist, dryWork, dryRun: true);
        Assert.Equal(originalMain, Git(sb, "-C", bare, "rev-parse", "main").StdOut.Trim());
        Assert.True(Directory.Exists(dryWork), "-DryRun must keep the work dir");
        AssertMigrated(dryWork);

        // (b) Real run pushes to the local bare repo.
        var realWork = sb.P("work-real");
        var real = RunSync(sb, bare, dist, realWork, dryRun: false);
        Assert.Contains("releases/windows/atlasimage", real.StdOut);
        var newMain = Git(sb, "-C", bare, "rev-parse", "main").StdOut.Trim();
        Assert.NotEqual(originalMain, newMain);

        var subject = Git(sb, "-C", bare, "log", "-1", "--format=%s", "main").StdOut;
        Assert.Contains("releases/windows/atlasimage", subject);

        var verify = sb.P("verify");
        Git(sb, "clone", "--branch", "main", bare, verify);
        AssertMigrated(verify);

        // Deletions were staged in the commit: git no longer tracks anything under release/.
        var tracked = Git(sb, "-C", verify, "ls-files").StdOut.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.DoesNotContain(tracked, f => f.StartsWith("release/", StringComparison.Ordinal));
        Assert.Contains("releases/mac/atlasimage/AtlasImage-1.0.12.dmg", tracked);
        Assert.Contains("releases/windows/atlasimage/AtlasImage-9.9.9-setup-x64.exe", tracked);
        Assert.Contains("releases/windows/atlasimage/AtlasImage-9.9.9-win-x64.zip", tracked);
    }

    [Fact]
    public void SyncSuite_LegacyFolderWithOtherFiles_KeepsNonAtlasImageFiles()
    {
        if (!ToolAvailable("pwsh", "-NoProfile", "-NonInteractive", "-Command", "exit 0") || !ToolAvailable("git", "--version"))
        {
            _output.WriteLine("NOTE: pwsh or git is not on PATH; sync-suite legacy-cleanup test skipped.");
            return;
        }

        using var sb = new Sandbox();
        var (bare, dist) = BuildFixture(sb);

        // Add a non-AtlasImage file under release/win and an old AtlasImage file in the new folder.
        var seed = sb.P("seed");
        WriteUtf8(Path.Combine(seed, "release", "win", "OtherApp-2.0.exe"), "other\n");
        WriteBytes(Path.Combine(seed, "releases", "windows", "atlasimage", "AtlasImage-1.0.1-setup-x64.exe"), [0x4D, 0x5A]);
        WriteUtf8(Path.Combine(seed, "releases", "windows", "atlasimage", "README.txt"), "not ours\n");
        Git(sb, "-C", seed, "add", "-A");
        Git(sb, "-C", seed, "commit", "-m", "Extra files");
        Git(sb, "-C", seed, "push", bare, "main:main");

        var work = sb.P("work-dry");
        RunSync(sb, bare, dist, work, dryRun: true);

        Assert.False(File.Exists(Path.Combine(work, "release", "win", "AtlasImage-1.0.2-setup-x64.exe")));
        Assert.Equal("other\n", File.ReadAllText(Path.Combine(work, "release", "win", "OtherApp-2.0.exe")));

        var winDir = Path.Combine(work, "releases", "windows", "atlasimage");
        Assert.False(File.Exists(Path.Combine(winDir, "AtlasImage-1.0.1-setup-x64.exe")), "old AtlasImage-* files must be replaced");
        Assert.Equal("not ours\n", File.ReadAllText(Path.Combine(winDir, "README.txt")));
        Assert.True(File.Exists(Path.Combine(winDir, "AtlasImage-9.9.9-setup-x64.exe")));
        Assert.Equal(DmgBytes, File.ReadAllBytes(Path.Combine(work, "releases", "mac", "atlasimage", "AtlasImage-1.0.12.dmg")));
    }
}
