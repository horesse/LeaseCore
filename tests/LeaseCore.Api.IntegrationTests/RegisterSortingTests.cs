using System.Net;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using OriginationPage = LeaseCore.Origination.Endpoints.PagedResult<LeaseCore.Origination.Endpoints.ApplicationListItem>;
using PartyPage = LeaseCore.Parties.Endpoints.PagedResult<LeaseCore.Parties.Endpoints.PartyListItem>;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>SRC-1: the parties and applications registers sort by their columns on the server.</summary>
public sealed class RegisterSortingTests(ApiFixture api)
{
    [Fact]
    public async Task Parties_sort_by_name_either_way_and_an_unknown_column_is_refused()
    {
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var tag = $"Сорт {TestJson.Unique(6)}";
        foreach (var letter in new[] { "Б", "В", "А" })
        {
            (await manager.PostJson("/api/parties", new SavePartyRequest(
                PartyKind.Organization, null, new OrganizationDto($"{tag} {letter}", "ooo", null), TestJson.Unique(9), [new PartyRole(PartyRoleKind.Client)], [], [], [])))
                .EnsureSuccessStatusCode();
        }

        var byName = await manager.GetJson<PartyPage>($"/api/parties?search={Uri.EscapeDataString(tag)}");
        var descending = await manager.GetJson<PartyPage>($"/api/parties?search={Uri.EscapeDataString(tag)}&sort=name&desc=true");
        var unknown = await manager.GetAsync("/api/parties?sort=compliance", TestContext.Current.CancellationToken);

        Assert.Equal([$"{tag} А", $"{tag} Б", $"{tag} В"], byName.Items.Select(p => p.DisplayName));
        Assert.Equal([$"{tag} В", $"{tag} Б", $"{tag} А"], descending.Items.Select(p => p.DisplayName));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
    }

    [Fact]
    public async Task Applications_sort_by_cost_either_way()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");

        var descending = await manager.GetJson<OriginationPage>("/api/applications?sort=cost&pageSize=200");
        var ascending = await manager.GetJson<OriginationPage>("/api/applications?sort=cost&desc=false&pageSize=200");
        var unknown = await manager.GetAsync("/api/applications?sort=owner", TestContext.Current.CancellationToken);

        // Drafts without a cost yet go where PostgreSQL puts nulls; the costs themselves are in order.
        var costs = (OriginationPage page) => page.Items.Where(a => a.TotalCost is not null).Select(a => a.TotalCost!.Value).ToList();
        Assert.NotEmpty(costs(descending));
        Assert.Equal(costs(descending).OrderDescending(), costs(descending));
        Assert.Equal(costs(ascending).Order(), costs(ascending));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
    }
}
