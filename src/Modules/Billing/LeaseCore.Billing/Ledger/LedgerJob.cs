using LeaseCore.Billing.Contracts;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine.EntityFrameworkCore;

namespace LeaseCore.Billing.Ledger;

public sealed class LedgerJobOptions
{
    public const string Section = "Billing:Ledger";

    public bool Enabled { get; set; } = true;

    /// <summary>When the ledgers are brought up to today (cron, docs/jobs.md); penalties are daily, so anything more often than daily will do.</summary>
    public string Cron { get; set; } = "0 * * * *";
}

/// <summary>Starts <see cref="LedgerJob"/>: sent by the schedule <c>billing-ledger</c>, or by hand from CritterWatch.</summary>
public sealed record RunLedgerJob;

public static class RunLedgerJobHandler
{
    public static Task Handle(RunLedgerJob _, LedgerJob job, TimeProvider clock, CancellationToken ct) =>
        job.RunAsync(DateOnly.FromDateTime(clock.GetLocalNow().Date), ct);
}

/// <summary>
/// PAY-5: the background job that accrues penalties. On every <see cref="LedgerJobOptions.Cron"/> occurrence
/// (<see cref="RunLedgerJob"/>) it replays every account through today, one transaction per account. Idempotent by date: a day already accrued is
/// not accrued again (the replay yields the same penalty, and one live penalty per day is a unique index), so a missed
/// or repeated run changes nothing. It also converts payments that waited for a rate (PAY-3).
/// </summary>
[SystemHandler("The penalty job has no caller: it replays every contract account of the tenant.")]
public sealed class LedgerJob(IServiceScopeFactory scopes, TimeProvider clock, ILogger<LedgerJob> logger)
{
    /// <summary>Replays every account through <paramref name="today"/>; returns how many changed.</summary>
    public async Task<int> RunAsync(DateOnly today, CancellationToken ct)
    {
        List<long> ids;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            var waiting = db.Payments.IgnoreQueryFilters().Where(p => p.State == PaymentState.AwaitingRate).Select(p => p.AccountId);
            ids = await db.Accounts.IgnoreQueryFilters()
                .Where(a => a.ReconciledThrough == null || a.ReconciledThrough < today || waiting.Contains(a.Id))
                .OrderBy(a => a.Id)
                .Select(a => a.Id)
                .ToListAsync(ct);
        }

        var changed = 0;
        foreach (var id in ids)
        {
            await using var scope = scopes.CreateAsyncScope();
            var outbox = scope.ServiceProvider.GetRequiredService<IDbContextOutbox<BillingDbContext>>();
            var ledger = scope.ServiceProvider.GetRequiredService<ContractLedger>();
            var db = outbox.DbContext;
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var account = await db.Accounts.IgnoreQueryFilters().SingleAsync(a => a.Id == id, ct);
            var overdueSince = account.OverdueSince;
            var now = clock.GetUtcNow();
            if (await ledger.ReconcileAsync(db, account, today, now, ReplayReason.Job, ct))
            {
                changed++;
                await outbox.PublishAsync(new AccountChanged(account.ContractId));
                if (OverdueNotice.For(account, overdueSince, now) is { } notice)
                {
                    await outbox.PublishAsync(notice);
                }

                if (OverdueNotice.Event(account, overdueSince) is { } overdue)
                {
                    await outbox.PublishAsync(overdue);
                }
            }

            await outbox.SaveChangesAndFlushMessagesAsync(ct);
        }

        if (changed > 0)
        {
            logger.LogInformation("Ledger job through {Today}: {Changed} of {Count} accounts changed", today, changed, ids.Count);
        }

        return changed;
    }
}
