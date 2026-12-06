using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;
using LeaseCore.Billing.Payments;

namespace LeaseCore.Billing.Endpoints;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

/// <summary>A page of the payments register; <see cref="Unmatched"/> counts the queue for the tab's badge.</summary>
public sealed record PaymentPage(IReadOnlyList<PaymentRow> Items, int Total, int Page, int PageSize, int Unmatched);

/// <summary>A row of the payments register (PAY-2, SRC-1); <c>Actions</c> are what the caller may do with it now (ORG-20).</summary>
public sealed record PaymentRow(
    long Id,
    DateOnly ValueDate,
    string PayerName,
    string? PayerUnp,
    string Purpose,
    decimal Amount,
    string Currency,
    long? ContractId,
    string? ContractNumber,
    PaymentMatch? MatchedBy,
    PaymentState State,
    decimal? ContractAmount,
    string? ContractCurrency,
    decimal Allocated,
    PaymentSource Source,
    string? StatementFile,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    IReadOnlyList<PaymentAction> Actions);

/// <summary>ORG-20: a step the caller may take on a payment; each is one endpoint.</summary>
public enum PaymentAction
{
    /// <summary>Bind to a contract from the queue (PAY-2).</summary>
    Bind,

    /// <summary>Split between contracts of one client (PAY-10).</summary>
    Split,

    /// <summary>Reverse (PAY-7); not offered to the one who registered the payment (ORG-21).</summary>
    Reverse,
}

/// <summary>
/// PAY-8: the contract's «Платежи» tab: the account, its balance on the date, charges and payments. PAY-6: the scheduled
/// charges annulled by later revisions and the history of re-allocations; PAY-9: the FX differences in BYN; with <see cref="KnownOn"/>, all of it as the
/// ledger stood at the end of that day.
/// </summary>
public sealed record AccountView(
    long ContractId,
    string ContractNumber,
    string Currency,
    AllocationStrategy Strategy,
    decimal ExchangeRateMarkupPercent,
    decimal PenaltyRatePerDay,
    DateOnly OpenedOn,
    DateOnly? ReconciledThrough,
    DateOnly? KnownOn,
    BalanceView Balance,
    IReadOnlyList<ChargeView> Charges,
    IReadOnlyList<PaymentView> Payments,
    IReadOnlyList<AnnulledChargeView> Annulled,
    IReadOnlyList<ReplayView> Replays,
    IReadOnlyList<FxDifference> FxDifferences,
    IReadOnlyList<RefundView> Refunds,
    IReadOnlyList<AccountAction> Actions,
    IReadOnlyList<CurrencyClauseCharge>? CurrencyClause = null);

public sealed record CurrencyClauseCharge(
    long ChargeId, decimal? DueRate, decimal? BynAtDue, decimal? BynOutstanding, decimal? BynRemeasurement);

/// <summary>ORG-20: a step the caller may take on a contract's account; none on the ledger as it stood (PAY-6).</summary>
public enum AccountAction
{
    /// <summary>Return an overpayment to the client (PAY-10).</summary>
    Refund,
}

/// <summary>PAY-10: an overpayment returned to the client.</summary>
public sealed record RefundView(long Id, DateOnly Date, decimal Amount, decimal BynAmount, string Reason, DateTimeOffset CreatedAt, string? CreatedByName);

/// <summary>PAY-10: the parts of a payment, one per contract of the same client, in the payment currency; they add up to the payment.</summary>
public sealed record SplitPaymentRequest(IReadOnlyList<SplitPart> Parts);

/// <summary>PAY-10: return <paramref name="Amount"/> of the overpayment, in the contract currency, today.</summary>
public sealed record RefundRequest(decimal Amount, string Reason);

/// <summary>PAY-6: a scheduled charge a later revision replaced; <see cref="RevisionNumber"/> is that revision.</summary>
public sealed record AnnulledChargeView(long Id, ChargeKind Kind, int Number, DateOnly DueDate, decimal Amount, DateTimeOffset AnnulledAt, int? RevisionNumber);

/// <summary>PAY-6: one re-allocation of the account, newest first.</summary>
public sealed record ReplayView(
    long Id,
    ReplayCause Cause,
    int? RevisionNumber,
    long? PaymentId,
    DateOnly From,
    DateOnly Through,
    int ChargesAnnulled,
    int ChargesAdded,
    int AllocationsReversed,
    decimal AmountReversed,
    int AllocationsMade,
    decimal AmountAllocated,
    int PenaltiesAnnulled,
    int PenaltiesAccrued,
    decimal OverdueBefore,
    decimal OverdueAfter,
    decimal AdvanceBefore,
    decimal AdvanceAfter,
    DateTimeOffset CreatedAt)
{
    public static ReplayView Of(LedgerReplay r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(
            r.Id, r.Cause, r.RevisionNumber, r.PaymentId, r.From, r.Through, r.ChargesAnnulled, r.ChargesAdded, r.AllocationsReversed, r.AmountReversed,
            r.AllocationsMade, r.AmountAllocated, r.PenaltiesAnnulled, r.PenaltiesAccrued, r.OverdueBefore, r.OverdueAfter, r.AdvanceBefore, r.AdvanceAfter,
            r.CreatedAt);
    }
}

/// <summary>Amounts in the contract currency; the <c>Byn</c> ones at the rate on the date, <see cref="PaidByn"/> as received.</summary>
public sealed record BalanceView(
    DateOnly Date,
    decimal Charged,
    decimal Paid,
    decimal Overdue,
    DateOnly? OverdueSince,
    decimal Advance,
    decimal Debt,
    decimal? Rate,
    DateOnly? RateDate,
    decimal? ChargedByn,
    decimal PaidByn,
    decimal? OverdueByn,
    decimal? AdvanceByn,
    decimal? DebtByn);

public sealed record ChargeView(
    long Id,
    ChargeKind Kind,
    int Number,
    DateOnly DueDate,
    decimal Amount,
    decimal? Principal,
    decimal? Income,
    decimal? Vat,
    decimal? PenaltyBase,
    decimal? PenaltyRate,
    decimal Paid,
    decimal Outstanding,
    ChargeState State);

/// <param name="Rate">Contract currency units per payment currency unit, as applied (PAY-3).</param>
/// <param name="Advance">What of it lies on the account, in the contract currency.</param>
public sealed record PaymentView(
    long Id,
    DateOnly ValueDate,
    decimal Amount,
    string Currency,
    string PayerName,
    string Purpose,
    PaymentMatch? MatchedBy,
    PaymentState State,
    decimal? ContractAmount,
    decimal? PaymentRate,
    decimal? ContractRate,
    decimal? Rate,
    DateOnly? RateDate,
    decimal? BynAmount,
    decimal Allocated,
    decimal Advance,
    DateTimeOffset? ReversedAt,
    string? ReversedByName,
    string? ReversalReason,
    IReadOnlyList<AllocationView> Allocations,
    int Reversals,
    IReadOnlyList<PaymentAction> Actions,
    decimal Refunded = 0,
    PaymentSource Source = PaymentSource.Manual);

/// <summary>An allocation that stands (not reversed); reversals are counted in <see cref="PaymentView.Reversals"/>.</summary>
public sealed record AllocationView(
    long Id,
    DateOnly Date,
    long ChargeId,
    ChargeKind ChargeKind,
    int ChargeNumber,
    DateOnly ChargeDue,
    decimal Amount,
    decimal PaymentAmount,
    bool FromAdvance);

/// <summary>A contract account to bind a payment to.</summary>
public sealed record AccountRef(long ContractId, string ContractNumber, string ClientName, string? ClientUnp, string Currency);

public sealed record BindPaymentRequest(long ContractId, long? TargetChargeId);

public sealed record ReversePaymentRequest(string Reason);
