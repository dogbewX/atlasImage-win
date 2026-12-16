using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using AtlasImage.Core;
using Xunit;

namespace AtlasImage.Core.Tests;

public sealed class SingleInstanceIpcTests
{
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(5);

    private static string UniquePipeName() => "atlasimage-test-" + Guid.NewGuid().ToString("N");

    private static IReadOnlyList<string>? Take(BlockingCollection<IReadOnlyList<string>> received) =>
        received.TryTake(out var item, ReceiveTimeout) ? item : null;

    [Fact]
    public void RoundTrip_DeliversThreePathsInOrder()
    {
        var name = UniquePipeName();
        var received = new BlockingCollection<IReadOnlyList<string>>();
        using (SingleInstanceIpc.StartServer(name, received.Add))
        {
            var paths = new[] { @"C:\a.png", @"C:\b.png", @"C:\c.png" };
            Assert.True(SingleInstanceIpc.TrySendFiles(name, paths, SendTimeout));
            Assert.Equal(paths, Take(received));
        }
    }

    [Fact]
    public void RoundTrip_EmptyArrayDeliveredAsCountZero()
    {
        var name = UniquePipeName();
        var received = new BlockingCollection<IReadOnlyList<string>>();
        using (SingleInstanceIpc.StartServer(name, received.Add))
        {
            Assert.True(SingleInstanceIpc.TrySendFiles(name, Array.Empty<string>(), SendTimeout));
            var got = Take(received);
            Assert.NotNull(got);
            Assert.Empty(got!);
        }
    }

    [Fact]
    public void TrySendFiles_NonExistentPipe_ReturnsFalseWithinThreeSeconds()
    {
        var sw = Stopwatch.StartNew();
        var ok = SingleInstanceIpc.TrySendFiles(UniquePipeName(), new[] { @"C:\a.png" }, TimeSpan.FromMilliseconds(500));
        sw.Stop();
        Assert.False(ok);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"took {sw.Elapsed}");
    }

    [Fact]
    public void TrySendFiles_AfterServerDisposed_ReturnsFalse()
    {
        var name = UniquePipeName();
        var server = SingleInstanceIpc.StartServer(name, _ => { });
        server.Dispose();
        Assert.False(SingleInstanceIpc.TrySendFiles(name, new[] { @"C:\a.png" }, TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public void MalformedPayload_IsIgnored_AndLaterValidSendArrives()
    {
        var name = UniquePipeName();
        var received = new BlockingCollection<IReadOnlyList<string>>();
        using (SingleInstanceIpc.StartServer(name, received.Add))
        {
            using (var raw = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly))
            {
                raw.Connect(2000);
                var bytes = Encoding.UTF8.GetBytes("not json");
                raw.Write(bytes, 0, bytes.Length);
                raw.Flush();
            }

            Assert.True(SingleInstanceIpc.TrySendFiles(name, new[] { @"C:\ok.png" }, SendTimeout));
            Assert.Equal(new[] { @"C:\ok.png" }, Take(received));
            Assert.Empty(received);
        }
    }

    [Fact]
    public void PipeNameForCurrentUser_HasExpectedFormat()
    {
        Assert.Equal($"com.dogbew.AtlasImage.win.{Environment.UserName}", SingleInstanceIpc.PipeNameForCurrentUser);
    }

    [Fact]
    public void CollectFileArguments_SkipsFlagsAndMissingFiles_ResolvesRelativePaths()
    {
        var dir = Path.Combine(Path.GetTempPath(), "atlasimage-ipc-" + Guid.NewGuid().ToString("N"));
        var originalCwd = Environment.CurrentDirectory;
        try
        {
            Directory.CreateDirectory(dir);
            var absolute = Path.Combine(dir, "abs.png");
            File.WriteAllText(absolute, "x");
            File.WriteAllText(Path.Combine(dir, "rel.png"), "x");
            Environment.CurrentDirectory = dir;

            var result = SingleInstanceIpc.CollectFileArguments(new[]
            {
                "--debug", "-x", absolute, "rel.png", Path.Combine(dir, "missing.png"), "",
            });

            Assert.Equal(new[] { absolute, Path.GetFullPath(Path.Combine(dir, "rel.png")) }, result);
        }
        finally
        {
            Environment.CurrentDirectory = originalCwd;
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
