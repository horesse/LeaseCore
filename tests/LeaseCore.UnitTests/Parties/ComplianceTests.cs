using LeaseCore.Parties.Domain;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.UnitTests.Parties;

/// <summary>PER-6: a compliance officer's decisions on a client.</summary>
public sealed class ComplianceTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 26, 10, 0, 0, TimeSpan.Zero);

    private static Party Client()
    {
        var party = Party.CreateOrganization(new OrganizationDetails { Name = "Альфа Агро", LegalForm = "ooo" }, "191234567", 3, new LTree("hq.minsk.minsk1"));
        party.AssignRole(new PartyRole(PartyRoleKind.Client));
        return party;
    }

    [Fact]
    public void New_client_is_not_checked()
    {
        Assert.Equal(ComplianceStatus.NotChecked, Client().Compliance);
    }

    [Fact]
    public void Decision_becomes_the_status_and_is_its_history_entry()
    {
        var client = Client();

        var decision = client.DecideCompliance(ComplianceStatus.Approved, "  ", "sub-6", "Контролёва Кира", Now);

        Assert.Equal(ComplianceStatus.Approved, client.Compliance);
        Assert.Equal((ComplianceStatus.Approved, (string?)null, "Контролёва Кира", Now), (decision.Status, decision.Comment, decision.DecidedByName, decision.DecidedAt));
    }

    [Theory]
    [InlineData(ComplianceStatus.Rejected)]
    [InlineData(ComplianceStatus.ManualReview)]
    public void Rejection_and_manual_review_need_a_reason(ComplianceStatus status)
    {
        var client = Client();

        Assert.Throws<DomainException>(() => client.DecideCompliance(status, null, "sub-6", null, Now));
        Assert.Equal(ComplianceStatus.NotChecked, client.Compliance);
    }

    [Fact]
    public void Decision_cannot_reset_to_not_checked()
    {
        Assert.Throws<DomainException>(() => Client().DecideCompliance(ComplianceStatus.NotChecked, "сброс", "sub-6", null, Now));
    }

    [Fact]
    public void Only_a_client_is_checked()
    {
        var supplier = Party.CreateOrganization(new OrganizationDetails { Name = "Сигма", LegalForm = "ooo" }, "191234568", 3, new LTree("hq"));
        supplier.AssignRole(new PartyRole(PartyRoleKind.Partner, PartnerKind.Supplier));

        Assert.Throws<DomainException>(() => supplier.DecideCompliance(ComplianceStatus.Approved, null, "sub-6", null, Now));
    }
}
