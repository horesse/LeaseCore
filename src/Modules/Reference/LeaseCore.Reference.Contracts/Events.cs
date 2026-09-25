namespace LeaseCore.Reference.Contracts;

// Integration events published by the Reference module via the Wolverine outbox.
public sealed record RateImported(string CurrencyCode, DateOnly Date);
