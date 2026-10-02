using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Parties.Contracts;

// Integration events published by the Parties module via the Wolverine outbox.
public sealed record PartyChanged(long PartyId) : IIntegrationEvent;

/// <summary>A party got an e-mail it did not have (INF-1: letters that waited for one go). No address in the event: it is personal data.</summary>
public sealed record PartyEmailAdded(long PartyId, DateTimeOffset At) : IIntegrationEvent;

/// <summary>PER-6: a compliance officer decided on a client; contracts keep the status as a field of their own (CTR-7).</summary>
public sealed record ClientComplianceChanged(long PartyId, ClientComplianceStatus Status, DateTimeOffset DecidedAt) : IIntegrationEvent;
