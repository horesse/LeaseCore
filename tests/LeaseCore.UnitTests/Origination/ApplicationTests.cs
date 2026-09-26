using LeaseCore.Origination.Domain;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.UnitTests.Origination;

/// <summary>APP-1, APP-3, APP-5: the version lock, editing only as a draft, the status path.</summary>
public sealed class ApplicationTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 26, 10, 0, 0, TimeSpan.Zero);
    private static readonly Actor Manager = new("sub-1", "Минский Максим");

    private static Application New() =>
        Application.Create("З-2026-000001", 1, "Спецтехника для агро", 10, 1, new DateOnly(2026, 9, 26), 5, new LTree("hq.minsk.minsk1"), Manager, Now);

    [Fact]
    public void Every_change_moves_the_version_and_a_stale_one_is_a_conflict()
    {
        var application = New();
        var read = application.Version;

        application.Save(ApplicationDocument.Empty, null, Now);

        Assert.Equal(read + 1, application.Version);
        Assert.Throws<ConflictException>(() => application.EnsureVersion(read));
    }

    [Fact]
    public void Save_keeps_the_client_name_and_the_total_for_the_register()
    {
        var application = New();
        var document = ApplicationDocument.Empty with
        {
            Client = new ClientRef(7),
            Items = [new LeaseItem(1, 1, 85_000, null, null), new LeaseItem(1, 1, 85_000.50m, null, null), new LeaseItem(null, null, null, null, null)],
            Terms = new LeaseTerms("EUR", null, null, null, null),
        };

        application.Save(document, "ООО «Альфа Агро»", Now);

        Assert.Equal((7L, "ООО «Альфа Агро»", 170_000.50m, "EUR"), (application.ClientId!.Value, application.ClientName, application.TotalCost!.Value, application.Currency));
    }

    [Fact]
    public void Only_a_draft_is_edited()
    {
        var application = New();
        application.Submit(Manager, Now);

        Assert.Throws<ConflictException>(() => application.Save(ApplicationDocument.Empty, null, Now));
    }

    [Fact]
    public void Status_path_goes_through_review_to_a_contract()
    {
        var application = New();

        application.Submit(Manager, Now);
        application.Approve(Manager, null, Now);
        application.MarkContracted(Manager, "Договор AGRO-2026-000001", Now);

        Assert.Equal(ApplicationStatus.Contracted, application.Status);
        Assert.Equal(
            [ApplicationStatus.Draft, ApplicationStatus.UnderReview, ApplicationStatus.Approved, ApplicationStatus.Contracted],
            application.History.Select(h => h.Status));
    }

    [Fact]
    public void Draft_is_not_approved_before_review()
    {
        var application = New();

        Assert.Throws<ConflictException>(() => application.Approve(Manager, null, Now));
    }

    [Fact]
    public void Rejection_needs_a_reason_and_is_final()
    {
        var application = New();
        application.Submit(Manager, Now);

        Assert.Throws<DomainException>(() => application.Reject(Manager, " ", Now));
        application.Reject(Manager, "Недостаточно обеспечения", Now);
        Assert.Throws<ConflictException>(() => application.Withdraw(Manager, null, Now));
        Assert.Equal("Недостаточно обеспечения", application.History[^1].Comment);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Client_withdraws_until_the_contract(int steps)
    {
        var application = New();
        if (steps > 0)
        {
            application.Submit(Manager, Now);
        }

        if (steps > 1)
        {
            application.Approve(Manager, null, Now);
        }

        application.Withdraw(Manager, "Клиент передумал", Now);

        Assert.Equal(ApplicationStatus.Withdrawn, application.Status);
    }
}
