using System.Globalization;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;
using LeaseCore.Products.Formulas;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>PRD-6 a product copied from a version and the difference between versions; PRD-7 the agent's fee in the contract.</summary>
public sealed class ProductCopyTests(ApiFixture api)
{
    [Fact]
    public async Task Copy_starts_from_the_version_the_diff_shows_the_changes_and_the_contract_keeps_the_agent_fee()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);

        var copy = await admin.PostJson($"/api/products/{setup.ProductId}/copy", new CopyProductRequest($"copy_{TestJson.Unique(6)}", "Агро через агентов", 1))
            .Read<ProductDto>();
        var draft = await admin.GetJson<ProductVersionDto>($"/api/products/{copy.Id}/versions/1");
        var terms = draft.Terms with { AgentFeePercent = 2, Rate = Pricing.Fixed(13) };
        (await admin.PutJson($"/api/products/{copy.Id}/draft", new SaveProductDraftRequest(terms, draft.Form, draft.Rules))).EnsureSuccessStatusCode();
        (await admin.PostJson($"/api/products/{copy.Id}/draft/publish", new PublishProductRequest(new DateOnly(2020, 1, 1), null))).EnsureSuccessStatusCode();
        (await admin.PostJson($"/api/products/{copy.Id}/draft", new { })).EnsureSuccessStatusCode();
        var second = await admin.GetJson<ProductVersionDto>($"/api/products/{copy.Id}/versions/2");
        (await admin.PutJson($"/api/products/{copy.Id}/draft", new SaveProductDraftRequest(second.Terms with { AgentFeePercent = 3 }, second.Form, second.Rules)))
            .EnsureSuccessStatusCode();
        var diff = await manager.GetJson<List<VersionChange>>($"/api/products/{copy.Id}/diff?from=1&to=2");

        Assert.NotEqual(setup.VersionId, draft.Id);
        Assert.Equal([setup.TypeId], draft.Terms.AssetTypeIds);
        Assert.Equal(["old_advance"], draft.Rules.Select(r => r.Code));
        Assert.Equal([new VersionChange("terms.agentFeePercent", "2", "3")], diff);

        // An application with an agent on the copy: the contract states 2% of the financed amount.
        var agent = await manager.PostJson("/api/parties", new SavePartyRequest(
            PartyKind.Organization, null, new OrganizationDto($"Агент {TestJson.Unique(4)}", "ooo", null), TestJson.Unique(9),
            [new PartyRole(PartyRoleKind.Partner, PartnerKind.Agent)], [], [], [])).Read<PartyDto>();
        var document = setup.Document() with { Participants = [new Participant(ParticipantRole.Guarantor, setup.GuarantorId), new Participant(ParticipantRole.Agent, agent.Id)] };
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(copy.Id, document)).Read<ApplicationDto>();
        var check = await manager.PostJson($"/api/applications/{created.Id}/check", new { }).Read<ApplicationCheckDto>();
        await manager.PostJson($"/api/applications/{created.Id}/submit", new StatusActionRequest(null));
        await manager.PostJson($"/api/applications/{created.Id}/approve", new StatusActionRequest(null));
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(created.Id, null)).Read<ContractDto>();
        var signed = await manager.GetJson<ContractAsOfDto>($"/api/contracts/{contract.Id}/as-of?on={contract.SignedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");

        Assert.Equal(2m, check.AgentFeePercent);
        Assert.Equal(2m, signed.Snapshot!.Terms.AgentFeePercent);
        Assert.Equal(Math.Round(signed.Snapshot.Financed * 0.02m, 2, MidpointRounding.AwayFromZero), signed.Snapshot.Terms.AgentFee);
    }
}
