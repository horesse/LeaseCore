using System.Net;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Endpoints;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>ORG-2: a transfer closes the current assignment and moves the employee's visibility at once.</summary>
public sealed class EmployeeTransferTests(ApiFixture api)
{
    [Fact]
    public async Task Transfer_keeps_history_and_refreshes_the_cached_unit()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var minsk1 = units.Single(u => u.Code == "minsk1");
        var gomel1 = units.Single(u => u.Code == "gomel1");
        var subject = Guid.NewGuid().ToString();
        var person = PartyVisibilityTests.NewPerson(out _).Person!;

        var employee = await hq.PostJson("/api/employees", new
        {
            Person = person, AccountSubject = subject, Position = "Менеджер", UnitId = minsk1.Id, From = new DateOnly(2025, 1, 1),
        }).Read<EmployeeDto>();

        await using var scope = api.Factory.Services.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<IUserUnitDirectory>();
        Assert.Equal(minsk1.Path, (await directory.FindAsync(subject, TestContext.Current.CancellationToken))!.Path);

        var transfer = await hq.PostJson($"/api/employees/{employee.Id}/transfer", new TransferEmployeeRequest(gomel1.Id, new DateOnly(2026, 3, 1)));
        var future = await hq.PostJson($"/api/employees/{employee.Id}/transfer", new TransferEmployeeRequest(minsk1.Id, DateOnly.FromDateTime(DateTime.Today.AddDays(30))));
        var assignments = await hq.GetJson<List<AssignmentDto>>($"/api/employees/{employee.Id}/assignments");

        Assert.Equal(HttpStatusCode.OK, transfer.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, future.StatusCode);
        Assert.Equal(gomel1.Path, (await directory.FindAsync(subject, TestContext.Current.CancellationToken))!.Path);
        Assert.Collection(
            assignments,
            a => Assert.Equal((minsk1.Id, (DateOnly?)new DateOnly(2026, 3, 1)), (a.UnitId, a.To)),
            a => Assert.Equal((gomel1.Id, (DateOnly?)null), (a.UnitId, a.To)));
    }
}
