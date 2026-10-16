using LeaseCore.Billing.Ledger;
using LeaseCore.Informing.Planning;
using LeaseCore.Parties.Handlers;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.Runtime.Recurring;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// Background jobs are cron schedules of Wolverine messages (docs/jobs.md): the schedule lives in the message store,
/// and the message runs the job through its handler.
/// </summary>
public sealed class RecurringJobTests(ApiFixture api)
{
    [Fact]
    public async Task Enabled_jobs_are_scheduled_in_the_message_store_with_their_next_run()
    {
        var control = api.Factory.Services.GetRequiredService<IRecurringScheduleControl>();

        var rows = await Eventually.Async(
            () => control.QueryAsync(TestContext.Current.CancellationToken),
            r => r.Count == 5 && r.All(x => x.NextOccurrence is not null));

        // The NBRB import is switched off in the tests (Reference:Nbrb:Enabled), so it is not scheduled at all.
        Assert.Equal(["billing-ledger", "informing-letters", "parties-access", "parties-powers-of-attorney", "parties-usage"], rows.Select(r => r.Name).Order());
        Assert.All(rows, r =>
        {
            Assert.False(r.Paused);
            Assert.True(r.NextOccurrence > DateTimeOffset.UtcNow.AddSeconds(-1));
        });
        Assert.Equal("0 * * * *", rows.Single(r => r.Name == "billing-ledger").CronExpression);
        Assert.Equal("17 * * * *", rows.Single(r => r.Name == "parties-access").CronExpression);
        Assert.Equal("41 * * * *", rows.Single(r => r.Name == "parties-usage").CronExpression);
        Assert.Equal("0 8 * * *", rows.Single(r => r.Name == "parties-powers-of-attorney").CronExpression);
    }

    [Fact]
    public async Task A_job_message_runs_its_job()
    {
        using var tenant = api.InTenant();
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();

        await bus.InvokeAsync(new RunLedgerJob(), TestContext.Current.CancellationToken);
        await bus.InvokeAsync(new RunInformingJob(), TestContext.Current.CancellationToken);
        await bus.InvokeAsync(new RemindPowersOfAttorney(), TestContext.Current.CancellationToken);
    }
}
