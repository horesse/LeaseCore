using System.Net;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>CHR-1–5 through the API. The first test is scenario E1 up to «вид доступен» (products come on day 4).</summary>
public sealed class CatalogTests(ApiFixture api)
{
    [Fact]
    public async Task E1_new_asset_type_without_a_release()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var suffix = TestJson.Unique(6);

        // Справочник «Цвет» с двумя значениями.
        var colors = $"color-{suffix}";
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(colors, "Цвет", false))).EnsureSuccessStatusCode();
        foreach (var (code, name) in new[] { ("yellow", "Жёлтый"), ("green", "Зелёный") })
        {
            (await admin.PostJson($"/api/dictionaries/{colors}/entries",
                new CreateEntryRequest(code, name, 1, new DateOnly(2020, 1, 1), null, null))).EnsureSuccessStatusCode();
        }

        // Характеристики «Цвет» (справочник), «Возраст» (число), «В собственности» (галочка).
        var color = await CreateCharacteristic(admin, $"color_{suffix}", "Цвет", CharacteristicType.Dictionary, colors);
        var age = await CreateCharacteristic(admin, $"age_{suffix}", "Возраст", CharacteristicType.Integer, rules: new CharacteristicRules { Min = 0, Max = 60 });
        var owned = await CreateCharacteristic(admin, $"owned_{suffix}", "В собственности", CharacteristicType.Boolean);

        // Вид «Спецтехника» с ними, опубликован.
        var type = await admin.PostJson("/api/asset-types", new CreateAssetTypeRequest($"special_{suffix}", "Спецтехника", null)).Read<AssetTypeDto>();
        (await admin.PutJson($"/api/asset-types/{type.Id}/draft", new SaveDraftRequest(
        [
            new DraftItemRequest(color.Id, true, "Внешний вид"),
            new DraftItemRequest(age.Id, true, null),
            new DraftItemRequest(owned.Id, false, null),
        ]))).EnsureSuccessStatusCode();
        var published = await admin.PostJson($"/api/asset-types/{type.Id}/draft/publish", new { }).Read<SchemaVersionDto>();

        // Вид сразу доступен: его видит любой сотрудник, значения проверяются по опубликованной схеме.
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var listed = (await manager.GetJson<List<AssetTypeDto>>("/api/asset-types")).Single(t => t.Id == type.Id);
        var valid = await Validate(manager, published.Id, new JsonObject { [color.Code] = "yellow", [age.Code] = 7, [owned.Code] = true });
        var invalid = await Validate(manager, published.Id, new JsonObject { [color.Code] = "purple", [age.Code] = 70 });

        Assert.Equal(SchemaStatus.Published, published.Status);
        Assert.Equal([color.Code, age.Code, owned.Code], published.Items.Select(i => i.Code));
        Assert.Equal(published.Id, listed.PublishedVersionId);
        Assert.True(valid.IsValid);
        Assert.Equal([color.Code, age.Code], invalid.Errors.Select(e => e.Code));
    }

    [Fact]
    public async Task Child_type_inherits_parent_characteristics()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var suffix = TestJson.Unique(6);
        var vin = await CreateCharacteristic(admin, $"vin_{suffix}", "VIN", CharacteristicType.String,
            rules: new CharacteristicRules { MinLength = 17, MaxLength = 17 });
        var seats = await CreateCharacteristic(admin, $"seats_{suffix}", "Мест", CharacteristicType.Integer);

        var transport = await admin.PostJson("/api/asset-types", new CreateAssetTypeRequest($"transport_{suffix}", "Транспорт", null)).Read<AssetTypeDto>();
        var car = await admin.PostJson("/api/asset-types", new CreateAssetTypeRequest($"car_{suffix}", "Легковой", transport.Id)).Read<AssetTypeDto>();
        (await admin.PutJson($"/api/asset-types/{car.Id}/draft", new SaveDraftRequest([new DraftItemRequest(seats.Id, false, null)]))).EnsureSuccessStatusCode();

        var tooEarly = await admin.PostJson($"/api/asset-types/{car.Id}/draft/publish", new { });
        (await admin.PutJson($"/api/asset-types/{transport.Id}/draft", new SaveDraftRequest([new DraftItemRequest(vin.Id, true, null)]))).EnsureSuccessStatusCode();
        (await admin.PostJson($"/api/asset-types/{transport.Id}/draft/publish", new { })).EnsureSuccessStatusCode();
        var carV1 = await admin.PostJson($"/api/asset-types/{car.Id}/draft/publish", new { }).Read<SchemaVersionDto>();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooEarly.StatusCode);
        Assert.Equal([(vin.Code, true), (seats.Code, false)], carV1.Items.Select(i => (i.Code, i.Inherited)));
        var missingVin = await Validate(admin, carV1.Id, new JsonObject { [seats.Code] = 5 });
        Assert.Equal(vin.Code, Assert.Single(missingVin.Errors).Code);
    }

    [Fact]
    public async Task Used_characteristic_cannot_change_type_or_be_deleted_only_archived()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var suffix = TestJson.Unique(6);
        var hours = await CreateCharacteristic(admin, $"hours_{suffix}", "Моточасы", CharacteristicType.Integer);
        var unused = await CreateCharacteristic(admin, $"tmp_{suffix}", "Временная", CharacteristicType.String);
        var type = await admin.PostJson("/api/asset-types", new CreateAssetTypeRequest($"tractor_{suffix}", "Трактор", null)).Read<AssetTypeDto>();
        (await admin.PutJson($"/api/asset-types/{type.Id}/draft", new SaveDraftRequest([new DraftItemRequest(hours.Id, false, null)]))).EnsureSuccessStatusCode();
        var v1 = await admin.PostJson($"/api/asset-types/{type.Id}/draft/publish", new { }).Read<SchemaVersionDto>();

        var retype = await admin.PutJson($"/api/characteristics/{hours.Id}", Request(hours.Code, "Моточасы", CharacteristicType.Decimal));
        var delete = await admin.DeleteAsync($"/api/characteristics/{hours.Id}", TestContext.Current.CancellationToken);
        var deleteUnused = await admin.DeleteAsync($"/api/characteristics/{unused.Id}", TestContext.Current.CancellationToken);
        (await admin.PostJson($"/api/characteristics/{hours.Id}/archive", new { })).EnsureSuccessStatusCode();
        var v2 = await admin.PostJson($"/api/asset-types/{type.Id}/draft", new { }).Read<SchemaVersionDto>();
        var addArchived = await admin.PutJson($"/api/asset-types/{type.Id}/draft", new SaveDraftRequest([new DraftItemRequest(hours.Id, false, null)]));
        var v1Again = await admin.GetJson<SchemaVersionDto>($"/api/asset-schemas/{v1.Id}");

        Assert.Equal(HttpStatusCode.Conflict, retype.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deleteUnused.StatusCode);
        Assert.Equal(2, v2.Number);
        Assert.Empty(v2.Items);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, addArchived.StatusCode);
        Assert.Equal(hours.Code, Assert.Single(v1Again.Items).Code);
    }

    [Fact]
    public async Task Dictionary_value_must_be_in_force_on_the_date()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var suffix = TestJson.Unique(6);
        var brands = $"brand-{suffix}";
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(brands, "Марка", false))).EnsureSuccessStatusCode();
        (await admin.PostJson($"/api/dictionaries/{brands}/entries",
            new CreateEntryRequest("belarus", "Беларус", 1, new DateOnly(2020, 1, 1), new DateOnly(2026, 1, 1), null))).EnsureSuccessStatusCode();
        var brand = await CreateCharacteristic(admin, $"brand_{suffix}", "Марка", CharacteristicType.Dictionary, brands);
        var price = await CreateCharacteristic(admin, $"price_{suffix}", "Цена", CharacteristicType.Money, rules: new CharacteristicRules { Min = 0, Scale = 2 });
        var type = await admin.PostJson("/api/asset-types", new CreateAssetTypeRequest($"harvester_{suffix}", "Комбайн", null)).Read<AssetTypeDto>();
        (await admin.PutJson($"/api/asset-types/{type.Id}/draft", new SaveDraftRequest(
            [new DraftItemRequest(brand.Id, true, null), new DraftItemRequest(price.Id, true, null)]))).EnsureSuccessStatusCode();
        var v1 = await admin.PostJson($"/api/asset-types/{type.Id}/draft/publish", new { }).Read<SchemaVersionDto>();
        var values = new JsonObject { [brand.Code] = "belarus", [price.Code] = new JsonObject { ["amount"] = 150000.00m, ["currency"] = "EUR" } };

        var in2025 = await admin.PostJson($"/api/asset-schemas/{v1.Id}/validate", new ValidateValuesRequest(new DateOnly(2025, 6, 1), values)).Read<AssetValuesValidation>();
        var in2026 = await admin.PostJson($"/api/asset-schemas/{v1.Id}/validate", new ValidateValuesRequest(new DateOnly(2026, 6, 1), values)).Read<AssetValuesValidation>();

        Assert.True(in2025.IsValid);
        Assert.Equal(brand.Code, Assert.Single(in2026.Errors).Code);
    }

    [Fact]
    public async Task Characteristic_needs_an_existing_dictionary_and_only_admin_edits_the_catalog()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");

        var noDictionary = await admin.PostJson("/api/characteristics",
            Request("paint_" + TestJson.Unique(6), "Краска", CharacteristicType.Dictionary, "no-such-dictionary"));
        var forbidden = await manager.PostJson("/api/characteristics", Request("x_" + TestJson.Unique(6), "X", CharacteristicType.String));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, noDictionary.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    private static SaveCharacteristicRequest Request(
        string code, string name, CharacteristicType type, string? dictionary = null, CharacteristicRules? rules = null) =>
        new(code, name, type, dictionary, null, null, false, rules);

    private static Task<CharacteristicDto> CreateCharacteristic(
        HttpClient client, string code, string name, CharacteristicType type, string? dictionary = null, CharacteristicRules? rules = null) =>
        client.PostJson("/api/characteristics", Request(code, name, type, dictionary, rules)).Read<CharacteristicDto>();

    private static Task<AssetValuesValidation> Validate(HttpClient client, long versionId, JsonObject values) =>
        client.PostJson($"/api/asset-schemas/{versionId}/validate", new ValidateValuesRequest(new DateOnly(2026, 9, 25), values)).Read<AssetValuesValidation>();
}
