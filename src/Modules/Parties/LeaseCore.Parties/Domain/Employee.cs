using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// The employee role of a party (PER-2). Belongs to exactly one org unit at a time (ORG-2); transfers are kept as dated
/// <see cref="EmployeeAssignment"/> rows with the position and the order. The Keycloak account (<c>sub</c>) is bound
/// later by an administrator: an employee without one is in the structure but cannot sign in.
/// </summary>
public sealed class Employee : IUnitScoped
{
    private readonly List<EmployeeAssignment> _assignments = [];

    private Employee()
    {
    }

    public long Id { get; private set; }

    public long PartyId { get; private set; }

    /// <summary>Табельный номер: unique across the tenant.</summary>
    public string PersonnelNumber { get; private set; } = null!;

    /// <summary>The first day of the current employment: a rehire starts it again.</summary>
    public DateOnly HiredOn { get; private set; }

    /// <summary>Last working day is the day before; from this date the account sees nothing.</summary>
    public DateOnly? DismissedOn { get; private set; }

    /// <summary>The <c>sub</c> claim of the employee's Keycloak account; null until an administrator binds one.</summary>
    public string? AccountSubject { get; private set; }

    public string Position { get; private set; } = null!;

    public EmploymentContract Contract { get; private set; }

    /// <summary>The last day of the probation period, if there is one.</summary>
    public DateOnly? ProbationUntil { get; private set; }

    public string? WorkEmail { get; private set; }

    public string? WorkPhone { get; private set; }

    /// <summary>Внутренний номер телефона.</summary>
    public string? Extension { get; private set; }

    public long UnitId { get; private set; }

    public LTree OwnerUnitPath { get; private set; }

    public IReadOnlyList<EmployeeAssignment> Assignments => _assignments;

    public static Employee Hire(
        Party party, string personnelNumber, string? accountSubject, string position, OrgUnit unit, DateOnly from, EmploymentDetails? details = null,
        string? order = null)
    {
        ArgumentNullException.ThrowIfNull(party);
        if (party.Kind != PartyKind.Individual)
        {
            throw new DomainException("Работником может быть только физическое лицо.");
        }

        Validate(personnelNumber, position);
        party.AssignRole(new PartyRole(PartyRoleKind.Employee));
        var employee = new Employee
        {
            PartyId = party.Id,
            PersonnelNumber = personnelNumber.Trim(),
            HiredOn = from,
            AccountSubject = Subject(accountSubject),
            Position = position.Trim(),
        };
        employee.Describe(details ?? EmploymentDetails.Default, from);
        employee.Assign(unit, from, employee.Position, order);
        return employee;
    }

    /// <summary>
    /// Hires a former employee again from <paramref name="from"/>: the history of the earlier employment stays, the card
    /// starts a new one. The account is not restored: the administrator binds one again.
    /// </summary>
    public void Rehire(string personnelNumber, string position, OrgUnit unit, DateOnly from, EmploymentDetails? details = null, string? order = null)
    {
        if (DismissedOn is not { } dismissed)
        {
            throw new DomainException("Сотрудник работает: повторный приём не нужен.");
        }

        if (from < dismissed)
        {
            throw new DomainException($"Сотрудник уволен с {dismissed:dd.MM.yyyy}: повторный приём не раньше этой даты.");
        }

        Validate(personnelNumber, position);
        PersonnelNumber = personnelNumber.Trim();
        Position = position.Trim();
        HiredOn = from;
        DismissedOn = null;
        AccountSubject = null;
        Describe(details ?? EmploymentDetails.Default, from);
        Assign(unit, from, Position, order);
    }

    /// <summary>
    /// Fixes what was entered wrong at hire: personnel number, position, hire date and the terms. The unit of the first
    /// assignment of this employment can be corrected only while there were no transfers and the employee works:
    /// afterwards the history of assignments is what visibility was, and a change of unit is a transfer.
    /// </summary>
    public void Correct(string personnelNumber, string position, DateOnly hiredOn, OrgUnit firstUnit, EmploymentDetails? details = null)
    {
        ArgumentNullException.ThrowIfNull(firstUnit);
        Validate(personnelNumber, position);
        var ordered = _assignments.Where(a => a.From >= HiredOn).OrderBy(a => a.From).ToList();
        var first = ordered[0];
        var unitChanged = !first.UnitPath.Equals(firstUnit.Path);
        if (unitChanged && ordered.Count > 1)
        {
            throw new DomainException("После перевода подразделение не исправляется: оформите новый перевод.");
        }

        if (unitChanged && DismissedOn is not null)
        {
            throw new DomainException($"Работник уволен с {DismissedOn:dd.MM.yyyy}: подразделение не исправляется.");
        }

        var next = ordered.Count > 1 ? ordered[1].From : DismissedOn;
        if (next is { } limit && hiredOn >= limit)
        {
            throw new DomainException($"Дата приёма должна быть раньше {limit:dd.MM.yyyy}.");
        }

        var previous = _assignments.Where(a => a.From < HiredOn).Select(a => a.To).Max();
        if (previous is { } left && hiredOn < left)
        {
            throw new DomainException($"Предыдущая работа закончилась {left:dd.MM.yyyy}: дата приёма не раньше.");
        }

        if ((unitChanged || hiredOn != HiredOn) && !firstUnit.IsActiveOn(hiredOn))
        {
            throw new DomainException($"Подразделение «{firstUnit.Name}» не действует на {hiredOn:dd.MM.yyyy}.");
        }

        Describe(details ?? new EmploymentDetails(Contract, ProbationUntil, WorkEmail, WorkPhone, Extension), hiredOn);
        PersonnelNumber = personnelNumber.Trim();
        Position = position.Trim();
        HiredOn = hiredOn;
        first.Correct(firstUnit.Id, firstUnit.Path, hiredOn);
        ordered[^1].ChangePosition(Position);
        if (ordered.Count == 1)
        {
            UnitId = firstUnit.Id;
            OwnerUnitPath = firstUnit.Path;
        }
    }

    /// <summary>Binds the Keycloak account the employee signs in with, or unbinds it with null.</summary>
    public void BindAccount(string? subject)
    {
        if (subject is not null)
        {
            EnsureEmployed();
        }

        AccountSubject = Subject(subject);
    }

    /// <summary>
    /// Moves the employee to another unit from <paramref name="date"/>; the previous assignment is closed. The position
    /// stays unless a new one is given.
    /// </summary>
    public void Transfer(OrgUnit unit, DateOnly date, string? position = null, string? order = null)
    {
        ArgumentNullException.ThrowIfNull(unit);
        EnsureEmployed();
        var current = _assignments.Single(a => a.To is null);
        if (current.UnitPath.Equals(unit.Path))
        {
            throw new DomainException("Работник уже числится в этом подразделении.");
        }

        if (date <= current.From)
        {
            throw new DomainException($"Дата перевода должна быть позже {current.From:dd.MM.yyyy}.");
        }

        if (!string.IsNullOrWhiteSpace(position))
        {
            Validate(PersonnelNumber, position);
            Position = position.Trim();
        }

        current.Close(date);
        Assign(unit, date, Position, order);
    }

    /// <summary>Dismisses the employee from <paramref name="date"/>: the current assignment closes on it.</summary>
    public void Dismiss(DateOnly date)
    {
        EnsureEmployed();
        var current = _assignments.Single(a => a.To is null);
        if (date <= current.From)
        {
            throw new DomainException($"Дата увольнения должна быть позже {current.From:dd.MM.yyyy}.");
        }

        current.Close(date);
        DismissedOn = date;
    }

    public bool IsEmployedOn(DateOnly date) => HiredOn <= date && (DismissedOn is null || date < DismissedOn);

    private void Describe(EmploymentDetails details, DateOnly from)
    {
        if (!Enum.IsDefined(details.Contract))
        {
            throw new DomainException("Вид договора: трудовой договор, контракт или гражданско-правовой договор.");
        }

        if (details.ProbationUntil is { } until && until <= from)
        {
            throw new DomainException("Испытательный срок должен закончиться позже даты приёма.");
        }

        Contract = details.Contract;
        ProbationUntil = details.ProbationUntil;
        WorkEmail = Text(details.WorkEmail);
        WorkPhone = Text(details.WorkPhone);
        Extension = Text(details.Extension);
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Subject(string? subject) => string.IsNullOrWhiteSpace(subject) ? null : subject.Trim();

    private static void Validate(string personnelNumber, string position)
    {
        if (string.IsNullOrWhiteSpace(position))
        {
            throw new DomainException("Должность обязательна.");
        }

        if (string.IsNullOrWhiteSpace(personnelNumber) || personnelNumber.Trim().Length > 20)
        {
            throw new DomainException("Табельный номер обязателен, до 20 символов.");
        }
    }

    private void EnsureEmployed()
    {
        if (DismissedOn is not null)
        {
            throw new DomainException($"Работник уволен с {DismissedOn:dd.MM.yyyy}.");
        }
    }

    private void Assign(OrgUnit unit, DateOnly from, string position, string? order)
    {
        if (!unit.IsActiveOn(from))
        {
            throw new DomainException($"Подразделение «{unit.Name}» не действует на {from:dd.MM.yyyy}.");
        }

        _assignments.Add(new EmployeeAssignment(unit.Id, unit.Path, from, position, Text(order)));
        UnitId = unit.Id;
        OwnerUnitPath = unit.Path;
    }
}

/// <summary>Вид договора с сотрудником.</summary>
public enum EmploymentContract
{
    /// <summary>Трудовой договор.</summary>
    Labor,

    /// <summary>Контракт: срочный трудовой договор.</summary>
    FixedTerm,

    /// <summary>Гражданско-правовой договор.</summary>
    Civil,
}

/// <summary>The terms of the employment and the work contacts, as the hire page and the card enter them.</summary>
public sealed record EmploymentDetails(
    EmploymentContract Contract, DateOnly? ProbationUntil, string? WorkEmail, string? WorkPhone, string? Extension)
{
    public static readonly EmploymentDetails Default = new(EmploymentContract.Labor, null, null, null, null);
}

/// <summary>A period during which the employee belonged to a unit: [From, To).</summary>
public sealed class EmployeeAssignment
{
    private EmployeeAssignment()
    {
    }

    internal EmployeeAssignment(long unitId, LTree unitPath, DateOnly from, string? position, string? order)
    {
        UnitId = unitId;
        UnitPath = unitPath;
        From = from;
        Position = position;
        Order = order;
    }

    public long Id { get; private set; }

    public long UnitId { get; private set; }

    public LTree UnitPath { get; private set; }

    public DateOnly From { get; private set; }

    public DateOnly? To { get; private set; }

    /// <summary>The position in this period; null in the rows made before positions were kept per period.</summary>
    public string? Position { get; private set; }

    /// <summary>Приказ: the number and date of the order this period started with.</summary>
    public string? Order { get; private set; }

    internal void ChangePosition(string position) => Position = position;

    internal void Close(DateOnly to) => To = to;

    internal void Correct(long unitId, LTree unitPath, DateOnly from)
    {
        UnitId = unitId;
        UnitPath = unitPath;
        From = from;
    }
}
