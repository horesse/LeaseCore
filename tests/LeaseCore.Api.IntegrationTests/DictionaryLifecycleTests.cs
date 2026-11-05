using System.Net;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>A user dictionary is renamed, archived and deleted while nothing refers to it (вне ТЗ).</summary>
public sealed class DictionaryLifecycleTests(ApiFixture api)
{
    [Fact]
    public async Task Rename_changes_name_and_description_but_not_the_code()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var code = "purpose-" + TestJson.Unique(6);
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(code, "Цель", false))).EnsureSuccessStatusCode();

        var renamed = await admin.PutJson($"/api/dictionaries/{code}", new UpdateDictionaryRequest("  Цель приобретения ", "Для чего берут технику")).Read<DictionaryDto>();
        var denied = await manager.PutJson($"/api/dictionaries/{code}", new UpdateDictionaryRequest("Взлом", null));
        var system = await admin.PutJson("/api/dictionaries/currencies", new UpdateDictionaryRequest("Деньги", null));
        var read = await manager.GetJson<DictionaryDto>($"/api/dictionaries/{code}");

        Assert.Equal((code, "Цель приобретения", "Для чего берут технику"), (renamed.Code, renamed.Name, renamed.Description));
        Assert.Equal(renamed with { Fields = read.Fields }, read);
        Assert.Equal(renamed.Fields, read.Fields);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, system.StatusCode);
    }

    [Fact]
    public async Task Unused_dictionary_is_deleted_with_its_entries_children_first()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var code = "brands-" + TestJson.Unique(6);
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(code, "Марки", true))).EnsureSuccessStatusCode();
        var brand = await admin.PostJson($"/api/dictionaries/{code}/entries",
            new CreateEntryRequest("mtz", "МТЗ", 1, new DateOnly(2020, 1, 1), null, null)).Read<EntryDto>();
        (await admin.PostJson($"/api/dictionaries/{code}/entries",
            new CreateEntryRequest("mtz-82", "МТЗ-82", 1, new DateOnly(2020, 1, 1), null, brand.Id))).EnsureSuccessStatusCode();

        var usage = await admin.GetJson<DictionaryUsageDto>($"/api/dictionaries/{code}/usage");
        var deleted = await admin.DeleteAsync($"/api/dictionaries/{code}", TestContext.Current.CancellationToken);
        var after = await admin.GetAsync($"/api/dictionaries/{code}", TestContext.Current.CancellationToken);
        var system = await admin.DeleteAsync("/api/dictionaries/currencies", TestContext.Current.CancellationToken);

        Assert.Equal((2, true), (usage.EntryCount, usage.CanDelete));
        Assert.Empty(usage.Characteristics);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, system.StatusCode);
    }

    [Fact]
    public async Task Dictionary_of_a_characteristic_cannot_be_deleted_and_once_archived_is_not_taken_by_new_characteristics()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var code = "shades-" + TestJson.Unique(6);
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(code, "Оттенки", false))).EnsureSuccessStatusCode();
        var characteristic = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            "shade_" + TestJson.Unique(6), "Оттенок", CharacteristicType.Dictionary, code, null, null, false, null)).Read<CharacteristicDto>();

        var usage = await admin.GetJson<DictionaryUsageDto>($"/api/dictionaries/{code}/usage");
        var deleted = await admin.DeleteAsync($"/api/dictionaries/{code}", TestContext.Current.CancellationToken);
        var archived = await admin.PostJson($"/api/dictionaries/{code}/archive", new { }).Read<DictionaryDto>();
        var newOne = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            "shade_" + TestJson.Unique(6), "Оттенок-2", CharacteristicType.Dictionary, code, null, null, false, null));
        var kept = await admin.PutJson($"/api/characteristics/{characteristic.Id}", new SaveCharacteristicRequest(
            characteristic.Code, "Оттенок кузова", CharacteristicType.Dictionary, code, null, null, false, null));
        var restored = await admin.PostJson($"/api/dictionaries/{code}/restore", new { }).Read<DictionaryDto>();

        Assert.False(usage.CanDelete);
        Assert.Equal(characteristic.Id, Assert.Single(usage.Characteristics).Id);
        Assert.Equal(HttpStatusCode.Conflict, deleted.StatusCode);
        Assert.True(archived.IsArchived);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, newOne.StatusCode);
        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        Assert.False(restored.IsArchived);
    }

    [Fact]
    public async Task Dictionary_read_by_a_product_formula_cannot_be_deleted()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var code = $"coef_{TestJson.Unique(6)}";
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(code, "Коэффициенты", false))).EnsureSuccessStatusCode();
        var product = await admin.PostJson("/api/products", new CreateProductRequest($"lk_{TestJson.Unique(6)}", "Продукт с таблицей")).Read<ProductDto>();
        var terms = new ProductTerms { Rate = new Pricing(PricingKind.Formula, 12, Expression: $"12 * lookup('{code}', 'x')") };
        (await admin.PutJson($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(terms, new ApplicationForm(), []))).EnsureSuccessStatusCode();

        var usage = await admin.GetJson<DictionaryUsageDto>($"/api/dictionaries/{code}/usage");
        var deleted = await admin.DeleteAsync($"/api/dictionaries/{code}", TestContext.Current.CancellationToken);

        var use = Assert.Single(usage.Products);
        Assert.Equal((product.Id, 1), (use.ProductId, Assert.Single(use.Versions)));
        Assert.Equal(HttpStatusCode.Conflict, deleted.StatusCode);
    }
}
