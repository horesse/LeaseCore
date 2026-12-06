using System.Net;
using System.Text.Json.Nodes;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Search.Endpoints;
using LeaseCore.Search.Index;
using ContractPage = LeaseCore.Contracts.Endpoints.PagedResult<LeaseCore.Contracts.Endpoints.ContractListItem>;
using SearchPage = LeaseCore.Search.Endpoints.PagedResult<LeaseCore.Search.Endpoints.ContractHit>;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// E7 through the API, every way to a contract at once: the register, the search index, the Ctrl+K search, the card
/// and what hangs off it. Seeded tree: hq → minsk → minsk1, hq → gomel → gomel1 (ORG-4, ORG-6, ORG-8, ORG-9).
/// </summary>
public sealed class E7VisibilityTests(ApiFixture api)
{
    [Fact]
    public async Task Branch_does_not_see_another_branch_contract_anywhere_the_region_and_head_office_do()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        using var gomel1 = await api.CreateClientAsync("gomel1.manager");
        using var region = await api.CreateClientAsync("minsk.region.head");
        using var hq = await api.CreateClientAsync("hq.admin");
        var contract = await minsk1.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
        var byProduct = new ContractSearchRequest(ProductIds: [setup.ProductId]);
        await Eventually.Async(() => SearchAsync(minsk1, byProduct), r => r.Total == 1);

        foreach (var url in new[]
                 {
                     $"/api/contracts/{contract.Id}", $"/api/contracts/{contract.Id}/audit", $"/api/contracts/{contract.Id}/documents",
                     $"/api/billing/contracts/{contract.Id}", $"/api/applications/{application.Id}", $"/api/parties/{setup.ClientId}",
                 })
        {
            var response = await gomel1.GetAsync(url, TestContext.Current.CancellationToken);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{url}: {response.StatusCode}");
        }

        Assert.Empty((await gomel1.GetJson<ContractPage>($"/api/contracts?number={contract.Number}")).Items);
        Assert.Empty((await SearchAsync(gomel1, byProduct)).Items);
        Assert.Empty(await gomel1.GetJson<List<ContractHit>>($"/api/search?q={contract.Number}"));

        foreach (var employee in new[] { region, hq })
        {
            Assert.Equal(contract.Number, (await employee.GetJson<ContractDto>($"/api/contracts/{contract.Id}")).Number);
            Assert.Equal(contract.Id, Assert.Single((await SearchAsync(employee, byProduct)).Items).Id);
            Assert.Contains(await employee.GetJson<List<ContractHit>>($"/api/search?q={contract.Number}"), h => h.Id == contract.Id);
        }
    }

    [Fact]
    public async Task Partner_sees_its_application_and_contract_with_the_client_document_masked_and_no_payments()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var partner = await api.CreateClientAsync("agent.partner");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var officer = await api.CreateClientAsync("compliance");
        using var region = await api.CreateClientAsync("minsk.region.head");

        // The agent brings an individual client and makes the application; the branch approves and concludes.
        var person = PartyVisibilityTests.NewPerson(out _);
        var client = await partner.PostJson("/api/parties", person).Read<JsonObject>();
        var clientId = (long)client["id"]!;
        var created = await partner.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, setup.Document() with { Client = new ClientRef(clientId) }))
            .Read<ApplicationDto>();
        (await manager.PostJson($"/api/applications/{created.Id}/submit", new StatusActionRequest(null))).EnsureSuccessStatusCode();
        (await region.PostJson($"/api/applications/{created.Id}/approve", new StatusActionRequest(null))).EnsureSuccessStatusCode();
        (await officer.PostJson($"/api/parties/{clientId}/compliance", new DecideComplianceRequest(Parties.Domain.ComplianceStatus.Approved, null)))
            .EnsureSuccessStatusCode();
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(created.Id, null)).Read<ContractDto>();

        var application = await partner.GetJson<ApplicationDto>($"/api/applications/{created.Id}");
        var card = await partner.GetJson<JsonObject>($"/api/contracts/{contract.Id}");
        var register = await Eventually.Async(() => SearchAsync(partner, new ContractSearchRequest(ProductIds: [setup.ProductId])), r => r.Total == 1);
        var document = Assert.IsType<string>(person.Person!.DocumentNumber);

        Assert.Equal(ApplicationStatus.Contracted, (await Eventually.Async(() => partner.GetJson<ApplicationDto>($"/api/applications/{created.Id}"), a => a.Status == ApplicationStatus.Contracted)).Status);
        Assert.Equal(created.Number, application.Number);
        Assert.Equal(contract.Id, Assert.Single(register.Items).Id);
        Assert.Equal($"{document[..2]} *****{document[^2..]}", (string?)card["snapshot"]!["client"]!["party"]!["person"]!["documentNumber"]);
        Assert.DoesNotContain(document, card.ToJsonString(), StringComparison.Ordinal);

        // No payments at all: the account, the payments register, the overdue filter and the journal are closed.
        foreach (var url in new[] { $"/api/billing/contracts/{contract.Id}", "/api/payments", "/api/billing/accounts?q=a", $"/api/contracts/{contract.Id}/audit", "/api/audit" })
        {
            var response = await partner.GetAsync(url, TestContext.Current.CancellationToken);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{url}: {response.StatusCode}");
        }

        var overdue = await partner.PostJson("/api/search/contracts", new ContractSearchRequest(Overdue: true));
        Assert.Equal(HttpStatusCode.Forbidden, overdue.StatusCode);
    }

    private static Task<SearchPage> SearchAsync(HttpClient client, ContractSearchRequest request) =>
        client.PostJson("/api/search/contracts", request).Read<SearchPage>();
}
