using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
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
    string ProductCode,
    string ProductName,
    long VersionId,
    long TypeId,
    long SchemaVersionId,
    string Age,
    string Color,
    string ColorDictionary,
    long GreenEntryId,
    PartyDto Client,
    PartyDto Supplier,
    PartyDto Guarantor,
    string? Vin = null,
    ApplicationCatalog.SecondaryAsset? Equipment = null)
{
    public sealed record SecondaryAsset(long TypeId, long SchemaVersionId, string Serial);

    public long ClientId => Client.Id;

    public long SupplierId => Supplier.Id;

    public long GuarantorId => Guarantor.Id;

    /// <param name="advance">The product's minimum advance from the age characteristic's code; a fixed 10% when omitted.</param>
    /// <param name="rate">The product's annual rate; a fixed 12% when omitted.</param>
    /// <param name="rateByColor">The product's rate from the color characteristic's code, when <paramref name="rate"/> is omitted.</param>
    public static async Task<ApplicationCatalog> ArrangeAsync(
        ApiFixture api, Func<string, Pricing>? advance = null, Pricing? rate = null, Func<string, Pricing>? rateByColor = null,
        string? clientEmail = null, AssetOperationsConfiguration? operations = null, ApplicationFormOptions? formOptions = null,
        bool withVin = false, bool withEquipment = false, string assetTypeName = "Трактор")
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var suffix = TestJson.Unique(6);
        var dictionary = $"color_{suffix}";
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(dictionary, "Цвет", false))).EnsureSuccessStatusCode();
        var green = await admin.PostJson($"/api/dictionaries/{dictionary}/entries", new CreateEntryRequest("green", "Зелёный", 1, new DateOnly(2020, 1, 1), null, null))
            .Read<EntryDto>();

        var age = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"age_{suffix}", "Возраст", CharacteristicType.Integer, null, "лет", null, false, new CharacteristicRules { Min = 0 })).Read<CharacteristicDto>();
        var color = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"color_{suffix}", "Цвет", CharacteristicType.Dictionary, dictionary, null, null, false, null)).Read<CharacteristicDto>();
        var fields = new List<DraftItemRequest> { new(age.Id, true, null), new(color.Id, true, null) };
        CharacteristicDto? vin = null;
        if (withVin)
        {
            vin = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
                $"vin_{suffix}", "VIN", CharacteristicType.String, null, null, null, false,
                new CharacteristicRules { MinLength = 17, MaxLength = 17, Unique = true })).Read<CharacteristicDto>();
            fields.Add(new DraftItemRequest(vin.Id, false, null));
        }
        var type = await admin.PostJson("/api/asset-types", new CreateAssetTypeRequest($"tractor_{suffix}", assetTypeName, null)).Read<AssetTypeDto>();
        (await admin.PutJson($"/api/asset-types/{type.Id}/draft", new SaveDraftRequest(
            fields, operations))).EnsureSuccessStatusCode();
        (await admin.PostJson($"/api/asset-types/{type.Id}/draft/publish", new { })).EnsureSuccessStatusCode();

        SecondaryAsset? equipment = null;
        if (withEquipment)
        {
            var serial = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
                $"equipment_number_{suffix}", "Заводской номер", CharacteristicType.Integer, null, null, null, false, null))
                .Read<CharacteristicDto>();
            var assetType = await admin.PostJson("/api/asset-types", new CreateAssetTypeRequest($"equipment_{suffix}", "Оборудование", null)).Read<AssetTypeDto>();
            (await admin.PutJson($"/api/asset-types/{assetType.Id}/draft", new SaveDraftRequest(
                [new DraftItemRequest(serial.Id, true, null)], AssetOperationsConfiguration.General with { IdentifierCharacteristic = serial.Code })))
                .EnsureSuccessStatusCode();
            var schema = await admin.PostJson($"/api/asset-types/{assetType.Id}/draft/publish", new { }).Read<SchemaVersionDto>();
            equipment = new SecondaryAsset(assetType.Id, schema.Id, serial.Code);
        }

        var product = await admin.PostJson("/api/products", new CreateProductRequest($"agro_{suffix}", $"Спецтехника для агро {suffix}")).Read<ProductDto>();
        var terms = new ProductTerms
        {
            AssetTypeIds = equipment is null ? [type.Id] : [type.Id, equipment.TypeId],
            Currencies = ["EUR"],
            ScheduleTypes = [ScheduleType.Seasonal],
            SeasonalCoefficients = [0.5m, 0.5m, 1, 1, 1, 1, 1, 1, 2, 2, 2, 0.5m],
            BuyoutPercent = 1,
            AdvancePercent = new NumberRange(10, 50),
            Rate = rate ?? rateByColor?.Invoke(color.Code) ?? Pricing.Fixed(12),
            Advance = advance?.Invoke(age.Code) ?? Pricing.Fixed(10),
        };
        var oldEquipment = equipment is null ? $"[item.chr.{age.Code}] > 5" : $"coalesce([item.chr.{age.Code}], 0) > 5";
        var rule = new EligibilityRule("old_advance", "Старая техника", oldEquipment, "[app.advance] >= 30", "Для техники старше 5 лет аванс не меньше 30%.");
        (await admin.PutJson($"/api/products/{product.Id}/draft",
            new SaveProductDraftRequest(terms, new ApplicationForm { Options = formOptions ?? new() }, [rule]))).EnsureSuccessStatusCode();
        var version = await admin.PostJson($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(new DateOnly(2020, 1, 1), null))
            .Read<ProductVersionDto>();

        // The form fills the characteristics by the latest published schema and sends its version (CHR-3).
        var form = await admin.GetJson<JsonObject>($"/api/product-versions/{version.Id}/form-schema");
        var typeSchema = ((JsonArray)form["ui"]!["assetTypes"]!).Single(entry => (long?)entry?["id"] == type.Id)!;
        var schemaVersionId = (long)typeSchema["schemaVersionId"]!;

        using var manager = await api.CreateClientAsync("minsk1.manager");
        var client = await manager.PostJson("/api/parties", Company("Альфа Агро", [new PartyRole(PartyRoleKind.Client)], clientEmail)).Read<PartyDto>();
        var supplier = await manager.PostJson("/api/parties", Company("Сигма Техника", [new PartyRole(PartyRoleKind.Partner, PartnerKind.Supplier)])).Read<PartyDto>();
        var guarantor = await manager.PostJson("/api/parties", Company("Омега Холдинг", [new PartyRole(PartyRoleKind.Client)])).Read<PartyDto>();

        return new ApplicationCatalog(
            product.Id, product.Code, product.Name, version.Id, type.Id, schemaVersionId, age.Code, color.Code, dictionary, green.Id, client, supplier, guarantor, vin?.Code, equipment);
    }

    /// <summary>The complete document of E3: two tractors of 85 000 EUR (1 and 7 years old, green), 30% advance, a guarantor.</summary>
    public ApplicationDocument Document(decimal advance = 30) => new(
        new ClientRef(ClientId),
        [Tractor(1), Tractor(7)],
        new LeaseTerms("EUR", 36, advance, ScheduleType.Seasonal, 15),
        [new Participant(ParticipantRole.Guarantor, GuarantorId)],
        [],
        null);

    /// <summary>
    /// An application with <see cref="Document"/>, submitted by the Minsk-1 manager and approved by the region's head
    /// (ORG-21: not by its author).
    /// </summary>
    public async Task<ApplicationDto> ApproveApplicationAsync(ApiFixture api, ApplicationDocument? document = null)
    {
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var region = await api.CreateClientAsync("minsk.region.head");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(ProductId, document ?? Document())).Read<ApplicationDto>();
        await manager.PostJson($"/api/applications/{created.Id}/submit", new StatusActionRequest(null)).Read<ApplicationDto>();
        return await region.PostJson($"/api/applications/{created.Id}/approve", new StatusActionRequest(null)).Read<ApplicationDto>();
    }

    /// <summary>PER-6: the compliance officer approves the client.</summary>
    public async Task ApproveClientAsync(ApiFixture api)
    {
        using var officer = await api.CreateClientAsync("compliance");
        (await officer.PostJson($"/api/parties/{ClientId}/compliance", new DecideComplianceRequest(ComplianceStatus.Approved, "Проверка по спискам пройдена")))
            .EnsureSuccessStatusCode();
    }

    private LeaseItem Tractor(int age) => new(TypeId, SchemaVersionId, 85_000, SupplierId, new JsonObject { [Age] = age, [Color] = "green" });

    private static SavePartyRequest Company(string name, IReadOnlyList<PartyRole> roles, string? email = null) => new(
        PartyKind.Organization, null, new OrganizationDto($"{name} {TestJson.Unique(4)}", "ooo", null), TestJson.Unique(9), roles,
        email is null ? [] : [new Contact(ContactKind.Email, email)], [], []);
}
