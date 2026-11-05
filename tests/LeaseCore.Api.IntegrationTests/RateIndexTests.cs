using System.Globalization;
using System.Net;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Products.Domain;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>REF-4 indexes for floating rates, PRD-1 «index + margin», SCH-6 the schedule follows a new index value.</summary>
public sealed class RateIndexTests(ApiFixture api)
{
    [Fact]
    public async Task New_index_value_rebuilds_the_floating_rate_contract_from_its_date_and_billing_follows()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var accountant = await api.CreateClientAsync("accountant");
        var code = "idx-" + TestJson.Unique(6);
        (await admin.PostJson("/api/rate-indexes", new CreateRateIndexRequest(code, "Тестовый индекс"))).EnsureSuccessStatusCode();
        (await admin.PutJson($"/api/rate-indexes/{code}/values", new SetRateIndexValueRequest(new DateOnly(2020, 1, 1), 9))).EnsureSuccessStatusCode();
        var denied = await manager.PutJson($"/api/rate-indexes/{code}/values", new SetRateIndexValueRequest(new DateOnly(2020, 1, 1), 1));

        // The product's rate is the index + 3: the contract gets 12% and stores the expression next to it (FRM-8).
        var setup = await ApplicationCatalog.ArrangeAsync(api, rate: new Pricing(PricingKind.IndexMargin, 3, IndexCode: code));
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
        Assert.Equal(1, (await admin.GetJson<List<RateIndexDto>>("/api/rate-indexes")).Single(i => i.Code == code).Contracts);
        var signed = await manager.GetJson<ContractAsOfDto>($"/api/contracts/{contract.Id}/as-of?on={Iso(contract.SignedOn)}");
        Assert.All(signed.Snapshot!.Items, i => Assert.Equal((12m, $"[index.{code}] + 3"), (i.Rate.Value!.Value, i.Rate.Expression)));
        await Eventually.Async(() => accountant.GetAsync($"/api/billing/contracts/{contract.Id}", TestContext.Current.CancellationToken), r => r.IsSuccessStatusCode);

        // The index rises to 11% two months ahead: a system revision from that date, the lines before it untouched.
        var from = contract.SignedOn.AddMonths(2);
        (await admin.PutJson($"/api/rate-indexes/{code}/values", new SetRateIndexValueRequest(from, 11))).EnsureSuccessStatusCode();
        var later = await Eventually.Async(
            () => manager.GetJson<ContractAsOfDto>($"/api/contracts/{contract.Id}/as-of?on={Iso(from.AddDays(1))}"),
            r => r.Revision?.Number == 2);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(RevisionKind.RateChange, later.Revision!.Kind);
        Assert.Equal(from, later.Revision.EffectiveFrom);
        Assert.Equal("Система", later.Revision.SignedByName);
        Assert.All(later.Snapshot!.Items, i => Assert.Equal(14m, i.Rate.Value));
        Assert.Equal(signed.Schedule!.Lines.Where(l => l.Date < from), later.Schedule!.Lines.Where(l => l.Date < from));
        Assert.Equal(signed.Schedule.Totals.Principal, later.Schedule.Totals.Principal);
        Assert.True(later.Schedule.Totals.Income > signed.Schedule.Totals.Income);

        // PAY-6: the scheduled charges from the date are replaced by the new revision's.
        var account = await Eventually.Async(
            () => accountant.GetJson<AccountView>($"/api/billing/contracts/{contract.Id}"),
            a => a.Annulled.Any(c => c.RevisionNumber == 2));
        var lease = later.Schedule.Lines.Where(l => l.Kind == ScheduleLineKind.Lease && l.Date >= from).ToList();
        Assert.Equal(
            lease.Select(l => (l.Date, l.Total)),
            account.Charges.Where(c => c.Kind == Billing.Domain.ChargeKind.Lease && c.DueDate >= from).OrderBy(c => c.DueDate).Select(c => (c.DueDate, c.Amount)));

        // The same value again changes nothing.
        (await admin.PutJson($"/api/rate-indexes/{code}/values", new SetRateIndexValueRequest(from, 11))).EnsureSuccessStatusCode();
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        var revisions = await manager.GetJson<ContractAsOfDto>($"/api/contracts/{contract.Id}/as-of?on={Iso(from.AddYears(5))}");
        Assert.Equal(2, revisions.Revision!.Number);
    }

    [Fact]
    public async Task Seeded_indexes_are_listed_and_a_value_out_of_range_is_refused()
    {
        using var admin = await api.CreateClientAsync("hq.admin");

        var indexes = await admin.GetJson<List<RateIndexDto>>("/api/rate-indexes");
        var tooHigh = await admin.PutJson("/api/rate-indexes/refinancing/values", new SetRateIndexValueRequest(new DateOnly(2020, 1, 1), 500));

        Assert.Contains(indexes, i => i.Code == "refinancing" && i.Name == "Ставка рефинансирования НБ РБ");
        Assert.Contains(indexes, i => i.Code == "euribor-3m");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooHigh.StatusCode);
    }

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
