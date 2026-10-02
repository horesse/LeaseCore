using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Domain.Events;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Origination;

/// <summary>APP-1, APP-3, APP-5, DEAL-2, DEAL-3: the version lock, editing only as a draft, the status path, as deciders and their fold.</summary>
public sealed class ApplicationTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 26, 10, 0, 0, TimeSpan.Zero);
    private static readonly Actor Manager = new("sub-1", "Минский Максим");

    private static Application New() =>
        Application.Create(new Opened(1, "З-2026-000001", new DateOnly(2026, 9, 26), 1, "Спецтехника для агро", 10, 1, 5, "hq.minsk.minsk1", null, Manager, Now));

    /// <summary>A step: the decider's event folded into the state, as the stream does it.</summary>
    private static Application Do(Application application, Func<Application, object> decide) => application.After(decide(application));

    [Fact]
    public void Every_change_moves_the_version_and_a_stale_one_is_a_conflict()
    {
        var application = New();
        var read = application.DocumentVersion;

        var saved = Do(application, a => a.Save(ApplicationDocument.Empty, null, Manager, Now));

        Assert.Equal(read + 1, saved.DocumentVersion);
        Assert.Throws<ConflictException>(() => saved.EnsureVersion(read));
    }

    [Fact]
    public void A_decider_changes_nothing_and_After_leaves_the_original_as_it_was()
    {
        var application = New();

        var submitted = Do(application, a => a.Submit(Manager, Now));

        Assert.Equal(ApplicationStatus.Draft, application.Status);
        Assert.Equal(ApplicationStatus.UnderReview, submitted.Status);
    }

    [Fact]
    public void Save_keeps_the_client_name_and_the_total_for_the_register()
    {
        var document = ApplicationDocument.Empty with
        {
            Client = new ClientRef(7),
            Items = [new LeaseItem(1, 1, 85_000, null, null), new LeaseItem(1, 1, 85_000.50m, null, null), new LeaseItem(null, null, null, null, null)],
            Terms = new LeaseTerms("EUR", null, null, null, null),
        };

        var application = Do(New(), a => a.Save(document, "ООО «Альфа Агро»", Manager, Now));

        Assert.Equal((7L, "ООО «Альфа Агро»", 170_000.50m, "EUR"), (application.ClientId!.Value, application.ClientName, application.TotalCost!.Value, application.Currency));
    }

    [Fact]
    public void The_audience_is_the_owner_unit_with_its_ancestors_and_the_partners()
    {
        var document = ApplicationDocument.Empty with { Items = [new LeaseItem(1, 1, 100, 42, null)] };

        var application = Do(New(), a => a.Save(document, null, Manager, Now));

        Assert.Equal(["unit:hq", "unit:hq.minsk", "unit:hq.minsk.minsk1", "partner:42"], application.Audience);
    }

    [Fact]
    public void Only_a_draft_is_edited()
    {
        var application = Do(New(), a => a.Submit(Manager, Now));

        Assert.Throws<ConflictException>(() => application.Save(ApplicationDocument.Empty, null, Manager, Now));
    }

    [Fact]
    public void Status_path_goes_through_review_to_a_contract()
    {
        var application = New();

        application = Do(application, a => a.Submit(Manager, Now));
        application = Do(application, a => a.Approve(Manager, null, Now));
        application = Do(application, a => a.MarkContracted(77, "AGRO-2026-000001", Manager, Now));

        Assert.Equal((ApplicationStatus.Contracted, 77L), (application.Status, application.ContractId!.Value));
        Assert.Equal(
            [ApplicationStatus.Draft, ApplicationStatus.UnderReview, ApplicationStatus.Approved, ApplicationStatus.Contracted],
            application.History.Select(h => h.Status));
    }

    [Fact]
    public void Draft_is_not_approved_before_review()
    {
        Assert.Throws<ConflictException>(() => New().Approve(Manager, null, Now));
    }

    [Fact]
    public void Rejection_needs_a_reason_and_is_final()
    {
        var application = Do(New(), a => a.Submit(Manager, Now));

        Assert.Throws<DomainException>(() => application.Reject(Manager, " ", Now));
        application = Do(application, a => a.Reject(Manager, "Недостаточно обеспечения", Now));
        Assert.Throws<ConflictException>(() => application.Withdraw(Manager, null, Now));
        Assert.Equal("Недостаточно обеспечения", application.History[^1].Comment);
    }

    [Fact]
    public void Only_an_approved_application_expires_and_the_step_is_automatic()
    {
        Assert.Throws<ConflictException>(() => New().Expire("Срок одобрения истёк", Now));

        var application = Do(Do(Do(New(), a => a.Submit(Manager, Now)), a => a.Approve(Manager, null, Now)), a => a.Expire("Срок одобрения истёк", Now));

        Assert.Equal(ApplicationStatus.Expired, application.Status);
        Assert.True(application.History[^1].Automatic);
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
            application = Do(application, a => a.Submit(Manager, Now));
        }

        if (steps > 1)
        {
            application = Do(application, a => a.Approve(Manager, null, Now));
        }

        application = Do(application, a => a.Withdraw(Manager, "Клиент передумал", Now));

        Assert.Equal(ApplicationStatus.Withdrawn, application.Status);
    }
}
