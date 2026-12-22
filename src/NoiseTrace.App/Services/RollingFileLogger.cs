using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace NoiseTrace.App.Services;

/// <summary>
/// Plain-text log files: one per day, at most <see cref="MaxBytes"/> each, the newest <see cref="KeepFiles"/> are kept.
/// Writing happens on a background thread from a bounded queue; when the disk cannot keep up, lines are dropped and
/// counted instead of blocking the app.
/// </summary>
public sealed class RollingFileLoggerProvider : ILoggerProvider
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private const int KeepFiles = 7;

    private readonly string _directory;
    private readonly BlockingCollection<string> _queue = new(2048);
    private readonly Thread _writer;
    private long _dropped;

    public RollingFileLoggerProvider(string directory)
    {
        _directory = directory;
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "NoiseTrace log writer" };
        _writer.Start();
    }

    public ILogger CreateLogger(string categoryName) =>
        new FileLogger(this, categoryName[(categoryName.LastIndexOf('.') + 1)..]);

    public void Dispose()
    {
        _queue.CompleteAdding();
        _writer.Join(TimeSpan.FromSeconds(2));
    }

    private void Enqueue(string line)
    {
        try
        {
            if (!_queue.TryAdd(line)) Interlocked.Increment(ref _dropped);
        }
        catch (InvalidOperationException) { /* shutting down */ }
    }

    private void WriteLoop()
    {
        StreamWriter? writer = null;
        var day = default(DateOnly);
        try
        {
            foreach (var line in _queue.GetConsumingEnumerable())
            {
                try
                {
                    var today = DateOnly.FromDateTime(DateTime.Now);
                    if (writer is null || today != day || writer.BaseStream.Length > MaxBytes)
                    {
                        writer?.Dispose();
                        writer = Open(today);
                        day = today;
                    }
                    var dropped = Interlocked.Exchange(ref _dropped, 0);
                    if (dropped > 0) writer.WriteLine($"({dropped} log lines dropped)");
                    writer.WriteLine(line);
                    if (_queue.Count == 0) writer.Flush();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    writer = null;
                }
            }
        }
        finally
        {
            try { writer?.Dispose(); } catch (IOException) { /* nothing left to do */ }
        }
    }

    private StreamWriter Open(DateOnly day)
    {
        Directory.CreateDirectory(_directory);
        for (var part = 0; ; part++)
        {
            var name = $"noisetrace-{day.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}{(part == 0 ? "" : $"-{part}")}.log";
            var path = Path.Combine(_directory, name);
            if (File.Exists(path) && new FileInfo(path).Length >= MaxBytes) continue;
            var writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false));
            foreach (var old in Directory.GetFiles(_directory, "noisetrace-*.log").OrderByDescending(File.GetLastWriteTimeUtc).Skip(KeepFiles))
            {
                try { File.Delete(old); } catch (IOException) { /* in use elsewhere; next time */ }
            }
            return writer;
        }
    }

    private sealed class FileLogger(RollingFileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var level = logLevel switch
            {
                LogLevel.Warning => "WARN",
                LogLevel.Error => "ERROR",
                LogLevel.Critical => "FATAL",
                _ => "INFO",
            };
            var text = $"{DateTime.Now:HH:mm:ss.fff} {level,-5} {category}: {formatter(state, exception)}";
            owner.Enqueue(exception is null ? text : text + Environment.NewLine + exception);
        }
    }
}
