using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>CHR-6 «Моточасы» required for used machinery, CHR-7 a VIN in one open contract only, CHR-8 «Возраст» computed.</summary>
public sealed class ConditionalCharacteristicsTests(ApiFixture api)
{
    [Fact]
    public async Task Age_is_computed_hours_are_required_when_used_and_a_vin_goes_into_one_contract_only()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var suffix = TestJson.Unique(6);
        var year = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"year_{suffix}", "Год выпуска", CharacteristicType.Integer, null, null, null, false, null)).Read<CharacteristicDto>();
        var used = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"used_{suffix}", "Б/у", CharacteristicType.Boolean, null, null, null, false, null)).Read<CharacteristicDto>();
        var hours = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"hours_{suffix}", "Моточасы", CharacteristicType.Integer, null, null, null, false, null)).Read<CharacteristicDto>();
        var vin = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"vin_{suffix}", "VIN", CharacteristicType.String, null, null, null, false, new CharacteristicRules { Unique = true })).Read<CharacteristicDto>();

        var draft = await admin.PostJson($"/api/asset-types/{setup.TypeId}/draft", new { }).Read<SchemaVersionDto>();
        var ageItem = draft.Items.Single(i => i.Code == setup.Age);
        var colorItem = draft.Items.Single(i => i.Code == setup.Color);
        var bad = await admin.PutJson($"/api/asset-types/{setup.TypeId}/draft", new SaveDraftRequest(
            [new DraftItemRequest(ageItem.CharacteristicId, true, null, Formula: "[item.chr.nope] + 1"), new DraftItemRequest(colorItem.CharacteristicId, true, null)]));
        var badPublish = await admin.PostJson($"/api/asset-types/{setup.TypeId}/draft/publish", new { });
        (await admin.PutJson($"/api/asset-types/{setup.TypeId}/draft", new SaveDraftRequest(
        [
            new DraftItemRequest(year.Id, true, null),
            new DraftItemRequest(ageItem.CharacteristicId, true, null, Formula: $"year([app.date]) - [item.chr.{year.Code}]"),
            new DraftItemRequest(colorItem.CharacteristicId, true, null),
            new DraftItemRequest(used.Id, false, null),
            new DraftItemRequest(hours.Id, false, null, RequiredWhen: $"coalesce([item.chr.{used.Code}], false)"),
            new DraftItemRequest(vin.Id, false, null),
        ]))).EnsureSuccessStatusCode();
        var schema = await admin.PostJson($"/api/asset-types/{setup.TypeId}/draft/publish", new { }).Read<SchemaVersionDto>();

        var values = new JsonObject { [year.Code] = 2018, [setup.Color] = "green", [used.Code] = true, [vin.Code] = $"VIN{suffix}" };
        var application = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, Document(setup, schema.Id, values))).Read<ApplicationDto>();
        var resolved = await manager.PostJson($"/api/asset-schemas/{schema.Id}/resolve", new ValidateValuesRequest(application.Date, values)).Read<ResolvedAssetValues>();
        var check = await manager.PostJson($"/api/applications/{application.Id}/check", new { }).Read<ApplicationCheckDto>();

        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badPublish.StatusCode);
        Assert.Contains(hours.Code, resolved.Required);
        Assert.Equal(application.Date.Year - 2018, (int)resolved.Values[setup.Age]!);
        Assert.Equal(application.Date.Year - 2018, (int)application.Document!.ItemList[0].Characteristics![setup.Age]!);
        Assert.Contains($"items[0].characteristics.{hours.Code}", check.Errors.Keys);

        // Hours filled in: the application goes through and a contract takes the VIN.
        values[hours.Code] = 1200;
        var saved = await Send(manager, HttpMethod.Put, $"/api/applications/{application.Id}", new SaveApplicationRequest(Document(setup, schema.Id, values)), application.Version)
            .Read<ApplicationDto>();
        var reviewed = await Send(manager, HttpMethod.Post, $"/api/applications/{application.Id}/submit", new StatusActionRequest(null), saved.Version).Read<ApplicationDto>();
        (await Send(manager, HttpMethod.Post, $"/api/applications/{application.Id}/approve", new StatusActionRequest(null), reviewed.Version)).EnsureSuccessStatusCode();
        (await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null))).EnsureSuccessStatusCode();

        // The same VIN in another application is refused while that contract is open.
        var second = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, Document(setup, schema.Id, values))).Read<ApplicationDto>();
        var secondCheck = await manager.PostJson($"/api/applications/{second.Id}/check", new { }).Read<ApplicationCheckDto>();

        Assert.Contains("уже есть в действующем договоре", secondCheck.Errors[$"items[0].characteristics.{vin.Code}"][0], StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> Send<T>(HttpClient client, HttpMethod method, string url, T body, int version)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, options: TestJson.Options) };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static ApplicationDocument Document(ApplicationCatalog setup, long schemaVersionId, JsonObject values) => new(
        new ClientRef(setup.ClientId),
        [new LeaseItem(setup.TypeId, schemaVersionId, 85_000, setup.SupplierId, (JsonObject)values.DeepClone())],
        new LeaseTerms("EUR", 36, 30, ScheduleType.Seasonal, 15),
        [new Participant(ParticipantRole.Guarantor, setup.GuarantorId)],
        [],
        null);
}
