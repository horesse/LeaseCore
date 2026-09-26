using System.Net;
using LeaseCore.DemoSeed;
using LeaseCore.Infrastructure.Auditing;
using ContractPage = LeaseCore.Contracts.Endpoints.PagedResult<LeaseCore.Contracts.Endpoints.ContractListItem>;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Day 13 demo seed: it fills the stand through the API as the scenario users would, and only once.</summary>
public sealed class DemoSeedTests(ApiFixture api)
{
    [Fact]
    public async Task Demo_seed_fills_the_stand_once_with_contracts_in_both_branches()
    {
        var seeder = new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null);

        var first = await seeder.RunAsync(TestContext.Current.CancellationToken);
        var second = await seeder.RunAsync(TestContext.Current.CancellationToken);

        using var minsk = await api.CreateClientAsync("minsk1.manager");
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        using var partner = await api.CreateClientAsync("agent.partner");
        var mine = await minsk.GetJson<ContractPage>("/api/contracts?number=AGRO-");
        var theirs = await gomel.GetJson<ContractPage>("/api/contracts?number=AGRO-");
        var alfa = Assert.Single(mine.Items);
        var history = await minsk.GetJson<List<AuditEntryDto>>($"/api/contracts/{alfa.Id}/audit");

        Assert.True(first);
        Assert.False(second);
        Assert.Contains("Альфа Агро", alfa.ClientName, StringComparison.Ordinal);
        Assert.Contains("Гомельагро", Assert.Single(theirs.Items).ClientName, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await partner.GetAsync($"/api/contracts/{alfa.Id}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Contains(history, e => e.Entity == "contracts.Contract" && e.UserName == "Менеджер Минск-1");
    }
}
