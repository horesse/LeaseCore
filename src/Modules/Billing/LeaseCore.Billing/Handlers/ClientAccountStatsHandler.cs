using LeaseCore.Billing.Contracts;
using LeaseCore.Billing.Persistence;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;

namespace LeaseCore.Billing.Handlers;

/// <summary>PER-1: contract accounts per client for the party register, with the caller's visibility (ORG-4).</summary>
[NonTransactional]
public static class ClientAccountStatsHandler
{
    public static async Task<ClientAccountStats> Handle(
        GetClientAccountStats query, BillingDbContext db, IMessageBus bus, TimeProvider clock, CancellationToken ct)
    {
        db.ViewAs(query.Viewer);
        var accounts = db.Accounts.AsNoTracking();
        if (query.ClientIds is { } ids)
        {
            var distinct = ids.Distinct().ToList();
            accounts = accounts.Where(a => distinct.Contains(a.ClientId));
        }

        var rows = await accounts.Select(a => new { a.ClientId, a.Currency, a.Overdue }).ToListAsync(ct);

        // Design P2 «Просрочка, BYN»: each currency at today's official rate, one lookup per currency.
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var rates = new Dictionary<string, decimal?>();
        foreach (var currency in rows.Where(r => r.Overdue > 0).Select(r => r.Currency).Distinct())
        {
            try
            {
                rates[currency] = (await bus.InvokeAsync<ExchangeRateDto>(new GetExchangeRate(currency, today), ct)).PerUnit;
            }
            catch (NotFoundException)
            {
                rates[currency] = null;
            }
        }

        var stats = rows
            .GroupBy(a => a.ClientId)
            .Select(g =>
            {
                var overdue = g.Where(a => a.Overdue > 0).ToList();
                decimal? byn = overdue.Any(a => rates[a.Currency] is null)
                    ? null
                    : Math.Round(overdue.Sum(a => a.Overdue * rates[a.Currency]!.Value), 2, MidpointRounding.AwayFromZero);
                return new ClientAccountStat(g.Key, g.Count(), overdue.Count, byn);
            })
            .ToList();
        return new ClientAccountStats(query.OverdueOnly ? stats.Where(s => s.OverdueContracts > 0).ToList() : stats);
    }
}
