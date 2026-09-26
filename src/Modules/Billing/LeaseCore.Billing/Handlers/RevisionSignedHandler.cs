using LeaseCore.Billing.Contracts;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Persistence;
using LeaseCore.Contracts.Contracts;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace LeaseCore.Billing.Handlers;

/// <summary>
/// PAY-1: a signed revision opens the contract account with a charge per line of its schedule and the commission. The
/// event is at least once, so a revision already charged is skipped. A later revision annuls the charges after its
/// effective date and replays the ledger (PAY-6, days 11–12); until then only the first one arrives.
/// </summary>
[SystemHandler("An outbox event has no caller: the account follows every contract, whatever unit owns it.")]
public static class RevisionSignedHandler
{
    public static async Task<OutgoingMessages> Handle(RevisionSigned message, BillingDbContext db, IMessageBus bus, TimeProvider clock, CancellationToken ct)
    {
        var messages = new OutgoingMessages();
        if (await db.Accounts.IgnoreQueryFilters().AnyAsync(a => a.ContractId == message.ContractId, ct))
        {
            return messages;
        }

        var revision = await bus.InvokeAsync<RevisionForBilling>(new GetRevisionForBilling(message.ContractId, message.RevisionId), ct);
        var now = clock.GetUtcNow();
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
            now);
        db.Accounts.Add(account);
        await db.SaveChangesAsync(ct);

        foreach (var line in revision.Schedule.Where(l => l.Total > 0))
        {
            var kind = line.Kind switch
            {
                ScheduleLineKind.Advance => ChargeKind.Advance,
                ScheduleLineKind.Buyout => ChargeKind.Buyout,
                _ => ChargeKind.Lease,
            };
            db.Charges.Add(Charge.Scheduled(account.Id, revision.RevisionId, kind, line.Number, line.Date, line.Total, line.Principal, line.Income, line.Vat, now));
        }

        if (revision.Commission > 0)
        {
            db.Charges.Add(Charge.Scheduled(account.Id, revision.RevisionId, ChargeKind.Commission, 0, revision.SignedOn, revision.Commission, null, null, null, now));
        }

        await db.SaveChangesAsync(ct);
        messages.Add(new AccountChanged(account.ContractId));
        return messages;
    }
}
