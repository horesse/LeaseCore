using System.Net;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Endpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>ORG-11: a unit moves in the tree at once, and the records of every schema follow it in the background.</summary>
public sealed class OrgUnitMoveTests(ApiFixture api)
{
    [Fact]
    public async Task Moved_unit_takes_its_subtree_employees_and_notifications_along_and_the_users_follow_when_the_job_ends()
    {
        var ct = TestContext.Current.CancellationToken;
        using var hq = await api.CreateClientAsync("hq.admin");
        var root = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.ParentId == null);
        var code = "mv" + TestJson.Unique(6);
        var from = new DateOnly(2025, 1, 1);
        var unit = await hq.PostJson("/api/org-units", new CreateOrgUnitRequest(root.Id, code, "Отдел лизинга", from)).Read<OrgUnitDto>();
        var child = await hq.PostJson("/api/org-units", new CreateOrgUnitRequest(unit.Id, code + "_1", "Сектор 1", from)).Read<OrgUnitDto>();
        var target = await hq.PostJson("/api/org-units", new CreateOrgUnitRequest(root.Id, code + "_to", "Региональная дирекция", from)).Read<OrgUnitDto>();
        var employee = await hq.PostJson("/api/employees", new
        {
            PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = "T" + TestJson.Unique(8),
            Position = "Менеджер",
            UnitId = child.Id,
            From = from,
            NewAccount = new NewAccountRequest("t" + TestJson.Unique(10), null),
        }).Read<EmployeeDto>();
        var subject = employee.AccountSubject!;
        using var tenant = api.InTenant();
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<IUserUnitDirectory>();
        var key = $"test:{code}";
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(
            new Notify(NotificationKind.Overdue, key, "Проверка", "Проверка", "/", ["deal-manager"], child.Path, null, DateTimeOffset.UtcNow), ct);
        Assert.Equal(child.Path, (await directory.FindAsync(subject, ct))!.Path);

        var intoItself = await hq.PostJson($"/api/org-units/{unit.Id}/move", new MoveOrgUnitRequest(child.Id));
        var theRoot = await hq.PostJson($"/api/org-units/{root.Id}/move", new MoveOrgUnitRequest(target.Id));
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var denied = await manager.PostJson($"/api/org-units/{unit.Id}/move", new MoveOrgUnitRequest(target.Id));
        var accepted = await hq.PostJson($"/api/org-units/{unit.Id}/move", new MoveOrgUnitRequest(target.Id));
        var move = await accepted.Read<UnitMoveDto>();
        var tree = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, intoItself.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, theRoot.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal((unit.Path, $"{target.Path}.{code}"), (move.FromPath, move.ToPath));
        Assert.Equal(($"{target.Path}.{code}", target.Id), tree.Where(u => u.Id == unit.Id).Select(u => (u.Path, u.ParentId!.Value)).Single());
        Assert.Equal($"{target.Path}.{code}.{code}_1", tree.Single(u => u.Id == child.Id).Path);

        // The job: every schema follows, then the cached units are dropped.
        var done = await Eventually.Async(() => hq.GetJson<List<UnitMoveDto>>("/api/org-units/moves"), m => m.Single(x => x.Id == move.Id).CompletedAt is not null);
        var moved = $"{target.Path}.{code}.{code}_1";
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        var assignments = await hq.GetJson<List<AssignmentDto>>($"/api/employees/{employee.Id}/assignments");

        Assert.True(done.Single(x => x.Id == move.Id).Records >= 2);
        Assert.Equal(moved, (await directory.FindAsync(subject, ct))!.Path);
        Assert.Equal(moved, Assert.Single(assignments).UnitPath);
        Assert.Equal(moved, (await notifications.Notifications.IgnoreQueryFilters().SingleAsync(n => n.Key == key, ct)).OwnerUnitPath.ToString());
    }
}
