using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Billing.Domain;

public enum PaymentSource
{
    Manual = 1,
    Statement,

    /// <summary>PAY-10: a part of a payment split between contracts of one client.</summary>
    Split,
}

/// <summary>PAY-2: how the payment found its contract.</summary>
public enum PaymentMatch
{
    /// <summary>The contract number is in the purpose.</summary>
    ContractNumber = 1,

    /// <summary>The payer's UNP belongs to the client of exactly one contract.</summary>
    PayerUnp,

    /// <summary>Bound by an accountant: entered for a contract or picked from the queue.</summary>
    Manual,
}

/// <summary>What the payments register shows in «Разнесение».</summary>
public enum PaymentState
{
    /// <summary>PAY-2: no contract found; waits in the queue for an accountant.</summary>
    Unmatched = 1,

    /// <summary>PAY-3: bound, but there is no NBRB rate for the date yet.</summary>
    AwaitingRate,

    /// <summary>Put on charges in full and closed every charge it touched.</summary>
    Allocated,

    /// <summary>Put on charges in full, but left a charge it touched open (a later payment may close it).</summary>
    Partial,

    /// <summary>PAY-4: some of it lies on the account as an advance.</summary>
    Advance,

    /// <summary>PAY-7: reversed; its allocations are reversed too.</summary>
    Reversed,

    /// <summary>PAY-10: split between contracts of one client; its parts are payments of their own.</summary>
    Split,
}

/// <summary>
/// PAY-2: a payment received, entered by hand or from a bank statement. Until it is bound to a contract account it
/// belongs to the unit of whoever brought it in; bound, it belongs to the account's unit (ORG-3). Binding converts it
/// into the contract currency once, at the NBRB rates of its date (PAY-3); the ledger then allocates it (PAY-4). A
/// payment is never deleted: a wrong one is reversed, which reverses its allocations (PAY-7).
/// </summary>
[VisibleWith(Permissions.PaymentRead)]
public sealed class Payment : IUnitScoped
{
    private Payment()
    {
    }

    public long Id { get; private set; }

    public PaymentSource Source { get; private set; }

    /// <summary>The statement file it came from.</summary>
    public string? StatementFile { get; private set; }

    /// <summary>A statement line's identity (date, document, payer, amount): the same line imported again is skipped.</summary>
    public string? ExternalId { get; private set; }

    /// <summary>The value date in the bank.</summary>
    public DateOnly ValueDate { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = null!;

    public string PayerName { get; private set; } = null!;

    public string? PayerUnp { get; private set; }

    public string Purpose { get; private set; } = null!;

    public string? DocumentNumber { get; private set; }

    public long? AccountId { get; private set; }

    /// <summary>PAY-10: the payment this one is a part of.</summary>
    public long? ParentId { get; private set; }

    /// <summary>PAY-10: returned to the client from the advance, in the contract currency.</summary>
    public decimal Refunded { get; private set; }

    public long? ContractId { get; private set; }

    public string? ContractNumber { get; private set; }

    public PaymentMatch? MatchedBy { get; private set; }

    /// <summary>PAY-4 «по назначению»: the charge the payment names.</summary>
    public long? TargetChargeId { get; private set; }

    public string? ContractCurrency { get; private set; }

    /// <summary>PAY-3: the payment in the contract currency; <c>null</c> until converted.</summary>
    public decimal? ContractAmount { get; private set; }

    /// <summary>NBRB BYN per unit of the payment currency on <see cref="RateDate"/>.</summary>
    public decimal? PaymentRate { get; private set; }

    /// <summary>NBRB BYN per unit of the contract currency on <see cref="RateDate"/>, with the contract's markup.</summary>
    public decimal? ContractRate { get; private set; }

    /// <summary>The date of the rates: the value date, or the last day a rate was set before it.</summary>
    public DateOnly? RateDate { get; private set; }

    /// <summary>PAY-8: what came in, in BYN at the NBRB rate (no markup).</summary>
    public decimal? BynAmount { get; private set; }

    /// <summary>The ledger's result: the part put on charges, in the contract currency.</summary>
    public decimal Allocated { get; private set; }

    public PaymentState State { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public string? CreatedByName { get; private set; }

    public DateTimeOffset? ReversedAt { get; private set; }

    public string? ReversedByName { get; private set; }

    public string? ReversalReason { get; private set; }

    public long OwnerUnitId { get; private set; }

    public LTree OwnerUnitPath { get; private set; }

    public bool IsReversed => ReversedAt is not null;

    /// <summary>What the payment brings to the account, in the contract currency: less what was refunded (PAY-10).</summary>
    public decimal? NetContractAmount => ContractAmount - Refunded;

    /// <summary>What is left of it on the account as an advance.</summary>
    public decimal Unallocated => IsReversed || NetContractAmount is not { } net ? 0 : net - Allocated;

    /// <summary>Contract currency units per payment currency unit, as applied.</summary>
    public decimal? Rate => PaymentRate / ContractRate;

    public static Payment Receive(
        PaymentSource source, string? statementFile, string? externalId, DateOnly valueDate, decimal amount, string currency, string payerName, string? payerUnp,
        string purpose, string? documentNumber, long ownerUnitId, LTree ownerUnitPath, string? by, string? byName, DateTimeOffset now, DateOnly today)
    {
        if (amount <= 0 || amount != decimal.Round(amount, 2))
        {
            throw new DomainException("Сумма платежа должна быть положительной, с точностью до копейки.");
        }

        if (valueDate > today)
        {
            throw new DomainException($"Дата платежа {valueDate:dd.MM.yyyy} ещё не наступила.");
        }

        if (string.IsNullOrWhiteSpace(payerName))
        {
            throw new DomainException("Укажите плательщика.");
        }

        return new Payment
        {
            Source = source,
            StatementFile = statementFile,
            ExternalId = externalId,
            ValueDate = valueDate,
            Amount = amount,
            Currency = currency.Trim().ToUpperInvariant(),
            PayerName = payerName.Trim(),
            PayerUnp = string.IsNullOrWhiteSpace(payerUnp) ? null : payerUnp.Trim(),
            Purpose = purpose.Trim(),
            DocumentNumber = string.IsNullOrWhiteSpace(documentNumber) ? null : documentNumber.Trim(),
            State = PaymentState.Unmatched,
            CreatedAt = now,
            CreatedBy = by,
            CreatedByName = byName,
            OwnerUnitId = ownerUnitId,
            OwnerUnitPath = ownerUnitPath,
        };
    }

    /// <summary>
    /// PAY-10: splits a payment not yet bound between contracts of one client. It stays in the register as «Разделён»;
    /// each part is a payment of its own with the same date, payer and purpose, bound to its contract.
    /// </summary>
    public IReadOnlyList<Payment> Split(IReadOnlyList<(Account Account, decimal Amount)> parts, string? by, string? byName, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(parts);
        EnsureNotReversed();
        if (State != PaymentState.Unmatched)
        {
            throw new ConflictException(State == PaymentState.Split
                ? "Платёж уже разделён."
                : $"Платёж привязан к договору {ContractNumber}: чтобы разделить его, сначала сторнируйте.");
        }

        if (parts.Count < 2 || parts.Select(p => p.Account.Id).Distinct().Count() != parts.Count)
        {
            throw new DomainException("Разделите платёж хотя бы на два разных договора.");
        }

        if (parts.Select(p => p.Account.ClientId).Distinct().Count() != 1)
        {
            throw new DomainException("Один платёж делится только между договорами одного клиента.");
        }

        if (parts.Any(p => p.Amount <= 0 || p.Amount != decimal.Round(p.Amount, 2)))
        {
            throw new DomainException("Сумма каждой части больше нуля, с точностью до копейки.");
        }

        if (parts.Sum(p => p.Amount) is var sum && sum != Amount)
        {
            throw new DomainException($"Сумма частей {sum:0.00} {Currency} не равна платежу {Amount:0.00} {Currency}.");
        }

        State = PaymentState.Split;
        return parts.Select(p =>
            {
                var part = new Payment
                {
                    Source = PaymentSource.Split,
                    StatementFile = StatementFile,
                    ValueDate = ValueDate,
                    Amount = p.Amount,
                    Currency = Currency,
                    PayerName = PayerName,
                    PayerUnp = PayerUnp,
                    Purpose = Purpose,
                    DocumentNumber = DocumentNumber,
                    ParentId = Id,
                    State = PaymentState.Unmatched,
                    CreatedAt = now,
                    CreatedBy = by,
                    CreatedByName = byName,
                    OwnerUnitId = OwnerUnitId,
                    OwnerUnitPath = OwnerUnitPath,
                };
                part.Bind(p.Account, PaymentMatch.Manual, null);
                return part;
            })
            .ToList();
    }

    /// <summary>PAY-10: returns <paramref name="amount"/> of what lies unallocated on the account to the client.</summary>
    public void Refund(decimal amount)
    {
        EnsureNotReversed();
        if (amount <= 0 || amount > Unallocated)
        {
            throw new InvalidOperationException($"A refund of {amount} exceeds what is unallocated of payment {Id}.");
        }

        Refunded += amount;
        Allocate(Allocated, State == PaymentState.Allocated);
    }

    /// <summary>PAY-2: binds the payment to a contract account; it moves to the account's unit.</summary>
    public void Bind(Account account, PaymentMatch match, long? targetChargeId)
    {
        ArgumentNullException.ThrowIfNull(account);
        EnsureNotReversed();
        if (AccountId is not null)
        {
            throw new ConflictException($"Платёж уже привязан к договору {ContractNumber}.");
        }

        if (ValueDate < account.OpenedOn)
        {
            throw new DomainException($"Платёж от {ValueDate:dd.MM.yyyy} раньше договора {account.ContractNumber} от {account.OpenedOn:dd.MM.yyyy}.");
        }

        AccountId = account.Id;
        ContractId = account.ContractId;
        ContractNumber = account.ContractNumber;
        ContractCurrency = account.Currency;
        MatchedBy = match;
        TargetChargeId = targetChargeId;
        OwnerUnitId = account.OwnerUnitId;
        OwnerUnitPath = account.OwnerUnitPath;
        State = PaymentState.AwaitingRate;
    }

    /// <summary>
    /// PAY-3: converts the payment at the NBRB rates of its date (BYN per unit), cross via BYN; the contract currency's
    /// rate is raised by <paramref name="markupPercent"/>. The same currency converts one to one.
    /// </summary>
    public void Convert(DateOnly rateDate, decimal paymentRate, decimal contractRate, decimal markupPercent)
    {
        EnsureNotReversed();
        if (ContractCurrency is null)
        {
            throw new InvalidOperationException("A payment is converted after it is bound.");
        }

        var applied = Currency == ContractCurrency ? paymentRate : contractRate * (1 + markupPercent / 100m);
        var contractAmount = Math.Round(Amount * paymentRate / applied, 2, MidpointRounding.AwayFromZero);
        if (contractAmount <= 0)
        {
            throw new DomainException($"Платёж {Amount:0.00} {Currency} слишком мал для пересчёта в {ContractCurrency}.");
        }

        RateDate = rateDate;
        PaymentRate = paymentRate;
        ContractRate = applied;
        ContractAmount = contractAmount;
        BynAmount = Math.Round(Amount * paymentRate, 2, MidpointRounding.AwayFromZero);
        State = PaymentState.Advance;
    }

    /// <summary>The ledger's result for the payment.</summary>
    public void Allocate(decimal allocated, bool closesEveryCharge)
    {
        if (IsReversed || NetContractAmount is not { } total)
        {
            return;
        }

        Allocated = allocated;
        State = allocated < total ? PaymentState.Advance : closesEveryCharge ? PaymentState.Allocated : PaymentState.Partial;
    }

    /// <summary>PAY-7: the payment was wrong (a duplicate, another payer's); the ledger reverses its allocations.</summary>
    public void Reverse(string reason, string? byName, DateTimeOffset now)
    {
        EnsureNotReversed();
        if (State == PaymentState.Split)
        {
            throw new ConflictException("Платёж разделён между договорами: сторнируйте его части.");
        }

        if (Refunded > 0)
        {
            throw new ConflictException($"С платежа уже возвращено {Refunded:0.00} {ContractCurrency}: сторно невозможно.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Укажите причину сторно.");
        }

        ReversedAt = now;
        ReversedByName = byName;
        ReversalReason = reason.Trim();
        State = PaymentState.Reversed;
    }

    private void EnsureNotReversed()
    {
        if (IsReversed)
        {
            throw new ConflictException("Платёж сторнирован.");
        }
    }
}
