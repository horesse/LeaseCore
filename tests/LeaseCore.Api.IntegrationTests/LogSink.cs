using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Keeps what the API logs in the given categories, so a test can assert that an event was logged.</summary>
public sealed class LogSink(params string[] categories) : ILoggerProvider
{
    private readonly ConcurrentQueue<LogRecord> _records = new();

    public IReadOnlyList<LogRecord> Records => [.. _records];

    public ILogger CreateLogger(string categoryName) =>
        categories.Contains(categoryName, StringComparer.Ordinal) ? new Logger(categoryName, _records) : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<LogRecord> records) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var properties = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
            records.Enqueue(new LogRecord(
                category,
                logLevel,
                eventId.Id,
                formatter(state, exception),
                properties.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)));
        }
    }
}

public sealed record LogRecord(string Category, LogLevel Level, int EventId, string Message, IReadOnlyDictionary<string, object?> Properties);
