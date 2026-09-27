using System.Net;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>FRM-10 a product rate from a table of coefficients in reference data; FRM-9 the application shows what it came from.</summary>
public sealed class LookupTableTests(ApiFixture api)
{
    [Fact]
    public async Task Rate_reads_the_coefficient_from_reference_data_and_the_check_shows_its_inputs()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var table = $"coef_{TestJson.Unique(6)}";
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(table, "Коэффициент ставки по цвету", false))).EnsureSuccessStatusCode();
        var green = await admin.PostJson($"/api/dictionaries/{table}/entries", new CreateEntryRequest("green", "Зелёный", 1, new DateOnly(2020, 1, 1), null, null, 1.25m))
            .Read<EntryDto>();
        var denied = await manager.PutJson($"/api/dictionaries/{table}/entries/{green.Id}", new UpdateEntryRequest("Зелёный", 1, 5));

        var setup = await ApplicationCatalog.ArrangeAsync(
            api, rateByColor: color => new Pricing(PricingKind.Formula, 12, Expression: $"[product.baseRate] * lookup('{table}', [item.chr.{color}])"));
        var catalog = await admin.GetJson<VariableCatalogDto>($"/api/product-versions/{setup.VersionId}/variables");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, setup.Document())).Read<ApplicationDto>();
        var check = await manager.PostJson($"/api/applications/{created.Id}/check", new { }).Read<ApplicationCheckDto>();

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(1.25m, green.Value);
        Assert.Contains(catalog.Tables, t => t.Code == table && t.Keys.SequenceEqual(["green"]));
        Assert.Contains("lookup", catalog.Functions);
        var rate = check.Terms![0].Rate;
        Assert.Equal(15m, rate.Value);
        Assert.Contains(rate.Inputs!, i => i.Name == "product.baseRate" && i.Value == "12");
        Assert.Contains(rate.Inputs!, i => i.Name == $"lookup('{table}', 'green')" && i.Value == "1.25");
    }

    [Fact]
    public async Task Product_naming_a_table_that_is_not_in_reference_data_cannot_be_published()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var product = await admin.PostJson("/api/products", new CreateProductRequest($"lk_{TestJson.Unique(6)}", "Продукт с таблицей")).Read<ProductDto>();
        var terms = new ProductTerms { Rate = new Pricing(PricingKind.Formula, 12, Expression: "12 * lookup('no_such_table', 'x')") };

        var saved = await admin.PutJson($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(terms, new ApplicationForm(), [])).Read<ProductVersionDto>();

        Assert.Contains(saved.Problems["terms.rate.expression"], p => p.Contains("Таблицы «no_such_table» нет в НСИ", StringComparison.Ordinal));
    }
}
