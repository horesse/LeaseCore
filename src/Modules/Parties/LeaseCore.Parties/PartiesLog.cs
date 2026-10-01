using Microsoft.Extensions.Logging;

namespace LeaseCore.Parties;

/// <summary>Business events of the module: one line per fact, ids only (names and documents stay in the database).</summary>
internal static partial class PartiesLog
{
    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Party {PartyId}: compliance decision {Status}")]
    public static partial void ComplianceDecided(ILogger logger, long partyId, string status);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = "Keycloak account {Subject} created for an employee")]
    public static partial void AccountCreated(ILogger logger, string subject);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Information, Message = "Employee {EmployeeId}: card corrected")]
    public static partial void EmployeeCorrected(ILogger logger, long employeeId);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Information, Message = "Org unit {UnitId}: changed, active until {ValidTo}")]
    public static partial void OrgUnitChanged(ILogger logger, long unitId, DateOnly? validTo);

    [LoggerMessage(EventId = 2005, Level = LogLevel.Information, Message = "Org unit {UnitId}: own payment methods {Count}, 0 means inherited")]
    public static partial void UnitPaymentChanged(ILogger logger, long unitId, int count);
}
