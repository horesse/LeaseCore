using Microsoft.Extensions.Logging;

namespace LeaseCore.Deals;

/// <summary>Business events of the module: one line per fact, ids and numbers only (who did it is in the audit journal).</summary>
internal static partial class DealsLog
{
    [LoggerMessage(EventId = 8001, Level = LogLevel.Information, Message = "Deal {Number} ({DealId}) started")]
    public static partial void Started(ILogger logger, string number, long dealId);

    [LoggerMessage(EventId = 8002, Level = LogLevel.Information, Message = "Deal {Number} ({DealId}): {From} -> {To}")]
    public static partial void Moved(ILogger logger, string number, long dealId, string from, string to);

    [LoggerMessage(EventId = 8003, Level = LogLevel.Information, Message = "Deal {Number} ({DealId}) closed: {Outcome}")]
    public static partial void Closed(ILogger logger, string number, long dealId, string outcome);

    [LoggerMessage(EventId = 8004, Level = LogLevel.Information, Message = "Deal {Number} ({DealId}) stalled at {Stage}: managers reminded")]
    public static partial void Reminded(ILogger logger, string number, long dealId, string stage);

    [LoggerMessage(EventId = 8005, Level = LogLevel.Warning, Message = "Deal {Number} ({DealId}) timed out at {Stage}")]
    public static partial void TimedOut(ILogger logger, string number, long dealId, string stage);

    [LoggerMessage(EventId = 8006, Level = LogLevel.Information, Message = "{Message} for deal {DealId} that was never started: ignored")]
    public static partial void Untracked(ILogger logger, string message, long dealId);
}
