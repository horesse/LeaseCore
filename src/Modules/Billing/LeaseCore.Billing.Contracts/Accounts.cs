using LeaseCore.SharedKernel.Scoping;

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

/// <summary>
/// PER-1 (redesign, вне ТЗ): contract accounts per client as <paramref name="Viewer"/> sees them (ORG-4): for the
/// party register's «Договоры» column and its «Есть просрочка» filter. <paramref name="ClientIds"/> <c>null</c> means
/// every visible client; <paramref name="OverdueOnly"/> keeps only clients with an overdue amount.
/// </summary>
public sealed record GetClientAccountStats(IReadOnlyList<long>? ClientIds, bool OverdueOnly, Viewer Viewer);

public sealed record ClientAccountStats(IReadOnlyList<ClientAccountStat> Clients);

/// <param name="Contracts">Contracts of the client that have an account (signed ones).</param>
/// <param name="OverdueContracts">Of them, with an overdue amount at the last ledger run.</param>
/// <param name="OverdueByn">Their overdue amounts in BYN at today's official rate; <c>null</c> when a currency has no rate.</param>
public sealed record ClientAccountStat(long ClientId, int Contracts, int OverdueContracts, decimal? OverdueByn = null);
