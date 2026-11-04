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
/// ORG-22, design A9: an employee asks for a role in another unit until a day (a stand-in, an audit); the head of that
/// unit (or the nearest head above), a holder of <c>access.approve</c> there or an access administrator decides. An
/// approval is an ordinary assignment with an end (<see cref="AccessAssignment"/>) and the request keeps a link to it;
/// the one who asked does not approve (ORG-21). Only a pending request changes, once. Requests made before the role
/// constructor have no role and link a grant (<see cref="GrantId"/>).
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

    /// <summary>The role asked for in the unit; <c>null</c> in a request made before the role constructor.</summary>
    public long? RoleId { get; private set; }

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

    /// <summary>The grant an approval made before the role constructor.</summary>
    public long? GrantId { get; private set; }

    /// <summary>The assignment an approval made.</summary>
    public long? AssignmentId { get; private set; }

    Type IAuditedPart.AuditRootType => typeof(Employee);

    long IAuditedPart.AuditRootId => EmployeeId;

    /// <param name="today">Today in the company's time zone.</param>
    /// <param name="settings">The unit's settings of requests; <c>null</c> for the defaults.</param>
    public static UnitAccessRequest Ask(
        Employee employee, OrgUnit unit, AccessRole role, UnitAccessSettings? settings, DateOnly validTo, string reason, string requestedBy,
        string? requestedByName, DateTimeOffset now, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(employee);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(role);
        var maxDays = settings?.MaxDays ?? UnitAccessSettings.DefaultMaxDays;
        if (settings is { AcceptsRequests: false })
        {
            throw new DomainException($"Подразделение «{unit.Name}» не принимает запросы доступа: обратитесь к администратору доступа.");
        }

        if (role.IsSystem || role.CompanyOnly)
        {
            throw new DomainException($"Роль «{role.Name}» по запросу не выдаётся.");
        }

        if (employee.UnitId == unit.Id)
        {
            throw new DomainException("Это ваше подразделение: доступ к нему запрашивать не нужно.");
        }

        if (employee.DismissedOn is not null)
        {
            throw new DomainException($"Работник уволен с {employee.DismissedOn:dd.MM.yyyy}: доступ не запрашивается.");
        }

        if (validTo < today)
        {
            throw new DomainException("Последний день доступа не может быть в прошлом.");
        }

        if (validTo > today.AddDays(maxDays))
        {
            throw new DomainException($"В «{unit.Name}» доступ выдаётся не больше чем на {maxDays} дней: для постоянной работы нужен перевод.");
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
            RoleId = role.Id,
            ValidTo = validTo,
            Reason = reason.Trim(),
            State = UnitAccessRequestState.Pending,
            RequestedAt = now,
        };
    }

    /// <summary>Approves the request: the caller then makes the assignment and links it (<see cref="Link"/>).</summary>
    public void Approve(string? by, string? byName, DateTimeOffset now)
    {
        if (RoleId is null)
        {
            throw new ConflictException("Запрос сделан до конструктора ролей: в нём нет роли. Отклоните его и назначьте роль в разделе «Назначения».");
        }

        Decide(UnitAccessRequestState.Approved, by, byName, null, now);
    }

    /// <summary>The assignment the approval made.</summary>
    public void Link(AccessAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        AssignmentId = assignment.Id;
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
