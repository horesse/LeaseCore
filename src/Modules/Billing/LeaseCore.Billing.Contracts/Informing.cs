namespace LeaseCore.Billing.Contracts;

/// <summary>A charge of the schedule as a letter to the client speaks of it.</summary>
public enum ScheduledChargeKind
{
    Advance = 1,
    Lease,
    Buyout,
    Commission,
}

/// <summary>
/// Informing: query (Wolverine mediator) for the live charges of the payment schedule due in
/// [<paramref name="DueFrom"/>, <paramref name="DueTo"/>], penalties left out. A system query: Informing plans letters
/// on a schedule, with no caller.
/// </summary>
/// <param name="ContractId">Only the charges of this contract (the check of a subscription on a contract).</param>
public sealed record GetScheduledCharges(DateOnly DueFrom, DateOnly DueTo, long? ContractId = null);

/// <summary>
/// Informing: query (Wolverine mediator) for charges by id as the ledger last computed them: what is allocated to them
/// and the advance on their account that will be set off when they fall due. A system query.
/// </summary>
public sealed record GetChargeStates(IReadOnlyList<long> ChargeIds);

public sealed record ScheduledCharges(IReadOnlyList<ScheduledCharge> Charges);

/// <param name="Amount">In the contract currency.</param>
/// <param name="Paid">Allocated to the charge so far, reversals subtracted.</param>
/// <param name="Advance">The unallocated money on the account (PAY-4), the same for every charge of the account.</param>
/// <param name="IsLast">The last scheduled charge of the contract: its due date is the end of the contract.</param>
/// <param name="Cancelled">Annulled by a later revision (PAY-6).</param>
public sealed record ScheduledCharge(
    long ChargeId, long ContractId, ScheduledChargeKind Kind, int Number, DateOnly Due, decimal Amount, decimal Paid, decimal Advance, bool IsLast, bool Cancelled);

/// <summary>
/// Informing: query (Wolverine mediator) for the reconciliation act of a contract (PAY-11) as a docx a letter attaches.
/// A system query.
/// </summary>
public sealed record RenderReconciliationAct(long ContractId, DateOnly From, DateOnly To);

public sealed record RenderedReconciliationAct(string FileName, byte[] Content);
