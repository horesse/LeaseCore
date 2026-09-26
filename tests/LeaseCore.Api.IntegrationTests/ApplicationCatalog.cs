using System.Text.Json.Nodes;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// E1 and E2 as they leave the catalog: «Трактор» with «Возраст» and «Цвет» (required, from a dictionary), a product
/// «age &gt; 5 → advance ≥ 30%» with a seasonal schedule and a 1% buyout, published in 2020; a client, a supplier and a guarantor in Минск-1.
/// </summary>
internal sealed record ApplicationCatalog(
    long ProductId,
    string ProductName,
    long VersionId,
    long TypeId,
    long SchemaVersionId,
    string Age,
    string Color,
    PartyDto Client,
    PartyDto Supplier,
    PartyDto Guarantor)
{
    public long ClientId => Client.Id;

    public long SupplierId => Supplier.Id;

    public long GuarantorId => Guarantor.Id;

    public static async Task<ApplicationCatalog> ArrangeAsync(ApiFixture api)
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var suffix = TestJson.Unique(6);
        var dictionary = $"color_{suffix}";
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(dictionary, "Цвет", false))).EnsureSuccessStatusCode();
        (await admin.PostJson($"/api/dictionaries/{dictionary}/entries", new CreateEntryRequest("green", "Зелёный", 1, new DateOnly(2020, 1, 1), null, null)))
            .EnsureSuccessStatusCode();

        var age = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"age_{suffix}", "Возраст", CharacteristicType.Integer, null, "лет", null, false, new CharacteristicRules { Min = 0 })).Read<CharacteristicDto>();
        var color = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"color_{suffix}", "Цвет", CharacteristicType.Dictionary, dictionary, null, null, false, null)).Read<CharacteristicDto>();
        var type = await admin.PostJson("/api/asset-types", new CreateAssetTypeRequest($"tractor_{suffix}", "Трактор", null)).Read<AssetTypeDto>();
        (await admin.PutJson($"/api/asset-types/{type.Id}/draft", new SaveDraftRequest(
            [new DraftItemRequest(age.Id, true, null), new DraftItemRequest(color.Id, true, null)]))).EnsureSuccessStatusCode();
        (await admin.PostJson($"/api/asset-types/{type.Id}/draft/publish", new { })).EnsureSuccessStatusCode();

        var product = await admin.PostJson("/api/products", new CreateProductRequest($"agro_{suffix}", $"Спецтехника для агро {suffix}")).Read<ProductDto>();
        var terms = new ProductTerms
        {
            AssetTypeIds = [type.Id],
            Currencies = ["EUR"],
            ScheduleTypes = [ScheduleType.Seasonal],
            SeasonalCoefficients = [0.5m, 0.5m, 1, 1, 1, 1, 1, 1, 2, 2, 2, 0.5m],
            BuyoutPercent = 1,
            AdvancePercent = new NumberRange(10, 50),
            Rate = Pricing.Fixed(12),
        };
        var rule = new EligibilityRule("old_advance", "Старая техника", $"[item.chr.{age.Code}] > 5", "[app.advance] >= 30", "Для техники старше 5 лет аванс не меньше 30%.");
        (await admin.PutJson($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(terms, new ApplicationForm(), [rule]))).EnsureSuccessStatusCode();
        var version = await admin.PostJson($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(new DateOnly(2020, 1, 1), null))
            .Read<ProductVersionDto>();

        // The form fills the characteristics by the latest published schema and sends its version (CHR-3).
        var form = await admin.GetJson<JsonObject>($"/api/product-versions/{version.Id}/form-schema");
        var schemaVersionId = (long)form["ui"]!["assetTypes"]![0]!["schemaVersionId"]!;

        using var manager = await api.CreateClientAsync("minsk1.manager");
        var client = await manager.PostJson("/api/parties", Company("Альфа Агро", [new PartyRole(PartyRoleKind.Client)])).Read<PartyDto>();
        var supplier = await manager.PostJson("/api/parties", Company("Сигма Техника", [new PartyRole(PartyRoleKind.Partner, PartnerKind.Supplier)])).Read<PartyDto>();
        var guarantor = await manager.PostJson("/api/parties", Company("Омега Холдинг", [new PartyRole(PartyRoleKind.Client)])).Read<PartyDto>();

        return new ApplicationCatalog(product.Id, product.Name, version.Id, type.Id, schemaVersionId, age.Code, color.Code, client, supplier, guarantor);
    }

    private static SavePartyRequest Company(string name, IReadOnlyList<PartyRole> roles) => new(
        PartyKind.Organization, null, new OrganizationDto($"{name} {TestJson.Unique(4)}", "ООО", null), TestJson.Unique(9), roles, [], [], []);
}
