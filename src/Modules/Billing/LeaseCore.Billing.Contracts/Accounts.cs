namespace LeaseCore.Billing.Contracts;

/// <summary>
/// SRC-1: query (Wolverine mediator) for the overdue amount and the advance of contract accounts, as the ledger last
/// computed them. A system query for the register projection: the register filters by the unit itself (ORG-6).
/// </summary>
public sealed record GetAccountSummaries(IReadOnlyList<long> ContractIds);

public sealed record AccountSummaries(IReadOnlyList<AccountSummary> Accounts);

/// <param name="Overdue">What was overdue at the end of <paramref name="AsOf"/>, in <paramref name="Currency"/>.</param>
/// <param name="OverdueSince">The due date of the oldest overdue charge.</param>
/// <param name="AsOf">The last day the ledger was replayed through; <c>null</c> before the first run.</param>
public sealed record AccountSummary(long ContractId, string Currency, decimal Overdue, DateOnly? OverdueSince, decimal Advance, DateOnly? AsOf);
