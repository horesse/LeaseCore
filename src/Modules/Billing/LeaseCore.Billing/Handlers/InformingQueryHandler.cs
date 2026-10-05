using LeaseCore.Billing.Contracts;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Billing.Persistence;
using LeaseCore.Documents;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Wolverine.Attributes;

namespace LeaseCore.Billing.Handlers;

/// <summary>Informing: the schedule charges letters remind of, their state at the moment of sending and the reconciliation act.</summary>
[NonTransactional]
[SystemHandler("Letters are planned and sent on a schedule, with no caller; Informing scopes its journal by the contract's unit path.")]
public static class InformingQueryHandler
{
    private static readonly ChargeKind[] Scheduled = [ChargeKind.Advance, ChargeKind.Lease, ChargeKind.Buyout, ChargeKind.Commission];

    public static async Task<ScheduledCharges> Handle(GetScheduledCharges query, BillingDbContext db, CancellationToken ct)
    {
        var charges = db.Charges.AsNoTracking()
            .Where(c => c.CancelledAt == null && Scheduled.Contains(c.Kind) && c.DueDate >= query.DueFrom && c.DueDate <= query.DueTo);
        if (query.ContractId is { } contractId)
        {
            var accountId = db.Accounts.IgnoreQueryFilters().Where(a => a.ContractId == contractId).Select(a => a.Id);
            charges = charges.Where(c => accountId.Contains(c.AccountId));
        }

        return await StatesAsync(db, await charges.ToListAsync(ct), ct);
    }

    public static async Task<ScheduledCharges> Handle(GetChargeStates query, BillingDbContext db, CancellationToken ct)
    {
        var ids = query.ChargeIds.Distinct().ToList();
        var charges = await db.Charges.AsNoTracking().Where(c => ids.Contains(c.Id) && Scheduled.Contains(c.Kind)).ToListAsync(ct);
        return await StatesAsync(db, charges, ct);
    }

    public static async Task<RenderedReconciliationAct> Handle(RenderReconciliationAct query, BillingDbContext db, IConfiguration configuration, CancellationToken ct)
    {
        var account = await db.Accounts.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(a => a.ContractId == query.ContractId, ct)
            ?? throw new NotFoundException($"У договора {query.ContractId} нет лицевого счёта.");
        var view = await ReconciliationEndpoints.BuildAsync(db, configuration, account, query.From, query.To, ct);
        return new RenderedReconciliationAct(ReconciliationEndpoints.FileName(view), DocxReport.Render(ReconciliationEndpoints.Report(view)));
    }

    private static async Task<ScheduledCharges> StatesAsync(BillingDbContext db, List<Charge> charges, CancellationToken ct)
    {
        var accountIds = charges.Select(c => c.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.IgnoreQueryFilters().AsNoTracking().Where(a => accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);
        var chargeIds = charges.Select(c => c.Id).ToList();
        var paid = await db.Allocations.AsNoTracking().Where(a => chargeIds.Contains(a.ChargeId))
            .GroupBy(a => a.ChargeId)
            .Select(g => new { g.Key, Amount = g.Sum(a => a.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        var last = await db.Charges.AsNoTracking()
            .Where(c => accountIds.Contains(c.AccountId) && c.CancelledAt == null && Scheduled.Contains(c.Kind))
            .GroupBy(c => c.AccountId)
            .Select(g => new { g.Key, Due = g.Max(c => c.DueDate) })
            .ToDictionaryAsync(x => x.Key, x => x.Due, ct);
        return new ScheduledCharges(charges
            .Where(c => accounts.ContainsKey(c.AccountId))
            .OrderBy(c => c.DueDate).ThenBy(c => c.Id)
            .Select(c =>
            {
                var account = accounts[c.AccountId];
                return new ScheduledCharge(
                    c.Id,
                    account.ContractId,
                    (ScheduledChargeKind)(int)c.Kind,
                    c.Number,
                    c.DueDate,
                    c.Amount,
                    paid.GetValueOrDefault(c.Id),
                    account.Advance,
                    last.GetValueOrDefault(c.AccountId) == c.DueDate,
                    c.CancelledAt is not null);
            })
            .ToList());
    }
}
