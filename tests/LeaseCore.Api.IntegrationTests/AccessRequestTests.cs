using System.Net;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// ORG-22: an employee of gomel1 asks for access to minsk1; a manager of another unit cannot decide, the head of minsk
/// (a unit role, not a realm role) approves and the requester sees the minsk1 client. The requester cancels a request
/// of their own and never approves one (ORG-21); the reference-data administrator rejects with a reason.
/// </summary>
public sealed class AccessRequestTests(ApiFixture api)
{
    [Fact]
    public async Task The_head_of_a_unit_approves_access_to_it_and_the_requester_sees_its_records()
    {
        var ct = TestContext.Current.CancellationToken;
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var minsk = units.Single(u => u.Code == "minsk");
        var minsk1 = units.Single(u => u.Code == "minsk1");
        var gomel1 = units.Single(u => u.Code == "gomel1");
        var (requesterLogin, _) = await HireAsync(hq, gomel1, ["deal-manager"]);
        var (chiefLogin, chief) = await HireAsync(hq, units.Single(u => u.Code == "hq"), []);
        (await hq.PostJson($"/api/employees/{chief.Id}/unit-roles", new AssignUnitRoleRequest(minsk.Id, UnitRoleKind.Head))).EnsureSuccessStatusCode();

        using var branchManager = await api.CreateClientAsync("minsk1.manager");
        var party = await branchManager.PostJson("/api/parties", PartyVisibilityTests.NewPerson(out _)).Read<PartyDto>();
        using var requester = await api.CreateClientAsync(requesterLogin);
        using var head = await api.CreateClientAsync(chiefLogin);
        using var gomel = await api.CreateClientAsync("gomel1.manager");

        // The head holds no realm role: the unit role alone opens the staff pages.
        var me = await Eventually.Async(() => head.GetJson<CurrentUserDto>("/api/me"), m => m.Roles.Contains("unit-head"));
        Assert.Equal(["unit-head"], me.Roles);

        var ownUnit = await requester.PostJson("/api/access-requests", new AskUnitAccessRequest(gomel1.Id, api.Clock.Today.AddDays(7), "Своё"));
        var asked = await requester.PostJson("/api/access-requests", new AskUnitAccessRequest(minsk1.Id, api.Clock.Today.AddDays(7), "Замещение на время отпуска"))
            .Read<UnitAccessRequestDto>();
        var twice = await requester.PostJson("/api/access-requests", new AskUnitAccessRequest(minsk1.Id, api.Clock.Today.AddDays(3), "Ещё раз"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ownUnit.StatusCode);
        Assert.Equal(UnitAccessRequestState.Pending, asked.State);
        Assert.Equal([AccessRequestAction.Cancel], asked.Actions);
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await requester.GetAsync($"/api/parties/{party.Id}", ct)).StatusCode);

        // A manager of gomel1 decides nothing; the head of minsk sees it with both steps.
        var other = await gomel.GetJson<AccessRequestsDto>("/api/access-requests");
        Assert.False(other.Approves);
        Assert.Equal(HttpStatusCode.NotFound, (await gomel.PostJson($"/api/access-requests/{asked.Id}/approve", new { })).StatusCode);
        var incoming = await Eventually.Async(() => head.GetJson<AccessRequestsDto>("/api/access-requests"), d => d.Incoming.Any(r => r.Id == asked.Id));
        Assert.True(incoming.Approves);
        Assert.Equal([AccessRequestAction.Approve, AccessRequestAction.Reject], incoming.Incoming.Single(r => r.Id == asked.Id).Actions);

        var approved = await head.PostJson($"/api/access-requests/{asked.Id}/approve", new { }).Read<UnitAccessRequestDto>();
        Assert.Equal(UnitAccessRequestState.Approved, approved.State);
        Assert.Empty(approved.Actions);
        var opened = await Eventually.Async(() => requester.GetAsync($"/api/parties/{party.Id}", ct), r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await head.PostJson($"/api/access-requests/{asked.Id}/approve", new { })).StatusCode);
    }

    [Fact]
    public async Task The_requester_cancels_and_never_approves_and_a_rejection_needs_a_reason()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var gomel1 = units.Single(u => u.Code == "gomel1");
        var minsk = units.Single(u => u.Code == "minsk");
        var (login, employee) = await HireAsync(hq, gomel1, ["deal-manager"]);
        using var requester = await api.CreateClientAsync(login);

        var cancelled = await requester.PostJson("/api/access-requests", new AskUnitAccessRequest(minsk.Id, api.Clock.Today.AddDays(5), "Аудит"))
            .Read<UnitAccessRequestDto>();
        cancelled = await requester.PostJson($"/api/access-requests/{cancelled.Id}/cancel", new { }).Read<UnitAccessRequestDto>();
        Assert.Equal(UnitAccessRequestState.Cancelled, cancelled.State);

        // The requester heads the unit they ask for: still not their own approval (ORG-21).
        (await hq.PostJson($"/api/employees/{employee.Id}/unit-roles", new AssignUnitRoleRequest(minsk.Id, UnitRoleKind.Head))).EnsureSuccessStatusCode();
        var asked = await requester.PostJson("/api/access-requests", new AskUnitAccessRequest(minsk.Id, api.Clock.Today.AddDays(5), "Аудит"))
            .Read<UnitAccessRequestDto>();
        var own = await Eventually.Async(() => requester.GetJson<AccessRequestsDto>("/api/access-requests"), d => d.Incoming.Any(r => r.Id == asked.Id));
        Assert.Equal([AccessRequestAction.Reject, AccessRequestAction.Cancel], own.Incoming.Single(r => r.Id == asked.Id).Actions);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.PostJson($"/api/access-requests/{asked.Id}/approve", new { })).StatusCode);

        var noReason = await hq.PostJson($"/api/access-requests/{asked.Id}/reject", new DecideAccessRequest(" "));
        var rejected = await hq.PostJson($"/api/access-requests/{asked.Id}/reject", new DecideAccessRequest("Аудит проводит другая группа"))
            .Read<UnitAccessRequestDto>();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noReason.StatusCode);
        Assert.Equal((UnitAccessRequestState.Rejected, "Аудит проводит другая группа"), (rejected.State, rejected.Comment));
        var mine = await requester.GetJson<AccessRequestsDto>("/api/access-requests");
        Assert.Equal([UnitAccessRequestState.Rejected, UnitAccessRequestState.Cancelled], mine.Mine.Select(r => r.State));
    }

    private async Task<(string Login, EmployeeDto Employee)> HireAsync(HttpClient hq, OrgUnitDto unit, string[] roles)
    {
        var login = "q" + TestJson.Unique(10);
        var employee = await hq.PostJson("/api/employees", new
        {
            Person = PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = "Q" + TestJson.Unique(8),
            Position = "Менеджер",
            UnitId = unit.Id,
            From = new DateOnly(2025, 1, 1),
            NewAccount = new NewAccountRequest(login, null, roles),
        }).Read<EmployeeDto>();
        await api.ActivateAccountAsync(employee.AccountSubject!);
        return (login, employee);
    }

    private sealed record CurrentUserDto(string? Subject, string? UserName, string? PartyId, string[] Roles);
}
