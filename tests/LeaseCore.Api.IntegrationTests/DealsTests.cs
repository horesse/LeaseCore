using System.Net;
using LeaseCore.Billing.Payments;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Deals;
using LeaseCore.Deals.Contracts;
using LeaseCore.Deals.Domain;
using LeaseCore.Deals.Endpoints;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>DEAL-1–DEAL-4: the deal saga follows an application to the first payment and keeps its time.</summary>
public sealed class DealsTests(ApiFixture api)
{
    // In the second company too: the saga, its cascades and the Kafka events between the modules keep the tenant
    // (docs/multitenancy.md), and what neman does stays in its database.
    [Theory]
    [InlineData(ApiFixture.DemoTenant)]
    [InlineData(ApiFixture.NemanTenant)]
    public async Task Deal_follows_the_application_to_the_contract_and_is_won_by_the_first_payment(string tenant)
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api, tenant: tenant);
        await setup.ApproveClientAsync(api, tenant);
        using var manager = await api.CreateClientAsync("minsk1.manager", tenant);
        using var gomel = await api.CreateClientAsync("gomel1.manager", tenant);
        using var accountant = await api.CreateClientAsync("accountant", tenant);
        using var region = await api.CreateClientAsync("minsk.region.head", tenant);
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, setup.Document())).Read<ApplicationDto>();

        var draft = await DealAsync(manager, created.Id, d => d.Deal.Stage == DealStage.Draft && d.Deal.ClientName != null);
        Assert.Equal((created.Number, setup.Client.DisplayName), (draft.Deal.Number, draft.Deal.ClientName));
        Assert.NotNull(draft.Deal.DueAt);

        (await manager.PostJson($"/api/applications/{created.Id}/submit", new StatusActionRequest(null))).EnsureSuccessStatusCode();
        var review = await DealAsync(manager, created.Id, d => d.Deal.Stage == DealStage.Review);
        Assert.Equal(Parties.Contracts.ClientComplianceStatus.Approved, review.Deal.Compliance);

        (await region.PostJson($"/api/applications/{created.Id}/approve", new StatusActionRequest(null))).EnsureSuccessStatusCode();
        await DealAsync(manager, created.Id, d => d.Deal.Stage == DealStage.Approved);
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(created.Id, null)).Read<ContractDto>();
        var contracted = await DealAsync(manager, created.Id, d => d.Deal.Stage == DealStage.Contracted);
        Assert.Equal((contract.Id, contract.Number), (contracted.Deal.ContractId, contracted.Deal.ContractNumber));
        Assert.NotNull(contracted.Deal.FirstPaymentDue);

        var board = await manager.GetJson<DealBoard>($"/api/deals?q={Uri.EscapeDataString(created.Number)}");
        Assert.Equal(created.Id, Assert.Single(board.Items).Id);
        Assert.Equal(1, board.Columns.Single(c => c.Stage == DealStage.Contracted).Count);
        Assert.Empty((await gomel.GetJson<DealBoard>($"/api/deals?q={Uri.EscapeDataString(created.Number)}")).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await gomel.GetAsync($"/api/deals/{created.Id}", TestContext.Current.CancellationToken)).StatusCode);

        var payment = new ManualPayment(contract.Id, contract.SignedOn, contracted.Deal.FirstPaymentAmount!.Value, contract.Currency, "Плательщик", null, null, null);
        (await accountant.PostJson("/api/payments", payment)).EnsureSuccessStatusCode();
        var won = await DealAsync(manager, created.Id, d => d.Deal.Stage == DealStage.Won);

        Assert.Equal(DealOutcome.Won, won.Deal.Outcome);
        Assert.Equal(
            [DealStage.Draft, DealStage.Review, DealStage.Approved, DealStage.Contracted, DealStage.Won],
            won.Steps.Select(s => s.Stage).Distinct());
    }

    [Fact]
    public async Task Application_without_a_decision_is_reminded_about_then_rejected_by_the_deal()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var region = await api.CreateClientAsync("minsk.region.head");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, setup.Document())).Read<ApplicationDto>();
        (await manager.PostJson($"/api/applications/{created.Id}/submit", new StatusActionRequest(null))).EnsureSuccessStatusCode();
        await DealAsync(manager, created.Id, d => d.Deal.Stage == DealStage.Review);

        // The deadlines the saga scheduled, run now (as CritterWatch would) instead of in days.
        await DeadlineAsync(created.Id, DeadlineKind.Reminder);
        var stalled = await DealAsync(manager, created.Id, d => d.Deal.Stalled);
        Assert.Contains(stalled.Steps, s => s is { Automatic: true, Title: "Напоминание менеджерам" });
        await Eventually.Async(() => NotificationTests.ListAsync(region), p => p.Items.Any(n =>
            n.Kind == NotificationKind.DealReminder && n.Title.StartsWith($"Заявление № {created.Number} ждёт решения", StringComparison.Ordinal)));

        await DeadlineAsync(created.Id, DeadlineKind.Timeout);
        var lost = await DealAsync(manager, created.Id, d => d.Deal.Stage == DealStage.Lost);
        var application = await manager.GetJson<ApplicationDto>($"/api/applications/{created.Id}");

        Assert.Equal(DealOutcome.Rejected, lost.Deal.Outcome);
        Assert.Equal(ApplicationStatus.Rejected, application.Status);
        Assert.Contains(lost.Steps, s => s is { Automatic: true, Stage: DealStage.Lost });
        await Eventually.Async(() => NotificationTests.ListAsync(region), p => p.Items.Any(n =>
            n.Kind == NotificationKind.DealClosed && n.Title.Contains(created.Number, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_stale_deadline_changes_nothing()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, setup.Document())).Read<ApplicationDto>();
        await DealAsync(manager, created.Id, d => d.Deal.ClientName != null);
        using var tenant = api.InTenant();
        var store = api.Factory.Services.GetRequiredService<IDealsStore>();
        await using var session = store.QuerySession(ApiFixture.DemoTenant);
        var generation = (await session.LoadAsync<Deal>(created.Id, TestContext.Current.CancellationToken))!.Generation;

        // The draft was saved again since: the timeout of the first save belongs to a generation that is gone.
        using var scope = api.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(
            new DealDeadline(created.Id, generation - 1, DeadlineKind.Timeout), TestContext.Current.CancellationToken);
        var application = await manager.GetJson<ApplicationDto>($"/api/applications/{created.Id}");
        var deal = await manager.GetJson<DealDto>($"/api/deals/{created.Id}");

        Assert.Equal(ApplicationStatus.Draft, application.Status);
        Assert.Equal(DealStage.Draft, deal.Deal.Stage);
    }

    private static Task<DealDto> DealAsync(HttpClient client, long id, Func<DealDto, bool> done) =>
        Eventually.Async(async () =>
        {
            var response = await client.GetAsync($"/api/deals/{id}", TestContext.Current.CancellationToken);
            return response.StatusCode == HttpStatusCode.NotFound ? null! : await response.Read<DealDto>();
        }, d => d is not null && done(d));

    /// <summary>Fires the current generation's deadline of the deal right away.</summary>
    private async Task DeadlineAsync(long dealId, DeadlineKind kind)
    {
        using var tenant = api.InTenant();
        var store = api.Factory.Services.GetRequiredService<IDealsStore>();
        await using var session = store.QuerySession(ApiFixture.DemoTenant);
        var deal = await session.LoadAsync<Deal>(dealId, TestContext.Current.CancellationToken);
        using var scope = api.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(
            new DealDeadline(dealId, deal!.Generation, kind), TestContext.Current.CancellationToken);
    }
}
