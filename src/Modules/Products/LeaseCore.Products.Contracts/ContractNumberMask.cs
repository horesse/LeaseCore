using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LeaseCore.Products.Contracts;

/// <summary>
/// CTR-2: the mask of a product's contract numbers, e.g. <c>{ПРОДУКТ}-{ГГГГ}-{СЧЁТЧИК:6}</c> → <c>AGRO-2026-000017</c>.
/// Placeholders: <c>{ПРОДУКТ}</c> (the product code in capitals), <c>{ГГГГ}</c> and <c>{ГГ}</c> (the year of the
/// contract date), <c>{ММ}</c> (its month) and exactly one <c>{СЧЁТЧИК:n}</c> (the counter, n digits with leading
/// zeros). Everything else is copied as is. The counter runs separately for each <see cref="CounterKey"/>: the number
/// with the counter left out, so a mask with the year starts again from 1 every year.
/// </summary>
public static partial class ContractNumberMask
{
    public const string Default = "{ПРОДУКТ}-{ГГГГ}-{СЧЁТЧИК:6}";

    public const int MaxLength = 40;

    /// <summary>What is wrong with the mask, in words for the product owner; empty when it is valid.</summary>
    public static IReadOnlyList<string> Validate(string? mask)
    {
        if (string.IsNullOrWhiteSpace(mask))
        {
            return ["Укажите маску номера договора, например " + Default + "."];
        }

        var errors = new List<string>();
        var counters = 0;
        foreach (Match token in Token().Matches(mask))
        {
            var name = token.Groups["name"].Value;
            if (IsCounter(name, out var digits))
            {
                counters++;
                if (digits is < 1 or > 12)
                {
                    errors.Add("В счётчике от 1 до 12 цифр: {СЧЁТЧИК:6}.");
                }
            }
            else if (name is not ("ПРОДУКТ" or "ГГГГ" or "ГГ" or "ММ"))
            {
                errors.Add($"Неизвестная часть маски {token.Value}. Можно: {{ПРОДУКТ}}, {{ГГГГ}}, {{ГГ}}, {{ММ}}, {{СЧЁТЧИК:n}}.");
            }
        }

        if (counters != 1)
        {
            errors.Add("В маске ровно один счётчик {СЧЁТЧИК:n}: без него номера повторятся.");
        }

        if (Token().Replace(mask, string.Empty).IndexOfAny(['{', '}']) >= 0)
        {
            errors.Add("Фигурные скобки в маске только вокруг её частей: {ГГГГ}.");
        }

        if (mask.Length > MaxLength)
        {
            errors.Add($"Маска не длиннее {MaxLength} символов.");
        }

        return errors;
    }

    /// <summary>The number with the counter left out: numbers with the same key share one counter.</summary>
    public static string CounterKey(string mask, string productCode, DateOnly date) => Build(mask, productCode, date, counter: null);

    /// <summary>The contract number for the <paramref name="counter"/>-th contract under the key.</summary>
    public static string Render(string mask, string productCode, DateOnly date, long counter)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(counter, 1);
        return Build(mask, productCode, date, counter);
    }

    private static string Build(string mask, string productCode, DateOnly date, long? counter)
    {
        ArgumentNullException.ThrowIfNull(productCode);
        if (Validate(mask) is { Count: > 0 } errors)
        {
            throw new ArgumentException(string.Join(" ", errors), nameof(mask));
        }

        var result = new StringBuilder();
        var position = 0;
        foreach (Match token in Token().Matches(mask))
        {
            result.Append(mask, position, token.Index - position);
            position = token.Index + token.Length;
            var name = token.Groups["name"].Value;
            result.Append(name switch
            {
                "ПРОДУКТ" => productCode.ToUpperInvariant(),
                "ГГГГ" => date.Year.ToString("D4", CultureInfo.InvariantCulture),
                "ГГ" => (date.Year % 100).ToString("D2", CultureInfo.InvariantCulture),
                "ММ" => date.Month.ToString("D2", CultureInfo.InvariantCulture),
                _ when IsCounter(name, out var digits) => counter is { } value
                    ? value.ToString("D" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
                    : "{#}",
                _ => throw new InvalidOperationException($"Unexpected token {token.Value}."),
            });
        }

        result.Append(mask, position, mask.Length - position);
        return result.ToString();
    }

    private static bool IsCounter(string name, out int digits)
    {
        digits = 0;
        var match = Counter().Match(name);
        return match.Success && int.TryParse(match.Groups["digits"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out digits);
    }

    [GeneratedRegex(@"\{(?<name>[^{}]*)\}")]
    private static partial Regex Token();

    [GeneratedRegex(@"^СЧ[ЁЕ]ТЧИК:(?<digits>\d{1,3})$")]
    private static partial Regex Counter();
}
