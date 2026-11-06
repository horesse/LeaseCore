using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Persistence;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Billing.Endpoints;

/// <summary>An amount in one currency.</summary>
public sealed record CurrencyAmount(string Currency, decimal Amount);

/// <summary>A planned payment of the coming week that is not paid in full yet.</summary>
public sealed record HomeCharge(long ContractId, string ContractNumber, string ClientName, DateOnly DueDate, decimal Amount, string Currency);

/// <summary>An account with an overdue debt.</summary>
public sealed record HomeOverdue(long ContractId, string ContractNumber, string ClientName, decimal Amount, string Currency, int Days);

/// <summary>
/// Design H1, the money of the start page: payments received today, what is due in the coming seven days and the
/// accounts in arrears, all of the contracts the caller sees (ORG-4).
/// </summary>
public sealed record HomeBillingDto(
    int PaymentsToday,
    IReadOnlyList<CurrencyAmount> PaidToday,
    IReadOnlyList<HomeCharge> Week,
    int OverdueAccounts,
    IReadOnlyList<CurrencyAmount> OverdueAmounts,
    int MaxOverdueDays,
    IReadOnlyList<HomeOverdue> Overdue);

/// <summary>Design H1: the start page's figures of the payments.</summary>
public static class HomeEndpoints
{
    private const int WeekRows = 8;
    private const int OverdueRows = 5;

    [NonTransactional]
    [WolverineGet("/api/billing/home")]
    [Authorize(Policy = Policies.Staff)]
    [Tags("Billing")]
    public static async Task<HomeBillingDto> Summary(BillingDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var weekEnd = today.AddDays(7);

        var paid = await db.Payments.AsNoTracking()
            .Where(p => p.ValueDate == today && p.ParentId == null && p.ReversedAt == null)
            .GroupBy(p => p.Currency)
            .Select(g => new { Currency = g.Key, Count = g.Count(), Amount = g.Sum(p => p.Amount) })
            .ToListAsync(ct);

        var accounts = db.Accounts.AsNoTracking();
        var standing = db.Allocations.Where(a => a.Reverses == null && !db.Allocations.Any(r => r.Reverses == a.Id));
        var week = await (
                from c in db.Charges.AsNoTracking()
                join a in accounts on c.AccountId equals a.Id
                where c.CancelledAt == null && c.Kind != ChargeKind.Penalty && c.DueDate >= today && c.DueDate < weekEnd
                let allocated = standing.Where(x => x.ChargeId == c.Id).Sum(x => (decimal?)x.Amount) ?? 0m
                where c.Amount - allocated > 0
                orderby c.DueDate, a.ContractNumber
                select new HomeCharge(a.ContractId, a.ContractNumber, a.ClientName, c.DueDate, c.Amount - allocated, a.Currency))
            .Take(WeekRows)
            .ToListAsync(ct);

        var overdue = await accounts.Where(a => a.Overdue > 0)
            .Select(a => new { a.ContractId, a.ContractNumber, a.ClientName, a.Overdue, a.Currency, a.OverdueSince })
            .ToListAsync(ct);
        int Days(DateOnly? since) => since is { } s ? Math.Max(1, today.DayNumber - s.DayNumber) : 0;

        return new HomeBillingDto(
            paid.Sum(p => p.Count),
            [.. paid.OrderBy(p => p.Currency, StringComparer.Ordinal).Select(p => new CurrencyAmount(p.Currency, p.Amount))],
            week,
            overdue.Count,
            [.. overdue.GroupBy(a => a.Currency).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new CurrencyAmount(g.Key, g.Sum(a => a.Overdue)))],
            overdue.Count == 0 ? 0 : overdue.Max(a => Days(a.OverdueSince)),
            [.. overdue.OrderByDescending(a => Days(a.OverdueSince)).Take(OverdueRows)
                .Select(a => new HomeOverdue(a.ContractId, a.ContractNumber, a.ClientName, a.Overdue, a.Currency, Days(a.OverdueSince)))]);
    }
}
