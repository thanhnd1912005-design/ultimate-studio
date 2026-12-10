using System.Collections.Concurrent;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Services;

namespace UltimateStudio.Storage;

public sealed class RedactedStudioLogger : IStudioLogger
{
    private readonly string _logFilePath;
    private readonly ConcurrentQueue<string> _ring = new();
    private readonly object _fileLock = new();

    public RedactedStudioLogger(string logsDir)
    {
        Directory.CreateDirectory(logsDir);
        _logFilePath = Path.Combine(logsDir, "studio.log");
    }

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message, Exception? ex = null)
    {
        var full = ex is null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
        Write("ERROR", full);
    }

    public IReadOnlyList<string> GetRecentLines(int maxLines = 100)
    {
        var items = _ring.ToArray();
        return items.Length <= maxLines ? items : items[^maxLines..];
    }

    private void Write(string level, string rawMessage)
    {
        var line = $"[{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}] [{level}] {LogRedactor.Redact(rawMessage)}";
        _ring.Enqueue(line);
        while (_ring.Count > 250 && _ring.TryDequeue(out _)) { }

        lock (_fileLock)
        {
            File.AppendAllText(_logFilePath, line + Environment.NewLine);
        }
    }
}
