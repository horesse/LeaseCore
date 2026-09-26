using System.Net;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Search.Endpoints;
using LeaseCore.Search.Index;
using SearchPage = LeaseCore.Search.Endpoints.PagedResult<LeaseCore.Search.Endpoints.ContractHit>;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>SRC-1, SRC-2, SRC-3 and ORG-6: the contract register in Elasticsearch, fed through the outbox.</summary>
public sealed class SearchTests(ApiFixture api)
{
    [Fact]
    public async Task Concluded_contract_is_found_by_characteristics_number_and_client()
    {
        var (setup, contract, manager) = await ConcludeAsync();
        using var _ = manager;
        var mine = new ContractSearchRequest(ProductIds: [setup.ProductId]);

        var all = await Eventually.Async(() => SearchAsync(manager, mine), r => r.Total == 1);
        var green = await SearchAsync(manager, mine with { Characteristics = [new(setup.Color, FilterOperator.In, Values: ["green", "red"])] });
        var red = await SearchAsync(manager, mine with { Characteristics = [new(setup.Color, FilterOperator.Equals, "red")] });
        var old = await SearchAsync(manager, mine with { Characteristics = [new(setup.Age, FilterOperator.Range, From: "5")] });
        var ancient = await SearchAsync(manager, mine with { Characteristics = [new(setup.Age, FilterOperator.Range, From: "10", To: "20")] });
        var byNumber = await manager.GetJson<List<ContractHit>>($"/api/search?q={contract.Number[^6..]}&pageSize=50");
        var byUnp = await SearchAsync(manager, new ContractSearchRequest(Q: setup.Client.Unp));

        Assert.Equal(contract.Number, Assert.Single(all.Items).Number);
        Assert.Single(green.Items);
        Assert.Empty(red.Items);
        Assert.Single(old.Items);
        Assert.Empty(ancient.Items);
        Assert.Contains(byNumber, h => h.Id == contract.Id);
        Assert.Equal(contract.Id, Assert.Single(byUnp.Items).Id);
    }

    [Fact]
    public async Task Register_follows_the_status_and_hides_other_branches()
    {
        var (setup, contract, manager) = await ConcludeAsync();
        using var _ = manager;
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        using var region = await api.CreateClientAsync("minsk.region.head");
        var mine = new ContractSearchRequest(ProductIds: [setup.ProductId]);
        await Eventually.Async(() => SearchAsync(manager, mine), r => r.Total == 1);

        (await manager.PostJson($"/api/contracts/{contract.Id}/activate", new ContractActionRequest(null, null))).EnsureSuccessStatusCode();
        var active = await Eventually.Async(() => SearchAsync(manager, mine with { Statuses = ["Active"] }), r => r.Total == 1);

        // ORG-6: the path filter is added to every query, whatever the request asks.
        Assert.Equal(contract.Id, Assert.Single(active.Items).Id);
        Assert.Empty((await SearchAsync(gomel, mine)).Items);
        Assert.Empty(await gomel.GetJson<List<ContractHit>>($"/api/search?q={contract.Number}"));
        Assert.Single((await SearchAsync(region, mine)).Items);
    }

    [Fact]
    public async Task Filter_operator_must_fit_the_characteristic_type()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");

        var wrong = await manager.PostJson("/api/search/contracts",
            new ContractSearchRequest(Characteristics: [new(setup.Color, FilterOperator.Range, From: "1")]));
        var unknown = await manager.PostJson("/api/search/contracts",
            new ContractSearchRequest(Characteristics: [new("no_such_characteristic", FilterOperator.Equals, "1")]));
        var characteristics = await manager.GetJson<List<SearchableCharacteristic>>("/api/search/characteristics");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        Assert.Contains(characteristics, c => c.Code == setup.Age && c.Operators.Contains(FilterOperator.Range));
    }

    private static Task<SearchPage> SearchAsync(HttpClient client, ContractSearchRequest request) =>
        client.PostJson("/api/search/contracts", request).Read<SearchPage>();

    private async Task<(ApplicationCatalog Setup, ContractDto Contract, HttpClient Manager)> ConcludeAsync()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        var manager = await api.CreateClientAsync("minsk1.manager");
        return (setup, await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>(), manager);
    }
}
