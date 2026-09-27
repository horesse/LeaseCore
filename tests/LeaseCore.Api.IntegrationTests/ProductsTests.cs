using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Formulas;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;
using LeaseCore.Products.Formulas;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>PRD-1–5 and FRM-1–8 through the API. The first test is scenario E2.</summary>
public sealed class ProductsTests(ApiFixture api)
{
    private sealed record Machinery(long TypeId, string Age, string Used);

    [Fact]
    public async Task E2_product_versions_and_the_eligibility_rule()
    {
        var machinery = await CreateMachineryAsync();
        using var owner = await api.CreateClientAsync("product.owner");
        var suffix = TestJson.Unique(6);

        // Продукт «Спецтехника для агро, EUR, сезонный график» с правилом «Возраст > 5 лет → аванс ≥ 30%».
        var product = await owner.PostJson("/api/products", new CreateProductRequest($"agro_{suffix}", "Спецтехника для агро")).Read<ProductDto>();
        var rule = new EligibilityRule(
            "old_advance", "Старая техника", $"[item.chr.{machinery.Age}] > 5", "[app.advance] >= 30", "Для техники старше 5 лет аванс не меньше 30%.");
        var draft = await owner.PutJson($"/api/products/{product.Id}/draft", Draft(machinery, 12, rule)).Read<ProductVersionDto>();
        var v1 = await owner.PostJson($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(new DateOnly(2026, 1, 1), null))
            .Read<ProductVersionDto>();

        // Версия 2 с другой ставкой.
        await owner.PostJson($"/api/products/{product.Id}/draft", new { }).Read<ProductVersionDto>();
        var terms2 = v1.Terms with { Rate = Pricing.Fixed(14) };
        (await owner.PutJson($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(terms2, v1.Form, v1.Rules))).EnsureSuccessStatusCode();
        var v2 = await owner.PostJson($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(new DateOnly(2026, 6, 1), null))
            .Read<ProductVersionDto>();

        // Заявление, созданное в марте, остаётся на версии 1; в июле действует версия 2.
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var march = await manager.GetJson<ProductVersionDto>($"/api/products/{product.Id}/versions/active?date=2026-03-01");
        var july = await manager.GetJson<ProductVersionDto>($"/api/products/{product.Id}/versions/active?date=2026-07-01");
        var v1Now = await manager.GetJson<ProductVersionDto>($"/api/products/{product.Id}/versions/1");

        var oldTractor = Terms(machinery, advance: 20, age: 7);
        var rejected = await manager.PostJson($"/api/product-versions/{v1.Id}/evaluate", oldTractor).Read<ProductTermsEvaluation>();
        var accepted = await manager.PostJson($"/api/product-versions/{v1.Id}/evaluate", oldTractor with { AdvancePercent = 30 }).Read<ProductTermsEvaluation>();
        var onV2 = await manager.PostJson($"/api/product-versions/{v2.Id}/evaluate", oldTractor with { AdvancePercent = 30 }).Read<ProductTermsEvaluation>();

        Assert.Empty(draft.Problems);
        Assert.Equal((ProductVersionStatus.Published, ProductVersionStatus.Published), (v1.Status, v2.Status));
        Assert.Equal((v1.Id, v2.Id), (march.Id, july.Id));
        Assert.Equal(new DateOnly(2026, 6, 1), v1Now.ValidTo);
        Assert.Equal(12, v1Now.Terms.Rate.Value);
        Assert.Equal(("items[0]", "old_advance"), (Assert.Single(rejected.Violations).Path, rejected.Violations[0].Rule));
        Assert.True(accepted.IsEligible);
        Assert.Equal(12m, accepted.Items[0].Rate.Value);
        Assert.Equal(14m, onV2.Items[0].Rate.Value);
    }

    [Fact]
    public async Task Invalid_formula_is_saved_in_the_draft_but_blocks_publishing()
    {
        var machinery = await CreateMachineryAsync();
        using var owner = await api.CreateClientAsync("product.owner");
        var product = await owner.PostJson("/api/products", new CreateProductRequest($"bad_{TestJson.Unique(6)}", "С ошибкой")).Read<ProductDto>();
        var request = Draft(machinery, 12, new EligibilityRule("r", "Правило", "[item.chr.weight] > 5", "[app.advance] >= 30", "Ошибка"));

        var saved = await owner.PutJson($"/api/products/{product.Id}/draft", request).Read<ProductVersionDto>();
        var publish = await owner.PostJson($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(new DateOnly(2026, 1, 1), null));
        var problem = await publish.Content.ReadFromJsonAsync<JsonObject>(TestJson.Options, TestContext.Current.CancellationToken);

        Assert.Contains("[item.chr.weight]", Assert.Single(saved.Problems["rules[0].condition"]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, publish.StatusCode);
        Assert.NotNull(problem!["errors"]!["rules[0].condition"]);
    }

    [Fact]
    public async Task Periods_of_published_versions_do_not_overlap()
    {
        var machinery = await CreateMachineryAsync();
        using var owner = await api.CreateClientAsync("product.owner");
        var product = await owner.PostJson("/api/products", new CreateProductRequest($"periods_{TestJson.Unique(6)}", "Периоды")).Read<ProductDto>();
        (await owner.PutJson($"/api/products/{product.Id}/draft", Draft(machinery, 10))).EnsureSuccessStatusCode();
        (await owner.PostJson($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(new DateOnly(2026, 5, 1), null))).EnsureSuccessStatusCode();
        await owner.PostJson($"/api/products/{product.Id}/draft", new { }).Read<ProductVersionDto>();

        var earlier = await owner.PostJson($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(new DateOnly(2026, 4, 1), null));
        var secondDraft = await owner.PostJson($"/api/products/{product.Id}/draft", new { });
        var draftStillEditable = await owner.PutJson($"/api/products/{product.Id}/draft", Draft(machinery, 11));

        Assert.Equal(HttpStatusCode.Conflict, earlier.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, secondDraft.StatusCode);
        Assert.Equal(HttpStatusCode.OK, draftStillEditable.StatusCode);
    }

    [Fact]
    public async Task Form_schema_variables_and_sandbox()
    {
        var machinery = await CreateMachineryAsync();
        using var owner = await api.CreateClientAsync("product.owner");
        var product = await owner.PostJson("/api/products", new CreateProductRequest($"form_{TestJson.Unique(6)}", "Форма")).Read<ProductDto>();
        var draft = await owner.PutJson($"/api/products/{product.Id}/draft", Draft(machinery, 10)).Read<ProductVersionDto>();

        using var manager = await api.CreateClientAsync("minsk1.manager");
        var schema = await manager.GetJson<JsonObject>($"/api/product-versions/{draft.Id}/form-schema");
        var variables = await manager.GetJson<VariableCatalogDto>($"/api/product-versions/{draft.Id}/variables");
        var sandbox = await owner.PostJson($"/api/product-versions/{draft.Id}/sandbox", new SandboxRequest(
            $"if([item.chr.{machinery.Age}] > 5, 30, 10)", FormulaType.Decimal,
            new Dictionary<string, JsonElement> { [$"item.chr.{machinery.Age}"] = JsonSerializer.SerializeToElement(7) })).Read<SandboxResult>();
        var managerSandbox = await manager.PostJson($"/api/product-versions/{draft.Id}/sandbox", new SandboxRequest("1", null, null));

        var characteristics = schema["jsonSchema"]!["$defs"]!.AsObject().Single().Value!["properties"]!["characteristics"]!["properties"]!;
        Assert.Equal("integer", (string)characteristics[machinery.Age]!["type"]!);
        Assert.Equal(["EUR"], schema["jsonSchema"]!["properties"]!["terms"]!["properties"]!["currency"]!["enum"]!.AsArray().Select(c => (string)c!));
        Assert.Contains(variables.Variables, v => v.Name == $"item.chr.{machinery.Used}" && v.Type == FormulaType.Boolean);
        var age = Assert.Single(variables.Variables, v => v.Name == $"item.chr.{machinery.Age}");
        Assert.Equal(("Возраст, лет", VariableGroup.Item), (age.Label, age.Group));
        Assert.Contains("«Спецтехника»", age.Source, StringComparison.Ordinal);
        Assert.Equal(VariableGroup.Product, Assert.Single(variables.Variables, v => v.Name == "product.baseRate").Group);
        Assert.Contains("monthsBetween", variables.Functions);
        Assert.Empty(sandbox.Errors);
        Assert.Equal(30m, ((JsonElement)sandbox.Value!).GetDecimal());
        Assert.Equal(HttpStatusCode.Forbidden, managerSandbox.StatusCode);
    }

    [Fact]
    public async Task Draft_is_deleted_and_the_published_version_stays()
    {
        var machinery = await CreateMachineryAsync();
        using var owner = await api.CreateClientAsync("product.owner");
        var product = await owner.PostJson("/api/products", new CreateProductRequest($"del_{TestJson.Unique(6)}", "Удаление черновика")).Read<ProductDto>();
        (await owner.PutJson($"/api/products/{product.Id}/draft", Draft(machinery, 10))).EnsureSuccessStatusCode();
        (await owner.PostJson($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(new DateOnly(2026, 1, 1), null))).EnsureSuccessStatusCode();
        await owner.PostJson($"/api/products/{product.Id}/draft", new { }).Read<ProductVersionDto>();
        using var manager = await api.CreateClientAsync("minsk1.manager");

        var byManager = await manager.DeleteAsync($"/api/products/{product.Id}/draft", TestContext.Current.CancellationToken);
        var deleted = await owner.DeleteAsync($"/api/products/{product.Id}/draft", TestContext.Current.CancellationToken);
        var again = await owner.DeleteAsync($"/api/products/{product.Id}/draft", TestContext.Current.CancellationToken);
        var versions = await owner.GetJson<ProductVersionDto[]>($"/api/products/{product.Id}/versions");
        var listed = Assert.Single(await owner.GetJson<ProductDto[]>("/api/products"), p => p.Id == product.Id);
        var next = await owner.PostJson($"/api/products/{product.Id}/draft", new { }).Read<ProductVersionDto>();

        Assert.Equal(HttpStatusCode.Forbidden, byManager.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Equal((1, ProductVersionStatus.Published), (Assert.Single(versions).Number, versions[0].Status));
        Assert.Equal((false, (int?)null, (int?)1), (listed.HasDraft, listed.DraftVersion, listed.ActiveVersion));
        Assert.Equal([machinery.TypeId], listed.Terms!.AssetTypeIds);
        Assert.Equal(2, next.Number);
    }

    [Fact]
    public async Task Only_product_owner_manages_products()
    {
        using var manager = await api.CreateClientAsync("minsk1.manager");

        var create = await manager.PostJson("/api/products", new CreateProductRequest($"x_{TestJson.Unique(6)}", "X"));
        var list = await manager.GetAsync("/api/products", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    private static SaveProductDraftRequest Draft(Machinery machinery, decimal rate, params EligibilityRule[] rules) => new(
        new ProductTerms
        {
            AssetTypeIds = [machinery.TypeId],
            Currencies = ["EUR"],
            ScheduleTypes = [ScheduleType.Seasonal],
            AdvancePercent = new NumberRange(10, 50),
            Rate = Pricing.Fixed(rate),
        },
        new ApplicationForm(),
        rules);

    private static ApplicationTerms Terms(Machinery machinery, decimal advance, int age) => new(
        new DateOnly(2026, 3, 1), ClientType.Organization, "EUR", 36, advance, ScheduleType.Seasonal,
        [new ApplicationItem(machinery.TypeId, 150_000, new JsonObject { [machinery.Age] = age, [machinery.Used] = true })]);

    /// <summary>E1 prerequisite: «Спецтехника» with «Возраст» and «Б/у», published.</summary>
    private async Task<Machinery> CreateMachineryAsync()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var suffix = TestJson.Unique(6);
        var age = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"age_{suffix}", "Возраст", CharacteristicType.Integer, null, "лет", null, false, new CharacteristicRules { Min = 0 })).Read<CharacteristicDto>();
        var used = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"used_{suffix}", "Б/у", CharacteristicType.Boolean, null, null, null, false, null)).Read<CharacteristicDto>();
        var type = await admin.PostJson("/api/asset-types", new CreateAssetTypeRequest($"special_{suffix}", "Спецтехника", null)).Read<AssetTypeDto>();
        (await admin.PutJson($"/api/asset-types/{type.Id}/draft", new SaveDraftRequest(
            [new DraftItemRequest(age.Id, true, null), new DraftItemRequest(used.Id, false, null)]))).EnsureSuccessStatusCode();
        (await admin.PostJson($"/api/asset-types/{type.Id}/draft/publish", new { })).EnsureSuccessStatusCode();
        return new Machinery(type.Id, age.Code, used.Code);
    }
}
