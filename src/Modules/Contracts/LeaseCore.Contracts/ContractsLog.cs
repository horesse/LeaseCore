using Microsoft.Extensions.Logging;

namespace LeaseCore.Contracts;

/// <summary>Business events of the module: one line per fact, ids and numbers only (who did it is in the audit journal).</summary>
internal static partial class ContractsLog
{
    [LoggerMessage(EventId = 4001, Level = LogLevel.Information, Message = "Contract {Number} ({ContractId}) concluded on {SignedOn} from application {ApplicationId}")]
    public static partial void Concluded(ILogger logger, string number, long contractId, DateOnly signedOn, long applicationId);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Information, Message = "Contract {Number} ({ContractId}): {From} -> {To}")]
    public static partial void StatusChanged(ILogger logger, string number, long contractId, string from, string to);

    [LoggerMessage(EventId = 4003, Level = LogLevel.Information, Message = "Contract {Number} ({ContractId}): revision {Revision} ({Kind}) signed, effective from {EffectiveFrom}")]
    public static partial void RevisionSigned(ILogger logger, string number, long contractId, int revision, string kind, DateOnly effectiveFrom);
}
