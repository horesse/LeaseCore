using LeaseCore.Infrastructure.Auditing;

namespace LeaseCore.Billing.Domain;

/// <summary>PAY-6: what made the ledger re-allocate from a date.</summary>
public enum ReplayCause
{
    /// <summary>A revision signed later applies from its effective date: the charges after it were replaced.</summary>
    Revision = 1,

    /// <summary>A payment dated in the past was bound to the account.</summary>
    Payment,

    /// <summary>A payment was reversed (PAY-7).</summary>
    PaymentReversal,

    /// <summary>The penalty job: a payment got its rate, or a day passed.</summary>
    Job,
}

/// <summary>
/// PAY-6: a record of one re-allocation of a contract account from <see cref="From"/>: the allocations reversed and
/// made again, the penalties annulled and accrued anew, and for a revision the scheduled charges annulled and added.
/// The ledger rows themselves stay the source of truth; this is what the «Платежи» tab shows as the history of
/// re-allocations. Written only when something already stored was undone, or for every revision after the first.
/// </summary>
[NotAudited("A log of re-allocations itself (PAY-6).")]
public sealed class LedgerReplay
{
    private LedgerReplay()
    {
    }

    public long Id { get; private set; }

    public long AccountId { get; private set; }

    public ReplayCause Cause { get; private set; }

    /// <summary>The revision that replaced the charges, for <see cref="ReplayCause.Revision"/>.</summary>
    public long? RevisionId { get; private set; }

    public int? RevisionNumber { get; private set; }

    /// <summary>The payment bound or reversed, for <see cref="ReplayCause.Payment"/> and <see cref="ReplayCause.PaymentReversal"/>.</summary>
    public long? PaymentId { get; private set; }

    /// <summary>The first business date re-allocated.</summary>
    public DateOnly From { get; private set; }

    /// <summary>The ledger was replayed through this day.</summary>
    public DateOnly Through { get; private set; }

    public int ChargesAnnulled { get; private set; }

    public int ChargesAdded { get; private set; }

    public int AllocationsReversed { get; private set; }

    /// <summary>In the contract currency: the sum of the allocations reversed.</summary>
    public decimal AmountReversed { get; private set; }

    public int AllocationsMade { get; private set; }

    public decimal AmountAllocated { get; private set; }

    public int PenaltiesAnnulled { get; private set; }

    public int PenaltiesAccrued { get; private set; }

    public decimal OverdueBefore { get; private set; }

    public decimal OverdueAfter { get; private set; }

    public decimal AdvanceBefore { get; private set; }

    public decimal AdvanceAfter { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static LedgerReplay Record(long accountId, ReplayReason reason, DateOnly from, DateOnly through, ReplayCounts counts, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(counts);
        return new()
        {
            AccountId = accountId,
            Cause = reason.Cause,
            RevisionId = reason.RevisionId,
            RevisionNumber = reason.RevisionNumber,
            PaymentId = reason.PaymentId,
            From = from,
            Through = through,
            ChargesAnnulled = reason.ChargesAnnulled,
            ChargesAdded = reason.ChargesAdded,
            AllocationsReversed = counts.AllocationsReversed,
            AmountReversed = counts.AmountReversed,
            AllocationsMade = counts.AllocationsMade,
            AmountAllocated = counts.AmountAllocated,
            PenaltiesAnnulled = counts.PenaltiesAnnulled,
            PenaltiesAccrued = counts.PenaltiesAccrued,
            OverdueBefore = counts.OverdueBefore,
            OverdueAfter = counts.OverdueAfter,
            AdvanceBefore = counts.AdvanceBefore,
            AdvanceAfter = counts.AdvanceAfter,
            CreatedAt = now,
        };
    }
}

/// <summary>
/// PAY-6: why the ledger is replayed. <paramref name="From"/> is the date a revision applies from: its record names it
/// even when no payment had to move.
/// </summary>
public sealed record ReplayReason(
    ReplayCause Cause,
    long? RevisionId = null,
    int? RevisionNumber = null,
    long? PaymentId = null,
    DateOnly? From = null,
    int ChargesAnnulled = 0,
    int ChargesAdded = 0)
{
    public static ReplayReason Job { get; } = new(ReplayCause.Job);
}

/// <summary>What one replay of the ledger undid and did again.</summary>
public sealed record ReplayCounts(
    int AllocationsReversed,
    decimal AmountReversed,
    int AllocationsMade,
    decimal AmountAllocated,
    int PenaltiesAnnulled,
    int PenaltiesAccrued,
    decimal OverdueBefore,
    decimal OverdueAfter,
    decimal AdvanceBefore,
    decimal AdvanceAfter);
