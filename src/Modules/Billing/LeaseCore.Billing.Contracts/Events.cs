using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Billing.Contracts;

// Integration events published by the Billing module via the Wolverine outbox.

/// <summary>
/// SRC-1: what the registers show of a contract account changed (the overdue amount, the advance); saved with the
/// change. Search re-reads the contract and its <see cref="AccountSummary"/>.
/// </summary>
public sealed record AccountChanged(long ContractId) : IIntegrationEvent;
