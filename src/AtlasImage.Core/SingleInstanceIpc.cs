using System.IO.Pipes;
using System.Text.Json;

namespace AtlasImage.Core;

/// <summary>
/// Per-user named-pipe handoff: a second launch forwards its image file arguments to the
/// running tray instance. Both ends use <see cref="PipeOptions.CurrentUserOnly"/>.
/// Wire format: one UTF-8 JSON string array per connection.
/// </summary>
public static class SingleInstanceIpc
{
    public const int MaxPayloadBytes = 64 * 1024;
    public const int MaxPaths = 64;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    public static string PipeNameForCurrentUser => $"com.dogbew.AtlasImage.win.{Environment.UserName}";

    public static IReadOnlyList<string> CollectFileArguments(IEnumerable<string> args)
    {
        var result = new List<string>();
        foreach (var arg in args)
        {
            if (string.IsNullOrEmpty(arg) || arg.StartsWith('-')) continue;
            try
            {
                if (File.Exists(arg)) result.Add(Path.GetFullPath(arg));
            }
            catch
            {
                // Invalid path characters etc. — skip.
            }
        }
        return result;
    }

    public static bool TrySendFiles(string pipeName, IReadOnlyList<string> paths, TimeSpan connectTimeout)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect((int)Math.Max(0, connectTimeout.TotalMilliseconds));
            var bytes = JsonSerializer.SerializeToUtf8Bytes(paths);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static IDisposable StartServer(string pipeName, Action<IReadOnlyList<string>> onFilesReceived)
    {
        var server = new Server(pipeName, onFilesReceived);
        server.Start();
        return server;
    }

    private sealed class Server : IDisposable
    {
        private readonly string _pipeName;
        private readonly Action<IReadOnlyList<string>> _onFilesReceived;
        private readonly CancellationTokenSource _cts = new();
        private readonly object _gate = new();
        private NamedPipeServerStream? _current;
        private Task? _loop;
        private bool _disposed;

        public Server(string pipeName, Action<IReadOnlyList<string>> onFilesReceived)
        {
            _pipeName = pipeName;
            _onFilesReceived = onFilesReceived;
        }

        public void Start() => _loop = Task.Run(() => RunAsync(_cts.Token));

        private async Task RunAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                NamedPipeServerStream? pipe = null;
                try
                {
                    pipe = new NamedPipeServerStream(_pipeName, PipeDirection.In,
                        NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    lock (_gate)
                    {
                        if (_disposed) { pipe.Dispose(); return; }
                        _current = pipe;
                    }

                    await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    var payload = await ReadPayloadAsync(pipe, ct).ConfigureAwait(false);
                    if (payload is null) continue;

                    IReadOnlyList<string> paths;
                    try
                    {
                        paths = Parse(payload);
                    }
                    catch (JsonException ex)
                    {
                        AppLogger.Warn("IPC", $"Ignored malformed handoff message: {ex.Message}");
                        continue;
                    }

                    try
                    {
                        _onFilesReceived(paths);
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Warn("IPC", $"Handoff callback failed: {ex.GetType().Name}: {ex.Message}");
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (ObjectDisposedException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) return;
                    AppLogger.Warn("IPC", $"Handoff connection failed: {ex.GetType().Name}: {ex.Message}");
                    // Avoid a hot loop if pipe creation keeps failing.
                    try { await Task.Delay(100, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }
                finally
                {
                    lock (_gate)
                    {
                        if (ReferenceEquals(_current, pipe)) _current = null;
                    }
                    try { pipe?.Dispose(); } catch { }
                }
            }
        }

        private static async Task<byte[]?> ReadPayloadAsync(Stream pipe, CancellationToken ct)
        {
            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            readCts.CancelAfter(ReadTimeout);
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            try
            {
                while (true)
                {
                    int n = await pipe.ReadAsync(chunk, readCts.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    if (buffer.Length + n > MaxPayloadBytes)
                    {
                        AppLogger.Warn("IPC", $"Ignored oversized handoff message (> {MaxPayloadBytes} bytes).");
                        return null;
                    }
                    buffer.Write(chunk, 0, n);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                AppLogger.Warn("IPC", "Handoff read timed out.");
                return null;
            }
            return buffer.ToArray();
        }

        private static IReadOnlyList<string> Parse(byte[] payload)
        {
            var arr = JsonSerializer.Deserialize<string?[]>(payload) ?? throw new JsonException("Expected a JSON array.");
            var result = new List<string>();
            foreach (var s in arr)
            {
                if (result.Count >= MaxPaths) break;
                if (!string.IsNullOrWhiteSpace(s)) result.Add(s);
            }
            return result;
        }

        public void Dispose()
        {
            NamedPipeServerStream? current;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                current = _current;
                _current = null;
            }
            try { _cts.Cancel(); } catch { }
            try { current?.Dispose(); } catch { }
            try { _loop?.Wait(TimeSpan.FromSeconds(2)); } catch { }
            _cts.Dispose();
        }
    }
}
