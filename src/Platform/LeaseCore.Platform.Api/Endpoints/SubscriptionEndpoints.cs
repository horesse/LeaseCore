using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Security;
using LeaseCore.Platform.Api.Subscriptions;
using LeaseCore.SharedKernel.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>
/// A company's subscription (T7, W1): the plan, the payer, the corrections into the next invoice and the invoices, the
/// quotas with their use (docs/platform.md, «Биллинг»).
/// </summary>
[Tags("Subscriptions")]
public static class SubscriptionEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/tenants/{id}/subscription")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<SubscriptionDto>> Get(string id, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id && t.Status != TenantStatus.Deleted, ct)
            ?? throw new NotFoundException($"Арендатора {id} нет.");
        var plan = await db.Plans.AsNoTracking().SingleAsync(p => p.Code == tenant.PlanCode, ct);
        var today = Today(clock);
        var month = Billing.MonthOf(today);
        var invoices = await db.Invoices.AsNoTracking().Where(i => i.TenantId == id).OrderByDescending(i => i.Period).ThenByDescending(i => i.Id).ToListAsync(ct);
        var charges = await db.Charges.AsNoTracking().Where(c => c.TenantId == id && c.InvoiceNumber == null).OrderBy(c => c.At).ToListAsync(ct);
        var usage = await db.Usage.AsNoTracking().SingleOrDefaultAsync(u => u.TenantId == id && u.Month == month, ct);
        var expected = await Invoicing.ExpectedAsync(db, tenant, plan, today, ct) is { } next
            ? Expected(next.Month, next.Lines)
            : null;
        return TypedResults.Ok(new SubscriptionDto(
            tenant.Id, tenant.Status, plan.Code, plan.Name, plan.MonthlyPrice, plan.PriceFrom,
            [.. tenant.Extras.Where(e => e.Kind == ExtraKind.AddOn).Select(e => new AddOnDto(e.Feature, FeatureCatalog.Find(e.Feature)?.Name ?? e.Feature, e.MonthlyPrice ?? 0))],
            tenant.MonthlyAmount(plan), month, Billing.EndOfMonth(month), tenant.PayingSince, tenant.TrialEndsOn, plan.GraceDays, Billing.PaymentTermDays,
            tenant.Status is TenantStatus.Grace or TenantStatus.Suspended or TenantStatus.Disabled ? tenant.Hold : null, tenant.Payer, expected,
            [.. charges.Select(ChargeDto.From)],
            [.. invoices.Select(i => InvoiceDto.From(i, tenant.Name, today))],
            [.. Billing.Use(plan, tenant.QuotaExtras, usage).Select(QuotaUseDto.From)],
            usage?.MeasuredAt));
    }

    /// <summary>W1: the surcharge of a dearer plan for the rest of the month, before it is chosen.</summary>
    [NonTransactional]
    [WolverineGet("/api/tenants/{id}/plan-change")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<PlanChangeDto>> PreviewPlanChange(string id, string plan, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantEndpoints.TenantAsync(db, id, ct);
        var current = await TenantEndpoints.PlanAsync(db, tenant.PlanCode, ct);
        var next = await TenantEndpoints.PlanAsync(db, plan, ct);
        var today = Today(clock);
        var billed = await BilledAsync(db, tenant, today, ct);
        var surcharge = billed ? Billing.Surcharge(current.MonthlyPrice, next.MonthlyPrice, today) : 0;
        return TypedResults.Ok(new PlanChangeDto(next.Code, surcharge, today, Billing.EndOfMonth(today), billed));
    }

    [WolverinePut("/api/tenants/{id}/payer")]
    [Authorize(Policy = PlatformPolicies.Subscriptions)]
    public static async Task<Ok<Payer>> SetPayer(string id, PayerRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantEndpoints.TenantAsync(db, id, ct);
        var payer = new Payer(request.Name.Trim(), Trim(request.Unp), Trim(request.Address), Trim(request.Account), Trim(request.Email));
        tenant.SetPayer(payer);
        db.Journal.Add(JournalEntry.Write(clock.GetUtcNow(), http.Actor(), id, "subscription.payer", $"Плательщик: {payer.Name}{(payer.Unp is null ? string.Empty : $", УНП {payer.Unp}")}"));
        return TypedResults.Ok(payer);
    }

    /// <summary>A correction of finance into the next invoice: a discount (negative) or a charge.</summary>
    [WolverinePost("/api/tenants/{id}/charges")]
    [Authorize(Policy = PlatformPolicies.Subscriptions)]
    public static async Task<Created<ChargeDto>> AddCharge(string id, ChargeRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantEndpoints.TenantAsync(db, id, ct);
        var now = clock.GetUtcNow();
        var charge = Charge.Create(tenant.Id, ChargeKind.Correction, request.Text, request.Amount, now, http.Actor());
        db.Charges.Add(charge);
        db.Journal.Add(JournalEntry.Write(now, http.Actor(), id, "subscription.charge", $"Корректировка в следующий счёт: {charge.Text}, {charge.Amount:0.00} BYN"));
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/tenants/{id}/subscription", ChargeDto.From(charge));
    }

    /// <summary>A charge that has not gone into an invoice yet is taken back.</summary>
    [WolverineDelete("/api/tenants/{id}/charges/{chargeId}")]
    [Authorize(Policy = PlatformPolicies.Subscriptions)]
    public static async Task<NoContent> RemoveCharge(string id, long chargeId, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var charge = await db.Charges.SingleOrDefaultAsync(c => c.Id == chargeId && c.TenantId == id, ct)
            ?? throw new NotFoundException($"Корректировки {chargeId} нет.");
        if (charge.InvoiceNumber is not null)
        {
            throw new DomainException($"Корректировка уже вошла в счёт {charge.InvoiceNumber}: её не убрать, только новой корректировкой.");
        }

        db.Charges.Remove(charge);
        db.Journal.Add(JournalEntry.Write(clock.GetUtcNow(), http.Actor(), id, "subscription.charge", $"Убрана корректировка: {charge.Text}, {charge.Amount:0.00} BYN"));
        return TypedResults.NoContent();
    }

    internal static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    /// <summary>The company pays now and the month of <paramref name="today"/> is invoiced: a change costs a surcharge.</summary>
    internal static async Task<bool> BilledAsync(PlatformDbContext db, Tenant tenant, DateOnly today, CancellationToken ct)
    {
        var month = Billing.MonthOf(today);
        return tenant.Status is TenantStatus.Active or TenantStatus.Grace or TenantStatus.Suspended
            && await db.Invoices.AnyAsync(i => i.TenantId == tenant.Id && i.Period == month && i.Status != InvoiceStatus.Void, ct);
    }

    internal static ExpectedInvoiceDto Expected(DateOnly month, IReadOnlyList<InvoiceLine> lines)
    {
        var (net, vat, total) = Billing.Totals(lines);
        return new ExpectedInvoiceDto(month, lines, net, vat, total);
    }

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
