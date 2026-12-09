namespace LeaseCore.Reference.Contracts;

/// <summary>
/// Query (Wolverine mediator): the official rate effective on <paramref name="Date"/>. On a day without a
/// published rate (weekend, holiday) the last rate set before it applies (REF-3). BYN is always 1.
/// </summary>
public sealed record GetExchangeRate(string CurrencyCode, DateOnly Date);

/// <summary>Effective rates keyed by requested date. Dates without a rate are omitted.</summary>
public sealed record GetExchangeRates(string CurrencyCode, IReadOnlyCollection<DateOnly> Dates);

/// <param name="RateDate">The date the rate was set for; earlier than the requested date on weekends.</param>
/// <param name="Rate">BYN for <paramref name="Scale"/> units of the currency.</param>
public sealed record ExchangeRateDto(string CurrencyCode, DateOnly RateDate, decimal Rate, int Scale)
{
    /// <summary>BYN per one unit of the currency.</summary>
    public decimal PerUnit => Rate / Scale;
}
