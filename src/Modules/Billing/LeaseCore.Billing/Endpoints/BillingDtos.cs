using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;

namespace LeaseCore.Billing.Endpoints;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

/// <summary>A page of the payments register; <see cref="Unmatched"/> counts the queue for the tab's badge.</summary>
public sealed record PaymentPage(IReadOnlyList<PaymentRow> Items, int Total, int Page, int PageSize, int Unmatched);

/// <summary>A row of the payments register (PAY-2, SRC-1).</summary>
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
    string? CreatedByName);

/// <summary>PAY-8: the contract's «Платежи» tab: the account, its balance on the date, charges and payments.</summary>
/// <param name="Rate">NBRB BYN per unit of the contract currency on the date; <c>null</c> when there is no rate.</param>
public sealed record AccountView(
    long ContractId,
    string ContractNumber,
    string Currency,
    AllocationStrategy Strategy,
    decimal ExchangeRateMarkupPercent,
    decimal PenaltyRatePerDay,
    DateOnly OpenedOn,
    DateOnly? ReconciledThrough,
    BalanceView Balance,
    IReadOnlyList<ChargeView> Charges,
    IReadOnlyList<PaymentView> Payments);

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
    int Reversals);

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
