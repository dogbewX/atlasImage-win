namespace AtlasImage.Core;

/// <summary>
/// Lightweight structured file logger in %LOCALAPPDATA%\AtlasImage\Logs. Never logs image bytes.
/// </summary>
public static class AppLogger
{
    private static readonly object Gate = new();

    public static string LogDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Product.Name, "Logs");

    public static string LogFilePath => Path.Combine(LogDirectory, "atlasimage.log");

    public static void Info(string category, string message) => Write("INFO", category, message);
    public static void Warn(string category, string message) => Write("WARN", category, message);
    public static void Error(string category, string message, Exception? ex = null) =>
        Write("ERROR", category, ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");

    /// <summary>Writes an ERROR line with the full exception (type, message, stack trace, inner exceptions).</summary>
    public static void LogException(string category, string context, Exception ex) =>
        Write("ERROR", category, $"{context}: {ex}");

    /// <summary>Writes crash-{timestamp}.txt with the full exception text. Returns the path, or null on failure. Never throws.</summary>
    public static string? WriteCrashReport(Exception ex, string? directory = null)
    {
        try
        {
            var dir = directory ?? LogDirectory;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"crash-{DateTimeOffset.Now:yyyyMMdd-HHmmss-fff}.txt");
            File.WriteAllText(path, ex.ToString());
            return path;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Common handler for unhandled UI / task / AppDomain exceptions. Always logs; writes a crash report
    /// only in DebugMode. Returns true when the exception should be marked handled (DebugMode off).
    /// </summary>
    public static bool HandleUnhandledException(string source, Exception ex, bool debugMode, string? crashDirectory = null)
    {
        LogException("Exceptions", source, ex);
        if (debugMode)
            WriteCrashReport(ex, crashDirectory);
        return !debugMode;
    }

    private static void Write(string level, string category, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LogDirectory);
                if (File.Exists(LogFilePath) && new FileInfo(LogFilePath).Length > 2 * 1024 * 1024)
                {
                    var old = LogFilePath + ".1";
                    File.Move(LogFilePath, old, overwrite: true);
                }
                var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [{category}] {message}{Environment.NewLine}";
                File.AppendAllText(LogFilePath, line);
            }
        }
        catch
        {
            // Logging must never crash the app.
        }
    }
}
