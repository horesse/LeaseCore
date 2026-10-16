using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Contracts;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;

namespace LeaseCore.Platform.Api.Subscriptions;

/// <summary>The daily run of the billing (docs/platform.md, «Биллинг»): a cron schedule of the platform sends it.</summary>
public sealed record RunBilling;

/// <summary>Brings one company's billing up to <paramref name="Today"/>: its own message, its own transaction.</summary>
/// <param name="TenantId">The company.</param>
/// <param name="Today">The business day of the run.</param>
public sealed record BillTenant(string TenantId, DateOnly Today);

/// <summary>Finds the companies the billing may concern and sends a <see cref="BillTenant"/> for each.</summary>
public static class RunBillingHandler
{
    [NonTransactional]
    public static async Task<OutgoingMessages> Handle(RunBilling run, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(clock);
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var ids = await db.Tenants.AsNoTracking()
            .Where(t => t.Status == TenantStatus.Trial || t.Status == TenantStatus.Active || t.Status == TenantStatus.Grace || t.Status == TenantStatus.Suspended)
            .OrderBy(t => t.Id).Select(t => t.Id).ToListAsync(ct);
        var messages = new OutgoingMessages();
        messages.AddRange(ids.Select(id => new BillTenant(id, today)));
        return messages;
    }
}

/// <summary>
/// One company's day of billing, in this order: the end of the trial, the invoice of the month, the overdue invoice (the
/// grace period after its due day, suspension after the plan's grace days). Every step is idempotent: a second run of the
/// same day changes nothing. A changed company goes to LeaseCore as <see cref="TenantChanged"/>.
/// </summary>
public static partial class BillTenantHandler
{
    public static async Task<OutgoingMessages> Handle(BillTenant bill, PlatformDbContext db, TimeProvider clock, ILogger<BillTenant> logger, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(bill);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(clock);
        var messages = new OutgoingMessages();
        var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Id == bill.TenantId, ct);
        if (tenant is null)
        {
            return messages;
        }

        var plan = await db.Plans.SingleAsync(p => p.Code == tenant.PlanCode, ct);
        var now = clock.GetUtcNow();
        var changed = false;
        if (tenant.TrialEnds(bill.Today, now))
        {
            db.Journal.Add(JournalEntry.Write(now, "billing", tenant.Id, "tenant.status", $"Пробный период закончился: «Пробный» → «Активен», тариф {plan.Name}"));
            changed = true;
        }

        if (tenant.Status is TenantStatus.Active or TenantStatus.Grace or TenantStatus.Suspended
            && await Invoicing.IssueMonthlyAsync(db, tenant, plan, bill.Today, ct) is { } invoice)
        {
            db.Journal.Add(JournalEntry.Write(now, "billing", tenant.Id, "invoice.issued", $"Выставлен счёт {invoice.Number} на {invoice.Total:0.00} BYN, оплатить до {invoice.DueOn:dd.MM.yyyy}"));
            Issued(logger, invoice.Number, tenant.Id);
        }

        changed |= await HoldAsync(db, tenant, plan, bill.Today, now, ct);
        if (changed)
        {
            messages.Add(new TenantChanged(tenant.ToRecord()));
        }

        return messages;
    }

    /// <summary>The oldest overdue invoice moves the company to the grace period, then suspends it.</summary>
    private static async Task<bool> HoldAsync(PlatformDbContext db, Tenant tenant, Plan plan, DateOnly today, DateTimeOffset now, CancellationToken ct)
    {
        var overdue = await Invoicing.OldestOverdueAsync(db, tenant.Id, today, ct);
        if (overdue is null)
        {
            return false;
        }

        var unpaid = overdue.ToUnpaid();
        if (today > overdue.DueOn.AddDays(plan.GraceDays)
            && tenant.HoldFor(unpaid, TenantStatus.Suspended, $"Не оплачен счёт {overdue.Number} на {overdue.Total:0.00} BYN", now, today))
        {
            db.Journal.Add(JournalEntry.Write(now, "billing", tenant.Id, "tenant.status", $"«Льготный период» → «Приостановлен»: не оплачен счёт {overdue.Number}"));
            return true;
        }

        if (tenant.HoldFor(unpaid, TenantStatus.Grace, $"Счёт {overdue.Number} на {overdue.Total:0.00} BYN не оплачен в срок", now, today))
        {
            db.Journal.Add(JournalEntry.Write(
                now, "billing", tenant.Id, "tenant.status",
                $"«Активен» → «Льготный период»: счёт {overdue.Number} не оплачен до {overdue.DueOn:dd.MM.yyyy}, приостановка после {overdue.DueOn.AddDays(plan.GraceDays):dd.MM.yyyy}"));
            return true;
        }

        return false;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Invoice {Number} issued to tenant {Tenant}")]
    private static partial void Issued(ILogger logger, string number, string tenant);
}
