using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Veylo.App;

/// <summary>One JSON object per event; no video data. One bounded-size log file per run.</summary>
public sealed class JsonLogProvider : ILoggerProvider
{
    private readonly object _gate = new();
    private StreamWriter? _writer;
    private long _bytes;
    private const long MaximumBytes = 10 * 1024 * 1024;

    public JsonLogProvider(string directory)
    {
        Directory.CreateDirectory(directory);
        // Keep at most ten completed session logs plus this run. Locked logs are left alone.
        foreach (var old in new DirectoryInfo(directory).GetFiles("veylo-*.jsonl")
            .OrderByDescending(file => file.LastWriteTimeUtc).Skip(10))
        {
            try { old.Delete(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        var path = Path.Combine(directory, $"veylo-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Environment.ProcessId}.jsonl");
        _writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
    }

    public ILogger CreateLogger(string categoryName) => new JsonLogger(this, categoryName);
    private void Write<TState>(string category, LogLevel level, TState state, Exception? error, string message)
    {
        var properties = state is IEnumerable<KeyValuePair<string, object?>> fields
            ? fields.ToDictionary(pair => pair.Key, pair => pair.Value) : null;
        var line = JsonSerializer.Serialize(new { timestamp = DateTimeOffset.UtcNow, level = level.ToString(), category,
            message, properties, exception = error?.ToString() });
        lock (_gate)
        {
            if (_writer is null) { Debug.WriteLine(line); return; }
            try
            {
                if (_bytes + line.Length * 4 > MaximumBytes)
                {
                    _writer.WriteLine("{\"level\":\"Warning\",\"message\":\"Session log limit reached; further events go to debug output.\"}");
                    _writer.Dispose();
                    _writer = null;
                    Debug.WriteLine(line);
                    return;
                }
                _writer.WriteLine(line);
                _bytes += System.Text.Encoding.UTF8.GetByteCount(line) + 2;
            }
            catch (IOException io)
            {
                Debug.WriteLine($"Logging failed: {io}; event: {line}");
                _writer?.Dispose();
                _writer = null;
            }
        }
    }

    public void Dispose() { lock (_gate) { _writer?.Dispose(); _writer = null; } }
    private sealed class JsonLogger(JsonLogProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(level)) owner.Write(category, level, state, exception, formatter(state, exception));
        }
    }
}
