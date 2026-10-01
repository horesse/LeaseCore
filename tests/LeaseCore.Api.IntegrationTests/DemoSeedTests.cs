using System.Net;
using LeaseCore.Contracts.Payments;
using LeaseCore.DemoSeed;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Products.Endpoints;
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
        var gomelPayment = await gomel.GetJson<ContractPaymentMethods>($"/api/contracts/{theirs.Items[0].Id}/payment-methods");

        Assert.True(first);
        Assert.False(second);
        Assert.Contains("Альфа Агро", alfa.ClientName, StringComparison.Ordinal);
        Assert.Contains("Гомельагро", Assert.Single(theirs.Items).ClientName, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await partner.GetAsync($"/api/contracts/{alfa.Id}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Contains(history, e => e.Entity == "contracts.Contract" && e.UserName == "Менеджер Минск-1");
        // ORG-16: Гомель-1 has no settings of its own and takes the region's.
        Assert.Equal(("Гомельский регион", 3), (gomelPayment.SourceUnitName, gomelPayment.Methods.Count(m => m.Excluded is null)));
    }

    [Fact]
    public async Task Demo_seed_adds_the_formula_products_with_versions_and_a_contract_each()
    {
        await new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null).RunAsync(TestContext.Current.CancellationToken);

        using var admin = await api.CreateClientAsync("hq.admin");
        using var minsk = await api.CreateClientAsync("minsk1.manager");
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        var products = await admin.GetJson<List<ProductDto>>("/api/products");
        var auto = products.Single(p => p.Code == DemoSeeder.AutoProductCode);
        var versions = await admin.GetJson<List<ProductVersionDto>>($"/api/products/{auto.Id}/versions");
        var cars = await minsk.GetJson<ContractPage>("/api/contracts?number=AUTO-");
        var trucks = await minsk.GetJson<ContractPage>("/api/contracts?number=TRK-");
        var equipment = await gomel.GetJson<ContractPage>("/api/contracts?number=EQ-");

        Assert.All(DemoSeeder.ProductCodes, code => Assert.Contains(products, p => p.Code == code));
        Assert.Equal(2, auto.ActiveVersion);
        Assert.Equal(3, versions.Count);
        Assert.Contains("Петрова", Assert.Single(cars.Items).ClientName, StringComparison.Ordinal);
        Assert.Contains("Транзит Логистик", Assert.Single(trucks.Items).ClientName, StringComparison.Ordinal);
        Assert.Contains("Медтехника Гомель", Assert.Single(equipment.Items).ClientName, StringComparison.Ordinal);
    }
}
