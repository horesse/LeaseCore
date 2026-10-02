using Microsoft.Extensions.Logging;

namespace LeaseCore.Informing;

/// <summary>Business events of the module: one line per fact, ids and counts only (addresses and texts stay in the journal).</summary>
internal static partial class InformingLog
{
    [LoggerMessage(EventId = 9001, Level = LogLevel.Information, Message = "{Count} letters queued for {Event} {Key} of contract {ContractId}")]
    public static partial void Queued(ILogger logger, int count, string @event, string key, long contractId);

    [LoggerMessage(EventId = 9002, Level = LogLevel.Information, Message = "{Count} letters planned for dated events through {Today}")]
    public static partial void Planned(ILogger logger, int count, DateOnly today);

    [LoggerMessage(EventId = 9003, Level = LogLevel.Information, Message = "Letter {LetterId} sent, attempt {Attempt}")]
    public static partial void Sent(ILogger logger, long letterId, int attempt);

    [LoggerMessage(EventId = 9004, Level = LogLevel.Information, Message = "Letter {LetterId} of {Event} skipped: the condition, the subscription or the contract says it must not go")]
    public static partial void Skipped(ILogger logger, long letterId, string @event);

    [LoggerMessage(EventId = 9005, Level = LogLevel.Warning, Message = "Letter {LetterId} attempt {Attempt} failed")]
    public static partial void AttemptFailed(ILogger logger, Exception exception, long letterId, int attempt);

    [LoggerMessage(EventId = 9006, Level = LogLevel.Warning, Message = "Letter {LetterId} of {Event} failed; the reason is in the journal")]
    public static partial void Failed(ILogger logger, long letterId, string @event);

    [LoggerMessage(EventId = 9007, Level = LogLevel.Information, Message = "{Count} letters older than {Months} months removed from the journal")]
    public static partial void Purged(ILogger logger, int count, int months);

    [LoggerMessage(EventId = 9008, Level = LogLevel.Information, Message = "{Count} letters of client {ClientId} requeued: the client got an e-mail")]
    public static partial void Requeued(ILogger logger, int count, long clientId);

    [LoggerMessage(EventId = 9009, Level = LogLevel.Information, Message = "Letter {LetterId} of {Event} skipped: the client has no e-mail, it waits for one")]
    public static partial void AwaitingEmail(ILogger logger, long letterId, string @event);
}
