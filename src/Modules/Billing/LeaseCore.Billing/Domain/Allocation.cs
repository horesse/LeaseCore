using LeaseCore.Infrastructure.Auditing;

namespace LeaseCore.Billing.Domain;

/// <summary>
/// PAY-3, PAY-4, PAY-7: a part of a payment put on a charge. Append-only (a database trigger refuses updates and
/// deletes): an allocation is undone by a reversal that <see cref="Reverses"/> it with the opposite amounts, dated the
/// same business day, so a balance on any date sums both to zero. The rate and the amounts in both currencies are
/// fixed in the row.
/// </summary>
[NotAudited("The append-only ledger is a journal itself (PAY-7).")]
public sealed class Allocation
{
    private Allocation()
    {
    }

    public long Id { get; private set; }

    public long AccountId { get; private set; }

    public long PaymentId { get; private set; }

    public long ChargeId { get; private set; }

    /// <summary>The business date the money was put on the charge: the payment date, or the due date for an advance set off.</summary>
    public DateOnly Date { get; private set; }

    /// <summary>In the contract currency; negative in a reversal.</summary>
    public decimal Amount { get; private set; }

    /// <summary>In the payment currency; negative in a reversal.</summary>
    public decimal PaymentAmount { get; private set; }

    public string PaymentCurrency { get; private set; } = null!;

    /// <summary>PAY-3: contract currency units per payment currency unit, as applied (NBRB, cross via BYN, with the markup).</summary>
    public decimal Rate { get; private set; }

    /// <summary>PAY-4: the money lay on the account as an advance and was set off when the charge fell due.</summary>
    public bool FromAdvance { get; private set; }

    /// <summary>The allocation this row reverses (PAY-7).</summary>
    public long? Reverses { get; private set; }

    public string? Reason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public bool IsReversal => Reverses is not null;

    public static Allocation Create(
        long accountId, long paymentId, long chargeId, DateOnly date, decimal amount, decimal paymentAmount, string paymentCurrency, decimal rate, bool fromAdvance,
        DateTimeOffset now) => new()
        {
            AccountId = accountId,
            PaymentId = paymentId,
            ChargeId = chargeId,
            Date = date,
            Amount = amount,
            PaymentAmount = paymentAmount,
            PaymentCurrency = paymentCurrency,
            Rate = rate,
            FromAdvance = fromAdvance,
            CreatedAt = now,
        };

    public Allocation Reverse(string reason, DateTimeOffset now) => new()
    {
        AccountId = AccountId,
        PaymentId = PaymentId,
        ChargeId = ChargeId,
        Date = Date,
        Amount = -Amount,
        PaymentAmount = -PaymentAmount,
        PaymentCurrency = PaymentCurrency,
        Rate = Rate,
        FromAdvance = FromAdvance,
        Reverses = Id,
        Reason = reason,
        CreatedAt = now,
    };
}
