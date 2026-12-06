using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Billing.Domain;

/// <summary>PAY-4: the order money is put on charges; the product sets the default (PRD-1).</summary>
public enum AllocationStrategy
{
    /// <summary>Penalties, then overdue, then current charges, oldest first.</summary>
    PenaltiesOverdueCurrent = 1,

    /// <summary>The charge the payer named first, then as <see cref="PenaltiesOverdueCurrent"/>.</summary>
    ByPurpose,
}

/// <summary>
/// The contract account (ContractAccount): the charges, payments and allocations of one contract, in the contract
/// currency. Opened when the first revision is signed; owned by the contract's unit (ORG-3), a partner never sees it
/// (E7). The terms of the rate, the allocation order and the penalty are the revision's (PAY-3–5). The summary fields
/// are what the ledger computed through <see cref="ReconciledThrough"/>; the register shows them (SRC-1).
/// </summary>
[VisibleWith(Permissions.PaymentRead)]
public sealed class Account : IUnitScoped
{
    private Account()
    {
    }

    public long Id { get; private set; }

    public long ContractId { get; private set; }

    public string ContractNumber { get; private set; } = null!;

    public long ClientId { get; private set; }

    public string ClientName { get; private set; } = null!;

    /// <summary>PAY-2: a statement line with this payer UNP goes to the account.</summary>
    public string? ClientUnp { get; private set; }

    public string Currency { get; private set; } = null!;

    public bool BynSettlement { get; private set; }

    /// <summary>The latest revision whose schedule the charges come from (PAY-1, PAY-6).</summary>
    public long RevisionId { get; private set; }

    public DateOnly OpenedOn { get; private set; }

    /// <summary>PAY-3: the NBRB rate of the contract currency on the payment date, plus this percent.</summary>
    public decimal ExchangeRateMarkupPercent { get; private set; }

    public AllocationStrategy Strategy { get; private set; }

    /// <summary>PAY-5: percent of the overdue amount per day.</summary>
    public decimal PenaltyRatePerDay { get; private set; }

    /// <summary>The last day the ledger was replayed through (penalties included); <c>null</c> before the first run.</summary>
    public DateOnly? ReconciledThrough { get; private set; }

    /// <summary>What was overdue at the end of <see cref="ReconciledThrough"/>.</summary>
    public decimal Overdue { get; private set; }

    /// <summary>The due date of the oldest overdue charge.</summary>
    public DateOnly? OverdueSince { get; private set; }

    /// <summary>Money on the account not yet set off (PAY-4).</summary>
    public decimal Advance { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public long OwnerUnitId { get; private set; }

    public LTree OwnerUnitPath { get; private set; }

    public static Account Open(
        long contractId, string contractNumber, long clientId, string clientName, string? clientUnp, string currency, long revisionId, DateOnly openedOn,
        decimal markupPercent, AllocationStrategy strategy, decimal penaltyRatePerDay, long ownerUnitId, LTree ownerUnitPath, DateTimeOffset now,
        bool bynSettlement = false) => new()
        {
            ContractId = contractId,
            ContractNumber = contractNumber,
            ClientId = clientId,
            ClientName = clientName,
            ClientUnp = string.IsNullOrWhiteSpace(clientUnp) ? null : clientUnp.Trim(),
            Currency = currency,
            BynSettlement = bynSettlement,
            RevisionId = revisionId,
            OpenedOn = openedOn,
            ExchangeRateMarkupPercent = markupPercent,
            Strategy = strategy,
            PenaltyRatePerDay = penaltyRatePerDay,
            OpenedAt = now,
            OwnerUnitId = ownerUnitId,
            OwnerUnitPath = ownerUnitPath,
        };

    /// <summary>PAY-6: the charges now come from a later revision; <c>false</c> when it is not later than the current one.</summary>
    public bool Follow(long revisionId)
    {
        if (revisionId <= RevisionId)
        {
            return false;
        }

        RevisionId = revisionId;
        return true;
    }

    /// <summary>Records what the ledger computed through <paramref name="through"/>; <c>true</c> when the register must follow.</summary>
    public bool Summarize(DateOnly through, decimal overdue, DateOnly? overdueSince, decimal advance)
    {
        var changed = Overdue != overdue || OverdueSince != overdueSince || Advance != advance;
        ReconciledThrough = through;
        Overdue = overdue;
        OverdueSince = overdueSince;
        Advance = advance;
        return changed;
    }
}
