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

    public static RateIndex Create(string code, string name)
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

        return new RateIndex { Code = normalized, Name = name.Trim() };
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

    public static RateIndexValue Create(long indexId, DateOnly date, decimal value)
    {
        var row = new RateIndexValue { IndexId = indexId, Date = date };
        row.Set(value);
        return row;
    }

    public void Set(decimal value)
    {
        if (value is < -10 or > 100)
        {
            throw new DomainValidationException("Значение не сохранено.", new Dictionary<string, string[]> { ["value"] = ["Значение индекса: от −10 до 100 % годовых."] });
        }

        Value = value;
    }
}
