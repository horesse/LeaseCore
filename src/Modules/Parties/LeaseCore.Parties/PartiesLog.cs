using LeaseCore.Parties.Domain;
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

    [LoggerMessage(EventId = 2006, Level = LogLevel.Information, Message = "OpenFGA tuples synced for one {Kind}: {Written} written, {Deleted} deleted")]
    public static partial void AccessSynced(ILogger logger, string kind, int written, int deleted);

    [LoggerMessage(EventId = 2007, Level = LogLevel.Information, Message = "Employee {EmployeeId}: access {GrantId} to unit {UnitId} granted until {ValidTo}")]
    public static partial void AccessGranted(ILogger logger, long employeeId, long grantId, long unitId, DateOnly validTo);

    [LoggerMessage(EventId = 2008, Level = LogLevel.Information, Message = "Employee {EmployeeId}: access {GrantId} revoked")]
    public static partial void AccessRevoked(ILogger logger, long employeeId, long grantId);

    [LoggerMessage(EventId = 2009, Level = LogLevel.Information, Message = "Employee {EmployeeId}: role {Role} in unit {UnitId} assigned ({AssignmentId})")]
    public static partial void UnitRoleAssigned(ILogger logger, long employeeId, long assignmentId, UnitRoleKind role, long unitId);

    [LoggerMessage(EventId = 2010, Level = LogLevel.Information, Message = "Employee {EmployeeId}: unit role {AssignmentId} revoked")]
    public static partial void UnitRoleRevoked(ILogger logger, long employeeId, long assignmentId);

    [LoggerMessage(EventId = 2011, Level = LogLevel.Information, Message = "Employee {EmployeeId}: access to unit {UnitId} requested ({RequestId})")]
    public static partial void AccessRequested(ILogger logger, long employeeId, long requestId, long unitId);

    [LoggerMessage(EventId = 2012, Level = LogLevel.Information, Message = "Access request {RequestId}: {State}")]
    public static partial void AccessRequestDecided(ILogger logger, long requestId, UnitAccessRequestState state);

    [LoggerMessage(EventId = 2013, Level = LogLevel.Information, Message = "Company administrator {Subject} invited by the platform")]
    public static partial void AdministratorInvited(ILogger logger, string subject);

    [LoggerMessage(EventId = 2014, Level = LogLevel.Information, Message = "Company administrator {Subject} hired as employee {EmployeeId}")]
    public static partial void AdministratorOnboarded(ILogger logger, string subject, long employeeId);

    [LoggerMessage(EventId = 2015, Level = LogLevel.Warning, Message = "Could not delete stored file {Key}")]
    public static partial void StoredFileNotDeleted(ILogger logger, Exception exception, string key);

    [LoggerMessage(EventId = 2016, Level = LogLevel.Information, Message = "Powers of attorney: {Count} expiring soon notified")]
    public static partial void PowersOfAttorneyNotified(ILogger logger, int count);

    [LoggerMessage(EventId = 2017, Level = LogLevel.Warning, Message = "State register (EGR) did not answer")]
    public static partial void EgrUnavailable(ILogger logger, Exception exception);
}
