using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LeaseCore.Api.Endpoints;
using LeaseCore.Api.IntegrationTests.E2E;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Parties.Endpoints;
using LeaseCore.SharedKernel.Security;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// Lida, the company no other test works in: who may enter it, and its status and plan (docs/multitenancy.md, «Доступ»,
/// «Статус компании», «Платные функции»), what the API answers in each status and without a paid function. The tests
/// change lida's state and put it back; the tests of one class run one after another.
/// </summary>
public sealed partial class TenantStatusTests(ApiFixture api, Browser browser)
{
    private TenantCatalog Catalog => api.Factory.Services.GetRequiredService<TenantCatalog>();

    [Fact]
    public async Task The_company_of_the_address_is_known_before_the_sign_in()
    {
        using var anonymous = await api.CreateClientAsync(tenantId: ApiFixture.LidaTenant);
        using var state = Set(new TenantState(TenantStatus.Disabled, "Счёт за сентябрь не оплачен", DataKeptUntil: new DateOnly(2027, 1, 6)));

        var tenant = await anonymous.GetJson<TenantInfo>("/api/tenant");

        Assert.Equal(ApiFixture.LidaTenant, tenant.Id);
        Assert.Equal("Лида Лизинг", tenant.Name);
        Assert.Equal(TenantStatus.Disabled, tenant.Status);
        Assert.Equal("Счёт за сентябрь не оплачен", tenant.Reason);
        Assert.Equal(new DateOnly(2027, 1, 6), tenant.DataKeptUntil);
    }

    [Fact]
    public async Task An_address_of_no_company_is_not_found_before_the_sign_in()
    {
        using var anonymous = await api.CreateClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/tenant");
        request.Headers.Host = "nowhere.localhost";

        var response = await anonymous.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(TenantProblems.NotFound, await Code(response));
    }

    [Theory]
    [InlineData(TenantStatus.Provisioning, HttpStatusCode.ServiceUnavailable, TenantProblems.Provisioning)]
    [InlineData(TenantStatus.Disabled, HttpStatusCode.Forbidden, TenantProblems.Disabled)]
    public async Task A_company_that_is_prepared_or_closed_answers_nothing_but_its_status(TenantStatus status, HttpStatusCode expected, string code)
    {
        using var admin = await api.CreateClientAsync("hq.admin", ApiFixture.LidaTenant);
        using var state = Set(new TenantState(status));

        var me = await admin.GetAsync("/api/me", TestContext.Current.CancellationToken);
        var tenant = await admin.GetJson<TenantInfo>("/api/tenant");

        Assert.Equal(expected, me.StatusCode);
        Assert.Equal(code, await Code(me));
        Assert.Equal(status, tenant.Status);
    }

    [Fact]
    public async Task A_suspended_company_reads_but_does_not_write()
    {
        using var admin = await api.CreateClientAsync("hq.admin", ApiFixture.LidaTenant);
        using var state = Set(new TenantState(TenantStatus.Suspended, "Счёт за сентябрь не оплачен"));

        var me = await admin.GetJson<CurrentUser>("/api/me");
        var units = await admin.GetJson<List<OrgUnitDto>>("/api/org-units");
        var create = await admin.PostJson("/api/org-units", new CreateOrgUnitRequest(units[0].Id, "LIDA-RO", "Только просмотр", api.Clock.Today));

        Assert.True(me.ReadOnly);
        Assert.NotEmpty(units);
        Assert.Equal((HttpStatusCode)423, create.StatusCode);
        Assert.Equal(TenantProblems.ReadOnly, await Code(create));
    }

    [Fact]
    public async Task A_company_in_grace_works_as_usual()
    {
        using var admin = await api.CreateClientAsync("hq.admin", ApiFixture.LidaTenant);
        using var state = Set(new TenantState(TenantStatus.Grace));

        var me = await admin.GetJson<CurrentUser>("/api/me");

        Assert.False(me.ReadOnly);
        Assert.Contains(Permissions.ReferenceWrite, me.Permissions);
    }

    [Fact]
    public async Task A_paid_function_outside_the_plan_is_closed()
    {
        using var admin = await api.CreateClientAsync("hq.admin", ApiFixture.LidaTenant);
        using var state = Set(new TenantState(TenantStatus.Active, Features: new HashSet<string>([Features.Branding])));

        var me = await admin.GetJson<CurrentUser>("/api/me");
        var units = await admin.GetJson<List<OrgUnitDto>>("/api/org-units");
        var create = await admin.PostJson("/api/org-units", new CreateOrgUnitRequest(units[0].Id, "LIDA-NEW", "Новое подразделение", api.Clock.Today));
        var letters = await admin.GetAsync("/api/informing/letters", TestContext.Current.CancellationToken);

        Assert.Equal([Features.Branding], me.Features);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(TenantProblems.FeatureNotInPlan, await Code(create));
        Assert.Equal(HttpStatusCode.Forbidden, letters.StatusCode);
        Assert.Equal(TenantProblems.FeatureNotInPlan, await Code(letters));
    }

    [Fact]
    public async Task Every_function_is_open_in_a_plan_that_has_it()
    {
        using var admin = await api.CreateClientAsync("hq.admin", ApiFixture.LidaTenant);

        var me = await admin.GetJson<CurrentUser>("/api/me");
        var letters = await admin.GetAsync("/api/informing/letters", TestContext.Current.CancellationToken);

        Assert.Equal(Features.All, me.Features);
        Assert.Equal(HttpStatusCode.OK, letters.StatusCode);
    }

    [Fact]
    public async Task A_caller_outside_the_company_is_refused_and_logged()
    {
        using var owner = await api.CreateClientAsync("product.owner", ApiFixture.LidaTenant);

        var response = await owner.GetAsync("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(TenantProblems.Forbidden, await Code(response));
        Assert.Contains(api.SecurityLog.Records, r => r.EventId == 1004 && Equals(r.Properties["Reason"], "not a member of tenant lida"));
    }

    [Fact]
    public async Task The_host_names_the_company()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        using var owner = await api.CreateClientAsync("product.owner");
        using var adminRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        adminRequest.Headers.Host = "lida.localhost";
        using var ownerRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        ownerRequest.Headers.Host = "lida.localhost";

        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(adminRequest, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.SendAsync(ownerRequest, TestContext.Current.CancellationToken)).StatusCode);
    }

    private IDisposable Set(TenantState state)
    {
        var before = Catalog.StateOf(Catalog.Find(ApiFixture.LidaTenant)!);
        Catalog.SetState(ApiFixture.LidaTenant, state);
        return new Restore(() => Catalog.SetState(ApiFixture.LidaTenant, before));
    }

    private static async Task<string?> Code(HttpResponseMessage response) =>
        (string?)(await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!["code"];

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}
