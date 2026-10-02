using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Authorization;

/// <summary>
/// ORG-23: how OpenFGA answers the API. Every call of <see cref="AccessStore"/> is timed into the histogram
/// <c>leasecore.authorization.duration</c> (milliseconds, tagged by <c>operation</c> and <c>outcome</c>), which the Aspire
/// dashboard shows and an alert in production watches (deploy/openfga/alerts.yml). The calls of the last minutes are also
/// kept here for the health check: slow or failing calls make <c>openfga</c> degraded before anyone files a ticket.
/// </summary>
public sealed partial class AccessMetrics
{
    public const string MeterName = "LeaseCore.Authorization";

    /// <summary>How far back the health check looks.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private const int MaxKept = 2_000;

    private readonly Histogram<double> _duration;
    private readonly Counter<long> _failures;
    private readonly ConcurrentQueue<Call> _recent = new();
    private readonly AccessSettings _settings;
    private readonly ILogger<AccessMetrics> _logger;

    // Real time, not the business clock: the window is about the server, whatever day the company lives in.
    private readonly TimeProvider _clock = TimeProvider.System;

    public AccessMetrics(IMeterFactory meters, AccessSettings settings, ILogger<AccessMetrics> logger)
    {
        ArgumentNullException.ThrowIfNull(meters);
        ArgumentNullException.ThrowIfNull(settings);
        (_settings, _logger) = (settings, logger);
        var meter = meters.Create(MeterName);
        _duration = meter.CreateHistogram<double>(
            "leasecore.authorization.duration", "ms", "Time of one call of the API to OpenFGA, by operation.");
        _failures = meter.CreateCounter<long>("leasecore.authorization.failures", "{call}", "Calls to OpenFGA that failed, by operation.");
    }

    /// <summary>Times <paramref name="call"/> as <paramref name="operation"/> (check, list_objects, read, write).</summary>
    public async Task<T> TimeAsync<T>(string operation, Func<Task<T>> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var started = Stopwatch.GetTimestamp();
        try
        {
            var result = await call();
            Record(operation, Stopwatch.GetElapsedTime(started), failed: false);
            return result;
        }
        catch
        {
            Record(operation, Stopwatch.GetElapsedTime(started), failed: true);
            throw;
        }
    }

    /// <summary>The calls of the last <see cref="Window"/>: how many, how many failed and the 95th percentile.</summary>
    public AccessCallStats Recent()
    {
        var since = _clock.GetUtcNow() - Window;
        var calls = _recent.Where(c => c.At >= since).ToList();
        if (calls.Count == 0)
        {
            return new AccessCallStats(0, 0, TimeSpan.Zero);
        }

        var sorted = calls.Select(c => c.Elapsed).Order().ToList();
        var p95 = sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(sorted.Count * 0.95) - 1)];
        return new AccessCallStats(calls.Count, calls.Count(c => c.Failed), p95);
    }

    private void Record(string operation, TimeSpan elapsed, bool failed)
    {
        var tags = new TagList { { "operation", operation }, { "outcome", failed ? "failure" : "success" } };
        _duration.Record(elapsed.TotalMilliseconds, tags);
        if (failed)
        {
            _failures.Add(1, new KeyValuePair<string, object?>("operation", operation));
        }

        _recent.Enqueue(new Call(_clock.GetUtcNow(), elapsed, failed));
        while (_recent.Count > MaxKept && _recent.TryDequeue(out _))
        {
        }

        if (elapsed >= _settings.SlowCall)
        {
            SlowCall(_logger, operation, (long)elapsed.TotalMilliseconds, (long)_settings.SlowCall.TotalMilliseconds);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "OpenFGA {Operation} took {ElapsedMs} ms (slow from {SlowMs} ms)")]
    private static partial void SlowCall(ILogger logger, string operation, long elapsedMs, long slowMs);

    private sealed record Call(DateTimeOffset At, TimeSpan Elapsed, bool Failed);
}

/// <param name="P95">The 95th percentile of the calls' time.</param>
public sealed record AccessCallStats(int Calls, int Failures, TimeSpan P95);
