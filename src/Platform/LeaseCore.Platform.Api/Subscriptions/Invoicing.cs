using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Platform.Api.Subscriptions;

/// <summary>The invoices of the catalog: numbering, the monthly invoice, what is overdue, what is expected next.</summary>
internal static class Invoicing
{
    /// <summary>«СЧ-2026-0371»: the year of the invoice and the next number of the platform's sequence.</summary>
    public static async Task<string> NextNumberAsync(PlatformDbContext db, DateOnly issuedOn, CancellationToken ct)
    {
        var next = await db.Database
            .SqlQueryRaw<long>($"select nextval('{PlatformDbContext.Schema}.{PlatformDbContext.InvoiceNumbers}') as \"Value\"")
            .SingleAsync(ct);
        return $"СЧ-{issuedOn.Year}-{next:D4}";
    }

    /// <summary>
    /// The invoice of the month of <paramref name="today"/>, when the company has none yet (not voided): the plan and the
    /// bought functions from the day it pays for, the pending charges, the overage of the month before.
    /// </summary>
    public static async Task<Invoice?> IssueMonthlyAsync(PlatformDbContext db, Tenant tenant, Plan plan, DateOnly today, CancellationToken ct)
    {
        var month = Billing.MonthOf(today);
        if (await db.Invoices.AnyAsync(i => i.TenantId == tenant.Id && i.Period == month && i.Status != InvoiceStatus.Void, ct))
        {
            return null;
        }

        var from = tenant.PayingSince is { } since && since > month ? since : month;
        var charges = await db.Charges.Where(c => c.TenantId == tenant.Id && c.InvoiceNumber == null).ToListAsync(ct);

        // The overage of the month before is billed only when that month was billed too: a trial's overage is free.
        var previousMonth = month.AddMonths(-1);
        var previous = await db.Invoices.AnyAsync(i => i.TenantId == tenant.Id && i.Period == previousMonth && i.Status != InvoiceStatus.Void, ct)
            ? await db.Usage.AsNoTracking().SingleOrDefaultAsync(u => u.TenantId == tenant.Id && u.Month == previousMonth, ct)
            : null;
        var lines = Billing.Lines(plan, tenant.Extras, tenant.QuotaExtras, month, from, charges, previous);
        var invoice = Invoice.Issue(await NextNumberAsync(db, today, ct), tenant.Id, month, lines, today, tenant.Payer);
        db.Invoices.Add(invoice);
        foreach (var charge in charges)
        {
            charge.Billed(invoice);
        }

        return invoice;
    }

    /// <summary>The oldest invoice of the company unpaid after its due day.</summary>
    public static Task<Invoice?> OldestOverdueAsync(PlatformDbContext db, string tenantId, DateOnly today, CancellationToken ct) =>
        db.Invoices.AsNoTracking()
            .Where(i => i.TenantId == tenantId && i.Status == InvoiceStatus.Issued && i.DueOn < today)
            .OrderBy(i => i.DueOn).ThenBy(i => i.Id)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// T7, «Ожидается»: the next month's invoice as it would be now, the overage counted from this month's measurement so
    /// far. Nothing for a company that does not pay.
    /// </summary>
    public static async Task<(DateOnly Month, IReadOnlyList<InvoiceLine> Lines)?> ExpectedAsync(
        PlatformDbContext db, Tenant tenant, Plan plan, DateOnly today, CancellationToken ct)
    {
        if (tenant.Status is not (TenantStatus.Active or TenantStatus.Grace or TenantStatus.Suspended or TenantStatus.Trial))
        {
            return null;
        }

        var charges = await db.Charges.AsNoTracking().Where(c => c.TenantId == tenant.Id && c.InvoiceNumber == null).ToListAsync(ct);

        // After the trial the first invoice is for the rest of the month it ends in.
        if (tenant.Status == TenantStatus.Trial)
        {
            return tenant.TrialEndsOn is { } end ? (Billing.MonthOf(end), Billing.Lines(plan, tenant.Extras, tenant.QuotaExtras, end, end, charges, null)) : null;
        }

        var month = Billing.MonthOf(today);
        var next = month.AddMonths(1);
        var billed = await db.Invoices.AnyAsync(i => i.TenantId == tenant.Id && i.Period == month && i.Status != InvoiceStatus.Void, ct);
        var usage = billed ? await db.Usage.AsNoTracking().SingleOrDefaultAsync(u => u.TenantId == tenant.Id && u.Month == month, ct) : null;
        return (next, Billing.Lines(plan, tenant.Extras, tenant.QuotaExtras, next, next, charges, usage));
    }
}
