using LeaseCore.Parties.Domain;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Parties;

/// <summary>ORG-2: an employee belongs to one unit at a time, transfers are kept as history.</summary>
public sealed class EmployeeTests
{
    private static readonly DateOnly Opened = new(2020, 1, 1);

    [Fact]
    public void Transfer_closes_the_current_assignment_and_moves_visibility()
    {
        var hq = OrgUnit.CreateRoot("hq", "Головной офис", Opened);
        var minsk = hq.CreateChild("minsk", "Минский регион", Opened);
        var gomel = hq.CreateChild("gomel", "Гомельский регион", Opened);
        var party = Party.CreateIndividual(
            new PersonDetails
            {
                LastName = "Петров", FirstName = "Пётр", BirthDate = new DateOnly(1990, 1, 1),
                DocumentType = "passport", DocumentNumber = "MP7654321",
            },
            0,
            minsk.Path);
        var employee = Employee.Hire(party, "T-1", "subject-2", "Менеджер", minsk, new DateOnly(2025, 1, 1));

        employee.Transfer(gomel, new DateOnly(2026, 3, 1));

        Assert.Equal("hq.gomel", employee.OwnerUnitPath.ToString());
        Assert.Collection(
            employee.Assignments,
            a => Assert.Equal((new DateOnly(2025, 1, 1), (DateOnly?)new DateOnly(2026, 3, 1)), (a.From, a.To)),
            a => Assert.Equal((new DateOnly(2026, 3, 1), (DateOnly?)null), (a.From, a.To)));
    }

    [Fact]
    public void Transfer_date_must_follow_the_current_assignment()
    {
        var hq = OrgUnit.CreateRoot("hq", "Головной офис", Opened);
        var minsk = hq.CreateChild("minsk", "Минский регион", Opened);
        var party = Party.CreateIndividual(
            new PersonDetails
            {
                LastName = "Петров", FirstName = "Пётр", BirthDate = new DateOnly(1990, 1, 1),
                DocumentType = "passport", DocumentNumber = "MP7654321",
            },
            0,
            hq.Path);
        var employee = Employee.Hire(party, "T-1", "subject-2", "Менеджер", hq, new DateOnly(2025, 1, 1));

        Assert.Throws<DomainException>(() => employee.Transfer(minsk, new DateOnly(2025, 1, 1)));
        Assert.Throws<DomainException>(() => employee.Transfer(hq, new DateOnly(2025, 6, 1)));
    }

    [Fact]
    public void Dismissal_closes_the_assignment_and_blocks_transfers()
    {
        var hq = OrgUnit.CreateRoot("hq", "Головной офис", Opened);
        var minsk = hq.CreateChild("minsk", "Минский регион", Opened);
        var party = Party.CreateIndividual(
            new PersonDetails
            {
                LastName = "Петров", FirstName = "Пётр", BirthDate = new DateOnly(1990, 1, 1),
                DocumentType = "passport", DocumentNumber = "MP7654321",
            },
            0,
            hq.Path);
        var employee = Employee.Hire(party, "000042", "subject-3", "Менеджер", hq, new DateOnly(2025, 1, 1));

        employee.Dismiss(new DateOnly(2026, 2, 1));

        Assert.Equal("000042", employee.PersonnelNumber);
        Assert.Equal(new DateOnly(2025, 1, 1), employee.HiredOn);
        Assert.True(employee.IsEmployedOn(new DateOnly(2026, 1, 31)));
        Assert.False(employee.IsEmployedOn(new DateOnly(2026, 2, 1)));
        Assert.Equal(new DateOnly(2026, 2, 1), Assert.Single(employee.Assignments).To);
        Assert.Throws<DomainException>(() => employee.Transfer(minsk, new DateOnly(2026, 3, 1)));
    }

    [Fact]
    public void Correction_fixes_the_card_and_the_first_unit_while_there_were_no_transfers()
    {
        var hq = OrgUnit.CreateRoot("hq", "Головной офис", Opened);
        var minsk = hq.CreateChild("minsk", "Минский регион", Opened);
        var gomel = hq.CreateChild("gomel", "Гомельский регион", Opened);
        var party = Party.CreateIndividual(
            new PersonDetails
            {
                LastName = "Петров", FirstName = "Пётр", BirthDate = new DateOnly(1990, 1, 1),
                DocumentType = "passport", DocumentNumber = "MP7654321",
            },
            0,
            hq.Path);
        var employee = Employee.Hire(party, "T-1", "subject-4", "Менеджр", minsk, new DateOnly(2025, 1, 10));

        employee.Correct(" T-2 ", "Менеджер", "subject-5", new DateOnly(2025, 1, 1), gomel);
        employee.Transfer(minsk, new DateOnly(2026, 1, 1));

        Assert.Equal(("T-2", "Менеджер", "subject-5", new DateOnly(2025, 1, 1)), (employee.PersonnelNumber, employee.Position, employee.AccountSubject, employee.HiredOn));
        Assert.Equal(("hq.gomel", new DateOnly(2025, 1, 1)), (employee.Assignments[0].UnitPath.ToString(), employee.Assignments[0].From));
        Assert.Throws<DomainException>(() => employee.Correct("T-2", "Менеджер", "subject-5", new DateOnly(2025, 1, 1), minsk));
        Assert.Throws<DomainException>(() => employee.Correct("T-2", "Менеджер", "subject-5", new DateOnly(2026, 1, 1), gomel));
    }
}
