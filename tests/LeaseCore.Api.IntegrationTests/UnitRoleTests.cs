using System.Net;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// ORG-19: a role held in a unit instead of the whole company. An employee of minsk without realm roles becomes a deal
/// manager of minsk1: they pass the policy, change the clients of minsk1 and below, but not those of minsk, which they
/// see as its member; revoking the role takes the policy away again.
/// </summary>
public sealed class UnitRoleTests(ApiFixture api)
{
    [Fact]
    public async Task A_role_held_in_a_unit_changes_its_records_and_no_others()
    {
        var ct = TestContext.Current.CancellationToken;
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var minsk = units.Single(u => u.Code == "minsk");
        var minsk1 = units.Single(u => u.Code == "minsk1");
        var login = "r" + TestJson.Unique(10);
        var employee = await hq.PostJson("/api/employees", new
        {
            Person = PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = "R" + TestJson.Unique(8),
            Position = "Менеджер филиала",
            UnitId = minsk.Id,
            From = new DateOnly(2025, 1, 1),
            NewAccount = new NewAccountRequest(login, null, []),
        }).Read<EmployeeDto>();
        await api.ActivateAccountAsync(employee.AccountSubject!);

        using var branchManager = await api.CreateClientAsync("minsk1.manager");
        using var head = await api.CreateClientAsync("minsk.region.head");
        var branchClient = PartyVisibilityTests.NewPerson(out _);
        var branchParty = await branchManager.PostJson("/api/parties", branchClient).Read<PartyDto>();
        var regionClient = PartyVisibilityTests.NewPerson(out _);
        var regionParty = await head.PostJson("/api/parties", regionClient).Read<PartyDto>();
        using var user = await api.CreateClientAsync(login);

        // No role yet: not even the register.
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/parties", ct)).StatusCode);

        var role = await hq.PostJson($"/api/employees/{employee.Id}/unit-roles", new AssignUnitRoleRequest(minsk1.Id, UnitRoleKind.DealManager))
            .Read<EmployeeUnitRoleDto>();
        var again = await hq.PostJson($"/api/employees/{employee.Id}/unit-roles", new AssignUnitRoleRequest(minsk1.Id, UnitRoleKind.DealManager));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var me = await Eventually.Async(() => user.GetJson<CurrentUserDto>("/api/me"), m => m.Roles.Contains("deal-manager"));
        Assert.Equal(["deal-manager", "pii.read"], me.Roles);

        // minsk1 is theirs to change; minsk, which they see as its member, is not. ORG-20: the card offers editing accordingly.
        Assert.Equal([PartyAction.Edit], (await user.GetJson<PartyDto>($"/api/parties/{branchParty.Id}")).Actions);
        Assert.Empty((await user.GetJson<PartyDto>($"/api/parties/{regionParty.Id}")).Actions);
        var edited = await user.PutJson($"/api/parties/{branchParty.Id}", branchClient with { Contacts = [new Contact(ContactKind.Phone, "+375297654321")] });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync($"/api/parties/{regionParty.Id}", ct)).StatusCode);
        var refused = await user.PutJson($"/api/parties/{regionParty.Id}", regionClient with { Contacts = [new Contact(ContactKind.Phone, "+375297654321")] });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        // A new client would belong to their own unit, minsk, where the role does not hold.
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostJson("/api/parties", PartyVisibilityTests.NewPerson(out _))).StatusCode);

        var access = await hq.GetJson<EmployeeAccessDto>($"/api/employees/{employee.Id}/access");
        Assert.Equal(minsk1.Id, Assert.Single(access.Roles).UnitId);

        (await hq.PostJson($"/api/employees/{employee.Id}/unit-roles/{role.Id}/revoke", new { })).EnsureSuccessStatusCode();
        var gone = await Eventually.Async(() => user.GetJson<CurrentUserDto>("/api/me"), m => m.Roles.Length == 0);
        Assert.Empty(gone.Roles);
    }

    private sealed record CurrentUserDto(string? Subject, string? UserName, string? PartyId, string[] Roles);
}
