using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Billing.Contracts;

// Integration events published by the Billing module via the Wolverine outbox.

/// <summary>
/// SRC-1: what the registers show of a contract account changed (the overdue amount, the advance); saved with the
/// change. Search re-reads the contract and its <see cref="AccountSummary"/>.
/// </summary>
public sealed record AccountChanged(long ContractId) : IIntegrationEvent;

/// <summary>
/// PAY-2: a payment was bound to a contract account (matched from a statement, entered for the contract, assigned from
/// the queue or split off); saved with the binding. Informing tells the client the money arrived.
/// </summary>
/// <param name="Amount">In the payment's own <paramref name="Currency"/>.</param>
public sealed record PaymentReceived(long ContractId, long PaymentId, decimal Amount, string Currency, DateOnly ValueDate) : IIntegrationEvent;

/// <summary>
/// PAY-5: the account went from no debt to a debt; saved with the ledger run that found it. A debt that grows is the
/// same one. Informing writes to the client about it.
/// </summary>
/// <param name="Overdue">What is overdue, in the contract currency.</param>
public sealed record AccountWentOverdue(long ContractId, DateOnly Since, decimal Overdue, string Currency) : IIntegrationEvent;
