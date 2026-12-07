using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Overtray.App.Logging;

// One line per entry in Logs\overtray-yyyyMMdd.log, kept for a week.
internal sealed class FileLoggerProvider : ILoggerProvider
{
    private const int RetentionDays = 7;

    private readonly string _folder;
    private readonly Lock _gate = new();
    private StreamWriter? _writer;
    private DateOnly _day;

    public FileLoggerProvider(string folder)
    {
        _folder = folder;
        try
        {
            Directory.CreateDirectory(folder);
            DeleteExpired();
        }
        catch (Exception)
        {
            // Logging is best effort; a missing log folder must not stop the app.
        }
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    internal void WriteLine(string line)
    {
        try
        {
            lock (_gate)
            {
                StreamWriter writer = GetWriter();
                writer.WriteLine(line);
                writer.Flush();
            }
        }
        catch (Exception)
        {
            // Nothing useful to report a broken log file to.
        }
    }

    private StreamWriter GetWriter()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        if (_writer is null || _day != today)
        {
            _writer?.Dispose();
            _day = today;
            var stream = new FileStream(
                Path.Combine(_folder, $"overtray-{today:yyyyMMdd}.log"),
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read);
            _writer = new StreamWriter(stream, new UTF8Encoding(false));
        }

        return _writer;
    }

    private void DeleteExpired()
    {
        DateTime cutoff = DateTime.UtcNow.AddDays(-RetentionDays);
        foreach (string file in Directory.EnumerateFiles(_folder, "overtray-*.log"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                    File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            string message = formatter(state, exception);
            if (exception is not null)
                message += $" ({exception.GetType().Name}: {exception.Message})";

            string timestamp = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
            provider.WriteLine($"{timestamp} {logLevel} {category}: {message}");
        }
    }
}
