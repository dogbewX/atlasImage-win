using System.IO.Pipes;
using System.Text.Json;

namespace AtlasImage.Core;

/// <summary>
/// Per-user named-pipe handoff from a secondary process to the running tray instance.
/// Wire format: one UTF-8 JSON array of absolute file paths per connection.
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
            if (string.IsNullOrWhiteSpace(arg) || arg.StartsWith('-')) continue;
            try
            {
                if (File.Exists(arg)) result.Add(Path.GetFullPath(arg));
            }
            catch
            {
                // Invalid path syntax: skip.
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
        catch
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
                    lock (_gate)
                    {
                        if (_disposed) return;
                        pipe = new NamedPipeServerStream(
                            _pipeName,
                            PipeDirection.In,
                            NamedPipeServerStream.MaxAllowedServerInstances,
                            PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                        _current = pipe;
                    }

                    await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    var payload = await ReadPayloadAsync(pipe, ct).ConfigureAwait(false);
                    if (payload is not null)
                        Deliver(payload);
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
                    AppLogger.Warn("IPC", $"Pipe server error: {ex.GetType().Name}: {ex.Message}");
                    try { await Task.Delay(100, ct).ConfigureAwait(false); } catch { return; }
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

        private static async Task<byte[]?> ReadPayloadAsync(NamedPipeServerStream pipe, CancellationToken ct)
        {
            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            readCts.CancelAfter(ReadTimeout);
            using var ms = new MemoryStream();
            var buffer = new byte[8192];
            try
            {
                while (true)
                {
                    int n = await pipe.ReadAsync(buffer.AsMemory(), readCts.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    if (ms.Length + n > MaxPayloadBytes)
                    {
                        AppLogger.Warn("IPC", $"Ignored oversized handoff payload (> {MaxPayloadBytes} bytes).");
                        return null;
                    }
                    ms.Write(buffer, 0, n);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                AppLogger.Warn("IPC", "Timed out reading handoff payload.");
                return null;
            }
            return ms.ToArray();
        }

        private void Deliver(byte[] payload)
        {
            List<string> paths;
            try
            {
                var parsed = JsonSerializer.Deserialize<string?[]>(payload) ?? [];
                paths = parsed
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Take(MaxPaths)
                    .Select(p => p!)
                    .ToList();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("IPC", $"Ignored malformed handoff payload: {ex.Message}");
                return;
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
            bool finished = true;
            try { finished = _loop?.Wait(TimeSpan.FromSeconds(2)) ?? true; } catch { }
            if (finished) _cts.Dispose();
        }
    }
}
