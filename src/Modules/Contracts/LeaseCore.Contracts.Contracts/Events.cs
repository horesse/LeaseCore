using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Contracts.Contracts;

// Integration events published by the Contracts module via the Wolverine outbox.

/// <summary>
/// A revision was signed; saved in the same transaction (outbox). Billing takes the charges from its schedule
/// (PAY-1) through <see cref="GetRevisionForBilling"/>.
/// </summary>
public sealed record RevisionSigned(long ContractId, long RevisionId) : IIntegrationEvent;

/// <summary>
/// CTR-1: a contract was concluded from an application; saved in the same transaction as the contract (outbox).
/// Origination marks the application «договор заключён» (APP-5); the deal waits for the first payment (DEAL-4).
/// </summary>
/// <param name="FirstPaymentDue">The date of the schedule's first line with something to pay (the advance, or the first lease payment).</param>
/// <param name="FirstPaymentAmount">What that line asks, in <paramref name="Currency"/>.</param>
public sealed record ContractConcluded(
    long ContractId,
    string Number,
    long ApplicationId,
    long RevisionId,
    DateOnly SignedOn,
    DateTimeOffset ConcludedAt,
    string? By,
    string? ByName,
    long ClientId = 0,
    string? Currency = null,
    decimal Cost = 0,
    DateOnly? FirstPaymentDue = null,
    decimal? FirstPaymentAmount = null,
    string? OwnerUnitPath = null,
    IReadOnlyList<ConcludedContractRef>? Batch = null,
    bool IsAdditionalContract = false) : IIntegrationEvent;

public sealed record ConcludedContractRef(
    long Id, string Number, decimal Cost, DateOnly? FirstPaymentDue, decimal? FirstPaymentAmount);

/// <summary>
/// SRC-1, ORG-6: something the contract register shows has changed (status, compliance); saved with the change
/// (outbox). Search re-reads the contract and updates its projection.
/// </summary>
public sealed record ContractChanged(long ContractId) : IIntegrationEvent;

/// <summary>
/// CTR-7: the contract moved to another status after signing (active, completed, bought out, terminated); saved with
/// the change (outbox). Informing writes to the client about it.
/// </summary>
/// <param name="Status">The new status name, e.g. <c>Active</c>.</param>
/// <param name="On">The business date of the step.</param>
public sealed record ContractStatusChanged(long ContractId, string Status, DateOnly On) : IIntegrationEvent;
