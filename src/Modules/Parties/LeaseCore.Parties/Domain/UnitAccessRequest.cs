using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Domain;

public enum UnitAccessRequestState
{
    Pending,
    Approved,
    Rejected,
    Cancelled,
}

/// <summary>
/// ORG-22: an employee asks for access to another unit until a day (a stand-in, an audit); the head of that unit or the
/// reference-data administrator decides. An approval is an ordinary grant (<see cref="UnitAccessGrant"/>, ORG-18) and
/// the request keeps a link to it; the one who asked does not approve (ORG-21). Only a pending request changes, once.
/// </summary>
public sealed class UnitAccessRequest : IAuditedPart
{
    private UnitAccessRequest()
    {
    }

    public long Id { get; private set; }

    public long EmployeeId { get; private set; }

    /// <summary>The account that asked: the one who may cancel and may not approve.</summary>
    public string RequestedBy { get; private set; } = null!;

    public string? RequestedByName { get; private set; }

    /// <summary>The requester's unit when they asked, for the approver.</summary>
    public long RequesterUnitId { get; private set; }

    public long UnitId { get; private set; }

    /// <summary>The last day of access asked for, inclusive.</summary>
    public DateOnly ValidTo { get; private set; }

    public string Reason { get; private set; } = null!;

    public UnitAccessRequestState State { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public string? DecidedBy { get; private set; }

    public string? DecidedByName { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    /// <summary>Why it was rejected, if it was.</summary>
    public string? Comment { get; private set; }

    /// <summary>The grant an approval made.</summary>
    public long? GrantId { get; private set; }

    Type IAuditedPart.AuditRootType => typeof(Employee);

    long IAuditedPart.AuditRootId => EmployeeId;

    /// <param name="today">Today in the company's time zone.</param>
    public static UnitAccessRequest Ask(
        Employee employee, OrgUnit unit, DateOnly validTo, string reason, string requestedBy, string? requestedByName, DateTimeOffset now, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(employee);
        ArgumentNullException.ThrowIfNull(unit);
        if (employee.DismissedOn is not null)
        {
            throw new DomainException($"Работник уволен с {employee.DismissedOn:dd.MM.yyyy}: доступ не запрашивается.");
        }

        if (validTo < today)
        {
            throw new DomainException("Последний день доступа не может быть в прошлом.");
        }

        if (validTo > today.AddDays(UnitAccessGrant.MaxDays))
        {
            throw new DomainException($"Доступ выдаётся не больше чем на {UnitAccessGrant.MaxDays} дней: для постоянной работы нужен перевод.");
        }

        if (!unit.IsActiveOn(today))
        {
            throw new DomainException($"Подразделение «{unit.Name}» сегодня не действует.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Укажите, зачем нужен доступ.");
        }

        return new UnitAccessRequest
        {
            EmployeeId = employee.Id,
            RequestedBy = requestedBy,
            RequestedByName = requestedByName,
            RequesterUnitId = employee.UnitId,
            UnitId = unit.Id,
            ValidTo = validTo,
            Reason = reason.Trim(),
            State = UnitAccessRequestState.Pending,
            RequestedAt = now,
        };
    }

    public void Approve(UnitAccessGrant grant, string? by, string? byName, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(grant);
        Decide(UnitAccessRequestState.Approved, by, byName, null, now);
        GrantId = grant.Id;
    }

    public void Reject(string? comment, string? by, string? byName, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(comment))
        {
            throw new DomainException("Укажите причину отказа.");
        }

        Decide(UnitAccessRequestState.Rejected, by, byName, comment.Trim(), now);
    }

    public void Cancel(string? by, string? byName, DateTimeOffset now) => Decide(UnitAccessRequestState.Cancelled, by, byName, null, now);

    private void Decide(UnitAccessRequestState state, string? by, string? byName, string? comment, DateTimeOffset now)
    {
        if (State != UnitAccessRequestState.Pending)
        {
            throw new ConflictException("По запросу уже есть решение.");
        }

        State = state;
        DecidedBy = by;
        DecidedByName = byName;
        DecidedAt = now;
        Comment = comment;
    }
}
