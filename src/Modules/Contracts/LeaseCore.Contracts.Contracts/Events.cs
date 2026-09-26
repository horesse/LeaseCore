namespace LeaseCore.Contracts.Contracts;

// Integration events published by the Contracts module via the Wolverine outbox.
public sealed record RevisionSigned(long ContractId, long RevisionId);

/// <summary>
/// CTR-1: a contract was concluded from an application; saved in the same transaction as the contract (outbox).
/// Origination marks the application «договор заключён» (APP-5).
/// </summary>
public sealed record ContractConcluded(
    long ContractId, string Number, long ApplicationId, long RevisionId, DateOnly SignedOn, DateTimeOffset ConcludedAt, string? By, string? ByName);
