using System.Net;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Parties.Endpoints.Access;
using LeaseCore.SharedKernel.Security;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// Design A5–A9 (ORG-17, ORG-19, ORG-22): roles of the constructor and their assignments. A new employee of minsk holds
/// only the base role; «Менеджер по сделкам» assigned on minsk1 lets them change the clients of minsk1 and no others;
/// closing it takes it away. A request of access, approved, is an assignment with an end; the requester never approves
/// it (ORG-21). An edit of a role holds for its holders at once.
/// </summary>
public sealed class AccessAdministrationTests(ApiFixture api)
{
    [Fact]
    public async Task A_role_assigned_in_a_unit_changes_its_records_and_no_others()
    {
        var ct = TestContext.Current.CancellationToken;
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var minsk = units.Single(u => u.Code == "minsk");
        var minsk1 = units.Single(u => u.Code == "minsk1");
        var roles = await hq.GetJson<List<AccessRoleRow>>("/api/access/roles");
        var manager = roles.Single(r => r.Code == "deal-manager");
        var (login, employee) = await HireAsync(hq, minsk);

        using var branchManager = await api.CreateClientAsync("minsk1.manager");
        using var head = await api.CreateClientAsync("minsk.region.head");
        var branchClient = PartyVisibilityTests.NewPerson(out _);
        var branchParty = await branchManager.PostJson("/api/parties", branchClient).Read<PartyDto>();
        var regionClient = PartyVisibilityTests.NewPerson(out _);
        var regionParty = await head.PostJson("/api/parties", regionClient).Read<PartyDto>();
        using var user = await api.CreateClientAsync(login);

        // The base role: they read their unit, and change nothing.
        var me = await Eventually.Async(() => user.GetJson<CurrentUserDto>("/api/me"), m => m.Permissions.Contains(Permissions.PartyRead));
        Assert.Equal(Permissions.Reads.Order(), me.Permissions.Order());
        Assert.Empty((await user.GetJson<PartyActions>($"/api/parties/{branchParty.Id}")).Actions);

        var assigned = await hq.PostJson(
                "/api/access/assignments",
                new AssignRoleRequest(employee.Id, manager.Id, minsk1.Id, true, api.Clock.Today, null, "Приказ 14-к"))
            .Read<AssignmentRow>();
        Assert.Equal(AssignmentState.Active, assigned.State);
        var again = await hq.PostJson(
            "/api/access/assignments", new AssignRoleRequest(employee.Id, manager.Id, minsk1.Id, true, api.Clock.Today, null, "Ещё раз"));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        await Eventually.Async(() => user.GetJson<CurrentUserDto>("/api/me"), m => m.Permissions.Contains(Permissions.PartyWrite));

        // minsk1 is theirs to change; minsk, which they see by the base role, is not. ORG-20: the card offers editing accordingly.
        Assert.Equal([PartyAction.Edit], (await user.GetJson<PartyActions>($"/api/parties/{branchParty.Id}")).Actions);
        Assert.Empty((await user.GetJson<PartyActions>($"/api/parties/{regionParty.Id}")).Actions);
        var edited = await user.PutJson($"/api/parties/{branchParty.Id}", branchClient with { Contacts = [new Contact(ContactKind.Phone, "+375297654321")] });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        var refused = await user.PutJson($"/api/parties/{regionParty.Id}", regionClient with { Contacts = [new Contact(ContactKind.Phone, "+375297654321")] });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        var access = await hq.GetJson<EmployeeAccessDto>($"/api/employees/{employee.Id}/access");
        Assert.Equal(["Базовый доступ", "Менеджер по сделкам"], access.Assignments.Select(a => a.RoleName));

        (await hq.PostJson($"/api/access/assignments/{assigned.Id}/close", new { })).EnsureSuccessStatusCode();
        var gone = await Eventually.Async(() => user.GetJson<CurrentUserDto>("/api/me"), m => !m.Permissions.Contains(Permissions.PartyWrite));
        Assert.DoesNotContain(Permissions.PartyWrite, gone.Permissions);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutJson($"/api/parties/{branchParty.Id}", branchClient)).StatusCode);
        var closed = await hq.GetJson<AssignmentPage>($"/api/access/assignments?tab=Closed&employeeId={employee.Id}");
        Assert.Equal(assigned.Id, Assert.Single(closed.Items).Id);
    }

    [Fact]
    public async Task An_approved_request_is_an_assignment_with_an_end()
    {
        var ct = TestContext.Current.CancellationToken;
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var minsk1 = units.Single(u => u.Code == "minsk1");
        var gomel1 = units.Single(u => u.Code == "gomel1");
        var observer = (await hq.GetJson<List<AccessRoleRow>>("/api/access/roles")).Single(r => r.Code == "observer");
        Assert.DoesNotContain(await hq.GetJson<List<RequestableRoleDto>>("/api/access/requestable-roles"), r => r.Name == "Администратор доступа");
        var (login, employee) = await HireAsync(hq, gomel1);

        using var branchManager = await api.CreateClientAsync("minsk1.manager");
        var party = await branchManager.PostJson("/api/parties", PartyVisibilityTests.NewPerson(out _)).Read<PartyDto>();
        using var requester = await api.CreateClientAsync(login);
        using var gomel = await api.CreateClientAsync("gomel1.manager");

        var ownUnit = await requester.PostJson("/api/access/requests", new AskAccessRequest(gomel1.Id, observer.Id, api.Clock.Today.AddDays(7), "Своё"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ownUnit.StatusCode);
        var tooLong = await requester.PostJson("/api/access/requests", new AskAccessRequest(minsk1.Id, observer.Id, api.Clock.Today.AddDays(200), "Долго"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLong.StatusCode);
        var asked = await requester.PostJson(
                "/api/access/requests", new AskAccessRequest(minsk1.Id, observer.Id, api.Clock.Today.AddDays(7), "Замещение на время отпуска"))
            .Read<AccessRequestRow>();
        Assert.Equal(UnitAccessRequestState.Pending, asked.State);
        Assert.Equal([AccessRequestAction.Cancel], asked.Actions);
        Assert.Equal(HttpStatusCode.NotFound, (await requester.GetAsync($"/api/parties/{party.Id}", ct)).StatusCode);

        // A manager of gomel1 decides nothing; the administrator of access decides every request.
        Assert.False((await gomel.GetJson<AccessRequestPage>("/api/access/requests")).Decides);
        Assert.Equal(HttpStatusCode.NotFound, (await gomel.PostJson($"/api/access/requests/{asked.Id}/approve", new { })).StatusCode);
        var incoming = await hq.GetJson<AccessRequestPage>("/api/access/requests");
        Assert.Equal([AccessRequestAction.Approve, AccessRequestAction.Reject], incoming.Items.Single(r => r.Id == asked.Id).Actions);

        var approved = await hq.PostJson($"/api/access/requests/{asked.Id}/approve", new { }).Read<AccessRequestRow>();
        Assert.Equal(UnitAccessRequestState.Approved, approved.State);
        Assert.NotNull(approved.AssignmentId);
        var opened = await Eventually.Async(() => requester.GetAsync($"/api/parties/{party.Id}", ct), r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        var assignment = (await hq.GetJson<AssignmentPage>($"/api/access/assignments?employeeId={employee.Id}")).Items.Single();
        Assert.Equal((observer.Id, minsk1.Id, (DateOnly?)api.Clock.Today.AddDays(7)), (assignment.RoleId, assignment.UnitId, assignment.EndsOn));

        // A rejection needs a reason.
        var second = await requester.PostJson(
                "/api/access/requests", new AskAccessRequest(units.Single(u => u.Code == "minsk1_d3").Id, observer.Id, api.Clock.Today.AddDays(3), "Проверка"))
            .Read<AccessRequestRow>();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await hq.PostJson($"/api/access/requests/{second.Id}/reject", new DecideAccessRequest(null))).StatusCode);
        var rejected = await hq.PostJson($"/api/access/requests/{second.Id}/reject", new DecideAccessRequest("Нет основания")).Read<AccessRequestRow>();
        Assert.Equal(UnitAccessRequestState.Rejected, rejected.State);
    }

    [Fact]
    public async Task An_edit_of_a_role_holds_for_its_holders_at_once()
    {
        var ct = TestContext.Current.CancellationToken;
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var (login, employee) = await HireAsync(hq, units.Single(u => u.Code == "gomel1"));
        var name = "Аудитор " + TestJson.Unique(6);
        var conflict = await hq.PostJson("/api/access/roles", new SaveAccessRoleRequest(name, null, [Permissions.PartyCheck, Permissions.ApplicationWrite]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, conflict.StatusCode);
        var role = await hq.PostJson("/api/access/roles", new SaveAccessRoleRequest(name, "Проверки", [Permissions.ContractRead])).Read<AccessRoleDto>();
        Assert.False(role.CompanyOnly);
        (await hq.PostJson("/api/access/assignments", new AssignRoleRequest(employee.Id, role.Id, null, true, api.Clock.Today, null, "Аудит")))
            .EnsureSuccessStatusCode();

        using var user = await api.CreateClientAsync(login);
        await Eventually.Async(() => user.GetJson<CurrentUserDto>("/api/me"), m => m.Permissions.Contains(Permissions.ContractRead));
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/audit", ct)).StatusCode);

        // A company permission makes the role company-only; its holders read the journal at once.
        var changed = await hq.PutJson($"/api/access/roles/{role.Id}", new SaveAccessRoleRequest(name, "Проверки", [Permissions.ContractRead, Permissions.AuditRead]))
            .Read<AccessRoleDto>();
        Assert.True(changed.CompanyOnly);
        var opened = await Eventually.Async(() => user.GetAsync("/api/audit", ct), r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await hq.DeleteAsync($"/api/access/roles/{role.Id}", ct)).StatusCode);

        // Design A10: the journal names the section and what was done; the search finds the role by the name it was saved with.
        var journal = await hq.GetJson<AuditPage>($"/api/audit?section=Roles&entity=parties.AccessRole&entityId={role.Id}");
        Assert.Equal(["Роль изменена", "Роль создана"], journal.Items.Select(e => e.What));
        var found = await hq.GetJson<AuditPage>($"/api/audit?section=Roles&search={Uri.EscapeDataString(name)}");
        Assert.Equal(["Роль создана"], found.Items.Select(e => e.What));
        Assert.All(journal.Items, e => Assert.Equal(AuditSection.Roles, e.Section));
        var export = await hq.GetAsync($"/api/audit/export?section=Roles&search={Uri.EscapeDataString(name)}", ct);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", export.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task The_accounts_of_the_company_show_whom_they_are_linked_to()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var page = await hq.GetJson<AccountPage>("/api/access/accounts?pageSize=200");
        var partner = page.Items.Single(a => a.Login == "agent.partner");
        Assert.Equal((AccountKind.Partner, "ООО «Агент-Партнёр»"), (partner.Kind, partner.PartyName));
        Assert.Equal(AccountKind.Employee, page.Items.Single(a => a.Login == "minsk1.manager").Kind);

        var account = await hq.GetJson<AccountCardDto>($"/api/access/accounts/{partner.Subject}");
        Assert.Equal("Партнёров Пётр Петрович", account.Person?.Name);
        var summary = await hq.GetJson<AdminSummaryDto>("/api/access/summary");
        Assert.True(summary.Roles >= 9);

        using var manager = await api.CreateClientAsync("minsk1.manager");
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/access/accounts", TestContext.Current.CancellationToken)).StatusCode);
    }

    private async Task<(string Login, EmployeeDto Employee)> HireAsync(HttpClient hq, OrgUnitDto unit)
    {
        var login = "q" + TestJson.Unique(10);
        var employee = await hq.PostJson("/api/employees", new
        {
            Person = PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = "Q" + TestJson.Unique(8),
            Position = "Менеджер",
            UnitId = unit.Id,
            From = new DateOnly(2025, 1, 1),
            NewAccount = new NewAccountRequest(login, null),
        }).Read<EmployeeDto>();
        await api.ActivateAccountAsync(employee.AccountSubject!);
        return (login, employee);
    }

    // Without party.pii the birth date comes masked: only the actions matter here.
    private sealed record PartyActions(long Id, PartyAction[] Actions);

    private sealed record CurrentUserDto(string? Subject, string? UserName, long? PartyId, bool Staff, bool Partner, string[] Permissions);
}
