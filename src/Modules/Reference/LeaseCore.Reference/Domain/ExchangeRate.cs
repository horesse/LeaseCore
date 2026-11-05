using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Reference.Domain;

public enum RateSource
{
    Nbrb = 1,
    Manual = 2,
}

/// <summary>
/// Official BYN rate of a currency on a date (REF-3): <see cref="Rate"/> BYN for <see cref="Scale"/>
/// units, as the National Bank publishes it (e.g. 3.4567 BYN per 1 EUR, 3.6 BYN per 100 RUB).
/// One rate per currency and date.
/// </summary>
public sealed class ExchangeRate
{
    private ExchangeRate()
    {
    }

    public long Id { get; private set; }

    public string CurrencyCode { get; private set; } = null!;

    public DateOnly Date { get; private set; }

    public decimal Rate { get; private set; }

    public int Scale { get; private set; }

    public RateSource Source { get; private set; }

    /// <summary>Design R1: why a rate was entered by hand (a bank's letter, the rate of a contract); none for NBRB.</summary>
    public string? Note { get; private set; }

    /// <summary>Who entered a manual rate, as the journal names them; none for NBRB.</summary>
    public string? EnteredBy { get; private set; }

    /// <summary>BYN per one unit of the currency.</summary>
    public decimal PerUnit => Rate / Scale;

    public static ExchangeRate Create(string currencyCode, DateOnly date, decimal rate, int scale, RateSource source, string? note = null, string? enteredBy = null)
    {
        var rateRecord = new ExchangeRate { CurrencyCode = ValidateCurrency(currencyCode), Date = date };
        rateRecord.Set(rate, scale, source, note, enteredBy);
        return rateRecord;
    }

    public void Set(decimal rate, int scale, RateSource source, string? note = null, string? enteredBy = null)
    {
        if (rate <= 0)
        {
            throw new DomainException("Курс должен быть положительным.");
        }

        if (scale is not (1 or 10 or 100 or 1000 or 10000 or 100000))
        {
            throw new DomainException("Масштаб курса: 1, 10, 100, 1000, 10000 или 100000 единиц.");
        }

        if (note?.Trim().Length > 500)
        {
            throw new DomainException("Основание: до 500 символов.");
        }

        Rate = rate;
        Scale = scale;
        Source = source;
        Note = source == RateSource.Manual && !string.IsNullOrWhiteSpace(note) ? note.Trim() : null;
        EnteredBy = source == RateSource.Manual ? enteredBy : null;
    }

    public static string ValidateCurrency(string code)
    {
        var normalized = code.Trim().ToUpperInvariant();
        if (normalized is not { Length: 3 } || !normalized.All(char.IsAsciiLetterUpper))
        {
            throw new DomainException($"Код валюты «{code}» не соответствует ISO 4217.");
        }

        if (normalized == "BYN")
        {
            throw new DomainException("Курс BYN к BYN не хранится: он всегда 1.");
        }

        return normalized;
    }
}
