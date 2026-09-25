namespace LeaseCore.Contracts.Contracts;

// Integration events published by the Contracts module via the Wolverine outbox.
public sealed record RevisionSigned(long ContractId, long RevisionId);
