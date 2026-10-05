using LeaseCore.Billing.Contracts;
using LeaseCore.Billing.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Billing.Handlers;

/// <summary>SRC-1: the overdue amount and the advance of contract accounts for the register projection.</summary>
[NonTransactional]
[SystemHandler("The search index holds every contract; the register filters by the unit path itself (ORG-6).")]
public static class AccountSummariesHandler
{
    public static async Task<AccountSummaries> Handle(GetAccountSummaries query, BillingDbContext db, CancellationToken ct)
    {
        var ids = query.ContractIds.Distinct().ToList();
        var accounts = await db.Accounts.IgnoreQueryFilters().AsNoTracking()
            .Where(a => ids.Contains(a.ContractId))
            .Select(a => new AccountSummary(a.ContractId, a.Currency, a.Overdue, a.OverdueSince, a.Advance, a.ReconciledThrough))
            .ToListAsync(ct);
        return new AccountSummaries(accounts);
    }
}
