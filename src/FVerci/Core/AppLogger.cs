using System.Collections.Concurrent;

namespace Verci.Core;

/// <summary>
/// Thread-safe file and in-memory logger for diagnostics.
/// </summary>
public static class AppLogger
{
    private static readonly object FileLock = new();
    private static readonly ConcurrentQueue<string> RecentLines = new();
    private static string? _logFilePath;

    public static event Action<string>? LineLogged;

    public static void Initialize()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Verci", "logs");
        Directory.CreateDirectory(dir);
        _logFilePath = Path.Combine(dir, "verci.log");

        // Rotate if > 2 MB
        try
        {
            if (File.Exists(_logFilePath) && new FileInfo(_logFilePath).Length > 2 * 1024 * 1024)
            {
                var backup = _logFilePath + ".old";
                if (File.Exists(backup)) File.Delete(backup);
                File.Move(_logFilePath, backup);
            }
        }
        catch { /* ignore rotation error */ }

        Info("Verci Recreation initialized (standalone, license-free build)");
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null)
        => Write("ERR ", ex is null ? message : $"{message}: {ex}");

    public static IReadOnlyList<string> GetRecentLines() => [.. RecentLines];

    public static string LogFilePath => _logFilePath ?? "";

    private static void Write(string level, string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level}] {message}";
        RecentLines.Enqueue(line);
        while (RecentLines.Count > 250)
            RecentLines.TryDequeue(out _);

        LineLogged?.Invoke(line);

        if (_logFilePath is null) return;
        lock (FileLock)
        {
            try
            {
                File.AppendAllText(_logFilePath, line + Environment.NewLine);
            }
            catch { /* ignore disk write failures */ }
        }
    }
}
