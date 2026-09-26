namespace LeaseCore.Reference.Contracts;

/// <summary>
/// Query (Wolverine mediator), REF-4: the values of rate indexes in force on <paramref name="Date"/>, keyed by index
/// code: the latest value set on or before the date. An index without a value then is left out.
/// </summary>
public sealed record GetRateIndexValues(IReadOnlyList<string> Codes, DateOnly Date);

/// <param name="Values">Percent a year, keyed by index code.</param>
public sealed record RateIndexValues(IReadOnlyDictionary<string, decimal> Values);
