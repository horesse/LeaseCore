using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// ORG-19: a role that may be held in a unit instead of the whole company (the realm role of the same meaning). ORG-22:
/// the head of a unit, who approves requests for access to it.
/// </summary>
public enum UnitRoleKind
{
    DealManager,
    ComplianceOfficer,
    Accountant,
    Head,
}

/// <summary>
/// ORG-19: an employee holds a role in a unit and everything below it (an accountant of one branch). They see the
/// unit's records and change them under the endpoints of the role; records of other units they may see (their own
/// unit, a grant) stay read-only for that role. A realm role in Keycloak still holds in the whole company. An assignment
/// is never edited, only revoked; after the dismissal none counts in OpenFGA.
/// </summary>
public sealed class EmployeeUnitRole : IAuditedPart
{
    private EmployeeUnitRole()
    {
    }

    public long Id { get; private set; }

    public long EmployeeId { get; private set; }

    public long UnitId { get; private set; }

    public UnitRoleKind Role { get; private set; }

    public string? AssignedBy { get; private set; }

    public string? AssignedByName { get; private set; }

    public DateTimeOffset AssignedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? RevokedBy { get; private set; }

    public string? RevokedByName { get; private set; }

    public bool IsActive => RevokedAt is null;

    Type IAuditedPart.AuditRootType => typeof(Employee);

    long IAuditedPart.AuditRootId => EmployeeId;

    /// <param name="today">Today in the company's time zone.</param>
    public static EmployeeUnitRole Assign(
        Employee employee, OrgUnit unit, UnitRoleKind role, string? assignedBy, string? assignedByName, DateTimeOffset now, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(employee);
        ArgumentNullException.ThrowIfNull(unit);
        if (employee.DismissedOn is not null)
        {
            throw new DomainException($"Работник уволен с {employee.DismissedOn:dd.MM.yyyy}: роль не назначается.");
        }

        if (!Enum.IsDefined(role))
        {
            throw new DomainException("Роль в подразделении: менеджер по сделкам, комплаенс-офицер, бухгалтер или руководитель.");
        }

        if (!unit.IsActiveOn(today))
        {
            throw new DomainException($"Подразделение «{unit.Name}» сегодня не действует.");
        }

        return new EmployeeUnitRole
        {
            EmployeeId = employee.Id,
            UnitId = unit.Id,
            Role = role,
            AssignedBy = assignedBy,
            AssignedByName = assignedByName,
            AssignedAt = now,
        };
    }

    public void Revoke(string? revokedBy, string? revokedByName, DateTimeOffset now)
    {
        if (RevokedAt is not null)
        {
            throw new DomainException($"Роль уже снята {RevokedAt:dd.MM.yyyy}.");
        }

        RevokedAt = now;
        RevokedBy = revokedBy;
        RevokedByName = revokedByName;
    }
}
