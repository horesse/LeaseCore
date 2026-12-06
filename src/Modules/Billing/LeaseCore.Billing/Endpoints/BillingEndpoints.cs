using System.Security.Claims;
using System.Text;
using FluentValidation;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;
using LeaseCore.Billing.Payments;
using LeaseCore.Billing.Persistence;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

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
public static class BillingEndpoints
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

    private static readonly Dictionary<PaymentState, string> StateLabels = new()
    {
        [PaymentState.Unmatched] = "Ожидает",
        [PaymentState.AwaitingRate] = "Нет курса",
        [PaymentState.Allocated] = "Разнесён",
        [PaymentState.Partial] = "Частично",
        [PaymentState.Advance] = "С авансом",
        [PaymentState.Reversed] = "Сторнирован",
        [PaymentState.Split] = "Разделён",
    };

    private static readonly Dictionary<PaymentMatch, string> MatchLabels = new()
    {
        [PaymentMatch.ContractNumber] = "по номеру в назначении",
        [PaymentMatch.PayerUnp] = "по УНП плательщика",
        [PaymentMatch.Manual] = "вручную",
    };

    private static readonly XlsxExport<PaymentRow> PaymentExport = new XlsxExport<PaymentRow>()
        .Column("Дата", p => p.ValueDate, XlsxFormat.Date, 12)
        .Column("Плательщик", p => p.PayerName, width: 36)
        .Column("УНП", p => p.PayerUnp, width: 12)
        .Column("Назначение", p => p.Purpose, width: 48)
        .Column("Сумма", p => p.Amount, XlsxFormat.Money, 14)
        .Column("Валюта", p => p.Currency, width: 8)
        .Column("Договор", p => p.ContractNumber, width: 20)
        .Column("Сумма по договору", p => p.ContractAmount, XlsxFormat.Money, 16)
        .Column("Валюта договора", p => p.ContractCurrency, width: 10)
        .Column("Разнесено", p => p.Allocated, XlsxFormat.Money, 14)
        .Column("Состояние", p => p.State, s => StateLabels[s], width: 14)
        .Column("Привязан", p => p.MatchedBy, m => m is { } match ? MatchLabels[match] : null, width: 22)
        .Column("Внесён", p => p.CreatedAt, XlsxFormat.DateTime, 17)
        .Column("Кем", p => p.CreatedByName, width: 24);

    /// <summary>SRC-1: the register's filters, shared by the page and the export.</summary>
    private static IQueryable<Payment> Filter(
        IQueryable<Payment> query, PaymentState? state, bool? unmatched, DateOnly? from, DateOnly? to, string? currency, string? q, long? contractId)
    {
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

        return query;
    }

    private static IOrderedQueryable<Payment> Order(IQueryable<Payment> query, string? sort, bool? desc)
    {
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
        return ordered.ThenByDescending(p => p.Id);
    }

    /// <summary>The register's rows with what the caller may do with each (ORG-20); without a caller, no actions (the export).</summary>
    private static async Task<List<PaymentRow>> ToRowsAsync(IQueryable<Payment> query, HttpContext? http, CancellationToken ct)
    {
        var rows = await query.Select(p => new
        {
            Row = new PaymentRow(
                    p.Id, p.ValueDate, p.PayerName, p.PayerUnp, p.Purpose, p.Amount, p.Currency, p.ContractId, p.ContractNumber, p.MatchedBy, p.State,
                    p.ContractAmount, p.ContractCurrency, p.Allocated, p.Source, p.StatementFile, p.CreatedAt, p.CreatedByName, Array.Empty<PaymentAction>()),
            Facts = new PaymentFacts(p.OwnerUnitPath, p.State, p.Refunded, p.CreatedBy),
        })
            .ToListAsync(ct);
        return rows.Select(r => http is null ? r.Row : r.Row with { Actions = ActionsOf(r.Facts, http) }).ToList();
    }

    /// <summary>What decides the actions on a payment (ORG-20, ORG-21).</summary>
    internal sealed record PaymentFacts(LTree OwnerUnitPath, PaymentState State, decimal Refunded, string? CreatedBy);

    internal static IReadOnlyList<PaymentAction> ActionsOf(PaymentFacts p, HttpContext http)
    {
        var accountant = RecordActions.May(http, Policies.PaymentAllocate, p.OwnerUnitPath.ToString());
        var queued = p.State == PaymentState.Unmatched;
        return RecordActions.Of(
            (PaymentAction.Bind, accountant && queued),
            (PaymentAction.Split, accountant && queued),
            (PaymentAction.Reverse, accountant && p.State is not (PaymentState.Reversed or PaymentState.Split) && p.Refunded == 0
                && SeparationOfDuties.Of(http).Allows(CallerAccess.Of(http).Subject, [p.CreatedBy])));
    }

    [NonTransactional]
    [WolverineGet("/api/payments")]
    [Authorize(Policy = Policies.Staff)]
    [Tags("Payments")]
    public static async Task<PaymentPage> List(
        BillingDbContext db, PaymentState? state, bool? unmatched, DateOnly? from, DateOnly? to, string? currency, string? q,
        long? contractId, string? sort, bool? desc, int? page, int? pageSize, HttpContext http, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var current = Math.Max(page ?? 1, 1);
        var query = Filter(db.Payments.AsNoTracking(), state, unmatched, from, to, currency, q, contractId);
        var ordered = Order(query, sort, desc);
        var total = await query.CountAsync(ct);
        var queue = await db.Payments.CountAsync(p => p.State == PaymentState.Unmatched, ct);
        var items = await ToRowsAsync(ordered.Skip((current - 1) * size).Take(size), http, ct);
        return new PaymentPage(items, total, current, size, queue);
    }

    // SRC-4: the register with the same filters and order, as xlsx.
    [NonTransactional]
    [WolverineGet("/api/payments/export")]
    [Authorize(Policy = Policies.Staff)]
    [Tags("Payments")]
    public static async Task<IResult> Export(
        BillingDbContext db, PaymentState? state, bool? unmatched, DateOnly? from, DateOnly? to, string? currency, string? q,
        long? contractId, string? sort, bool? desc, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var query = Order(Filter(db.Payments.AsNoTracking(), state, unmatched, from, to, currency, q, contractId), sort, desc);
        var rows = await ToRowsAsync(query.Take(XlsxExport<PaymentRow>.MaxRows), null, ct);
        return PaymentExport.File(http, "Платежи", rows, DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
    }

    [WolverinePost("/api/payments")]
    [Authorize(Policy = Policies.PaymentAllocate)]
    [Tags("Payments")]
    public static async Task<(Created<PaymentRow>, OutgoingMessages)> Create(
        ManualPayment request, PaymentIntake intake, HttpContext http, CancellationToken ct)
    {
        var payment = await intake.EnterAsync(request, Author(http.User), ct);
        return (TypedResults.Created($"/api/payments/{payment.Id}", Row(payment, http)), intake.Outgoing);
    }

    // PAY-2: the bank statement in CSV; a file with an error is refused whole.
    [WolverinePost("/api/payments/import")]
    [Authorize(Policy = Policies.PaymentAllocate)]
    [Tags("Payments")]
    public static async Task<(StatementImport, OutgoingMessages)> Import(HttpRequest http, PaymentIntake intake, CancellationToken ct)
    {
        var (name, text) = await ReadStatementAsync(http, ct);
        return (await intake.ImportAsync(name, text, Author(http.HttpContext.User), ct), intake.Outgoing);
    }

    [WolverinePost("/api/payments/import/preview")]
    [Authorize(Policy = Policies.PaymentAllocate)]
    [Tags("Payments")]
    public static async Task<StatementPreview> PreviewImport(HttpRequest http, PaymentIntake intake, CancellationToken ct)
    {
        var (name, text) = await ReadStatementAsync(http, ct);
        return await intake.PreviewAsync(name, text, ct);
    }

    private static async Task<(string Name, string Text)> ReadStatementAsync(HttpRequest http, CancellationToken ct)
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

        return (Path.GetFileName(file.FileName), text);
    }

    [WolverinePost("/api/payments/{id:long}/bind")]
    [Authorize(Policy = Policies.PaymentAllocate)]
    [Tags("Payments")]
    public static async Task<(PaymentRow, OutgoingMessages)> Bind(
        long id, BindPaymentRequest request, PaymentIntake intake, HttpContext http, CancellationToken ct) =>
        (Row(await intake.AssignAsync(id, request.ContractId, request.TargetChargeId, ct), http), intake.Outgoing);

    // PAY-10: one payment between several contracts of one client.
    [WolverinePost("/api/payments/{id:long}/split")]
    [Authorize(Policy = Policies.PaymentAllocate)]
    [Tags("Payments")]
    public static async Task<(List<PaymentRow>, OutgoingMessages)> Split(
        long id, SplitPaymentRequest request, PaymentIntake intake, HttpContext http, CancellationToken ct) =>
        ((await intake.SplitAsync(id, request.Parts ?? [], Author(http.User), ct)).Select(p => Row(p, http)).ToList(), intake.Outgoing);

    [WolverinePost("/api/payments/{id:long}/reverse")]
    [Authorize(Policy = Policies.PaymentAllocate)]
    [Tags("Payments")]
    public static async Task<(PaymentRow, OutgoingMessages)> Reverse(
        long id, ReversePaymentRequest request, PaymentIntake intake, HttpContext http, CancellationToken ct) =>
        (Row(await intake.ReverseAsync(id, request.Reason, Author(http.User), ct), http), intake.Outgoing);

    // PAY-2: the contracts a payment can be bound to (ORG-4: the ones the accountant sees).
    [NonTransactional]
    [WolverineGet("/api/billing/accounts")]
    [Authorize(Policy = Policies.Staff)]
    [Tags("Billing")]
    public static async Task<List<AccountRef>> Accounts(string? q, BillingDbContext db, CancellationToken ct)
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
    }

    // PAY-10: an overpayment returned to the client from the account's advance.
    [WolverinePost("/api/billing/contracts/{contractId:long}/refunds")]
    [Authorize(Policy = Policies.PaymentAllocate)]
    [Tags("Billing")]
    public static async Task<(Ok<RefundView>, OutgoingMessages)> Refund(
        long contractId, RefundRequest request, PaymentIntake intake, ClaimsPrincipal user, CancellationToken ct)
    {
        var refund = await intake.RefundAsync(contractId, request.Amount, request.Reason ?? "", Author(user), ct);
        return (TypedResults.Ok(ToView(refund)), intake.Outgoing);
    }

    // PAY-8: the account of a contract on a date; 404 when the contract is not visible or has no account yet.
    // PAY-6, E6: with «known», the account on the date as the ledger stood at the end of that day: the rows recorded
    // later (a revision signed afterwards, its re-allocation, a payment entered late) are left out.
    [NonTransactional]
    [WolverineGet("/api/billing/contracts/{contractId:long}")]
    [Authorize(Policy = Policies.Staff)]
    [Tags("Billing")]
    public static async Task<Results<Ok<AccountView>, NotFound>> GetContract(
        long contractId, DateOnly? on, DateOnly? known, BillingDbContext db, IMessageBus bus, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.ContractId == contractId, ct);
        if (account is null)
        {
            return TypedResults.NotFound();
        }

        var date = on ?? DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var knownBefore = known is { } k ? EndOfDay(k, clock) : (DateTimeOffset?)null;
        if (knownBefore is not null && account.OpenedAt >= knownBefore)
        {
            throw new DomainException($"На {known:dd.MM.yyyy} лицевого счёта договора {account.ContractNumber} ещё не было.");
        }

        return TypedResults.Ok(await AccountViews.BuildAsync(db, bus, account, date, known, knownBefore, http, ct));
    }

    internal static RefundView ToView(Refund r) => new(r.Id, r.Date, r.Amount, r.BynAmount, r.Reason, r.CreatedAt, r.CreatedByName);

    private static PaymentRow Row(Payment p, HttpContext http) => new(
        p.Id, p.ValueDate, p.PayerName, p.PayerUnp, p.Purpose, p.Amount, p.Currency, p.ContractId, p.ContractNumber, p.MatchedBy, p.State, p.ContractAmount,
        p.ContractCurrency, p.Allocated, p.Source, p.StatementFile, p.CreatedAt, p.CreatedByName,
        ActionsOf(new PaymentFacts(p.OwnerUnitPath, p.State, p.Refunded, p.CreatedBy), http));

    /// <summary>The end of a local business day: what was recorded before it was known on that day.</summary>
    private static DateTimeOffset EndOfDay(DateOnly day, TimeProvider clock)
    {
        var midnight = day.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, clock.LocalTimeZone.GetUtcOffset(midnight));
    }

    private static Actor Author(ClaimsPrincipal user) =>
        new(user.FindFirst("sub")?.Value, user.FindFirst("name")?.Value ?? user.Identity?.Name);
}

/// <summary>
/// PAY-8: the «Платежи» tab from the stored ledger rows. PAY-6: with <c>knownBefore</c>, only the rows recorded before
/// that moment count, and a charge or a payment annulled or reversed later still stands: the ledger as it was then.
/// </summary>
internal static class AccountViews
{
    public static async Task<AccountView> BuildAsync(
        BillingDbContext db, IMessageBus bus, Account account, DateOnly date, DateOnly? knownOn, DateTimeOffset? knownBefore,
        HttpContext http, CancellationToken ct)
    {
        // Filtered after loading: an account holds a few hundred rows, and «now» needs no bound in SQL.
        var cutoff = knownBefore ?? DateTimeOffset.MaxValue;
        var stored = (await db.Charges.AsNoTracking().Where(c => c.AccountId == account.Id).ToListAsync(ct)).Where(c => c.CreatedAt < cutoff).ToList();
        var charges = stored.Where(c => c.CancelledAt is null || c.CancelledAt >= cutoff).ToList();
        var allocations = (await db.Allocations.AsNoTracking().Where(a => a.AccountId == account.Id).OrderBy(a => a.Id).ToListAsync(ct))
            .Where(a => a.CreatedAt < cutoff)
            .ToList();
        var payments = (await db.Payments.AsNoTracking().Where(p => p.AccountId == account.Id).OrderBy(p => p.ValueDate).ThenBy(p => p.Id).ToListAsync(ct))
            .Where(p => p.CreatedAt < cutoff)
            .Select(p => (Payment: p, Reversed: p.ReversedAt < cutoff))
            .ToList();
        var replays = (await db.Replays.AsNoTracking().Where(r => r.AccountId == account.Id).OrderByDescending(r => r.Id).ToListAsync(ct))
            .Where(r => r.CreatedAt < cutoff)
            .ToList();
        var live = payments.Where(p => !p.Reversed && p.Payment.ContractAmount is not null).Select(p => p.Payment).ToList();
        var refunds = (await db.Refunds.AsNoTracking().Where(r => r.AccountId == account.Id).OrderBy(r => r.Id).ToListAsync(ct)).Where(r => r.CreatedAt < cutoff).ToList();

        // PAY-10: a refund is money going back: it counts against what was paid from its date.
        var balance = BalanceCalculator.On(
            date,
            charges.Select(c => new BalanceCharge(c.Id, c.Kind, c.DueDate, c.Amount)).ToList(),
            allocations.Select(a => new BalanceAllocation(a.Date, a.ChargeId, a.Amount)).ToList(),
            live.Select(p => new BalancePayment(p.ValueDate, p.ContractAmount!.Value, p.BynAmount ?? 0))
                .Concat(refunds.Select(r => new BalancePayment(r.Date, -r.Amount, -r.BynAmount)))
                .ToList());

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

        var chargeById = stored.ToDictionary(c => c.Id);
        var onDate = balance.Charges.ToDictionary(c => c.Id);
        var reversed = allocations.Where(a => a.Reverses is not null).Select(a => a.Reverses!.Value).ToHashSet();
        var standing = allocations.Where(a => a.Reverses is null && !reversed.Contains(a.Id)).ToLookup(a => a.PaymentId);
        var reversals = allocations.Where(a => a.Reverses is not null).ToLookup(a => a.PaymentId);
        // PAY-9: the rate of the charge date against the payment date, for what was paid after it fell due.
        var fxAllocations = payments.Where(x => !x.Reversed)
            .SelectMany(x => standing[x.Payment.Id].Where(a => chargeById.ContainsKey(a.ChargeId)).Select(a =>
                new FxAllocation(a.Id, a.PaymentId, a.ChargeId, chargeById[a.ChargeId].Kind, chargeById[a.ChargeId].Number, chargeById[a.ChargeId].DueDate, x.Payment.ValueDate, a.Amount)))
            .ToList();
        var fxRates = new Dictionary<DateOnly, decimal?>();
        if (!string.Equals(account.Currency, "BYN", StringComparison.OrdinalIgnoreCase))
        {
            var rateDays = FxDifferences.Dates(fxAllocations).ToHashSet();
            if (account.BynSettlement)
            {
                rateDays.UnionWith(charges.Where(c => c.Kind != ChargeKind.Penalty && c.DueDate <= date).Select(c => c.DueDate));
            }
            foreach (var day in rateDays)
            {
                try
                {
                    fxRates[day] = (await bus.InvokeAsync<ExchangeRateDto>(new GetExchangeRate(account.Currency, day), ct)).PerUnit;
                }
                catch (NotFoundException)
                {
                    fxRates[day] = null;
                }
            }
        }

        var revisionAt = replays.Where(r => r.Cause == ReplayCause.Revision).GroupBy(r => r.CreatedAt).ToDictionary(g => g.Key, g => g.First().RevisionNumber);

        return new AccountView(
            account.ContractId,
            account.ContractNumber,
            account.Currency,
            account.Strategy,
            account.ExchangeRateMarkupPercent,
            account.PenaltyRatePerDay,
            account.OpenedOn,
            account.ReconciledThrough,
            knownOn,
            new BalanceView(
                date, balance.Charged, balance.Paid, balance.Overdue, balance.OverdueSince, balance.Advance, balance.Debt, rate?.PerUnit, rate?.RateDate,
                Byn(balance.Charged), balance.PaidByn, Byn(balance.Overdue), Byn(balance.Advance), Byn(balance.Debt)),
            charges
                .OrderBy(c => c.DueDate).ThenBy(c => c.Kind == ChargeKind.Penalty ? 0 : 1).ThenBy(c => c.Number).ThenBy(c => c.Id)
                .Select(c => new ChargeView(
                    c.Id, c.Kind, c.Number, c.DueDate, c.Amount, c.Principal, c.Income, c.Vat, c.PenaltyBase, c.PenaltyRate, onDate[c.Id].Paid,
                    onDate[c.Id].Outstanding, onDate[c.Id].State))
                .ToList(),
            payments.Select(x =>
                {
                    var p = x.Payment;
                    var lines = standing[p.Id].Where(a => chargeById.ContainsKey(a.ChargeId)).OrderBy(a => a.Date).ThenBy(a => a.Id).ToList();
                    var (state, allocated) = knownBefore is null ? (p.State, p.Allocated) : StateThen(p, x.Reversed, lines, onDate);
                    return new PaymentView(
                        p.Id, p.ValueDate, p.Amount, p.Currency, p.PayerName, p.Purpose, p.MatchedBy, state, p.ContractAmount, p.PaymentRate, p.ContractRate, p.Rate,
                        p.RateDate, p.BynAmount, allocated, x.Reversed || p.NetContractAmount is null ? 0 : p.NetContractAmount.Value - allocated,
                        x.Reversed ? p.ReversedAt : null, x.Reversed ? p.ReversedByName : null, x.Reversed ? p.ReversalReason : null,
                        lines.Select(a => new AllocationView(
                                a.Id, a.Date, a.ChargeId, chargeById[a.ChargeId].Kind, chargeById[a.ChargeId].Number, chargeById[a.ChargeId].DueDate, a.Amount,
                                a.PaymentAmount, a.FromAdvance))
                            .ToList(),
                        reversals[p.Id].Count(),
                        knownBefore is null
                            ? BillingEndpoints.ActionsOf(new BillingEndpoints.PaymentFacts(p.OwnerUnitPath, p.State, p.Refunded, p.CreatedBy), http)
                            : [],
                        p.Refunded,
                        p.Source);
                })
                .ToList(),
            stored
                .Where(c => c.Kind != ChargeKind.Penalty && c.CancelledAt < cutoff)
                .OrderBy(c => c.DueDate).ThenBy(c => c.Number).ThenBy(c => c.Id)
                .Select(c => new AnnulledChargeView(
                    c.Id, c.Kind, c.Number, c.DueDate, c.Amount, c.CancelledAt!.Value, revisionAt.GetValueOrDefault(c.CancelledAt!.Value)))
                .ToList(),
            replays.Select(ReplayView.Of).ToList(),
            FxDifferences.Compute(account.Currency, fxAllocations, d => fxRates.GetValueOrDefault(d)),
            refunds.Select(BillingEndpoints.ToView).ToList(),
            RecordActions.Of((AccountAction.Refund, knownBefore is null && RecordActions.May(http, Policies.PaymentAllocate, account.OwnerUnitPath.ToString()))),
            account.BynSettlement
                ? charges.Where(c => c.Kind != ChargeKind.Penalty).OrderBy(c => c.DueDate).ThenBy(c => c.Id)
                    .Select(c => Clause(c, onDate[c.Id], fxRates.GetValueOrDefault(c.DueDate), rate?.PerUnit)).ToList()
                : null);
    }

    private static CurrencyClauseCharge Clause(Charge charge, ChargeOnDate balance, decimal? dueRate, decimal? currentRate)
    {
        static decimal Byn(decimal value, decimal at) => Math.Round(value * at, 2, MidpointRounding.AwayFromZero);
        var outstanding = currentRate is { } current ? Byn(balance.Outstanding, current) : (decimal?)null;
        var original = dueRate is { } due ? Byn(balance.Outstanding, due) : (decimal?)null;
        return new(charge.Id, dueRate, dueRate is { } at ? Byn(charge.Amount, at) : null, outstanding, outstanding - original);
    }

    /// <summary>What the register said of a payment before <c>knownBefore</c>: from the allocations recorded by then.</summary>
    private static (PaymentState State, decimal Allocated) StateThen(Payment payment, bool reversed, List<Allocation> lines, Dictionary<long, ChargeOnDate> charges)
    {
        if (reversed)
        {
            return (PaymentState.Reversed, payment.Allocated);
        }

        if (payment.NetContractAmount is not { } total)
        {
            return (payment.State, 0);
        }

        var allocated = lines.Sum(a => a.Amount);
        var state = allocated < total ? PaymentState.Advance
            : lines.Any(a => charges.TryGetValue(a.ChargeId, out var c) && c.Outstanding > 0) ? PaymentState.Partial
            : PaymentState.Allocated;
        return (state, allocated);
    }
}
