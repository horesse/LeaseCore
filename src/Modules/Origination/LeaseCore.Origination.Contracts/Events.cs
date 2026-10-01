using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Origination.Contracts;

// Integration events published by the Origination module via the Wolverine outbox.

/// <summary>APP-5: an application was approved; saved in the same transaction as the status (outbox).</summary>
public sealed record ApplicationApproved(long ApplicationId, string Number, long? ClientId, long OwnerUnitId, DateTimeOffset ApprovedAt) : IIntegrationEvent;
