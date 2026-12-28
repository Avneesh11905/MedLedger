using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace MedLedger.Infrastructure.Logging;

public sealed class RollingFileLoggerProvider : ILoggerProvider
{
    private readonly string _logsDirectory;
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<string, RollingFileLogger> _loggers = new();

    public RollingFileLoggerProvider(string logsDirectory)
    {
        _logsDirectory = logsDirectory;
        Directory.CreateDirectory(_logsDirectory);
        PruneOldLogs(14);
    }

    public ILogger CreateLogger(string categoryName)
        => _loggers.GetOrAdd(categoryName, name => new RollingFileLogger(name, this));

    internal void WriteLine(string line)
    {
        lock (_lock)
        {
            var path = Path.Combine(_logsDirectory, $"medledger-{DateTime.UtcNow:yyyy-MM-dd}.log");
            File.AppendAllText(path, line + Environment.NewLine);
        }
    }

    private void PruneOldLogs(int keepDays)
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-keepDays);
            foreach (var file in Directory.GetFiles(_logsDirectory, "medledger-*.log"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                    File.Delete(file);
            }
        }
        catch { /* best-effort cleanup */ }
    }

    public void Dispose() => _loggers.Clear();

    private sealed class RollingFileLogger(string category, RollingFileLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var msg = $"{MedLedger.SharedKernel.UtcTime.NowUtc()} [{logLevel}] {category}: {formatter(state, exception)}";
            if (exception is not null) msg += $" | {exception.GetType().Name}: {exception.Message}";
            provider.WriteLine(msg);
        }
    }
}
