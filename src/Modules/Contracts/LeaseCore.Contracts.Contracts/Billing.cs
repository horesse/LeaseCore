namespace LeaseCore.Contracts.Contracts;

/// <summary>
/// PAY-1: query (Wolverine mediator) for what Billing needs from a signed revision: the contract, the terms of the
/// rate, allocation and penalty (PAY-3–5), the commission and the schedule. A system query: Billing asks it from an
/// outbox event, which has no caller.
/// </summary>
public sealed record GetRevisionForBilling(long ContractId, long RevisionId);

/// <param name="EffectiveFrom">PAY-6: a later revision replaces the charges due from this date.</param>
/// <param name="AllocationStrategy">PAY-4 strategy name, e.g. <c>PenaltiesOverdueCurrent</c>.</param>
/// <param name="Commission">The commission of the contract in its currency, due on the signing date; 0 when there is none.</param>
/// <param name="OwnerUnitPath">ORG-3: the account belongs to the contract's unit.</param>
public sealed record RevisionForBilling(
    long ContractId,
    string Number,
    long RevisionId,
    int RevisionNumber,
    DateOnly SignedOn,
    DateOnly EffectiveFrom,
    long ClientId,
    string ClientName,
    string? ClientUnp,
    string Currency,
    decimal ExchangeRateMarkupPercent,
    string AllocationStrategy,
    decimal PenaltyRatePerDay,
    decimal Commission,
    IReadOnlyList<ScheduleLine> Schedule,
    long OwnerUnitId,
    string OwnerUnitPath,
    bool BynSettlement = false);
