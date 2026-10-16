extern alias platform;

using System.Net;
using System.Text.Json.Nodes;
using LeaseCore.Api.Endpoints;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Parties.Usage;
using LeaseCore.Platform.Contracts;
using Microsoft.Extensions.DependencyInjection;
using platform::LeaseCore.Platform.Api.Endpoints;
using platform::LeaseCore.Platform.Api.Subscriptions;
using Wolverine;
using InvoiceStatus = platform::LeaseCore.Platform.Api.Domain.InvoiceStatus;
using PlatformStatus = platform::LeaseCore.Platform.Api.Domain.TenantStatus;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// The platform's billing and quotas with LeaseCore (docs/platform.md, «Квоты», «Биллинг»): invoices, the surcharge of
/// a dearer plan, the grace period and suspension of an unpaid company and its return after the payment, LeaseCore's
/// measurement and the limits it enforces. Every test creates a company of its own.
/// </summary>
public sealed class PlatformBillingTests(ApiFixture api)
{
    [Fact]
    public async Task An_unpaid_company_goes_to_the_grace_period_then_is_suspended_and_works_again_after_the_payment()
    {
        using var platform = await api.CreatePlatformClientAsync("tenants.manager");
        using var finance = await api.CreatePlatformClientAsync("finance.officer");
        var id = await CreatePreparedAsync(platform);
        using var anonymous = await api.CreateClientAsync(tenantId: id);

        // The trial ends early: the company pays from today, its first invoice is for the rest of the month.
        (await platform.PostJson($"/api/tenants/{id}/status", new ChangeStatusRequest(PlatformStatus.Active, null))).EnsureSuccessStatusCode();
        var today = DateOnly.FromDateTime(api.Platform.Services.GetRequiredService<TimeProvider>().GetLocalNow().DateTime);
        await BillAsync(id, today);
        var first = Assert.Single((await finance.GetJson<SubscriptionDto>($"/api/tenants/{id}/subscription")).Invoices);
        Assert.Equal(InvoiceStatus.Issued, first.Status);
        Assert.Equal(today.AddDays(10), first.DueOn);
        Assert.Equal(first.Net + Math.Round(first.Net * 0.2m, 2, MidpointRounding.AwayFromZero), first.Total);

        // W1: a dearer plan costs its difference for the rest of the month, in the next invoice.
        var preview = await platform.GetJson<PlanChangeDto>($"/api/tenants/{id}/plan-change?plan=business");
        Assert.True(preview.Billed);
        Assert.True(preview.Surcharge > 0);
        (await finance.PostJson($"/api/tenants/{id}/plan", new ChangePlanRequest("business"))).EnsureSuccessStatusCode();
        var charge = Assert.Single((await finance.GetJson<SubscriptionDto>($"/api/tenants/{id}/subscription")).Charges);
        Assert.Equal(preview.Surcharge, charge.Amount);

        // Unpaid after its due day: the grace period, then suspension after the plan's 14 days. LeaseCore reads only.
        await BillAsync(id, first.DueOn.AddDays(1));
        await Eventually.Async(() => anonymous.GetJson<TenantInfo>("/api/tenant"), t => t.Status == TenantStatus.Grace);
        await BillAsync(id, first.DueOn.AddDays(15));
        var suspended = await Eventually.Async(() => anonymous.GetJson<TenantInfo>("/api/tenant"), t => t.Status == TenantStatus.Suspended);
        Assert.Contains(first.Number, suspended.Reason, StringComparison.Ordinal);
        Assert.Equal(first.Number, CatalogState(id).UnpaidInvoice?.Number);

        // The surcharge waits for the next invoice or is in it, when the billed days reached the next month.
        var subscription = await finance.GetJson<SubscriptionDto>($"/api/tenants/{id}/subscription");
        Assert.True(
            subscription.Charges.Any(c => c.Id == charge.Id)
            || subscription.Invoices.Any(i => i.Lines.Any(l => l.Text.StartsWith("Доплата за тариф «Бизнес»", StringComparison.Ordinal))));

        // The invoice that held the company paid: it works again on its own (an invoice of a later month is not due yet).
        (await finance.PostJson($"/api/invoices/{Uri.EscapeDataString(first.Number)}/payment", new PaymentRequest(today, "п/п 77"))).EnsureSuccessStatusCode();

        await Eventually.Async(() => anonymous.GetJson<TenantInfo>("/api/tenant"), t => t.Status == TenantStatus.Active);
        Assert.Null(CatalogState(id).UnpaidInvoice);
        var card = await platform.GetJson<TenantCardDto>($"/api/tenants/{id}");
        Assert.Null(card.Hold);
        Assert.Equal("Бизнес", CatalogState(id).Plan);
    }

    [Fact]
    public async Task LeaseCore_reports_what_a_company_uses_and_refuses_more_than_its_plan_allows()
    {
        using var platform = await api.CreatePlatformClientAsync("tenants.manager");
        var id = await CreatePreparedAsync(platform);
        await Eventually.Async(() => Task.FromResult(CatalogState(id)), s => s.Quotas is { Count: > 0 });
        Assert.Contains(new TenantQuota(QuotaResources.Users, 10, QuotaKinds.Hard), CatalogState(id).Quotas!);

        // The hourly job of Parties measures the company with every module's meter and reports it to the platform through Kafka.
        using (api.InTenant(id))
        {
            await using var scope = api.Factory.Services.CreateAsyncScope();
            var now = await scope.ServiceProvider.GetRequiredService<TenantUsage>().MeasureAsync(TestContext.Current.CancellationToken);
            Assert.Equal(
                [QuotaResources.Users, QuotaResources.Storage, QuotaResources.Database, QuotaResources.ActiveContracts, QuotaResources.Emails, QuotaResources.Prints],
                now.Keys);
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(new ReportUsage(), TestContext.Current.CancellationToken);
        }

        var measured = await Eventually.Async(() => platform.GetJson<TenantCardDto>($"/api/tenants/{id}"), c => c.MeasuredAt is not null);
        Assert.Equal(0, measured.Quotas.Single(q => q.Resource == QuotaResources.ActiveContracts).Used);
        Assert.True(measured.Quotas.Single(q => q.Resource == QuotaResources.Database).Used > 0);

        // A hard limit refuses at the limit, a soft one 10% over it, an overage never.
        using (api.InTenant(id))
        {
            var catalog = api.Factory.Services.GetRequiredService<TenantCatalog>();
            catalog.SetState(id, CatalogState(id) with
            {
                Quotas = [new(QuotaResources.Users, 0, QuotaKinds.Hard), new(QuotaResources.ActiveContracts, 0, QuotaKinds.Soft), new(QuotaResources.Emails, 0, QuotaKinds.Overage)],
            });
            await using var scope = api.Factory.Services.CreateAsyncScope();
            var usage = scope.ServiceProvider.GetRequiredService<TenantUsage>();
            var refused = await Assert.ThrowsAsync<QuotaExceededException>(() => usage.EnsureRoomAsync(QuotaResources.Users, 1, TestContext.Current.CancellationToken));
            Assert.Equal(QuotaResources.Users, refused.Resource);
            await Assert.ThrowsAsync<QuotaExceededException>(() => usage.EnsureRoomAsync(QuotaResources.ActiveContracts, 1, TestContext.Current.CancellationToken));
            Assert.True(await usage.HasRoomAsync(QuotaResources.Emails, 1_000, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task The_administrator_sees_the_plans_limits_and_the_use_of_the_company()
    {
        using var admin = await api.CreateClientAsync("hq.admin");

        var subscription = await admin.GetJson<JsonNode>("/api/tenant/subscription");

        Assert.Equal("Active", subscription["status"]!.GetValue<string>());
        Assert.NotNull(subscription["measuredAt"]);

        using var staff = await api.CreateClientAsync("accountant");
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync(new Uri("/api/tenant/subscription", UriKind.Relative), TestContext.Current.CancellationToken)).StatusCode);
    }

    private TenantState CatalogState(string id)
    {
        var catalog = api.Factory.Services.GetRequiredService<TenantCatalog>();
        return catalog.StateOf(catalog.Find(id)!);
    }

    /// <summary>The billing's day for one company, as the daily run sends it.</summary>
    private async Task BillAsync(string id, DateOnly day)
    {
        await using var scope = api.Platform.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(new BillTenant(id, day), TestContext.Current.CancellationToken);
    }

    private static async Task<string> CreatePreparedAsync(HttpClient platform)
    {
        var id = $"b{Guid.NewGuid():N}"[..12];
        (await platform.PostJson("/api/tenants", new CreateTenantRequest(
            id, $"Лизинг {id}", "start", new AdministratorDto($"{id}.admin@leasecore.local", "Сидоренко", "Анна", null, null)))).EnsureSuccessStatusCode();
        var deadline = DateTime.UtcNow.AddMinutes(2);
        while (true)
        {
            var card = await platform.GetJson<TenantCardDto>($"/api/tenants/{id}");
            if (card.Status != PlatformStatus.Provisioning || card.Provisioning?.Error is not null || DateTime.UtcNow > deadline)
            {
                Assert.True(card.Provisioning?.Error is null, $"The preparation failed: {card.Provisioning?.Error}");
                Assert.Equal(PlatformStatus.Trial, card.Status);
                return id;
            }

            await Task.Delay(500, TestContext.Current.CancellationToken);
        }
    }
}
