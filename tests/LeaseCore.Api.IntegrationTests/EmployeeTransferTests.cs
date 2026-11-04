using System.Net;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Access;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Parties.Endpoints.Access;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// ORG-2: a transfer closes the current assignment and moves the employee's visibility at once; the roles held in units
/// that do not cover the new one close with it (design S7).
/// </summary>
public sealed class EmployeeTransferTests(ApiFixture api)
{
    [Fact]
    public async Task Transfer_keeps_history_and_refreshes_the_cached_unit()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var minsk1 = units.Single(u => u.Code == "minsk1");
        var gomel1 = units.Single(u => u.Code == "gomel1");
        var person = PartyVisibilityTests.NewPerson(out _).Person!;

        var employee = await hq.PostJson("/api/employees", new
        {
            Person = person,
            PersonnelNumber = "T" + TestJson.Unique(8),
            Position = "Менеджер",
            UnitId = minsk1.Id,
            From = new DateOnly(2025, 1, 1),
            NewAccount = new NewAccountRequest("t" + TestJson.Unique(10), null),
        }).Read<EmployeeDto>();
        var subject = employee.AccountSubject!;

        using var tenant = api.InTenant();
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<IUserUnitDirectory>();
        Assert.Equal(minsk1.Path, (await directory.FindAsync(subject, TestContext.Current.CancellationToken))!.Path);
        var hqRoot = units.Single(u => u.ParentId == null);
        var roles = (await hq.GetJson<List<AccessRoleRow>>("/api/access/roles")).ToDictionary(r => r.Code ?? r.Name, r => r.Id);
        await hq.PostJson("/api/access/assignments", new AssignRoleRequest(
            employee.Id, roles[AccessRoleTemplates.DealManager], minsk1.Id, true, api.Clock.Today, null, "Приказ 1")).Read<AssignmentRow>();
        await hq.PostJson("/api/access/assignments", new AssignRoleRequest(
            employee.Id, roles[AccessRoleTemplates.Accountant], hqRoot.Id, true, api.Clock.Today, null, "Приказ 2")).Read<AssignmentRow>();

        var transfer = await hq.PostJson($"/api/employees/{employee.Id}/transfer", new TransferEmployeeRequest(gomel1.Id, new DateOnly(2026, 3, 1)));
        var future = await hq.PostJson($"/api/employees/{employee.Id}/transfer", new TransferEmployeeRequest(minsk1.Id, api.Clock.Today.AddDays(30)));
        var assignments = await hq.GetJson<List<AssignmentDto>>($"/api/employees/{employee.Id}/assignments");

        var held = (await hq.GetJson<EmployeeAccessDto>($"/api/employees/{employee.Id}/access")).Assignments;

        Assert.Equal(HttpStatusCode.OK, transfer.StatusCode);
        Assert.Equal(
            [roles[AccessRoleTemplates.Accountant]],
            held.Where(a => a.Id != null && a.State is AssignmentState.Active or AssignmentState.Upcoming).Select(a => a.RoleId));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, future.StatusCode);
        Assert.Equal(gomel1.Path, (await directory.FindAsync(subject, TestContext.Current.CancellationToken))!.Path);
        Assert.Collection(
            assignments,
            a => Assert.Equal((minsk1.Id, (DateOnly?)new DateOnly(2026, 3, 1)), (a.UnitId, a.To)),
            a => Assert.Equal((gomel1.Id, (DateOnly?)null), (a.UnitId, a.To)));
    }

    [Fact]
    public async Task Dismissed_employee_loses_access_and_personnel_number_is_unique()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var minsk1 = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.Code == "minsk1");
        var number = "T" + TestJson.Unique(8);

        var employee = await hq.PostJson("/api/employees", new
        {
            Person = PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = number,
            NewAccount = new NewAccountRequest("t" + TestJson.Unique(10), null),
            Position = "Менеджер",
            UnitId = minsk1.Id,
            From = new DateOnly(2025, 1, 1),
        }).Read<EmployeeDto>();
        var subject = employee.AccountSubject!;
        var sameNumber = await hq.PostJson("/api/employees", new
        {
            Person = PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = number,
            NewAccount = new NewAccountRequest("t" + TestJson.Unique(10), null),
            Position = "Менеджер",
            UnitId = minsk1.Id,
            From = new DateOnly(2025, 1, 1),
        });

        using var tenant = api.InTenant();
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<IUserUnitDirectory>();
        Assert.NotNull(await directory.FindAsync(subject, TestContext.Current.CancellationToken));

        var dismissed = await hq.PostJson($"/api/employees/{employee.Id}/dismiss", new DismissEmployeeRequest(new DateOnly(2026, 2, 1))).Read<EmployeeDto>();
        var transfer = await hq.PostJson($"/api/employees/{employee.Id}/transfer", new TransferEmployeeRequest(minsk1.Id, new DateOnly(2026, 3, 1)));

        Assert.Equal(new DateOnly(2025, 1, 1), employee.HiredOn);
        Assert.Equal(HttpStatusCode.Conflict, sameNumber.StatusCode);
        Assert.Equal(new DateOnly(2026, 2, 1), dismissed.DismissedOn);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, transfer.StatusCode);
        Assert.Null(await directory.FindAsync(subject, TestContext.Current.CancellationToken));
    }
}
