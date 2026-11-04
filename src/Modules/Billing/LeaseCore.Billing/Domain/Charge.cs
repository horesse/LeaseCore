using LeaseCore.Infrastructure.Auditing;

namespace LeaseCore.Billing.Domain;

/// <summary>PAY-1 kinds of charges.</summary>
public enum ChargeKind
{
    Advance = 1,
    Lease,
    Buyout,
    Commission,
    Penalty,
}

/// <summary>
/// PAY-1: a planned payment (начисление) of a contract account in the contract currency. Scheduled charges come from
/// the lines of the revision's schedule and the commission; penalties are accrued by the ledger, one per day (PAY-5).
/// A charge is read through its account, so the account's visibility applies. It is never deleted: when a replay of
/// the ledger no longer yields a penalty, the charge is annulled (<see cref="CancelledAt"/>), and a new revision will
/// annul the scheduled charges after its effective date the same way (PAY-6).
/// </summary>
[NotAudited("Derived by the system from signed revisions and the ledger; the revision and the payment are audited.")]
public sealed class Charge
{
    private Charge()
    {
    }

    public long Id { get; private set; }

    public long AccountId { get; private set; }

    /// <summary>The revision the charge came from; <c>null</c> for a penalty.</summary>
    public long? RevisionId { get; private set; }

    public ChargeKind Kind { get; private set; }

    /// <summary>The number of a lease payment in the schedule; 0 for the other kinds.</summary>
    public int Number { get; private set; }

    public DateOnly DueDate { get; private set; }

    /// <summary>In the contract currency, VAT included.</summary>
    public decimal Amount { get; private set; }

    public decimal? Principal { get; private set; }

    public decimal? Income { get; private set; }

    public decimal? Vat { get; private set; }

    /// <summary>PAY-5: what was overdue at the end of the day before, and the rate applied to it.</summary>
    public decimal? PenaltyBase { get; private set; }

    public decimal? PenaltyRate { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public static Charge Scheduled(
        long accountId, long revisionId, ChargeKind kind, int number, DateOnly due, decimal amount, decimal? principal, decimal? income, decimal? vat, DateTimeOffset now) => new()
        {
            AccountId = accountId,
            RevisionId = revisionId,
            Kind = kind,
            Number = number,
            DueDate = due,
            Amount = amount,
            Principal = principal,
            Income = income,
            Vat = vat,
            CreatedAt = now,
        };

    public static Charge Penalty(long accountId, DateOnly day, decimal @base, decimal rate, decimal amount, DateTimeOffset now) => new()
    {
        AccountId = accountId,
        Kind = ChargeKind.Penalty,
        DueDate = day,
        Amount = amount,
        PenaltyBase = @base,
        PenaltyRate = rate,
        CreatedAt = now,
    };

    public void Cancel(DateTimeOffset now) => CancelledAt ??= now;
}
