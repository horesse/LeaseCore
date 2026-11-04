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
                LastName = "Петров",
                FirstName = "Пётр",
                BirthDate = new DateOnly(1990, 1, 1),
                DocumentType = "passport",
                DocumentNumber = "MP7654321",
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
                LastName = "Петров",
                FirstName = "Пётр",
                BirthDate = new DateOnly(1990, 1, 1),
                DocumentType = "passport",
                DocumentNumber = "MP7654321",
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
                LastName = "Петров",
                FirstName = "Пётр",
                BirthDate = new DateOnly(1990, 1, 1),
                DocumentType = "passport",
                DocumentNumber = "MP7654321",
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
                LastName = "Петров",
                FirstName = "Пётр",
                BirthDate = new DateOnly(1990, 1, 1),
                DocumentType = "passport",
                DocumentNumber = "MP7654321",
            },
            0,
            hq.Path);
        var employee = Employee.Hire(party, "T-1", "subject-4", "Менеджр", minsk, new DateOnly(2025, 1, 10));

        employee.Correct(" T-2 ", "Менеджер", new DateOnly(2025, 1, 1), gomel);
        employee.Transfer(minsk, new DateOnly(2026, 1, 1), "Ведущий менеджер", "№ 31-к");

        Assert.Equal(("T-2", "Ведущий менеджер", "subject-4", new DateOnly(2025, 1, 1)), (employee.PersonnelNumber, employee.Position, employee.AccountSubject, employee.HiredOn));
        Assert.Equal(("hq.gomel", new DateOnly(2025, 1, 1), "Менеджер"), (employee.Assignments[0].UnitPath.ToString(), employee.Assignments[0].From, employee.Assignments[0].Position));
        Assert.Equal(("Ведущий менеджер", "№ 31-к"), (employee.Assignments[1].Position, employee.Assignments[1].Order));
        Assert.Throws<DomainException>(() => employee.Correct("T-2", "Менеджер", new DateOnly(2025, 1, 1), minsk));
        Assert.Throws<DomainException>(() => employee.Correct("T-2", "Менеджер", new DateOnly(2026, 1, 1), gomel));
    }

    [Fact]
    public void Former_employee_is_hired_again_without_the_account_and_keeps_the_earlier_history()
    {
        var hq = OrgUnit.CreateRoot("hq", "Головной офис", Opened);
        var minsk = hq.CreateChild("minsk", "Минский регион", Opened);
        var party = Party.CreateIndividual(
            new PersonDetails
            {
                LastName = "Ковальчук",
                FirstName = "Андрей",
                BirthDate = new DateOnly(1988, 11, 3),
                DocumentType = "passport",
                DocumentNumber = "MP7654322",
            },
            0,
            hq.Path);
        var employee = Employee.Hire(party, "T-7", "subject-7", "Менеджер", minsk, new DateOnly(2024, 1, 1));
        employee.Dismiss(new DateOnly(2025, 7, 1));

        Assert.Throws<DomainException>(() => employee.Rehire("T-8", "Специалист", hq, new DateOnly(2025, 6, 1)));
        employee.Rehire("T-8", "Специалист", hq, new DateOnly(2026, 1, 12), new EmploymentDetails(EmploymentContract.FixedTerm, new DateOnly(2026, 4, 12), null, null, null), "№ 2-к");

        Assert.Equal(("T-8", (string?)null, (DateOnly?)null, new DateOnly(2026, 1, 12)), (employee.PersonnelNumber, employee.AccountSubject, employee.DismissedOn, employee.HiredOn));
        Assert.Equal((EmploymentContract.FixedTerm, (DateOnly?)new DateOnly(2026, 4, 12)), (employee.Contract, employee.ProbationUntil));
        Assert.Equal(2, employee.Assignments.Count);
        Assert.Throws<DomainException>(() => employee.Correct("T-8", "Специалист", new DateOnly(2025, 6, 1), hq));
        Assert.Throws<DomainException>(() => employee.Rehire("T-9", "Специалист", hq, new DateOnly(2026, 2, 1)));
    }
}
