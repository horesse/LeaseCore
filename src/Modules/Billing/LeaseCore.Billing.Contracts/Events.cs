namespace LeaseCore.Billing.Contracts;

// Integration events published by the Billing module via the Wolverine outbox.
public sealed record PaymentAllocated(long PaymentId);
