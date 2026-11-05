using System.Text.RegularExpressions;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Reference.Domain;

/// <summary>
/// REF-4: an index a floating rate follows, such as the NBRB refinancing rate or EURIBOR. Its values live in
/// <see cref="RateIndexValue"/>; a product rate of kind «index + margin» refers to it by <see cref="Code"/>.
/// </summary>
public sealed partial class RateIndex
{
    private RateIndex()
    {
    }

    public long Id { get; private set; }

    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    /// <summary>Design R2: the currency of the contracts that follow the index (EUR for EURIBOR); none when any.</summary>
    public string? Currency { get; private set; }

    public static RateIndex Create(string code, string name, string? currency = null)
    {
        var normalized = code.Trim().ToLowerInvariant();
        if (!CodePattern().IsMatch(normalized))
        {
            throw new DomainValidationException("Индекс не создан.", new Dictionary<string, string[]> { ["code"] = ["Код: латиница, цифры и дефис, до 32 символов, с буквы."] });
        }

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
        {
            throw new DomainValidationException("Индекс не создан.", new Dictionary<string, string[]> { ["name"] = ["Укажите название, до 200 символов."] });
        }

        var iso = string.IsNullOrWhiteSpace(currency) ? null : currency.Trim().ToUpperInvariant();
        if (iso is not null && (iso.Length != 3 || !iso.All(char.IsAsciiLetterUpper)))
        {
            throw new DomainValidationException("Индекс не создан.", new Dictionary<string, string[]> { ["currency"] = ["Валюта: код ISO 4217 из трёх букв."] });
        }

        return new RateIndex { Code = normalized, Name = name.Trim(), Currency = iso };
    }

    [GeneratedRegex("^[a-z][a-z0-9-]{0,31}$")]
    private static partial Regex CodePattern();
}

/// <summary>REF-4: the value of an index from a date on, percent a year. One value per index and date.</summary>
public sealed class RateIndexValue
{
    private RateIndexValue()
    {
    }

    public long Id { get; private set; }

    public long IndexId { get; private set; }

    public DateOnly Date { get; private set; }

    public decimal Value { get; private set; }

    /// <summary>Design R2: the act the value comes from (a resolution of the NBRB board); optional.</summary>
    public string? Basis { get; private set; }

    public static RateIndexValue Create(long indexId, DateOnly date, decimal value, string? basis = null)
    {
        var row = new RateIndexValue { IndexId = indexId, Date = date };
        row.Set(value, basis);
        return row;
    }

    public void Set(decimal value, string? basis = null)
    {
        if (value is < -10 or > 100)
        {
            throw new DomainValidationException("Значение не сохранено.", new Dictionary<string, string[]> { ["value"] = ["Значение индекса: от −10 до 100 % годовых."] });
        }

        if (basis?.Trim().Length > 500)
        {
            throw new DomainValidationException("Значение не сохранено.", new Dictionary<string, string[]> { ["basis"] = ["Основание: до 500 символов."] });
        }

        Value = value;
        Basis = string.IsNullOrWhiteSpace(basis) ? null : basis.Trim();
    }
}
