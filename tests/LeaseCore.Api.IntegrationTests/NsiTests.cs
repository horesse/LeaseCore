using System.Net;
using System.Net.Http.Headers;
using LeaseCore.Documents;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Design R1–R4: the fields of a dictionary, its import from Excel, the rates on a date and the panel of НСИ.</summary>
public sealed class NsiTests(ApiFixture api)
{
    [Fact]
    public async Task Fields_of_a_dictionary_are_checked_on_every_entry_and_kept_by_key_when_renamed()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var code = $"brands-{TestJson.Unique(6)}";
        var created = await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(code, "Марки", false,
        [
            new DictionaryFieldInput(null, "Страна", DictionaryFieldType.Dictionary, "countries", true),
            new DictionaryFieldInput(null, "Мощность", DictionaryFieldType.Number, null, false),
        ])).Read<DictionaryDto>();
        var country = created.Fields[0].Key;
        var power = created.Fields[1].Key;

        // A required field missing, a code that is not in «Страны», a number that is not one: refused field by field.
        var missing = await admin.PostJson($"/api/dictionaries/{code}/entries", new CreateEntryRequest("maz", "МАЗ", 1, new DateOnly(2024, 1, 1), null, null));
        var unknown = await admin.PostJson($"/api/dictionaries/{code}/entries",
            new CreateEntryRequest("maz", "МАЗ", 1, new DateOnly(2024, 1, 1), null, null, null, new Dictionary<string, string?> { [country] = "XX", [power] = "сто" }));
        var entry = await admin.PostJson($"/api/dictionaries/{code}/entries",
            new CreateEntryRequest("maz", "МАЗ", 1, new DateOnly(2024, 1, 1), null, null, null, new Dictionary<string, string?> { [country] = "BY", [power] = "330,5" }, "MAZ, Минский")).Read<EntryDto>();

        // Renaming a field keeps its values; a removed one stops being returned.
        var renamed = await admin.PutJson($"/api/dictionaries/{code}", new UpdateDictionaryRequest("Марки", null,
            [new DictionaryFieldInput(country, "Страна производства", DictionaryFieldType.Dictionary, "countries", true)])).Read<DictionaryDto>();
        var entries = await admin.GetJson<List<EntryDto>>($"/api/dictionaries/{code}/entries");
        var usage = await admin.GetJson<EntryUsageDto>($"/api/dictionaries/{code}/entries/{entry.Id}/usage");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
        Assert.Contains($"attributes.{country}", await missing.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        var problems = await unknown.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains($"attributes.{country}", problems);
        Assert.Contains($"attributes.{power}", problems);
        Assert.Equal("BY", entry.Attributes[country]);
        Assert.Equal("330.5", entry.Attributes[power]);
        Assert.Equal("MAZ, Минский", entry.Synonyms);
        Assert.Equal([(country, "Страна производства")], renamed.Fields.Select(f => (f.Key, f.Name)));
        Assert.Equal("BY", Assert.Single(entries).Attributes[country]);
        Assert.Equal(0, usage.Contracts);
    }

    [Fact]
    public async Task Import_from_Excel_adds_new_codes_updates_those_in_force_and_reports_bad_rows()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var code = $"purposes-{TestJson.Unique(6)}";
        var dictionary = await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(code, "Цели", false,
            [new DictionaryFieldInput(null, "Страна", DictionaryFieldType.Dictionary, "countries", false)])).Read<DictionaryDto>();
        (await admin.PostJson($"/api/dictionaries/{code}/entries", new CreateEntryRequest("own", "Своё", 10, new DateOnly(2024, 1, 1), null, null))).EnsureSuccessStatusCode();
        var file = XlsxTable.Render("Цели", [new("Код"), new("Название"), new("Страна"), new("Действует с", XlsxFormat.Date)],
        [
            ["own", "Собственное производство", "BY", null],
            ["rent", "Сдача в аренду", null, new DateOnly(2026, 1, 1)],
            ["bad", "Плохая страна", "XX", null],
            [null, null, null, null],
        ]);

        using var content = new MultipartFormDataContent();
        var part = new ByteArrayContent(file);
        part.Headers.ContentType = new MediaTypeHeaderValue(XlsxTable.ContentType);
        content.Add(part, "file", "цели.xlsx");
        var result = await (await admin.PostAsync($"/api/dictionaries/{code}/import", content, TestContext.Current.CancellationToken)).Read<EntryImportResult>();
        var entries = await admin.GetJson<List<EntryDto>>($"/api/dictionaries/{code}/entries");

        Assert.Equal(1, result.Added);
        Assert.Equal(1, result.Updated);
        Assert.Equal(4, Assert.Single(result.Errors).Row);
        Assert.Equal("Собственное производство", entries.Single(e => e.Code == "own").Name);
        Assert.Equal("BY", entries.Single(e => e.Code == "own").Attributes[dictionary.Fields[0].Key]);
        Assert.Equal(new DateOnly(2026, 1, 1), entries.Single(e => e.Code == "rent").ValidFrom);
        Assert.DoesNotContain(entries, e => e.Code == "bad");
    }

    [Fact]
    public async Task Rates_on_a_date_give_each_currency_its_latest_rate_with_the_change_and_who_entered_it()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        // A year no other test sets rates in; SEK is not imported from the NBRB (the demo seed may hold earlier SEK rates).
        (await admin.PutJson("/api/exchange-rates", new SetExchangeRateRequest("SEK", new DateOnly(2031, 3, 3), 3.1000m, 10))).EnsureSuccessStatusCode();
        (await admin.PutJson("/api/exchange-rates", new SetExchangeRateRequest("SEK", new DateOnly(2031, 3, 4), 3.1044m, 10, "Письмо банка"))).EnsureSuccessStatusCode();

        var onDate = await admin.GetJson<List<ExchangeRateRow>>("/api/exchange-rates/on?date=2031-03-06&q=швед");
        var history = await admin.GetJson<ExchangeRatesPage>("/api/exchange-rates?currency=SEK&from=2031-03-01&to=2031-03-31");
        var summary = await admin.GetJson<NsiSummaryDto>("/api/reference/summary");
        var export = await admin.GetAsync("/api/exchange-rates/export?date=2031-03-06", TestContext.Current.CancellationToken);

        var sek = Assert.Single(onDate);
        Assert.Equal(("SEK", "Шведская крона", new DateOnly(2031, 3, 4)), (sek.CurrencyCode, sek.CurrencyName, sek.Date));
        Assert.Equal(0.0044m, sek.Change);
        Assert.Equal(RateSource.Manual, sek.Source);
        Assert.Equal("Письмо банка", sek.Note);
        Assert.False(string.IsNullOrEmpty(sek.EnteredBy));
        Assert.Equal(2, history.Total);
        Assert.Equal(0.0044m, history.Items.Single(r => r.Date == new DateOnly(2031, 3, 4)).Change);
        Assert.True(summary.Currencies >= 1);
        Assert.Contains(summary.Dictionaries, d => d.Code == "countries" && d.Entries >= 10);
        Assert.Equal(XlsxTable.ContentType, export.Content.Headers.ContentType?.MediaType);
    }
}
