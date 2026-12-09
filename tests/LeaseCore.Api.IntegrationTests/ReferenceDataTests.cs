using System.Net;
using System.Text;
using LeaseCore.Reference.Contracts;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Endpoints;
using LeaseCore.Reference.Persistence;
using LeaseCore.Reference.Rates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>REF-1 user dictionaries with periods, REF-2 system dictionaries, REF-3 NBRB rates.</summary>
public sealed class ReferenceDataTests(ApiFixture api)
{
    [Fact]
    public async Task User_dictionary_entries_have_non_overlapping_periods()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var code = "seasons-" + TestJson.Unique(6);
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(code, "Сезоны", IsHierarchical: false))).EnsureSuccessStatusCode();

        var winter = await admin.PostJson($"/api/dictionaries/{code}/entries",
            new CreateEntryRequest("winter", "Зима", 1, new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1), null));
        var overlap = await admin.PostJson($"/api/dictionaries/{code}/entries",
            new CreateEntryRequest("winter", "Зима-2", 1, new DateOnly(2025, 6, 1), null, null));
        var next = await admin.PostJson($"/api/dictionaries/{code}/entries",
            new CreateEntryRequest("winter", "Зимний сезон", 1, new DateOnly(2026, 1, 1), null, null));

        Assert.Equal(HttpStatusCode.Created, winter.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        Assert.Equal(HttpStatusCode.Created, next.StatusCode);

        var in2025 = await admin.GetJson<List<EntryDto>>($"/api/dictionaries/{code}/entries?onDate=2025-06-01");
        var in2026 = await admin.GetJson<List<EntryDto>>($"/api/dictionaries/{code}/entries?onDate=2026-06-01");
        Assert.Equal("Зима", Assert.Single(in2025).Name);
        Assert.Equal("Зимний сезон", Assert.Single(in2026).Name);
    }

    [Fact]
    public async Task Hierarchical_dictionary_keeps_parent_links()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var code = "regions-" + TestJson.Unique(6);
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(code, "Регионы", IsHierarchical: true))).EnsureSuccessStatusCode();

        var region = await admin.PostJson($"/api/dictionaries/{code}/entries",
            new CreateEntryRequest("minsk-region", "Минская область", 1, new DateOnly(2020, 1, 1), null, null)).Read<EntryDto>();
        var city = await admin.PostJson($"/api/dictionaries/{code}/entries",
            new CreateEntryRequest("borisov", "Борисов", 1, new DateOnly(2020, 1, 1), null, region.Id)).Read<EntryDto>();

        Assert.Equal(region.Id, city.ParentId);
    }

    [Fact]
    public async Task System_dictionaries_are_seeded_and_only_admin_edits_reference_data()
    {
        using var manager = await api.CreateClientAsync("minsk1.manager");

        var dictionaries = await manager.GetJson<List<DictionaryDto>>("/api/dictionaries");
        var currencies = await manager.GetJson<List<EntryDto>>("/api/dictionaries/currencies/entries?onDate=2026-09-25");
        var create = await manager.PostJson("/api/dictionaries", new CreateDictionaryRequest("hacked", "Взлом", false));

        Assert.Contains(dictionaries, d => d.Code == "currencies" && d.IsSystem);
        Assert.Contains(dictionaries, d => d.Code == "banks" && d.IsSystem);
        Assert.Contains(currencies, e => e.Code == "EUR");
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Weekend_uses_the_last_established_rate_and_byn_is_one()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var friday = new DateOnly(2026, 9, 18);
        (await admin.PutJson("/api/exchange-rates", new SetExchangeRateRequest("EUR", friday, 3.4567m, 1))).EnsureSuccessStatusCode();

        var sunday = await admin.GetJson<ExchangeRateDto>("/api/exchange-rates/effective?currency=EUR&date=2026-09-20");
        var byn = await admin.GetJson<ExchangeRateDto>("/api/exchange-rates/effective?currency=BYN&date=2026-09-20");
        var none = await admin.GetAsync("/api/exchange-rates/effective?currency=EUR&date=1999-01-01", TestContext.Current.CancellationToken);

        Assert.Equal(friday, sunday.RateDate);
        Assert.Equal(3.4567m, sunday.Rate);
        Assert.Equal(1m, byn.PerUnit);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
    }

    [Fact]
    public async Task Batch_rates_reuse_the_last_rate_and_omit_dates_without_one()
    {
        var ct = TestContext.Current.CancellationToken;
        using var admin = await api.CreateClientAsync("hq.admin");
        var missing = new DateOnly(1998, 1, 1);
        var first = new DateOnly(1998, 1, 2);
        var next = first.AddDays(1);
        var updated = first.AddDays(2);
        (await admin.PutJson("/api/exchange-rates", new SetExchangeRateRequest("RUB", first, 3.40m, 100))).EnsureSuccessStatusCode();
        (await admin.PutJson("/api/exchange-rates", new SetExchangeRateRequest("RUB", updated, 3.60m, 100))).EnsureSuccessStatusCode();

        await using var scope = api.Factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ExchangeRateService>();
        var rates = await service.GetEffectiveAsync(" rub ", [updated, missing, next, next], ct);
        var domestic = await service.GetEffectiveAsync("BYN", [missing], ct);

        Assert.Equal(2, rates.Count);
        Assert.DoesNotContain(missing, rates.Keys);
        Assert.Equal(new ExchangeRateDto("RUB", first, 3.40m, 100), rates[next]);
        Assert.Equal(new ExchangeRateDto("RUB", updated, 3.60m, 100), rates[updated]);
        Assert.Equal(new ExchangeRateDto("BYN", missing, 1m, 1), domestic[missing]);
    }

    [Fact]
    public async Task Nbrb_import_keeps_configured_currencies_and_their_scale()
    {
        var date = new DateOnly(2026, 8, 3);
        const string published = """
            [
              {"Cur_ID":431,"Date":"2026-08-03T00:00:00","Cur_Abbreviation":"USD","Cur_Scale":1,"Cur_Name":"Доллар США","Cur_OfficialRate":2.9512},
              {"Cur_ID":456,"Date":"2026-08-03T00:00:00","Cur_Abbreviation":"RUB","Cur_Scale":100,"Cur_Name":"Российских рублей","Cur_OfficialRate":3.6120},
              {"Cur_ID":462,"Date":"2026-08-03T00:00:00","Cur_Abbreviation":"CNY","Cur_Scale":10,"Cur_Name":"Китайских юаней","Cur_OfficialRate":4.1000}
            ]
            """;

        await using (var scope = api.Factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            using var http = new HttpClient(new StubHandler(published)) { BaseAddress = new Uri("https://nbrb.test/") };
            var importer = new NbrbRateImporter(
                http,
                services.GetRequiredService<ExchangeRateService>(),
                services.GetRequiredService<ReferenceDbContext>(),
                services.GetRequiredService<IOptions<NbrbOptions>>(),
                NullLogger<NbrbRateImporter>.Instance);

            Assert.Equal(new NbrbImport(2, 0, 0), await importer.ImportAsync(date, TestContext.Current.CancellationToken));

            // Pressing «Загрузить» again finds nothing new.
            Assert.Equal(new NbrbImport(0, 0, 2), await importer.ImportAsync(date, TestContext.Current.CancellationToken));
        }

        using var admin = await api.CreateClientAsync("hq.admin");
        var rub = await admin.GetJson<ExchangeRateDto>("/api/exchange-rates/effective?currency=RUB&date=2026-08-04");
        var rows = (await admin.GetJson<ExchangeRatesPage>("/api/exchange-rates?from=2026-08-03&to=2026-08-03")).Items;

        Assert.Equal(100, rub.Scale);
        Assert.Equal(0.036120m, rub.PerUnit);
        Assert.DoesNotContain(rows, r => r.CurrencyCode == "CNY");
        Assert.All(rows, r => Assert.Equal(RateSource.Nbrb, r.Source));
    }

    private sealed class StubHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("/exrates/rates", request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
