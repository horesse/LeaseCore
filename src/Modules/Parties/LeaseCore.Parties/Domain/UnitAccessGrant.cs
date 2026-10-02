using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// ORG-18: an employee sees the records of another unit and everything below it until the end of
/// <see cref="ValidTo"/> (a stand-in during a vacation, an internal audit). A grant is never edited: it ends by itself
/// or is revoked, and a longer one is a new grant. OpenFGA holds it as a conditional tuple that expires at
/// <see cref="ExpiresAt"/>, the start of the day after <see cref="ValidTo"/> in the company's time zone.
/// </summary>
public sealed class UnitAccessGrant : IAuditedPart
{
    /// <summary>The longest a grant may run: access for longer is a transfer.</summary>
    public const int MaxDays = 366;

    private UnitAccessGrant()
    {
    }

    public long Id { get; private set; }

    public long EmployeeId { get; private set; }

    public long UnitId { get; private set; }

    /// <summary>The last day of access, inclusive.</summary>
    public DateOnly ValidTo { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public string Reason { get; private set; } = null!;

    public string? GrantedBy { get; private set; }

    public string? GrantedByName { get; private set; }

    public DateTimeOffset GrantedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? RevokedBy { get; private set; }

    public string? RevokedByName { get; private set; }

    Type IAuditedPart.AuditRootType => typeof(Employee);

    long IAuditedPart.AuditRootId => EmployeeId;

    /// <param name="today">Today in the company's time zone.</param>
    /// <param name="zone">The company's time zone: the grant ends at its midnight.</param>
    public static UnitAccessGrant Grant(
        Employee employee, OrgUnit unit, DateOnly validTo, string reason, string? grantedBy, string? grantedByName, DateTimeOffset now, DateOnly today, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(employee);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(zone);
        if (employee.DismissedOn is not null)
        {
            throw new DomainException($"Работник уволен с {employee.DismissedOn:dd.MM.yyyy}: доступ не выдаётся.");
        }

        if (validTo < today)
        {
            throw new DomainException("Последний день доступа не может быть в прошлом.");
        }

        if (validTo > today.AddDays(MaxDays))
        {
            throw new DomainException($"Доступ выдаётся не больше чем на {MaxDays} дней: для постоянной работы оформите перевод.");
        }

        if (!unit.IsActiveOn(today))
        {
            throw new DomainException($"Подразделение «{unit.Name}» сегодня не действует.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Укажите основание доступа.");
        }

        return new UnitAccessGrant
        {
            EmployeeId = employee.Id,
            UnitId = unit.Id,
            ValidTo = validTo,
            ExpiresAt = EndOf(validTo, zone),
            Reason = reason.Trim(),
            GrantedBy = grantedBy,
            GrantedByName = grantedByName,
            GrantedAt = now,
        };
    }

    public bool IsActiveAt(DateTimeOffset now) => RevokedAt is null && now < ExpiresAt;

    public void Revoke(string? revokedBy, string? revokedByName, DateTimeOffset now)
    {
        if (RevokedAt is not null)
        {
            throw new DomainException($"Доступ уже отозван {RevokedAt:dd.MM.yyyy}.");
        }

        if (now >= ExpiresAt)
        {
            throw new DomainException("Срок доступа уже истёк.");
        }

        RevokedAt = now;
        RevokedBy = revokedBy;
        RevokedByName = revokedByName;
    }

    /// <summary>The moment <paramref name="lastDay"/> ends in <paramref name="zone"/>: midnight of the next day there.</summary>
    public static DateTimeOffset EndOf(DateOnly lastDay, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var midnight = lastDay.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).ToUniversalTime();
    }
}
