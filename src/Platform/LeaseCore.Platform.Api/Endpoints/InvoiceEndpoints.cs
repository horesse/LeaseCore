using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Security;
using LeaseCore.Platform.Api.Subscriptions;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>
/// The invoices of every company (the list of finance, the printable invoice) and their payment: the payment of the
/// invoice that held a company lets it work again (docs/platform.md, «Биллинг»).
/// </summary>
[Tags("Invoices")]
public static class InvoiceEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/invoices")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<List<InvoiceDto>>> List(InvoiceStatus? status, bool? overdue, string? tenant, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var today = SubscriptionEndpoints.Today(clock);
        var invoices = db.Invoices.AsNoTracking();
        if (status is { } s)
        {
            invoices = invoices.Where(i => i.Status == s);
        }

        if (overdue == true)
        {
            invoices = invoices.Where(i => i.Status == InvoiceStatus.Issued && i.DueOn < today);
        }

        if (!string.IsNullOrWhiteSpace(tenant))
        {
            invoices = invoices.Where(i => i.TenantId == tenant);
        }

        var rows = await invoices.OrderByDescending(i => i.IssuedOn).ThenByDescending(i => i.Id).Take(500).ToListAsync(ct);
        var ids = rows.Select(i => i.TenantId).Distinct().ToList();
        var names = await db.Tenants.AsNoTracking().Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        return TypedResults.Ok(rows.Select(i => InvoiceDto.From(i, names.GetValueOrDefault(i.TenantId) ?? i.TenantId, today)).ToList());
    }

    [NonTransactional]
    [WolverineGet("/api/invoices/{number}")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<InvoiceDto>> Get(string number, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var invoice = await db.Invoices.AsNoTracking().SingleOrDefaultAsync(i => i.Number == number, ct)
            ?? throw new NotFoundException($"Счёта {number} нет.");
        var name = await db.Tenants.AsNoTracking().Where(t => t.Id == invoice.TenantId).Select(t => t.Name).SingleAsync(ct);
        return TypedResults.Ok(InvoiceDto.From(invoice, name, SubscriptionEndpoints.Today(clock)));
    }

    /// <summary>The money came: a company held for this invoice works again, or is held by its next overdue one.</summary>
    [WolverinePost("/api/invoices/{number}/payment")]
    [Authorize(Policy = PlatformPolicies.Subscriptions)]
    public static async Task<(Ok<InvoiceDto>, OutgoingMessages)> Pay(
        string number, PaymentRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var invoice = await InvoiceAsync(db, number, ct);
        var today = SubscriptionEndpoints.Today(clock);
        if (request.PaidOn > today)
        {
            throw new DomainException("Дата оплаты не может быть позже сегодняшней.");
        }

        invoice.Pay(request.PaidOn, request.Reference, http.Actor());
        var now = clock.GetUtcNow();
        db.Journal.Add(JournalEntry.Write(now, http.Actor(), invoice.TenantId, "invoice.paid", $"Оплачен счёт {invoice.Number} · {invoice.Total:0.00} BYN"));
        return (TypedResults.Ok(InvoiceDto.From(invoice, await NameAsync(db, invoice, ct), today)), await ReleaseAsync(db, invoice, today, now, http.Actor(), ct));
    }

    /// <summary>Issued by mistake: nothing to pay. A company held for it works again.</summary>
    [WolverinePost("/api/invoices/{number}/cancel")]
    [Authorize(Policy = PlatformPolicies.Subscriptions)]
    public static async Task<(Ok<InvoiceDto>, OutgoingMessages)> Cancel(
        string number, CancelInvoiceRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var invoice = await InvoiceAsync(db, number, ct);
        invoice.Cancel(request.Reason, http.Actor());
        var now = clock.GetUtcNow();
        var today = SubscriptionEndpoints.Today(clock);
        db.Journal.Add(JournalEntry.Write(now, http.Actor(), invoice.TenantId, "invoice.cancelled", $"Аннулирован счёт {invoice.Number}: {invoice.Reference}"));
        return (TypedResults.Ok(InvoiceDto.From(invoice, await NameAsync(db, invoice, ct), today)), await ReleaseAsync(db, invoice, today, now, http.Actor(), ct));
    }

    private static async Task<OutgoingMessages> ReleaseAsync(PlatformDbContext db, Invoice invoice, DateOnly today, DateTimeOffset now, string actor, CancellationToken ct)
    {
        var tenant = await db.Tenants.SingleAsync(t => t.Id == invoice.TenantId, ct);
        var next = await db.Invoices.AsNoTracking()
            .Where(i => i.TenantId == tenant.Id && i.Number != invoice.Number && i.Status == InvoiceStatus.Issued && i.DueOn < today)
            .OrderBy(i => i.DueOn).ThenBy(i => i.Id).FirstOrDefaultAsync(ct);
        var before = tenant.Status;
        if (!tenant.Paid(invoice.Number, next?.ToUnpaid(), now, actor))
        {
            return [];
        }

        if (tenant.Status != before)
        {
            db.Journal.Add(JournalEntry.Write(now, actor, tenant.Id, "tenant.status", $"{TenantLifecycle.Title(before)} → {TenantLifecycle.Title(tenant.Status)}: счёт {invoice.Number} закрыт"));
        }

        return [new TenantChanged(tenant.ToRecord())];
    }

    private static async Task<Invoice> InvoiceAsync(PlatformDbContext db, string number, CancellationToken ct) =>
        await db.Invoices.SingleOrDefaultAsync(i => i.Number == number, ct) ?? throw new NotFoundException($"Счёта {number} нет.");

    private static Task<string> NameAsync(PlatformDbContext db, Invoice invoice, CancellationToken ct) =>
        db.Tenants.AsNoTracking().Where(t => t.Id == invoice.TenantId).Select(t => t.Name).SingleAsync(ct);
}
