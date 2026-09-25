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

    /// <summary>The <c>sub</c> claim of the employee's Keycloak account.</summary>
    public string AccountSubject { get; private set; } = null!;

    public string Position { get; private set; } = null!;

    public long UnitId { get; private set; }

    public LTree OwnerUnitPath { get; private set; }

    public IReadOnlyList<EmployeeAssignment> Assignments => _assignments;

    public static Employee Hire(Party party, string accountSubject, string position, OrgUnit unit, DateOnly from)
    {
        if (party.Kind != PartyKind.Individual)
        {
            throw new DomainException("Работником может быть только физическое лицо.");
        }

        if (string.IsNullOrWhiteSpace(accountSubject) || string.IsNullOrWhiteSpace(position))
        {
            throw new DomainException("Учётная запись и должность обязательны.");
        }

        party.AssignRole(new PartyRole(PartyRoleKind.Employee));
        var employee = new Employee { PartyId = party.Id, AccountSubject = accountSubject, Position = position.Trim() };
        employee.Assign(party, unit, from);
        return employee;
    }

    /// <summary>Moves the employee to another unit from <paramref name="date"/>; the previous assignment is closed.</summary>
    public void Transfer(Party party, OrgUnit unit, DateOnly date)
    {
        var current = _assignments.Single(a => a.To is null);
        if (current.UnitId == unit.Id)
        {
            throw new DomainException("Работник уже числится в этом подразделении.");
        }

        if (date <= current.From)
        {
            throw new DomainException($"Дата перевода должна быть позже {current.From:dd.MM.yyyy}.");
        }

        current.Close(date);
        Assign(party, unit, date);
    }

    private void Assign(Party party, OrgUnit unit, DateOnly from)
    {
        if (!unit.IsActiveOn(from))
        {
            throw new DomainException($"Подразделение «{unit.Name}» не действует на {from:dd.MM.yyyy}.");
        }

        _assignments.Add(new EmployeeAssignment(unit.Id, unit.Path, from));
        UnitId = unit.Id;
        OwnerUnitPath = unit.Path;
        party.MoveToUnit(unit.Id, unit.Path);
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
}
