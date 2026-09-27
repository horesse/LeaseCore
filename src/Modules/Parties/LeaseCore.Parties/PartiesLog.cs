using Microsoft.Extensions.Logging;

namespace LeaseCore.Parties;

/// <summary>Business events of the module: one line per fact, ids only (names and documents stay in the database).</summary>
internal static partial class PartiesLog
{
    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Party {PartyId}: compliance decision {Status}")]
    public static partial void ComplianceDecided(ILogger logger, long partyId, string status);
}
