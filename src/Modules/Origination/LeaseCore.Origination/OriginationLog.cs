using Microsoft.Extensions.Logging;

namespace LeaseCore.Origination;

/// <summary>Business events of the module: one line per fact, ids and numbers only (who did it is in the audit journal).</summary>
internal static partial class OriginationLog
{
    [LoggerMessage(EventId = 3001, Level = LogLevel.Information, Message = "Application {Number} ({ApplicationId}) created for product {ProductId} v{ProductVersion}")]
    public static partial void Created(ILogger logger, string number, long applicationId, long productId, int productVersion);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Information, Message = "Application {Number} ({ApplicationId}): {From} -> {To}")]
    public static partial void StatusChanged(ILogger logger, string number, long applicationId, string from, string to);
}
