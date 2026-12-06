using LeaseCore.Billing.Contracts;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;
using LeaseCore.Billing.Persistence;
using LeaseCore.Contracts.Contracts;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine;
using Wolverine.Attributes;

namespace LeaseCore.Billing.Handlers;

/// <summary>
/// PAY-1: the first signed revision opens the contract account with a charge per line of its schedule and the
/// commission. PAY-6: a later one annuls the scheduled charges due from its effective date, adds its own from that
/// date (<see cref="RevisionCharges"/>) and replays the ledger, which reverses the allocations that no longer hold and
/// allocates the payments again in their order. The event is at least once: a revision already applied is skipped.
/// Events of one contract may be handled at once: a later revision that arrives before the account is opened, or a
/// second copy that loses the race to open it, is retried a moment later, when the account is there.
/// </summary>
[SystemHandler("An outbox event has no caller: the account follows every contract, whatever unit owns it.")]
public static class RevisionSignedHandler
{
    [ScheduleRetry(typeof(AccountNotReadyException), 1, 2, 5, 10, 30)]
    public static async Task<OutgoingMessages> Handle(
        RevisionSigned message, BillingDbContext db, ContractLedger ledger, IMessageBus bus, TimeProvider clock, CancellationToken ct)
    {
        var messages = new OutgoingMessages();
        var account = await db.Accounts.IgnoreQueryFilters().SingleOrDefaultAsync(a => a.ContractId == message.ContractId, ct);
        if (account is not null && message.RevisionId <= account.RevisionId)
        {
            return messages;
        }

        var revision = await bus.InvokeAsync<RevisionForBilling>(new GetRevisionForBilling(message.ContractId, message.RevisionId), ct);
        var now = clock.GetUtcNow();
        if (account is null && revision.RevisionNumber > 1)
        {
            throw new AccountNotReadyException($"Revision {revision.RevisionNumber} of {revision.Number} came before the account was opened.");
        }

        if (account is null)
        {
            try
            {
                await OpenAsync(db, revision, now, ct);
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                throw new AccountNotReadyException($"The account of {revision.Number} is being opened by another copy of the event.", e);
            }
        }
        else
        {
            var overdueSince = account.OverdueSince;
            await ReplaceAsync(db, ledger, account, revision, now, DateOnly.FromDateTime(clock.GetLocalNow().Date), ct);
            if (OverdueNotice.For(account, overdueSince, now) is { } notice)
            {
                messages.Add(notice);
            }
        }

        messages.Add(new AccountChanged(message.ContractId));
        return messages;
    }

    private static async Task OpenAsync(BillingDbContext db, RevisionForBilling revision, DateTimeOffset now, CancellationToken ct)
    {
        var account = Account.Open(
            revision.ContractId,
            revision.Number,
            revision.ClientId,
            revision.ClientName,
            revision.ClientUnp,
            revision.Currency,
            revision.RevisionId,
            revision.SignedOn,
            revision.ExchangeRateMarkupPercent,
            Enum.TryParse<AllocationStrategy>(revision.AllocationStrategy, out var strategy) ? strategy : AllocationStrategy.PenaltiesOverdueCurrent,
            revision.PenaltyRatePerDay,
            revision.OwnerUnitId,
            new LTree(revision.OwnerUnitPath),
            now,
            revision.BynSettlement);
        db.Accounts.Add(account);
        await db.SaveChangesAsync(ct);

        foreach (var line in revision.Schedule.Where(l => l.Total > 0))
        {
            db.Charges.Add(Charge.Scheduled(
                account.Id, revision.RevisionId, RevisionCharges.Kind(line.Kind), line.Number, line.Date, line.Total, line.Principal, line.Income, line.Vat, now));
        }

        if (revision.Commission > 0)
        {
            db.Charges.Add(Charge.Scheduled(account.Id, revision.RevisionId, ChargeKind.Commission, 0, revision.SignedOn, revision.Commission, null, null, null, now));
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>PAY-6: in one transaction with the account locked, so a payment or the penalty job never sees half of it.</summary>
    private static async Task ReplaceAsync(
        BillingDbContext db, ContractLedger ledger, Account account, RevisionForBilling revision, DateTimeOffset now, DateOnly today, CancellationToken ct)
    {
        await using var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        await db.LockAccountAsync(account.Id, ct);
        await db.Entry(account).ReloadAsync(ct);
        if (!account.Follow(revision.RevisionId))
        {
            return;
        }

        var charges = await db.Charges.Where(c => c.AccountId == account.Id && c.CancelledAt == null && c.Kind != ChargeKind.Penalty).ToListAsync(ct);
        var plan = RevisionCharges.Plan(charges.Select(c => new StoredCharge(c.Id, c.Kind, c.DueDate)).ToList(), revision.Schedule, revision.EffectiveFrom);
        var annul = plan.Annul.ToHashSet();
        foreach (var charge in charges.Where(c => annul.Contains(c.Id)))
        {
            charge.Cancel(now);
        }

        foreach (var line in plan.Add)
        {
            db.Charges.Add(Charge.Scheduled(account.Id, revision.RevisionId, line.Kind, line.Number, line.Due, line.Amount, line.Principal, line.Income, line.Vat, now));
        }

        await db.SaveChangesAsync(ct);
        var reason = new ReplayReason(
            ReplayCause.Revision, revision.RevisionId, revision.RevisionNumber, From: revision.EffectiveFrom, ChargesAnnulled: annul.Count, ChargesAdded: plan.Add.Count);
        await ledger.ReconcileAsync(db, account, today, now, reason, ct);
        if (own is not null)
        {
            await own.CommitAsync(ct);
        }
    }
}

/// <summary>
/// A later revision came before the first one opened the account, or another copy of the event is opening it: the
/// handler tries again a moment later.
/// </summary>
public sealed class AccountNotReadyException : Exception
{
    public AccountNotReadyException()
    {
    }

    public AccountNotReadyException(string message)
        : base(message)
    {
    }

    public AccountNotReadyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
