using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Persistence;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Billing.Endpoints;

public sealed record CollectionContactView(
    long Id, DateTimeOffset RecordedAt, string? RecordedByName, ContactMethod Method, string Note,
    DateOnly? PromiseOn, decimal? PromiseAmount, DateOnly? NextOn, string? NextStep);

public sealed record OverdueRow(
    long ContractId, string ContractNumber, string ClientName, decimal Amount, string Currency,
    DateOnly Since, int Days, decimal Penalty, CollectionContactView? LastContact, bool CanRecordContact);

public sealed record OverdueBand(int MinDays, int? MaxDays, int Count);

public sealed record OverdueQueue(PagedResult<OverdueRow> Queue, IReadOnlyList<OverdueBand> Bands, IReadOnlyList<CurrencyAmount> Totals);

public sealed record RecordContactRequest(
    ContactMethod Method, string Note, DateOnly? PromiseOn, decimal? PromiseAmount, DateOnly? NextOn, string? NextStep);

[Tags("Billing")]
public static class OverdueEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/billing/overdue")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<OverdueQueue> Queue(
        int? band, string? q, int? page, int? pageSize, BillingDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var month = today.AddDays(-30);
        var twoMonths = today.AddDays(-60);
        var quarter = today.AddDays(-90);
        var overdue = db.Accounts.AsNoTracking().Where(a => a.Overdue > 0 && a.OverdueSince != null && a.OverdueSince < today);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = $"%{q.Trim()}%";
            overdue = overdue.Where(a => EF.Functions.ILike(a.ContractNumber, term) || EF.Functions.ILike(a.ClientName, term));
        }

        var counts = await overdue
            .GroupBy(a => a.OverdueSince >= month ? 1 : a.OverdueSince >= twoMonths ? 31 : a.OverdueSince >= quarter ? 61 : 91)
            .Select(g => new { Min = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Min, x => x.Count, ct);
        OverdueBand[] bands = [new(1, 30, counts.GetValueOrDefault(1)), new(31, 60, counts.GetValueOrDefault(31)),
            new(61, 90, counts.GetValueOrDefault(61)), new(91, null, counts.GetValueOrDefault(91))];
        overdue = band switch
        {
            1 => overdue.Where(a => a.OverdueSince >= month),
            31 => overdue.Where(a => a.OverdueSince < month && a.OverdueSince >= twoMonths),
            61 => overdue.Where(a => a.OverdueSince < twoMonths && a.OverdueSince >= quarter),
            91 => overdue.Where(a => a.OverdueSince < quarter),
            _ => overdue,
        };
        var totals = await overdue.GroupBy(a => a.Currency).OrderBy(g => g.Key)
            .Select(g => new CurrencyAmount(g.Key, g.Sum(a => a.Overdue))).ToListAsync(ct);
        var total = await overdue.CountAsync(ct);
        var size = Math.Clamp(pageSize ?? 50, 1, 100);
        var current = Math.Clamp(page ?? 1, 1, Math.Max(1, (total + size - 1) / size));
        var accounts = await overdue.OrderBy(a => a.OverdueSince).ThenByDescending(a => a.Overdue).ThenBy(a => a.Id)
            .Skip((current - 1) * size).Take(size).ToListAsync(ct);
        var ids = accounts.Select(a => a.Id).ToArray();
        var latest = await db.CollectionContacts.AsNoTracking().Where(c => ids.Contains(c.AccountId))
            .GroupBy(c => c.AccountId).Select(g => g.OrderByDescending(c => c.Id).First()).ToListAsync(ct);
        var contacts = latest.ToDictionary(c => c.AccountId);
        var standing = db.Allocations.Where(a => a.Reverses == null && !db.Allocations.Any(r => r.Reverses == a.Id));
        var penalties = await db.Charges.AsNoTracking()
            .Where(c => ids.Contains(c.AccountId) && c.CancelledAt == null && c.Kind == ChargeKind.Penalty && c.DueDate <= today)
            .Select(c => new { c.AccountId, Unpaid = c.Amount - (standing.Where(a => a.ChargeId == c.Id).Sum(a => (decimal?)a.Amount) ?? 0m) })
            .GroupBy(c => c.AccountId).Select(g => new { Id = g.Key, Total = g.Sum(c => c.Unpaid) })
            .ToDictionaryAsync(x => x.Id, x => x.Total, ct);
        var items = accounts.Select(a => new OverdueRow(a.ContractId, a.ContractNumber, a.ClientName, a.Overdue, a.Currency,
            a.OverdueSince!.Value, today.DayNumber - a.OverdueSince.Value.DayNumber, penalties.GetValueOrDefault(a.Id),
            contacts.TryGetValue(a.Id, out var contact) ? View(contact) : null, RecordActions.May(http, Policies.PaymentAllocate, a.OwnerUnitPath))).ToList();
        return new(new(items, total, current, size), bands, totals);
    }

    [NonTransactional]
    [WolverineGet("/api/billing/contracts/{contractId:long}/contacts")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<IReadOnlyList<CollectionContactView>> Contacts(long contractId, BillingDbContext db, CancellationToken ct)
    {
        var account = await AccountAsync(contractId, db, ct);
        var contacts = await db.CollectionContacts.AsNoTracking().Where(c => c.AccountId == account.Id)
            .OrderByDescending(c => c.Id).Take(100).ToListAsync(ct);
        return contacts.Select(View).ToList();
    }

    [WolverinePost("/api/billing/contracts/{contractId:long}/contacts")]
    [Authorize(Policy = Policies.PaymentAllocate)]
    public static async Task<CollectionContactView> RecordContact(
        long contractId, RecordContactRequest request, BillingDbContext db, UnitScope scope, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var account = await AccountAsync(contractId, db, ct);
        scope.EnsureWritable(account.OwnerUnitPath);
        var note = request.Note?.Trim();
        var next = request.NextStep?.Trim();
        if (!Enum.IsDefined(request.Method) || string.IsNullOrEmpty(note) || note.Length > 1000 || next?.Length > 500)
        {
            throw new DomainException("Укажите канал, итог контакта до 1000 символов и следующий шаг до 500 символов.");
        }
        if ((request.PromiseOn is null) != (request.PromiseAmount is null)
            || request.PromiseAmount is { } amount && (amount <= 0 || amount >= 10_000_000_000_000_000m || amount != decimal.Round(amount, 2)))
        {
            throw new DomainException("Для обещания оплаты укажите дату и положительную сумму с точностью до копейки.");
        }
        if (request.NextOn is not null && string.IsNullOrEmpty(next))
        {
            throw new DomainException("Укажите, что нужно сделать в дату следующего шага.");
        }

        var contact = new CollectionContact
        {
            AccountId = account.Id,
            RecordedAt = clock.GetUtcNow(),
            RecordedBy = http.User.FindFirst("sub")?.Value,
            RecordedByName = http.User.FindFirst("name")?.Value ?? http.User.Identity?.Name,
            Method = request.Method,
            Note = note,
            PromiseOn = request.PromiseOn,
            PromiseAmount = request.PromiseAmount,
            NextOn = request.NextOn,
            NextStep = string.IsNullOrEmpty(next) ? null : next,
        };
        db.CollectionContacts.Add(contact);
        await db.SaveChangesAsync(ct);
        return View(contact);
    }

    private static async Task<Account> AccountAsync(long contractId, BillingDbContext db, CancellationToken ct) =>
        await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.ContractId == contractId, ct)
            ?? throw new NotFoundException("Лицевой счёт не найден или недоступен.");

    private static CollectionContactView View(CollectionContact c) =>
        new(c.Id, c.RecordedAt, c.RecordedByName, c.Method, c.Note, c.PromiseOn, c.PromiseAmount, c.NextOn, c.NextStep);
}
