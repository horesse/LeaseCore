using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// The employee role of a party (PER-2) bound to a Keycloak account by <c>sub</c>. Belongs to exactly
/// one org unit at a time (ORG-2); transfers are kept as dated <see cref="EmployeeAssignment"/> rows.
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

    public DateOnly HiredOn { get; private set; }

    /// <summary>Last working day is the day before; from this date the account sees nothing.</summary>
    public DateOnly? DismissedOn { get; private set; }

    /// <summary>The <c>sub</c> claim of the employee's Keycloak account.</summary>
    public string AccountSubject { get; private set; } = null!;

    public string Position { get; private set; } = null!;

    public long UnitId { get; private set; }

    public LTree OwnerUnitPath { get; private set; }

    public IReadOnlyList<EmployeeAssignment> Assignments => _assignments;

    public static Employee Hire(Party party, string personnelNumber, string accountSubject, string position, OrgUnit unit, DateOnly from)
    {
        if (party.Kind != PartyKind.Individual)
        {
            throw new DomainException("Работником может быть только физическое лицо.");
        }

        Validate(personnelNumber, accountSubject, position);
        party.AssignRole(new PartyRole(PartyRoleKind.Employee));
        var employee = new Employee { PartyId = party.Id, PersonnelNumber = personnelNumber.Trim(), HiredOn = from, AccountSubject = accountSubject, Position = position.Trim() };
        employee.Assign(unit, from);
        return employee;
    }

    /// <summary>
    /// Fixes what was entered wrong at hire (вне ТЗ): personnel number, position, account and hire date. The unit of the
    /// first assignment can be corrected only while there were no transfers and the employee works: afterwards the
    /// history of assignments is what visibility was, and a change of unit is a transfer.
    /// </summary>
    public void Correct(string personnelNumber, string position, string accountSubject, DateOnly hiredOn, OrgUnit firstUnit)
    {
        ArgumentNullException.ThrowIfNull(firstUnit);
        Validate(personnelNumber, accountSubject, position);
        var ordered = _assignments.OrderBy(a => a.From).ToList();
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

        if ((unitChanged || hiredOn != HiredOn) && !firstUnit.IsActiveOn(hiredOn))
        {
            throw new DomainException($"Подразделение «{firstUnit.Name}» не действует на {hiredOn:dd.MM.yyyy}.");
        }

        PersonnelNumber = personnelNumber.Trim();
        Position = position.Trim();
        AccountSubject = accountSubject;
        HiredOn = hiredOn;
        first.Correct(firstUnit.Id, firstUnit.Path, hiredOn);
        if (ordered.Count == 1)
        {
            UnitId = firstUnit.Id;
            OwnerUnitPath = firstUnit.Path;
        }
    }

    /// <summary>Moves the employee to another unit from <paramref name="date"/>; the previous assignment is closed.</summary>
    public void Transfer(OrgUnit unit, DateOnly date)
    {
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

        current.Close(date);
        Assign(unit, date);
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

    private static void Validate(string personnelNumber, string accountSubject, string position)
    {
        if (string.IsNullOrWhiteSpace(accountSubject) || string.IsNullOrWhiteSpace(position))
        {
            throw new DomainException("Учётная запись и должность обязательны.");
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

    private void Assign(OrgUnit unit, DateOnly from)
    {
        if (!unit.IsActiveOn(from))
        {
            throw new DomainException($"Подразделение «{unit.Name}» не действует на {from:dd.MM.yyyy}.");
        }

        _assignments.Add(new EmployeeAssignment(unit.Id, unit.Path, from));
        UnitId = unit.Id;
        OwnerUnitPath = unit.Path;
    }
}

/// <summary>A period during which the employee belonged to a unit: [From, To).</summary>
public sealed class EmployeeAssignment
{
    private EmployeeAssignment()
    {
    }

    internal EmployeeAssignment(long unitId, LTree unitPath, DateOnly from)
    {
        UnitId = unitId;
        UnitPath = unitPath;
        From = from;
    }

    public long Id { get; private set; }

    public long UnitId { get; private set; }

    public LTree UnitPath { get; private set; }

    public DateOnly From { get; private set; }

    public DateOnly? To { get; private set; }

    internal void Close(DateOnly to) => To = to;

    internal void Correct(long unitId, LTree unitPath, DateOnly from)
    {
        UnitId = unitId;
        UnitPath = unitPath;
        From = from;
    }
}
