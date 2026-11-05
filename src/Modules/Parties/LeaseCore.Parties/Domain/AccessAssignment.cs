using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// An assignment of a role to an employee (design A7, A8, ORG-17): where it holds (a unit with the units below it, the
/// unit only, or the whole company when <see cref="UnitId"/> is empty), from which day to which day, and on what basis.
/// It replaces the realm roles, the roles in units (ORG-19) and the grants of access (ORG-18). It is never edited: it is
/// closed, and a different one is a new assignment. After the dismissal none counts (OpenFGA asks for an employee).
/// </summary>
public sealed class AccessAssignment : IAuditedPart
{
    private AccessAssignment()
    {
    }

    public long Id { get; private set; }

    public long EmployeeId { get; private set; }

    public long RoleId { get; private set; }

    /// <summary>The unit; <c>null</c> for the whole company.</summary>
    public long? UnitId { get; private set; }

    /// <summary>The units below <see cref="UnitId"/> are included.</summary>
    public bool IncludeChildren { get; private set; }

    /// <summary>The first day, inclusive.</summary>
    public DateOnly StartsOn { get; private set; }

    /// <summary>The last day, inclusive; <c>null</c> for no end.</summary>
    public DateOnly? EndsOn { get; private set; }

    /// <summary>Why: an order, a stand-in, a request.</summary>
    public string Basis { get; private set; } = null!;

    /// <summary>The request of access an approval made it from (ORG-22).</summary>
    public long? RequestId { get; private set; }

    public string? AssignedBy { get; private set; }

    public string? AssignedByName { get; private set; }

    public DateTimeOffset AssignedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? ClosedBy { get; private set; }

    public string? ClosedByName { get; private set; }

    Type IAuditedPart.AuditRootType => typeof(Employee);

    long IAuditedPart.AuditRootId => EmployeeId;

    /// <param name="unit">The unit; <c>null</c> for the whole company.</param>
    /// <param name="today">Today in the company's time zone.</param>
    public static AccessAssignment Assign(
        Employee employee, AccessRole role, OrgUnit? unit, bool includeChildren, DateOnly startsOn, DateOnly? endsOn, string basis,
        string? by, string? byName, DateTimeOffset now, DateOnly today, long? requestId = null)
    {
        ArgumentNullException.ThrowIfNull(employee);
        ArgumentNullException.ThrowIfNull(role);
        if (employee.DismissedOn is not null)
        {
            throw new DomainException($"Сотрудник уволен с {employee.DismissedOn:dd.MM.yyyy}: роль не назначается.");
        }

        if (role.IsSystem)
        {
            throw new DomainException("«Базовый доступ» есть у каждого сотрудника в его подразделении: назначать его не нужно.");
        }

        if (unit is not null && role.CompanyOnly)
        {
            throw new DomainException($"Роль «{role.Name}» содержит разрешения всей компании и назначается только на всю компанию.");
        }

        if (unit is not null && !unit.IsActiveOn(today))
        {
            throw new DomainException($"Подразделение «{unit.Name}» сегодня не действует.");
        }

        if (endsOn is { } end && end < startsOn)
        {
            throw new DomainException("Назначение не может закончиться раньше, чем начнётся.");
        }

        if (endsOn is { } last && last < today)
        {
            throw new DomainException("Последний день назначения не может быть в прошлом.");
        }

        if (string.IsNullOrWhiteSpace(basis))
        {
            throw new DomainException("Укажите основание назначения.");
        }

        return new AccessAssignment
        {
            EmployeeId = employee.Id,
            RoleId = role.Id,
            UnitId = unit?.Id,
            IncludeChildren = unit is null || includeChildren,
            StartsOn = startsOn,
            EndsOn = endsOn,
            Basis = basis.Trim(),
            RequestId = requestId,
            AssignedBy = by,
            AssignedByName = byName,
            AssignedAt = now,
        };
    }

    /// <summary>Not closed and not over by <paramref name="today"/>: in force or still to come.</summary>
    public bool IsOpenOn(DateOnly today) => ClosedAt is null && (EndsOn is not { } end || end >= today);

    /// <summary>In force on <paramref name="today"/>.</summary>
    public bool IsActiveOn(DateOnly today) => IsOpenOn(today) && StartsOn <= today;

    /// <summary>When it counts in OpenFGA: from the start of the first day to the end of the last one in <paramref name="zone"/>.</summary>
    public (DateTimeOffset StartsAt, DateTimeOffset? EndsAt) PeriodIn(TimeZoneInfo zone) =>
        (StartOf(StartsOn, zone), EndsOn is { } end ? StartOf(end.AddDays(1), zone) : null);

    public void Close(string? by, string? byName, DateTimeOffset now, DateOnly today)
    {
        if (!IsOpenOn(today))
        {
            throw new DomainException("Назначение уже не действует.");
        }

        ClosedAt = now;
        ClosedBy = by;
        ClosedByName = byName;
    }

    /// <summary>Midnight that starts <paramref name="day"/> in <paramref name="zone"/>.</summary>
    public static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var midnight = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).ToUniversalTime();
    }
}
