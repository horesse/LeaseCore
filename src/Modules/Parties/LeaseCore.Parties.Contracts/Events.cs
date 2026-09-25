namespace LeaseCore.Parties.Contracts;

// Integration events published by the Parties module via the Wolverine outbox.
public sealed record PartyChanged(long PartyId);
