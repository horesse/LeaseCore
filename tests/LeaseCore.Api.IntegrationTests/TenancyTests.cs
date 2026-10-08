using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// Multi-tenancy (docs/multitenancy.md): every company works in a database of its own, the host (here the X-Tenant header)
/// picks it, and the token's organizations decide who may enter.
/// </summary>
public sealed class TenancyTests(ApiFixture api)
{
    [Fact]
    public async Task What_one_company_writes_the_other_does_not_see()
    {
        var neman = await ApplicationCatalog.ArrangeAsync(api, tenant: ApiFixture.NemanTenant);
        using var nemanManager = await api.CreateClientAsync("minsk1.manager", ApiFixture.NemanTenant);
        using var demoManager = await api.CreateClientAsync("minsk1.manager");
        using var nemanAdmin = await api.CreateClientAsync("hq.admin", ApiFixture.NemanTenant);
        using var demoAdmin = await api.CreateClientAsync("hq.admin");

        // EF (Reference, Parties) and the event-sourced applications (Origination, Marten). The ids are each database's
        // own and may repeat, so what is compared is the unique names.
        var application = await nemanManager.PostJson("/api/applications", new CreateApplicationRequest(neman.ProductId, neman.Document()))
            .Read<ApplicationDto>();
        var search = Uri.EscapeDataString(neman.Client.DisplayName);

        Assert.Contains(await nemanAdmin.GetJson<List<DictionaryDto>>("/api/dictionaries"), d => d.Code == neman.ColorDictionary);
        Assert.DoesNotContain(await demoAdmin.GetJson<List<DictionaryDto>>("/api/dictionaries"), d => d.Code == neman.ColorDictionary);
        Assert.Single((await nemanManager.GetJson<PartyPage>($"/api/parties?search={search}")).Items);
        Assert.Empty((await demoManager.GetJson<PartyPage>($"/api/parties?search={search}")).Items);
        Assert.Contains(
            (await nemanManager.GetJson<LeaseCore.Origination.Endpoints.PagedResult<ApplicationListItem>>($"/api/applications?number={application.Number}")).Items,
            a => a.ProductName == neman.ProductName);
        Assert.DoesNotContain(
            (await demoManager.GetJson<LeaseCore.Origination.Endpoints.PagedResult<ApplicationListItem>>($"/api/applications?number={application.Number}")).Items,
            a => a.ProductName == neman.ProductName);
    }

    [Fact]
    public async Task A_caller_outside_the_company_is_refused_and_logged()
    {
        using var owner = await api.CreateClientAsync("product.owner", ApiFixture.NemanTenant);

        var response = await owner.GetAsync("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(TenantProblems.Forbidden, (string?)(await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!["code"]);
        Assert.Contains(api.SecurityLog.Records, r => r.EventId == 1004 && Equals(r.Properties["Reason"], "not a member of tenant neman"));
    }

    [Fact]
    public async Task A_host_of_no_company_is_not_found()
    {
        using var client = await api.CreateClientAsync("hq.admin");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Host = "nowhere.localhost";

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(TenantProblems.NotFound, (string?)(await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!["code"]);
    }

    [Fact]
    public async Task The_host_names_the_company()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        using var owner = await api.CreateClientAsync("product.owner");
        using var nemanRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        nemanRequest.Headers.Host = "neman.localhost";
        using var ownerRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        ownerRequest.Headers.Host = "neman.localhost";

        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(nemanRequest, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.SendAsync(ownerRequest, TestContext.Current.CancellationToken)).StatusCode);
    }
}
