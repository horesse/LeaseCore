using LeaseCore.Infrastructure.Auditing;

namespace LeaseCore.Billing.Domain;

/// <summary>
/// PAY-10: an overpayment returned to the client. It is taken from what lies on the account as an advance, from the
/// latest payments first; <see cref="Payment.Refunded"/> keeps each payment's part, this row the fact of the refund.
/// Never changed: a refund made by mistake is a new payment from the client.
/// </summary>
public sealed class Refund : IAuditedPart
{
    private Refund()
    {
    }

    public long Id { get; private set; }

    public long AccountId { get; private set; }

    /// <summary>The business date the money left.</summary>
    public DateOnly Date { get; private set; }

    /// <summary>In the contract currency.</summary>
    public decimal Amount { get; private set; }

    /// <summary>In BYN at the rates the refunded payments came in at: what the account received and now gives back.</summary>
    public decimal BynAmount { get; private set; }

    public string Reason { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public string? CreatedByName { get; private set; }

    Type IAuditedPart.AuditRootType => typeof(Account);

    long IAuditedPart.AuditRootId => AccountId;

    public static Refund Create(long accountId, DateOnly date, decimal amount, decimal bynAmount, string reason, string? by, string? byName, DateTimeOffset now) => new()
    {
        AccountId = accountId,
        Date = date,
        Amount = amount,
        BynAmount = bynAmount,
        Reason = reason.Trim(),
        CreatedAt = now,
        CreatedBy = by,
        CreatedByName = byName,
    };
}
