using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Reference.Contracts;

// Integration events published by the Reference module via the Wolverine outbox.
public sealed record RateImported(string CurrencyCode, DateOnly Date) : IIntegrationEvent;

/// <summary>REF-4, SCH-6: a rate index got a value from <paramref name="Date"/>; floating-rate contracts follow it.</summary>
public sealed record RateIndexValueSet(string IndexCode, DateOnly Date, decimal Value) : IIntegrationEvent;
