using LeaseCore.Billing.Contracts;
using LeaseCore.Billing.Persistence;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Billing.Handlers;

/// <summary>PER-1: contract accounts per client for the party register, with the caller's visibility (ORG-4).</summary>
[NonTransactional]
public static class ClientAccountStatsHandler
{
    public static async Task<ClientAccountStats> Handle(GetClientAccountStats query, BillingDbContext db, CancellationToken ct)
    {
        db.ViewAs(query.Viewer);
        var accounts = db.Accounts.AsNoTracking();
        if (query.ClientIds is { } ids)
        {
            var distinct = ids.Distinct().ToList();
            accounts = accounts.Where(a => distinct.Contains(a.ClientId));
        }

        var stats = await accounts
            .GroupBy(a => a.ClientId)
            .Select(g => new ClientAccountStat(g.Key, g.Count(), g.Count(a => a.Overdue > 0)))
            .ToListAsync(ct);
        return new ClientAccountStats(query.OverdueOnly ? stats.Where(s => s.OverdueContracts > 0).ToList() : stats);
    }
}
