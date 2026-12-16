using AtlasImage.Core;
using Xunit;

namespace AtlasImage.Core.Tests;

public sealed class ExceptionGuardTests
{
    private static InvalidOperationException ThrowAndCatch()
    {
        try
        {
            throw new InvalidOperationException("guard test boom");
        }
        catch (InvalidOperationException ex)
        {
            return ex;
        }
    }

    [Fact]
    public void HandleUnhandledException_DebugOff_ReturnsTrue_WritesNoCrashFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "atlasimage-crash-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            Assert.True(AppLogger.HandleUnhandledException("Test", ThrowAndCatch(), debugMode: false, crashDirectory: dir));
            Assert.Empty(Directory.GetFiles(dir, "crash-*.txt"));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void HandleUnhandledException_DebugOn_ReturnsFalse_WritesOneCrashFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "atlasimage-crash-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            Assert.False(AppLogger.HandleUnhandledException("Test", ThrowAndCatch(), debugMode: true, crashDirectory: dir));
            var files = Directory.GetFiles(dir, "crash-*.txt");
            Assert.Single(files);
            var text = File.ReadAllText(files[0]);
            Assert.Contains(typeof(InvalidOperationException).FullName!, text);
            Assert.Contains("guard test boom", text);
            Assert.Contains("   at ", text);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
