using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Products.Contracts;

// Integration events published by the Products module via the Wolverine outbox.
public sealed record ProductVersionPublished(long ProductId, int Version) : IIntegrationEvent;
