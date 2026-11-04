using LeaseCore.Billing.Ledger;
using LeaseCore.Informing.Planning;
using LeaseCore.Parties.Handlers;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.Runtime;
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

        // The informing job runs every minute, under Wolverine's timer threshold (15 minutes): it fires from a timer agent
        // of its own and keeps no row in the store (the test below).
        var rows = await Eventually.Async(
            () => control.QueryAsync(TestContext.Current.CancellationToken),
            r => r.Count == 4 && r.All(x => x.NextOccurrence is not null));

        // The NBRB import is switched off in the tests (Reference:Nbrb:Enabled), so it is not scheduled at all.
        Assert.Equal(["billing-ledger", "parties-access", "parties-powers-of-attorney", "parties-usage"], rows.Select(r => r.Name).Order());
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
    public void A_job_every_few_minutes_runs_on_a_timer_and_the_hourly_ones_as_scheduled_messages()
    {
        var schedules = api.Factory.Services.GetRequiredService<IWolverineRuntime>().Options.Schedules;

        Assert.Equal(RecurringExecutionPath.Timer, schedules.FindByName("informing-letters")!.ExecutionPath);
        Assert.Equal(RecurringExecutionPath.ScheduledMessages, schedules.FindByName("billing-ledger")!.ExecutionPath);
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
