namespace LeaseCore.Origination.Contracts;

// Integration events published by the Origination module via the Wolverine outbox.
public sealed record ApplicationApproved(long ApplicationId);
