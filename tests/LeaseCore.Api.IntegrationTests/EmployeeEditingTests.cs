using System.Net;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// An employee is hired with or without a Keycloak account (one that exists, or one created with a temporary password),
/// the account is bound later, the card is corrected without a dismissal, a former employee is hired again, and a unit
/// gets a head, is renamed and closed once its children and employees are gone (design «Структура»).
/// </summary>
public sealed class EmployeeEditingTests(ApiFixture api)
{
    private const string HqAdminSubject = "00000000-0000-4000-8000-000000000001";

    [Fact]
    public async Task Hire_checks_the_account_in_Keycloak_and_creates_one_with_a_temporary_password()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var minsk1 = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.Code == "minsk1");
        object Hire(string? subject, NewAccountRequest? account, string? number = null) => new
        {
            PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = number ?? "T" + TestJson.Unique(8),
            AccountSubject = subject,
            NewAccount = account,
            Position = "Менеджер",
            UnitId = minsk1.Id,
            From = new DateOnly(2025, 1, 1),
        };

        var missing = await hq.PostJson("/api/employees", Hire(Guid.NewGuid().ToString(), null));
        var taken = await hq.PostJson("/api/employees", Hire(HqAdminSubject, null));
        var neither = await hq.PostJson("/api/employees", Hire(null, null)).Read<Hired>();
        var both = await hq.PostJson("/api/employees", Hire(HqAdminSubject, new NewAccountRequest("t" + TestJson.Unique(10), null)));
        var login = "t" + TestJson.Unique(10);
        var hired = await hq.PostJson("/api/employees", Hire(null, new NewAccountRequest(login, $"{login}@leasecore.local"))).Read<Hired>();
        var account = await hq.GetJson<AccountDto>($"/api/employees/accounts?login={login}");
        var sameLogin = await hq.PostJson("/api/employees", Hire(null, new NewAccountRequest(login, null)));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Null(neither.AccountSubject);
        Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
        Assert.Equal(12, hired.TemporaryPassword?.Length);
        Assert.Equal((hired.AccountSubject, hired.Id, true), (account.Subject, account.EmployeeId, account.Enabled));
        Assert.Equal(HttpStatusCode.Conflict, sameLogin.StatusCode);
    }

    [Fact]
    public async Task Account_created_for_a_failed_hire_is_removed()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var minsk1 = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.Code == "minsk1");
        var number = "T" + TestJson.Unique(8);
        await hq.PostJson("/api/employees", new
        {
            PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = number,
            Position = "Менеджер",
            UnitId = minsk1.Id,
            From = new DateOnly(2025, 1, 1),
            NewAccount = new NewAccountRequest("t" + TestJson.Unique(10), null),
        }).Read<Hired>();
        var login = "t" + TestJson.Unique(10);

        var sameNumber = await hq.PostJson("/api/employees", new
        {
            PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = number,
            Position = "Менеджер",
            UnitId = minsk1.Id,
            From = new DateOnly(2025, 1, 1),
            NewAccount = new NewAccountRequest(login, null),
        });

        Assert.Equal(HttpStatusCode.Conflict, sameNumber.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await hq.GetAsync($"/api/employees/accounts?login={login}", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Card_is_corrected_and_the_unit_only_before_a_transfer()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var minsk1 = units.Single(u => u.Code == "minsk1");
        var gomel1 = units.Single(u => u.Code == "gomel1");
        var employee = await hq.PostJson("/api/employees", new
        {
            PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = "T" + TestJson.Unique(8),
            Position = "Менеджр",
            UnitId = minsk1.Id,
            From = new DateOnly(2025, 1, 10),
            NewAccount = new NewAccountRequest("t" + TestJson.Unique(10), null),
        }).Read<EmployeeDto>();
        var number = "T" + TestJson.Unique(8);

        var corrected = await hq.PutJson($"/api/employees/{employee.Id}", new UpdateEmployeeRequest(
            number, "Менеджер", new DateOnly(2025, 1, 1), gomel1.Id, EmploymentContract.FixedTerm, new DateOnly(2025, 4, 1), "t@leasecore.local", "+375 17 200-00-14",
            "214")).Read<EmployeeDto>();
        var stranger = await hq.PutJson($"/api/employees/{employee.Id}/account", new BindAccountRequest(Guid.NewGuid().ToString()));
        await hq.PostJson($"/api/employees/{employee.Id}/transfer", new TransferEmployeeRequest(minsk1.Id, new DateOnly(2026, 1, 1), "Ведущий менеджер", "№ 31-к"))
            .Read<EmployeeDto>();
        var unitAfterTransfer = await hq.PutJson($"/api/employees/{employee.Id}", new UpdateEmployeeRequest(number, "Менеджер", new DateOnly(2025, 1, 1), minsk1.Id));
        var hiredAfterTransfer = await hq.PutJson($"/api/employees/{employee.Id}", new UpdateEmployeeRequest(number, "Менеджер", new DateOnly(2026, 2, 1), null));
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var denied = await manager.PutJson($"/api/employees/{employee.Id}", new UpdateEmployeeRequest(number, "Менеджер", new DateOnly(2025, 1, 1), null));
        var assignments = await hq.GetJson<List<AssignmentDto>>($"/api/employees/{employee.Id}/assignments");
        var card = await hq.GetJson<EmployeeDto>($"/api/employees/{employee.Id}");

        Assert.Equal((number, "Менеджер", new DateOnly(2025, 1, 1), gomel1.Id), (corrected.PersonnelNumber, corrected.Position, corrected.HiredOn, corrected.UnitId));
        Assert.Equal(
            (EmploymentContract.FixedTerm, (DateOnly?)new DateOnly(2025, 4, 1), "t@leasecore.local", "+375 17 200-00-14", "214", "Ведущий менеджер"),
            (card.Contract, card.ProbationUntil, card.WorkEmail, card.WorkPhone, card.Extension, card.Position));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, stranger.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unitAfterTransfer.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, hiredAfterTransfer.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Collection(
            assignments,
            a => Assert.Equal((gomel1.Id, new DateOnly(2025, 1, 1), "Менеджер"), (a.UnitId, a.From, a.Position)),
            a => Assert.Equal((minsk1.Id, new DateOnly(2026, 1, 1), "Ведущий менеджер", "№ 31-к"), (a.UnitId, a.From, a.Position, a.Order)));
    }

    [Fact]
    public async Task Account_is_bound_after_the_hire_and_a_former_employee_comes_back_without_it()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var minsk1 = units.Single(u => u.Code == "minsk1");
        var gomel1 = units.Single(u => u.Code == "gomel1");
        var employee = await hq.PostJson("/api/employees", new
        {
            PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = "T" + TestJson.Unique(8),
            Position = "Менеджер",
            UnitId = minsk1.Id,
            From = new DateOnly(2025, 1, 10),
            Contract = "FixedTerm",
            ProbationUntil = new DateOnly(2025, 4, 10),
            Order = "№ 2-к",
        }).Read<EmployeeDto>();
        var login = "t" + TestJson.Unique(10);

        var bound = await hq.PutJson($"/api/employees/{employee.Id}/account", new BindAccountRequest(null, new NewAccountRequest(login, null))).Read<Hired>();
        var account = await hq.GetJson<AccountDto>($"/api/employees/accounts?login={login}");
        await hq.PostJson($"/api/employees/{employee.Id}/dismiss", new DismissEmployeeRequest(new DateOnly(2025, 12, 1))).Read<EmployeeDto>();
        var again = await hq.PostJson("/api/employees", new
        {
            employee.PartyId,
            PersonnelNumber = "T" + TestJson.Unique(8),
            Position = "Специалист",
            UnitId = gomel1.Id,
            From = new DateOnly(2026, 1, 12),
        }).Read<EmployeeDto>();
        var twice = await hq.PostJson("/api/employees", new
        {
            employee.PartyId,
            PersonnelNumber = "T" + TestJson.Unique(8),
            Position = "Специалист",
            UnitId = gomel1.Id,
            From = new DateOnly(2026, 1, 12),
        });
        var assignments = await hq.GetJson<List<AssignmentDto>>($"/api/employees/{employee.Id}/assignments");

        Assert.Equal((EmploymentContract.FixedTerm, (DateOnly?)new DateOnly(2025, 4, 10), (string?)null), (employee.Contract, employee.ProbationUntil, employee.AccountSubject));
        Assert.Equal(12, bound.TemporaryPassword?.Length);
        Assert.Equal((bound.AccountSubject, employee.Id), (account.Subject, account.EmployeeId));
        Assert.Equal((employee.Id, gomel1.Id, (string?)null, (DateOnly?)null), (again.Id, again.UnitId, again.AccountSubject, again.DismissedOn));
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        Assert.Equal(["№ 2-к", null], assignments.Select(a => a.Order));
    }

    [Fact]
    public async Task Unit_gets_a_head_who_works_and_loses_them_at_the_dismissal()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var root = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.ParentId == null);
        var code = "hd" + TestJson.Unique(6);
        var from = new DateOnly(2025, 1, 1);
        var head = await hq.PostJson("/api/employees", new
        {
            PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = "T" + TestJson.Unique(8),
            Position = "Директор",
            UnitId = root.Id,
            From = from,
        }).Read<EmployeeDto>();

        var unit = await hq.PostJson("/api/org-units", new CreateOrgUnitRequest(root.Id, code, "Филиал", from, head.Id)).Read<OrgUnitDto>();
        var nobody = await hq.PutJson($"/api/org-units/{unit.Id}", new UpdateOrgUnitRequest("Филиал", from, null, -1));
        await hq.PostJson($"/api/employees/{head.Id}/dismiss", new DismissEmployeeRequest(new DateOnly(2025, 12, 1))).Read<EmployeeDto>();
        var after = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.Id == unit.Id);
        var dismissed = await hq.PutJson($"/api/org-units/{unit.Id}", new UpdateOrgUnitRequest("Филиал", from, null, head.Id));

        Assert.Equal(head.Id, unit.HeadEmployeeId);
        Assert.Equal(HttpStatusCode.NotFound, nobody.StatusCode);
        Assert.Null(after.HeadEmployeeId);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, dismissed.StatusCode);
    }

    [Fact]
    public async Task Unit_is_renamed_and_closed_after_its_children_and_employees()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var root = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.ParentId == null);
        var code = "ed" + TestJson.Unique(6);
        var from = new DateOnly(2025, 1, 1);
        var closing = new DateOnly(2026, 1, 1);
        var unit = await hq.PostJson("/api/org-units", new CreateOrgUnitRequest(root.Id, code, "Отдел", from)).Read<OrgUnitDto>();
        var child = await hq.PostJson("/api/org-units", new CreateOrgUnitRequest(unit.Id, code + "_1", "Сектор", from)).Read<OrgUnitDto>();
        var employee = await hq.PostJson("/api/employees", new
        {
            PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = "T" + TestJson.Unique(8),
            Position = "Менеджер",
            UnitId = child.Id,
            From = new DateOnly(2025, 3, 1),
            NewAccount = new NewAccountRequest("t" + TestJson.Unique(10), null),
        }).Read<EmployeeDto>();

        var renamed = await hq.PutJson($"/api/org-units/{unit.Id}", new UpdateOrgUnitRequest("Отдел лизинга", from, null)).Read<OrgUnitDto>();
        var childOpen = await hq.PutJson($"/api/org-units/{unit.Id}", new UpdateOrgUnitRequest("Отдел лизинга", from, closing));
        var employeeWorks = await hq.PutJson($"/api/org-units/{child.Id}", new UpdateOrgUnitRequest("Сектор", from, closing));
        var openedLater = await hq.PutJson($"/api/org-units/{child.Id}", new UpdateOrgUnitRequest("Сектор", new DateOnly(2025, 6, 1), null));
        var theRoot = await hq.PutJson($"/api/org-units/{root.Id}", new UpdateOrgUnitRequest(root.Name, root.ValidFrom, closing));
        await hq.PostJson($"/api/employees/{employee.Id}/dismiss", new DismissEmployeeRequest(new DateOnly(2025, 12, 1))).Read<EmployeeDto>();
        var childClosed = await hq.PutJson($"/api/org-units/{child.Id}", new UpdateOrgUnitRequest("Сектор", from, closing)).Read<OrgUnitDto>();
        var closed = await hq.PutJson($"/api/org-units/{unit.Id}", new UpdateOrgUnitRequest("Отдел лизинга", from, closing)).Read<OrgUnitDto>();
        var childLater = await hq.PutJson($"/api/org-units/{child.Id}", new UpdateOrgUnitRequest("Сектор", from, closing.AddDays(1)));

        Assert.Equal(("Отдел лизинга", (DateOnly?)null), (renamed.Name, renamed.ValidTo));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, childOpen.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, employeeWorks.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, openedLater.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, theRoot.StatusCode);
        Assert.Equal(closing, childClosed.ValidTo);
        Assert.Equal(closing, closed.ValidTo);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, childLater.StatusCode);
    }

    private sealed record Hired(long Id, string? AccountSubject, string? TemporaryPassword);
}
