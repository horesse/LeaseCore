using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Catalog.Contracts;

// Integration events published by the Catalog module via the Wolverine outbox.
public sealed record AssetSchemaPublished(long AssetTypeId, int SchemaVersion) : IIntegrationEvent;
