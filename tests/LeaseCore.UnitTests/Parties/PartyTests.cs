using LeaseCore.Parties.Domain;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.UnitTests.Parties;

/// <summary>PER-1, PER-2: the party subtype is fixed, roles are a separate many-to-many list.</summary>
public sealed class PartyTests
{
    private static readonly LTree Branch = new("hq.minsk.minsk1");

    private static PersonDetails Person(string document = "MP1234567") => new()
    {
        LastName = "Иванов",
        FirstName = "Иван",
        MiddleName = "Иванович",
        BirthDate = new DateOnly(1985, 5, 20),
        DocumentType = "passport",
        DocumentNumber = document,
    };

    [Fact]
    public void Individual_can_be_client_and_employee_at_once()
    {
        var party = Party.CreateIndividual(Person(), 3, Branch);

        party.AssignRole(new PartyRole(PartyRoleKind.Client));
        var employee = Employee.Hire(party, "T-1", "subject-1", "Менеджер", OrgUnit.CreateRoot("hq", "Головной офис", new DateOnly(2020, 1, 1)), new DateOnly(2026, 1, 1));

        Assert.True(party.HasRole(PartyRoleKind.Client));
        Assert.True(party.HasRole(PartyRoleKind.Employee));
        Assert.Equal("hq", employee.OwnerUnitPath.ToString());
        Assert.Equal(Branch, party.OwnerUnitPath);
    }

    [Fact]
    public void Organization_cannot_be_an_employee()
    {
        var party = Party.CreateOrganization(new OrganizationDetails { Name = "Ромашка", LegalForm = "ООО" }, "190000002", 3, Branch);

        Assert.Throws<DomainException>(() => party.AssignRole(new PartyRole(PartyRoleKind.Employee)));
    }

    [Fact]
    public void Partner_role_needs_a_subtype()
    {
        var party = Party.CreateOrganization(new OrganizationDetails { Name = "Ромашка", LegalForm = "ООО" }, "190000002", 3, Branch);

        Assert.Throws<DomainException>(() => party.AssignRole(new PartyRole(PartyRoleKind.Partner)));
        party.AssignRole(new PartyRole(PartyRoleKind.Partner, PartnerKind.Supplier));
        party.AssignRole(new PartyRole(PartyRoleKind.Client));

        Assert.Equal(2, party.Roles.Count);
    }

    [Fact]
    public void Assigning_the_same_role_twice_keeps_one()
    {
        var party = Party.CreateIndividual(Person(), 3, Branch);

        party.AssignRole(new PartyRole(PartyRoleKind.Client));
        party.AssignRole(new PartyRole(PartyRoleKind.Client));

        Assert.Single(party.Roles);
    }

    [Fact]
    public void Entrepreneur_needs_unp_and_person()
    {
        Assert.ThrowsAny<DomainException>(() => Party.CreateEntrepreneur(Person(), "bad", 3, Branch));

        var party = Party.CreateEntrepreneur(Person(), " 19000000a ", 3, Branch);

        Assert.Equal("19000000A", party.Unp);
        Assert.NotNull(party.Person);
        Assert.Null(party.Organization);
    }

    [Fact]
    public void Display_name_follows_the_subtype()
    {
        var person = Party.CreateIndividual(Person(), 3, Branch);
        var company = Party.CreateOrganization(new OrganizationDetails { Name = "Ромашка", LegalForm = "ООО" }, "190000002", 3, Branch);

        Assert.Contains("Иванов", person.DisplayName);
        Assert.Contains("Ромашка", company.DisplayName);
    }
}
