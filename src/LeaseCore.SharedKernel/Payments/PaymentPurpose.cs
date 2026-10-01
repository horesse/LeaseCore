using System.Globalization;
using System.Text.RegularExpressions;

namespace LeaseCore.SharedKernel.Payments;

/// <summary>
/// ORG-16: the payment purpose the client writes. A template with tags; the contract number is required in it, because
/// a payment is matched to its contract by the number in the purpose (PAY-2).
/// </summary>
public static partial class PaymentPurpose
{
    public const string Number = "{{договор.номер}}";

    public const string Date = "{{договор.дата}}";

    public const string Default = $"Лизинговый платёж по договору {Number} от {Date}";

    /// <summary>What is wrong with the template; empty when it is fine.</summary>
    public static IReadOnlyList<string> Check(string? template)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return ["Укажите шаблон назначения платежа."];
        }

        var errors = new List<string>();
        if (template.Length > 300)
        {
            errors.Add("Шаблон назначения: до 300 символов.");
        }

        if (!template.Contains(Number, StringComparison.Ordinal))
        {
            errors.Add($"В назначении нужен номер договора {Number}: по нему платёж находит договор.");
        }

        errors.AddRange(Tag().Matches(template).Select(m => m.Value).Where(t => t is not (Number or Date)).Distinct()
            .Select(t => $"Тег {t} не поддерживается: есть {Number} и {Date}."));
        return errors;
    }

    public static string Render(string template, string contractNumber, DateOnly? signedOn) => template
        .Replace(Number, contractNumber, StringComparison.Ordinal)
        .Replace(Date, signedOn?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "", StringComparison.Ordinal);

    [GeneratedRegex(@"\{\{[^{}]*\}\}")]
    private static partial Regex Tag();
}
