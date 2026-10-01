using System.Text.RegularExpressions;
using LeaseCore.Billing.Contracts;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;
using LeaseCore.Billing.Persistence;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Payments;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace LeaseCore.Billing.Payments;

/// <summary>Who does something, from the token.</summary>
public sealed record Actor(string? Subject, string? Name);

/// <param name="Duplicates">Lines imported before, skipped.</param>
/// <param name="Unmatched">PAY-2: lines left in the queue for manual binding.</param>
public sealed record StatementImport(string FileName, int Imported, int Duplicates, int Matched, int Unmatched);

/// <summary>PAY-2: a payment entered by hand, for a contract or to be matched like a statement line.</summary>
/// <param name="TargetChargeId">PAY-4 «по назначению»: the charge the payer named.</param>
/// <summary>PAY-10: a part of a split payment, in the payment currency.</summary>
public sealed record SplitPart(long ContractId, decimal Amount);

public sealed record ManualPayment(
    long? ContractId, DateOnly ValueDate, decimal Amount, string Currency, string PayerName, string? PayerUnp, string? Purpose, long? TargetChargeId);

/// <summary>
/// PAY-2: payments come in by hand or from a bank statement. A payment is matched to a contract account by a contract
/// number in its purpose, else by the payer's UNP when it is the client of exactly one account; what is not found
/// waits in the queue for an accountant. Matching looks at every account of the tenant (the statement is the whole
/// bank's), so an accountant of one unit can bind a payment of another; the payment then belongs to the account's
/// unit. Each change replays the touched ledgers in the same transaction (PAY-3–5) and tells the registers through
/// the outbox.
/// </summary>
[SystemHandler("Statement import: a payment is matched against every contract account of the tenant, whatever unit the accountant is in.")]
public sealed partial class PaymentIntake(
    IDbContextOutbox<BillingDbContext> outbox, ContractLedger ledger, UnitScope scope, IMessageBus bus, TimeProvider clock, ILogger<PaymentIntake> logger)
{
    public async Task<StatementImport> ImportAsync(string fileName, string text, Actor actor, CancellationToken ct)
    {
        var parsed = StatementCsv.Parse(text);
        var today = Today();
        var errors = parsed.Errors
            .Concat(parsed.Lines.Where(l => l.Date > today).Select(l => $"Строка {l.Line}: дата {l.Date:dd.MM.yyyy} ещё не наступила."))
            .ToList();
        if (errors.Count > 0)
        {
            throw new DomainValidationException($"Выписка {fileName} не загружена: {string.Join(" ", errors)}", new Dictionary<string, string[]> { ["file"] = [.. errors] });
        }

        var db = outbox.DbContext;
        var ids = parsed.Lines.Select(l => l.ExternalId).Distinct().ToList();
        var known = (await db.Payments.IgnoreQueryFilters().Where(p => p.ExternalId != null && ids.Contains(p.ExternalId)).Select(p => p.ExternalId!).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        var fresh = parsed.Lines.Where(l => known.Add(l.ExternalId)).ToList();

        var (unitId, unitPath) = scope.RequireUnit();
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var payments = fresh
            .Select(l => Payment.Receive(
                PaymentSource.Statement, fileName, l.ExternalId, l.Date, l.Amount, l.Currency, l.Payer, l.PayerUnp, l.Purpose, l.Document, unitId, unitPath,
                actor.Subject, actor.Name, now, today))
            .ToList();
        db.Payments.AddRange(payments);
        await db.SaveChangesAsync(ct);

        var accounts = new Dictionary<long, Account>();
        foreach (var payment in payments)
        {
            if (await MatchAsync(db, payment, ct) is { } match && await AutoBindAsync(payment, match.Account, match.How, ct))
            {
                accounts.TryAdd(match.Account.Id, match.Account);
            }
        }

        await SaveAsync(accounts.Values, payments.Where(p => p.AccountId is not null), today, now, new ReplayReason(ReplayCause.Payment), ct);
        var matched = payments.Count(p => p.AccountId is not null);
        BillingLog.StatementImported(logger, fileName, payments.Count, parsed.Lines.Count - payments.Count, matched, payments.Count - matched);
        return new StatementImport(fileName, payments.Count, parsed.Lines.Count - payments.Count, matched, payments.Count - matched);
    }

    public async Task<Payment> EnterAsync(ManualPayment request, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var db = outbox.DbContext;
        var today = Today();
        var now = clock.GetUtcNow();
        var (unitId, unitPath) = scope.RequireUnit();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var payment = Payment.Receive(
            PaymentSource.Manual, null, null, request.ValueDate, request.Amount, request.Currency, request.PayerName, request.PayerUnp, request.Purpose ?? "",
            null, unitId, unitPath, actor.Subject, actor.Name, now, today);
        db.Payments.Add(payment);
        await db.SaveChangesAsync(ct);

        Account? account = null;
        if (request.ContractId is { } contractId)
        {
            account = await VisibleAccountAsync(db, contractId, ct);
            payment.Bind(account, PaymentMatch.Manual, await TargetAsync(db, account, request.TargetChargeId, ct));
        }
        else if (await MatchAsync(db, payment, ct) is { } match && await AutoBindAsync(payment, match.Account, match.How, ct))
        {
            account = match.Account;
        }

        await SaveAsync(account is null ? [] : [account], account is null ? [] : [payment], today, now, new ReplayReason(ReplayCause.Payment, PaymentId: payment.Id), ct);
        BillingLog.Entered(logger, payment.Id, payment.Amount, payment.Currency, payment.ValueDate, account?.ContractNumber ?? "unidentified");
        return payment;
    }

    /// <summary>PAY-2: an accountant binds a payment from the queue to a contract.</summary>
    public async Task<Payment> AssignAsync(long paymentId, long contractId, long? targetChargeId, CancellationToken ct)
    {
        var db = outbox.DbContext;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var payment = await db.Payments.SingleOrDefaultAsync(p => p.Id == paymentId, ct) ?? throw new NotFoundException($"Платёж {paymentId} не найден.");
        var account = await VisibleAccountAsync(db, contractId, ct);
        payment.Bind(account, PaymentMatch.Manual, await TargetAsync(db, account, targetChargeId, ct));
        await SaveAsync([account], [payment], Today(), clock.GetUtcNow(), new ReplayReason(ReplayCause.Payment, PaymentId: payment.Id), ct);
        BillingLog.Assigned(logger, payment.Id, account.ContractNumber);
        return payment;
    }

    /// <summary>PAY-7: reverses a payment; its allocations are reversed by new rows and the ledger replayed from its date.</summary>
    public async Task<Payment> ReverseAsync(long paymentId, string reason, Actor actor, CancellationToken ct)
    {
        var db = outbox.DbContext;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var payment = await db.Payments.SingleOrDefaultAsync(p => p.Id == paymentId, ct) ?? throw new NotFoundException($"Платёж {paymentId} не найден.");
        var now = clock.GetUtcNow();
        payment.Reverse(reason, actor.Name, now);
        var account = payment.AccountId is { } accountId ? await db.Accounts.IgnoreQueryFilters().SingleAsync(a => a.Id == accountId, ct) : null;
        await SaveAsync(account is null ? [] : [account], [], Today(), now, new ReplayReason(ReplayCause.PaymentReversal, PaymentId: payment.Id), ct);
        BillingLog.Reversed(logger, payment.Id);
        return payment;
    }

    /// <summary>PAY-2: by a contract number in the purpose, else by the payer's UNP; <c>null</c> when none or several fit.</summary>
    /// <summary>PAY-10: one payment of a client between several of its contracts; each part is allocated on its own account.</summary>
    public async Task<IReadOnlyList<Payment>> SplitAsync(long paymentId, IReadOnlyList<SplitPart> parts, Actor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var db = outbox.DbContext;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var payment = await db.Payments.SingleOrDefaultAsync(p => p.Id == paymentId, ct) ?? throw new NotFoundException($"Платёж {paymentId} не найден.");
        var accounts = new List<(Account Account, decimal Amount)>();
        foreach (var part in parts)
        {
            accounts.Add((await VisibleAccountAsync(db, part.ContractId, ct), part.Amount));
        }

        if (accounts.FirstOrDefault(a => payment.ValueDate < a.Account.OpenedOn) is { Account: { } early })
        {
            throw new DomainException($"Платёж от {payment.ValueDate:dd.MM.yyyy} раньше договора {early.ContractNumber} от {early.OpenedOn:dd.MM.yyyy}.");
        }

        var split = payment.Split(accounts, actor.Subject, actor.Name, clock.GetUtcNow());
        db.Payments.AddRange(split);
        await SaveAsync(accounts.Select(a => a.Account), split, Today(), clock.GetUtcNow(), new ReplayReason(ReplayCause.Payment, PaymentId: payment.Id), ct);
        BillingLog.Split(logger, payment.Id, string.Join(", ", accounts.Select(a => a.Account.ContractNumber)));
        return split;
    }

    /// <summary>
    /// PAY-10: returns an overpayment to the client today. It is taken from the advance on the account, from the latest
    /// payments first, so the money that came earlier keeps paying the charges.
    /// </summary>
    public async Task<Refund> RefundAsync(long contractId, decimal amount, string reason, Actor actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainValidationException("Возврат не оформлен.", new Dictionary<string, string[]> { ["reason"] = ["Укажите основание возврата."] });
        }

        if (amount <= 0 || amount != decimal.Round(amount, 2))
        {
            throw new DomainValidationException("Возврат не оформлен.", new Dictionary<string, string[]> { ["amount"] = ["Сумма больше нуля, с точностью до копейки."] });
        }

        var db = outbox.DbContext;
        var today = Today();
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var account = await VisibleAccountAsync(db, contractId, ct);
        await ledger.ReconcileAsync(db, account, today, now, new ReplayReason(ReplayCause.Payment), ct);
        if (amount > account.Advance)
        {
            throw new DomainValidationException(
                "Возврат не оформлен.",
                new Dictionary<string, string[]> { ["amount"] = [$"На счёте переплата {account.Advance:#,0.00} {account.Currency}: вернуть можно не больше."] });
        }

        var payments = await db.Payments.IgnoreQueryFilters()
            .Where(p => p.AccountId == account.Id && p.ReversedAt == null && p.ContractAmount != null && p.ValueDate <= today)
            .OrderByDescending(p => p.ValueDate).ThenByDescending(p => p.Id)
            .ToListAsync(ct);
        var left = amount;
        var byn = 0m;
        foreach (var payment in payments.Where(p => p.Unallocated > 0))
        {
            var part = Math.Min(left, payment.Unallocated);
            payment.Refund(part);
            byn += Math.Round(payment.BynAmount!.Value * part / payment.ContractAmount!.Value, 2, MidpointRounding.AwayFromZero);
            left -= part;
            if (left == 0)
            {
                break;
            }
        }

        if (left > 0)
        {
            throw new ConflictException("Переплата изменилась, пока оформлялся возврат. Обновите страницу.");
        }

        var refund = Refund.Create(account.Id, today, amount, byn, reason, actor.Subject, actor.Name, now);
        db.Refunds.Add(refund);
        await SaveAsync([account], [], today, now, new ReplayReason(ReplayCause.Payment), ct);
        BillingLog.Refunded(logger, amount, account.Currency, account.ContractNumber);
        return refund;
    }

    private static async Task<(Account Account, PaymentMatch How)?> MatchAsync(BillingDbContext db, Payment payment, CancellationToken ct)
    {
        var tokens = ContractNumberLike().Matches(payment.Purpose).Select(m => m.Value.ToUpperInvariant()).Distinct().ToList();
        if (tokens.Count > 0)
        {
            var byNumber = await db.Accounts.IgnoreQueryFilters().Where(a => tokens.Contains(a.ContractNumber.ToUpper())).ToListAsync(ct);
            if (byNumber.Count == 1)
            {
                return (byNumber[0], PaymentMatch.ContractNumber);
            }

            if (byNumber.Count > 1)
            {
                return null;
            }
        }

        if (payment.PayerUnp is { } unp)
        {
            var byUnp = await db.Accounts.IgnoreQueryFilters().Where(a => a.ClientUnp == unp).OrderBy(a => a.Id).Take(2).ToListAsync(ct);
            if (byUnp.Count == 1)
            {
                return (byUnp[0], PaymentMatch.PayerUnp);
            }
        }

        return null;
    }

    /// <summary>
    /// PRD-8: a payment found by the number or the UNP goes to the contract by itself unless it is in another currency
    /// and the contract's product accepts the contract currency only; then it waits in the queue for an accountant.
    /// </summary>
    private async Task<bool> AutoBindAsync(Payment payment, Account account, PaymentMatch how, CancellationToken ct)
    {
        if (payment.Currency != account.Currency
            && (await bus.InvokeAsync<ContractForeignCurrencyRule>(new GetContractForeignCurrencyRule(account.ContractId), ct)).Rule == ForeignCurrencyRule.ContractCurrencyOnly)
        {
            BillingLog.ForeignCurrencyNotAccepted(logger, payment.Id, payment.Currency, account.ContractNumber);
            return false;
        }

        return TryBind(payment, account, how, null);
    }

    /// <summary>A payment older than the contract stays in the queue: it cannot be for it.</summary>
    private static bool TryBind(Payment payment, Account account, PaymentMatch how, long? target)
    {
        if (payment.ValueDate < account.OpenedOn)
        {
            return false;
        }

        payment.Bind(account, how, target);
        return true;
    }

    /// <summary>ORG-4: an accountant binds only to a contract it sees.</summary>
    private static async Task<Account> VisibleAccountAsync(BillingDbContext db, long contractId, CancellationToken ct) =>
        await db.Accounts.SingleOrDefaultAsync(a => a.ContractId == contractId, ct)
            ?? throw new NotFoundException($"Лицевой счёт договора {contractId} не найден или недоступен.");

    private static async Task<long?> TargetAsync(BillingDbContext db, Account account, long? chargeId, CancellationToken ct)
    {
        if (chargeId is not { } id)
        {
            return null;
        }

        return await db.Charges.AnyAsync(c => c.Id == id && c.AccountId == account.Id && c.CancelledAt == null, ct)
            ? id
            : throw new DomainException($"Начисление {id} не относится к договору {account.ContractNumber}.");
    }

    /// <summary>Replays the touched ledgers, puts <see cref="AccountChanged"/> into the outbox and commits.</summary>
    /// <param name="received">PAY-2: the payments this call bound to a contract; Informing hears of each.</param>
    private async Task SaveAsync(
        IEnumerable<Account> accounts, IEnumerable<Payment> received, DateOnly today, DateTimeOffset now, ReplayReason reason, CancellationToken ct)
    {
        var db = outbox.DbContext;
        await db.SaveChangesAsync(ct);
        foreach (var payment in received.Where(p => p.ContractId is not null))
        {
            await outbox.PublishAsync(new PaymentReceived(payment.ContractId!.Value, payment.Id, payment.Amount, payment.Currency, payment.ValueDate));
        }

        foreach (var account in accounts)
        {
            var overdueSince = account.OverdueSince;
            await ledger.ReconcileAsync(db, account, today, now, reason, ct);
            await outbox.PublishAsync(new AccountChanged(account.ContractId));
            if (OverdueNotice.For(account, overdueSince, now) is { } notice)
            {
                await outbox.PublishAsync(notice);
            }

            if (OverdueNotice.Event(account, overdueSince) is { } overdue)
            {
                await outbox.PublishAsync(overdue);
            }
        }

        await outbox.SaveChangesAndFlushMessagesAsync(ct);
    }

    private DateOnly Today() => DateOnly.FromDateTime(clock.GetLocalNow().Date);

    /// <summary>Contract numbers look like «AGRO-2026-000017»: letters and digits in two or more parts joined by hyphens.</summary>
    [GeneratedRegex(@"[\p{L}\p{N}_]+(?:-[\p{L}\p{N}_]+)+")]
    private static partial Regex ContractNumberLike();
}
