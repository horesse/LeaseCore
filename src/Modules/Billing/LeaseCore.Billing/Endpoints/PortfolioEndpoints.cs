using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Billing.Endpoints;

public sealed record PortfolioBalance(string Currency, int Contracts, decimal Outstanding, int OverdueContracts, decimal Overdue, decimal Advance);

public sealed record PortfolioCash(string Currency, decimal Received, decimal Refunded, decimal Net);

public sealed record PortfolioMaturity(DateOnly From, string Currency, int Charges, decimal Outstanding);

public sealed record PortfolioReport(
    DateOnly Date, DateOnly From, DateOnly To, IReadOnlyList<PortfolioBalance> Balances,
    IReadOnlyList<PortfolioCash> Cash, IReadOnlyList<PortfolioMaturity> Maturities);

[Tags("Billing")]
public static class PortfolioEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/billing/portfolio")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<PortfolioReport> Summary(DateOnly? from, DateOnly? to, BillingDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var end = to ?? today;
        var start = from ?? new DateOnly(end.Year, end.Month, 1);
        if (start > end || end > today || end.DayNumber - start.DayNumber > 366)
            throw new DomainException("Введите период поступлений до года, который заканчивается не позже сегодняшнего дня.");

        var accounts = db.Accounts.AsNoTracking();
        var allocations = db.Allocations.AsNoTracking().Where(a => a.Reverses == null && !db.Allocations.Any(r => r.Reverses == a.Id));
        var unpaid =
            from c in db.Charges.AsNoTracking()
            join a in accounts on c.AccountId equals a.Id
            where c.CancelledAt == null
            let rest = c.Amount - (allocations.Where(x => x.ChargeId == c.Id).Sum(x => (decimal?)x.Amount) ?? 0m)
            where rest > 0
            select new { Account = a.Id, a.Currency, c.DueDate, c.Kind, Amount = rest };
        var byCurrency = await unpaid.GroupBy(x => x.Currency).Select(g => new { Currency = g.Key, Outstanding = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.Currency, x => x.Outstanding, ct);
        var totals = await accounts.GroupBy(a => a.Currency).OrderBy(g => g.Key)
            .Select(g => new { Currency = g.Key, Contracts = g.Count(), OverdueContracts = g.Count(a => a.Overdue > 0),
                Overdue = g.Sum(a => a.Overdue), Advance = g.Sum(a => a.Advance) }).ToListAsync(ct);
        var balances = totals.Select(a => new PortfolioBalance(a.Currency, a.Contracts, byCurrency.GetValueOrDefault(a.Currency),
            a.OverdueContracts, a.Overdue, a.Advance)).ToList();

        var received = await db.Payments.AsNoTracking().Where(p => p.ReversedAt == null && p.ValueDate >= start && p.ValueDate <= end
                && p.AccountId != null && accounts.Any(a => a.Id == p.AccountId))
            .GroupBy(p => p.Currency).Select(g => new { Currency = g.Key, Amount = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(g => g.Currency, g => g.Amount, ct);
        var refunded = await db.Refunds.AsNoTracking().Where(r => r.Date >= start && r.Date <= end && accounts.Any(a => a.Id == r.AccountId))
            .SumAsync(r => r.BynAmount, ct);
        if (refunded > 0) received.TryAdd("BYN", 0m);
        var cash = received.OrderBy(x => x.Key, StringComparer.Ordinal).Select(p =>
        {
            var returned = p.Key == "BYN" ? refunded : 0m;
            return new PortfolioCash(p.Key, p.Value, returned, p.Value - returned);
        }).ToList();

        var horizon = new DateOnly(today.Year, today.Month, 1).AddMonths(13);
        var forecast = await unpaid.Where(c => c.Kind != ChargeKind.Penalty && c.DueDate >= today && c.DueDate < horizon)
            .GroupBy(c => new { c.Currency, c.DueDate.Year, c.DueDate.Month })
            .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month).ThenBy(g => g.Key.Currency)
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.Currency, Count = g.Count(), Outstanding = g.Sum(x => x.Amount) })
            .ToListAsync(ct);
        return new(today, start, end, balances, cash,
            forecast.Select(p => new PortfolioMaturity(new(p.Year, p.Month, 1), p.Currency, p.Count, p.Outstanding)).ToList());
    }
}
