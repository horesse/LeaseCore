using System.Security.Claims;
using System.Text;
using FluentValidation;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;
using LeaseCore.Billing.Payments;
using LeaseCore.Billing.Persistence;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace LeaseCore.Billing.Endpoints;

public sealed class ManualPaymentValidator : AbstractValidator<ManualPayment>
{
    public ManualPaymentValidator()
    {
        RuleFor(r => r.Amount).GreaterThan(0);
        RuleFor(r => r.Currency).NotEmpty().Length(3);
        RuleFor(r => r.PayerName).NotEmpty().MaximumLength(500);
        RuleFor(r => r.PayerUnp).Matches("^[0-9]{9}$").When(r => !string.IsNullOrEmpty(r.PayerUnp)).WithMessage("УНП состоит из 9 цифр.");
        RuleFor(r => r.Purpose).MaximumLength(1000);
    }
}

/// <summary>
/// PAY-2, PAY-7, PAY-8, SRC-1: the payments register and queue, statement import, manual entry and binding, reversal,
/// and the contract's account. Staff read (the unit filter applies, ORG-4); an accountant changes. A partner sees no
/// payments at all (E7): every endpoint here is closed to it.
/// </summary>
internal static class BillingEndpoints
{
    /// <summary>A statement is small: 2 MB is some ten thousand lines.</summary>
    private const long MaxStatementBytes = 2 * 1024 * 1024;

    private static readonly Dictionary<string, string> Sorts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["date"] = "date",
        ["amount"] = "amount",
        ["payer"] = "payer",
        ["contract"] = "contract",
    };

    public static void Map(IEndpointRouteBuilder app)
    {
        var payments = app.MapGroup("/api/payments").WithTags("Payments");

        payments.MapGet("/", async (
                BillingDbContext db, PaymentState? state, bool? unmatched, DateOnly? from, DateOnly? to, string? currency, string? q, long? contractId, string? sort,
                bool? desc, int? page, int? pageSize, CancellationToken ct) =>
            {
                var size = Math.Clamp(pageSize ?? 50, 1, 200);
                var current = Math.Max(page ?? 1, 1);
                var query = db.Payments.AsNoTracking();
                if (unmatched == true)
                {
                    query = query.Where(p => p.State == PaymentState.Unmatched);
                }

                if (state is not null)
                {
                    query = query.Where(p => p.State == state);
                }

                if (from is not null)
                {
                    query = query.Where(p => p.ValueDate >= from);
                }

                if (to is not null)
                {
                    query = query.Where(p => p.ValueDate <= to);
                }

                if (!string.IsNullOrWhiteSpace(currency))
                {
                    var code = currency.Trim().ToUpperInvariant();
                    query = query.Where(p => p.Currency == code);
                }

                if (contractId is not null)
                {
                    query = query.Where(p => p.ContractId == contractId);
                }

                if (!string.IsNullOrWhiteSpace(q))
                {
                    var pattern = $"%{q.Trim()}%";
                    query = query.Where(p => EF.Functions.ILike(p.PayerName, pattern) || EF.Functions.ILike(p.Purpose, pattern)
                        || (p.PayerUnp != null && EF.Functions.ILike(p.PayerUnp, pattern)) || (p.ContractNumber != null && EF.Functions.ILike(p.ContractNumber, pattern)));
                }

                var descending = desc ?? true;
                var key = string.IsNullOrWhiteSpace(sort) ? "date" : Sorts.GetValueOrDefault(sort) ?? throw new DomainException($"По полю «{sort}» реестр не сортируется.");
                var ordered = (key, descending) switch
                {
                    ("amount", true) => query.OrderByDescending(p => p.Amount),
                    ("amount", false) => query.OrderBy(p => p.Amount),
                    ("payer", true) => query.OrderByDescending(p => p.PayerName),
                    ("payer", false) => query.OrderBy(p => p.PayerName),
                    ("contract", true) => query.OrderByDescending(p => p.ContractNumber),
                    ("contract", false) => query.OrderBy(p => p.ContractNumber),
                    (_, true) => query.OrderByDescending(p => p.ValueDate),
                    _ => query.OrderBy(p => p.ValueDate),
                };

                var total = await query.CountAsync(ct);
                var queue = await db.Payments.CountAsync(p => p.State == PaymentState.Unmatched, ct);
                var items = await ordered.ThenByDescending(p => p.Id)
                    .Skip((current - 1) * size)
                    .Take(size)
                    .Select(p => new PaymentRow(
                        p.Id, p.ValueDate, p.PayerName, p.PayerUnp, p.Purpose, p.Amount, p.Currency, p.ContractId, p.ContractNumber, p.MatchedBy, p.State,
                        p.ContractAmount, p.ContractCurrency, p.Allocated, p.Source, p.StatementFile, p.CreatedAt, p.CreatedByName))
                    .ToListAsync(ct);
                return new PaymentPage(items, total, current, size, queue);
            })
            .RequireAuthorization(Policies.Staff);

        payments.MapPost("/", async (ManualPayment request, PaymentIntake intake, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var payment = await intake.EnterAsync(request, Author(user), ct);
                return TypedResults.Created($"/api/payments/{payment.Id}", Row(payment));
            })
            .Validate<ManualPayment>()
            .RequireAuthorization(Policies.Accountant);

        // PAY-2: the bank statement in CSV; a file with an error is refused whole.
        payments.MapPost("/import", async (HttpRequest http, PaymentIntake intake, CancellationToken ct) =>
            {
                if (!http.HasFormContentType)
                {
                    throw new DomainException("Загрузите файл выписки CSV.");
                }

                var form = await http.ReadFormAsync(ct);
                var file = form.Files.Count == 1 ? form.Files[0] : throw new DomainException("Загрузите один файл выписки CSV.");
                if (file.Length == 0 || file.Length > MaxStatementBytes)
                {
                    throw new DomainException($"Файл выписки должен быть непустым и не больше {MaxStatementBytes / 1024 / 1024} МБ.");
                }

                if (!file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                {
                    throw new DomainException("Выписка загружается в формате CSV.");
                }

                string text;
                await using (var stream = file.OpenReadStream())
                using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true))
                {
                    try
                    {
                        text = await reader.ReadToEndAsync(ct);
                    }
                    catch (DecoderFallbackException)
                    {
                        throw new DomainException("Выписка должна быть в кодировке UTF-8.");
                    }
                }

                return await intake.ImportAsync(Path.GetFileName(file.FileName), text, Author(http.HttpContext.User), ct);
            })
            .RequireAuthorization(Policies.Accountant)
            .DisableAntiforgery();

        payments.MapPost("/{id:long}/bind", async (long id, BindPaymentRequest request, PaymentIntake intake, CancellationToken ct) =>
                Row(await intake.AssignAsync(id, request.ContractId, request.TargetChargeId, ct)))
            .RequireAuthorization(Policies.Accountant);

        payments.MapPost("/{id:long}/reverse", async (long id, ReversePaymentRequest request, PaymentIntake intake, ClaimsPrincipal user, CancellationToken ct) =>
                Row(await intake.ReverseAsync(id, request.Reason, Author(user), ct)))
            .RequireAuthorization(Policies.Accountant);

        var billing = app.MapGroup("/api/billing").WithTags("Billing");

        // PAY-2: the contracts a payment can be bound to (ORG-4: the ones the accountant sees).
        billing.MapGet("/accounts", async (string? q, BillingDbContext db, CancellationToken ct) =>
            {
                var query = db.Accounts.AsNoTracking();
                if (!string.IsNullOrWhiteSpace(q))
                {
                    var pattern = $"%{q.Trim()}%";
                    query = query.Where(a => EF.Functions.ILike(a.ContractNumber, pattern) || EF.Functions.ILike(a.ClientName, pattern)
                        || (a.ClientUnp != null && EF.Functions.ILike(a.ClientUnp, pattern)));
                }

                return await query.OrderByDescending(a => a.Id).Take(20)
                    .Select(a => new AccountRef(a.ContractId, a.ContractNumber, a.ClientName, a.ClientUnp, a.Currency))
                    .ToListAsync(ct);
            })
            .RequireAuthorization(Policies.Staff);

        // PAY-8: the account of a contract on a date; 404 when the contract is not visible or has no account yet.
        billing.MapGet("/contracts/{contractId:long}", async Task<Results<Ok<AccountView>, NotFound>> (
                long contractId, DateOnly? on, BillingDbContext db, IMessageBus bus, TimeProvider clock, CancellationToken ct) =>
            {
                var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.ContractId == contractId, ct);
                if (account is null)
                {
                    return TypedResults.NotFound();
                }

                var date = on ?? DateOnly.FromDateTime(clock.GetLocalNow().Date);
                return TypedResults.Ok(await AccountViews.BuildAsync(db, bus, account, date, ct));
            })
            .RequireAuthorization(Policies.Staff);
    }

    private static PaymentRow Row(Payment p) => new(
        p.Id, p.ValueDate, p.PayerName, p.PayerUnp, p.Purpose, p.Amount, p.Currency, p.ContractId, p.ContractNumber, p.MatchedBy, p.State, p.ContractAmount,
        p.ContractCurrency, p.Allocated, p.Source, p.StatementFile, p.CreatedAt, p.CreatedByName);

    private static Actor Author(ClaimsPrincipal user) =>
        new(user.FindFirst("sub")?.Value, user.FindFirst("name")?.Value ?? user.Identity?.Name);
}

/// <summary>PAY-8: the «Платежи» tab from the stored ledger rows.</summary>
internal static class AccountViews
{
    public static async Task<AccountView> BuildAsync(BillingDbContext db, IMessageBus bus, Account account, DateOnly date, CancellationToken ct)
    {
        var charges = await db.Charges.AsNoTracking().Where(c => c.AccountId == account.Id && c.CancelledAt == null).ToListAsync(ct);
        var allocations = await db.Allocations.AsNoTracking().Where(a => a.AccountId == account.Id).OrderBy(a => a.Id).ToListAsync(ct);
        var payments = await db.Payments.AsNoTracking().Where(p => p.AccountId == account.Id).OrderBy(p => p.ValueDate).ThenBy(p => p.Id).ToListAsync(ct);
        var live = payments.Where(p => !p.IsReversed && p.ContractAmount is not null).ToList();

        var balance = BalanceCalculator.On(
            date,
            charges.Select(c => new BalanceCharge(c.Id, c.Kind, c.DueDate, c.Amount)).ToList(),
            allocations.Select(a => new BalanceAllocation(a.Date, a.ChargeId, a.Amount)).ToList(),
            live.Select(p => new BalancePayment(p.ValueDate, p.ContractAmount!.Value, p.BynAmount ?? 0)).ToList());

        ExchangeRateDto? rate = null;
        try
        {
            rate = await bus.InvokeAsync<ExchangeRateDto>(new GetExchangeRate(account.Currency, date), ct);
        }
        catch (NotFoundException)
        {
            // Shown without BYN amounts.
        }

        decimal? Byn(decimal amount) => rate is null ? null : Math.Round(amount * rate.PerUnit, 2, MidpointRounding.AwayFromZero);

        var chargeById = charges.ToDictionary(c => c.Id);
        var onDate = balance.Charges.ToDictionary(c => c.Id);
        var reversed = allocations.Where(a => a.Reverses is not null).Select(a => a.Reverses!.Value).ToHashSet();
        var standing = allocations.Where(a => a.Reverses is null && !reversed.Contains(a.Id)).ToLookup(a => a.PaymentId);
        var reversals = allocations.Where(a => a.Reverses is not null).ToLookup(a => a.PaymentId);

        return new AccountView(
            account.ContractId,
            account.ContractNumber,
            account.Currency,
            account.Strategy,
            account.ExchangeRateMarkupPercent,
            account.PenaltyRatePerDay,
            account.OpenedOn,
            account.ReconciledThrough,
            new BalanceView(
                date, balance.Charged, balance.Paid, balance.Overdue, balance.OverdueSince, balance.Advance, balance.Debt, rate?.PerUnit, rate?.RateDate,
                Byn(balance.Charged), balance.PaidByn, Byn(balance.Overdue), Byn(balance.Advance), Byn(balance.Debt)),
            charges
                .OrderBy(c => c.DueDate).ThenBy(c => c.Kind == ChargeKind.Penalty ? 0 : 1).ThenBy(c => c.Number).ThenBy(c => c.Id)
                .Select(c => new ChargeView(
                    c.Id, c.Kind, c.Number, c.DueDate, c.Amount, c.Principal, c.Income, c.Vat, c.PenaltyBase, c.PenaltyRate, onDate[c.Id].Paid,
                    onDate[c.Id].Outstanding, onDate[c.Id].State))
                .ToList(),
            payments.Select(p => new PaymentView(
                    p.Id, p.ValueDate, p.Amount, p.Currency, p.PayerName, p.Purpose, p.MatchedBy, p.State, p.ContractAmount, p.PaymentRate, p.ContractRate, p.Rate,
                    p.RateDate, p.BynAmount, p.Allocated, p.IsReversed || p.ContractAmount is null ? 0 : p.ContractAmount.Value - p.Allocated, p.ReversedAt,
                    p.ReversedByName, p.ReversalReason,
                    standing[p.Id]
                        .Where(a => chargeById.ContainsKey(a.ChargeId))
                        .OrderBy(a => a.Date).ThenBy(a => a.Id)
                        .Select(a => new AllocationView(
                            a.Id, a.Date, a.ChargeId, chargeById[a.ChargeId].Kind, chargeById[a.ChargeId].Number, chargeById[a.ChargeId].DueDate, a.Amount,
                            a.PaymentAmount, a.FromAdvance))
                        .ToList(),
                    reversals[p.Id].Count()))
                .ToList());
    }
}
