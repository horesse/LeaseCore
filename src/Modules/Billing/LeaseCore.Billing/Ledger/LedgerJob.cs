using LeaseCore.Billing.Contracts;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Persistence;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.SharedKernel.Scoping;
using LeaseCore.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace LeaseCore.Billing.Ledger;

public sealed class LedgerJobOptions
{
    public const string Section = "Billing:Ledger";

    public bool Enabled { get; set; } = true;

    /// <summary>When the ledgers are brought up to today (cron, docs/jobs.md); penalties are daily, so anything more often than daily will do.</summary>
    public string Cron { get; set; } = "0 * * * *";
}

/// <summary>
/// PAY-5: starts the ledger job: sent by the schedule <c>billing-ledger</c>, or by hand from CritterWatch. The job
/// finds the accounts behind today and sends a <see cref="ReconcileAccount"/> for each.
/// </summary>
public sealed record RunLedgerJob;

/// <summary>PAY-5: brings one account up to <paramref name="Through"/>, in a transaction of its own.</summary>
public sealed record ReconcileAccount(long AccountId, DateOnly Through);

/// <summary>
/// PAY-5: the background job that accrues penalties. On every <see cref="LedgerJobOptions.Cron"/> occurrence it
/// replays every account that is behind today, one message and one transaction per account: CritterWatch shows each,
/// a failed account is retried on its own and does not stop the others. Idempotent by date: a day already accrued is
/// not accrued again (the replay yields the same penalty, and one live penalty per day is a unique index), so a missed
/// or repeated run changes nothing. It also converts payments that waited for a rate (PAY-3).
/// </summary>
[SystemHandler("The penalty job has no caller: it replays every contract account of the tenant.")]
public static class RunLedgerJobHandler
{
    public static async Task<OutgoingMessages> Handle(RunLedgerJob _, BillingDbContext db, TimeProvider clock, ILogger<Account> logger, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var waiting = db.Payments.IgnoreQueryFilters().Where(p => p.State == PaymentState.AwaitingRate).Select(p => p.AccountId);
        var ids = await db.Accounts.IgnoreQueryFilters()
            .Where(a => a.ReconciledThrough == null || a.ReconciledThrough < today || waiting.Contains(a.Id))
            .OrderBy(a => a.Id)
            .Select(a => a.Id)
            .ToListAsync(ct);
        if (ids.Count > 0)
        {
            BillingLog.LedgerJobStarted(logger, today, ids.Count);
        }

        return [.. ids.Select(id => new ReconcileAccount(id, today))];
    }
}

/// <summary>PAY-5: one account of the ledger job; what changed goes out with the account's transaction.</summary>
[SystemHandler("A message of the penalty job: the account is found by id whatever unit owns it.")]
public static class ReconcileAccountHandler
{
    public static async Task<OutgoingMessages> Handle(
        ReconcileAccount message, BillingDbContext db, ContractLedger ledger, TimeProvider clock, CancellationToken ct)
    {
        var account = await db.Accounts.IgnoreQueryFilters().SingleOrDefaultAsync(a => a.Id == message.AccountId, ct);
        if (account is null)
        {
            return [];
        }

        var overdueSince = account.OverdueSince;
        var now = clock.GetUtcNow();
        var changed = await ledger.ReconcileAsync(db, account, message.Through, now, ReplayReason.Job, ct);
        var messages = new OutgoingMessages();
        if (account.Overdue > 0)
        {
            var contact = await db.CollectionContacts.AsNoTracking().Where(c => c.AccountId == account.Id)
                .OrderByDescending(c => c.Id).FirstOrDefaultAsync(ct);
            if (contact?.NextOn is { } next && next <= message.Through && contact.NextStep is not null)
            {
                messages.Add(new Notify(NotificationKind.Overdue, $"collection-follow-up:{contact.Id}",
                    $"Следующий шаг по просрочке · {account.ContractNumber}",
                    $"Срок {next:dd.MM.yyyy}. Откройте карточку контакта в очереди просрочки.",
                    $"/payments/overdue?q={Uri.EscapeDataString(account.ContractNumber)}", [Permissions.PaymentAllocate],
                    account.OwnerUnitPath.ToString(), null, now));
            }
        }
        if (!changed)
        {
            return messages;
        }

        messages.Add(new AccountChanged(account.ContractId));
        if (OverdueNotice.For(account, overdueSince, now) is { } notice)
        {
            messages.Add(notice);
        }

        if (OverdueNotice.Event(account, overdueSince) is { } overdue)
        {
            messages.Add(overdue);
        }

        return messages;
    }
}
