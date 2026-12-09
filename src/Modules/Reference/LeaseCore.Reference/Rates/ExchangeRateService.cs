using LeaseCore.Reference.Contracts;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Reference.Rates;

/// <summary>REF-3 rate lookup, also served to other modules as the <see cref="GetExchangeRate"/> query.</summary>
public sealed class ExchangeRateService(ReferenceDbContext db)
{
    public async Task<ExchangeRateDto> GetEffectiveAsync(string currencyCode, DateOnly date, CancellationToken ct)
    {
        var code = currencyCode.Trim().ToUpperInvariant();
        if (code == "BYN")
        {
            return new ExchangeRateDto("BYN", date, 1m, 1);
        }

        // "Курс на выходной = последний установленный": the latest rate on or before the date.
        var rate = await db.ExchangeRates.AsNoTracking()
            .Where(r => r.CurrencyCode == code && r.Date <= date)
            .OrderByDescending(r => r.Date)
            .FirstOrDefaultAsync(ct);

        return rate is null
            ? throw new NotFoundException($"Нет курса {code} на {date:dd.MM.yyyy} и ранее.")
            : new ExchangeRateDto(rate.CurrencyCode, rate.Date, rate.Rate, rate.Scale);
    }

    public async Task<IReadOnlyDictionary<DateOnly, ExchangeRateDto>> GetEffectiveAsync(
        string currencyCode, IReadOnlyCollection<DateOnly> dates, CancellationToken ct)
    {
        var code = currencyCode.Trim().ToUpperInvariant();
        var days = dates.Distinct().ToArray();
        if (code == "BYN")
        {
            return days.ToDictionary(day => day, day => new ExchangeRateDto(code, day, 1m, 1));
        }

        // Look up each date against the (currency_code, date) index in a single round trip.
        var rates = await db.Database.SqlQuery<EffectiveRateRow>($"""
            select day.requested as requested_date, rate.date as rate_date, rate.rate, rate.scale
            from unnest({days}::date[]) as day(requested)
            cross join lateral (
                select date, rate, scale
                from reference.exchange_rates
                where currency_code = {code} and date <= day.requested
                order by date desc
                limit 1
            ) as rate
            """).ToListAsync(ct);
        return rates.ToDictionary(row => row.RequestedDate, row => new ExchangeRateDto(code, row.RateDate, row.Rate, row.Scale));
    }

    private sealed record EffectiveRateRow(DateOnly RequestedDate, DateOnly RateDate, decimal Rate, int Scale);

    /// <summary>Sets the rate for a date, replacing the one already stored for it.</summary>
    public async Task<ExchangeRate> SetAsync(
        string currencyCode, DateOnly date, decimal rate, int scale, RateSource source, CancellationToken ct, string? note = null, string? enteredBy = null)
    {
        var code = ExchangeRate.ValidateCurrency(currencyCode);
        var existing = await db.ExchangeRates.SingleOrDefaultAsync(r => r.CurrencyCode == code && r.Date == date, ct);
        if (existing is null)
        {
            existing = ExchangeRate.Create(code, date, rate, scale, source, note, enteredBy);
            db.ExchangeRates.Add(existing);
        }
        else
        {
            existing.Set(rate, scale, source, note, enteredBy);
        }

        return existing;
    }
}

/// <summary>Wolverine handler for the cross-module query.</summary>
[NonTransactional]
public static class GetExchangeRateHandler
{
    public static Task<ExchangeRateDto> Handle(GetExchangeRate query, ExchangeRateService rates, CancellationToken ct) =>
        rates.GetEffectiveAsync(query.CurrencyCode, query.Date, ct);
}

[NonTransactional]
public static class GetExchangeRatesHandler
{
    public static Task<IReadOnlyDictionary<DateOnly, ExchangeRateDto>> Handle(
        GetExchangeRates query, ExchangeRateService rates, CancellationToken ct) =>
        rates.GetEffectiveAsync(query.CurrencyCode, query.Dates, ct);
}
