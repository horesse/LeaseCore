using System.Net;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Parties.Endpoints;
using Microsoft.Extensions.DependencyInjection;
using static LeaseCore.Infrastructure.Authorization.AccessModel;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// ORG-17, ORG-18: OpenFGA decides what an employee sees and may do. A new employee of gomel1 sees their unit only; a
/// grant opens minsk1 until it is revoked; a dismissal takes every staff permission away although the Keycloak account
/// keeps its roles. The tuples follow the org structure and the reconciliation repairs one that went missing.
/// </summary>
public sealed class UnitAccessTests(ApiFixture api)
{
    [Fact]
    public async Task A_grant_opens_another_unit_until_revoked_and_a_dismissal_closes_everything()
    {
        var ct = TestContext.Current.CancellationToken;
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var gomel1 = units.Single(u => u.Code == "gomel1");
        var minsk1 = units.Single(u => u.Code == "minsk1");
        var login = "t" + TestJson.Unique(10);
        var employee = await hq.PostJson("/api/employees", new
        {
            Person = PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = "T" + TestJson.Unique(8),
            Position = "Менеджер сделки",
            UnitId = gomel1.Id,
            From = new DateOnly(2025, 1, 1),
            NewAccount = new NewAccountRequest(login, null, ["deal-manager"]),
        }).Read<EmployeeDto>();
        await api.ActivateAccountAsync(employee.AccountSubject!);

        using var minsk1Manager = await api.CreateClientAsync("minsk1.manager");
        var party = await minsk1Manager.PostJson("/api/parties", PartyVisibilityTests.NewPerson(out _)).Read<PartyDto>();
        using var standIn = await api.CreateClientAsync(login);

        // Before the grant: gomel1 only, so the minsk1 client is not there.
        var before = await Eventually.Async(() => hq.GetJson<EmployeeAccessDto>($"/api/employees/{employee.Id}/access"), a => a.Sees.Count > 0);
        Assert.Equal([gomel1.Path], before.Sees.Select(u => u.Path));
        Assert.Equal(HttpStatusCode.NotFound, (await standIn.GetAsync($"/api/parties/{party.Id}", ct)).StatusCode);

        var tooLong = await hq.PostJson($"/api/employees/{employee.Id}/access-grants", new GrantUnitAccessRequest(minsk1.Id, api.Clock.Today.AddDays(400), "Замещение"));
        var ownUnit = await hq.PostJson($"/api/employees/{employee.Id}/access-grants", new GrantUnitAccessRequest(gomel1.Id, api.Clock.Today, "Замещение"));
        var grant = await hq.PostJson($"/api/employees/{employee.Id}/access-grants", new GrantUnitAccessRequest(minsk1.Id, api.Clock.Today.AddDays(14), "Замещение на время отпуска"))
            .Read<UnitAccessGrantDto>();
        var again = await hq.PostJson($"/api/employees/{employee.Id}/access-grants", new GrantUnitAccessRequest(minsk1.Id, api.Clock.Today.AddDays(7), "Ещё раз"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ownUnit.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(UnitAccessGrantState.Active, grant.State);

        // With the grant: both subtrees, the minsk1 client opens; a partner-free sibling (minsk) stays closed.
        var granted = await Eventually.Async(() => hq.GetJson<EmployeeAccessDto>($"/api/employees/{employee.Id}/access"), a => a.Sees.Count == 2);
        Assert.Equal(new[] { gomel1.Path, minsk1.Path }.Order(), granted.Sees.Select(u => u.Path).Order());
        var opened = await Eventually.Async(() => standIn.GetAsync($"/api/parties/{party.Id}", ct), r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);

        // Revoked: closed again.
        var revoked = await hq.PostJson($"/api/employees/{employee.Id}/access-grants/{grant.Id}/revoke", new { }).Read<UnitAccessGrantDto>();
        Assert.Equal(UnitAccessGrantState.Revoked, revoked.State);
        var closed = await Eventually.Async(() => standIn.GetAsync($"/api/parties/{party.Id}", ct), r => r.StatusCode == HttpStatusCode.NotFound);
        Assert.Equal(HttpStatusCode.NotFound, closed.StatusCode);

        // Dismissed: the token still says deal-manager, OpenFGA says nothing counts.
        Assert.Contains("deal-manager", (await standIn.GetJson<CurrentUserDto>("/api/me")).Roles);
        (await hq.PostJson($"/api/employees/{employee.Id}/dismiss", new DismissEmployeeRequest(api.Clock.Today))).EnsureSuccessStatusCode();
        var denied = await Eventually.Async(() => standIn.GetAsync("/api/parties", ct), r => r.StatusCode == HttpStatusCode.Forbidden);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Empty((await standIn.GetJson<CurrentUserDto>("/api/me")).Roles);
    }

    [Fact]
    public async Task Tuples_follow_the_tree_and_the_reconciliation_restores_a_lost_one()
    {
        var ct = TestContext.Current.CancellationToken;
        using var hq = await api.CreateClientAsync("hq.admin");
        var minsk = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.Code == "minsk");
        var code = "fga" + TestJson.Unique(6);
        var unit = await hq.PostJson("/api/org-units", new CreateOrgUnitRequest(minsk.Id, code, "Отделение " + code, new DateOnly(2025, 1, 1))).Read<OrgUnitDto>();

        using var tenant = api.InTenant();
        var store = api.Factory.Services.GetRequiredService<AccessStore>();
        var parent = await Eventually.Async(() => store.ReadAsync(null, UnitRelations.Parent, Unit(unit.Id), ct), t => t.Count == 1);
        Assert.Equal(Unit(minsk.Id), Assert.Single(parent).User);

        // Lost: the reconciliation writes it back, and leaves the rest as it is.
        await store.ApplyAsync(new AccessChanges(parent, []), ct);
        Assert.Empty(await store.ReadAsync(null, UnitRelations.Parent, Unit(unit.Id), ct));
        var changed = await api.Factory.Services.GetRequiredService<AccessReconciler>().ReconcileAsync(ct);

        Assert.True(changed >= 1);
        Assert.Equal(Unit(minsk.Id), Assert.Single(await store.ReadAsync(null, UnitRelations.Parent, Unit(unit.Id), ct)).User);
        Assert.Contains(await store.ReadAsync(RoleAssignees("pii.read"), CompanyRelations.PiiReader, Company, ct), t => t.Object == Company);
    }

    [Fact]
    public async Task Policies_and_masking_follow_openfga()
    {
        using var compliance = await api.CreateClientAsync("compliance");
        using var manager = await api.CreateClientAsync("minsk1.manager");

        var me = await compliance.GetJson<CurrentUserDto>("/api/me");
        Assert.Contains("compliance-officer", me.Roles);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/audit", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/employees/accounts?login=hq.admin", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostJson("/api/org-units", new CreateOrgUnitRequest(null, "x", "x", new DateOnly(2025, 1, 1)))).StatusCode);
    }

    private sealed record CurrentUserDto(string? Subject, string? UserName, string? PartyId, string[] Roles);
}
