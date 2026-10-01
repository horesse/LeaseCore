using System.Globalization;
using System.Text.RegularExpressions;

namespace LeaseCore.SharedKernel.Payments;

/// <summary>How a client pays a leasing payment (ORG-16).</summary>
public enum PaymentMethodKind
{
    /// <summary>ЕРИП: the path in the ЕРИП tree and the service code; always in BYN.</summary>
    Erip,

    /// <summary>A bank transfer to a settlement account of the company.</summary>
    BankTransfer,
}

/// <summary>
/// PRD-8: what a method is used for on a given contract. A product may turn a use off for the methods of the units,
/// e.g. no conversion for a programme that is paid in the contract currency only.
/// </summary>
public enum PaymentUse
{
    /// <summary>Through ЕРИП.</summary>
    Erip,

    /// <summary>A transfer in the contract currency.</summary>
    Transfer,

    /// <summary>A transfer in another currency, converted at the NBRB rate of the day it comes in (PAY-3).</summary>
    ConvertedTransfer,
}

/// <summary>PRD-8: what happens to a payment that is not in the contract currency.</summary>
public enum ForeignCurrencyRule
{
    /// <summary>Accepted and converted at the NBRB rate of the day it comes in (PAY-3).</summary>
    Convert,

    /// <summary>Only the contract currency is accepted; a payment in another one waits in the unidentified queue.</summary>
    ContractCurrencyOnly,
}

/// <summary>
/// ORG-16: one way to pay, set by an org unit (or added by a product, PRD-8).
/// </summary>
/// <param name="Currency">The currency the client pays in (ISO 4217).</param>
/// <param name="ContractCurrencies">The currencies of the contracts the method is for.</param>
/// <param name="EripPath">ЕРИП: the path in the ЕРИП tree, as the client sees it in a bank app.</param>
/// <param name="EripServiceCode">ЕРИП: the service code.</param>
/// <param name="Account">Transfer: the IBAN of the settlement account.</param>
/// <param name="BankName">Transfer: the bank of the account.</param>
/// <param name="Bic">Transfer: the BIC of the bank.</param>
/// <param name="Title">What the method is called for the client, e.g. «Субсидия по госпрограмме»; optional.</param>
public sealed record PaymentMethod(
    PaymentMethodKind Kind,
    string Currency,
    IReadOnlyList<string> ContractCurrencies,
    string? EripPath = null,
    string? EripServiceCode = null,
    string? Account = null,
    string? BankName = null,
    string? Bic = null,
    string? Title = null)
{
    /// <summary>Whether the method is for contracts in <paramref name="contractCurrency"/>.</summary>
    public bool Serves(string contractCurrency) => ContractCurrencies.Contains(contractCurrency, StringComparer.Ordinal);

    /// <summary>What the method is on a contract in <paramref name="contractCurrency"/>.</summary>
    public PaymentUse UseFor(string contractCurrency) => Kind == PaymentMethodKind.Erip
        ? PaymentUse.Erip
        : string.Equals(Currency, contractCurrency, StringComparison.Ordinal) ? PaymentUse.Transfer : PaymentUse.ConvertedTransfer;

    /// <summary>The same method with codes and the account in canonical form: capitals, no spaces.</summary>
    public PaymentMethod Normalize() => this with
    {
        Currency = Currency.Trim().ToUpperInvariant(),
        ContractCurrencies = [.. ContractCurrencies.Select(c => c.Trim().ToUpperInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
        EripPath = Kind == PaymentMethodKind.Erip ? EripPath?.Trim() : null,
        EripServiceCode = Kind == PaymentMethodKind.Erip ? EripServiceCode?.Trim() : null,
        Account = Kind == PaymentMethodKind.BankTransfer ? Iban.Compact(Account) : null,
        BankName = Kind == PaymentMethodKind.BankTransfer ? BankName?.Trim() : null,
        Bic = Kind == PaymentMethodKind.BankTransfer ? Bic?.Trim().ToUpperInvariant() : null,
        Title = string.IsNullOrWhiteSpace(Title) ? null : Title.Trim(),
    };
}

/// <summary>ORG-16, PRD-8: checks of a list of payment methods; errors are keyed by field, like a form shows them.</summary>
public static partial class PaymentMethodRules
{
    /// <summary>Currencies a leasing contract can be in.</summary>
    public static readonly IReadOnlyList<string> Currencies = ["BYN", "EUR", "USD"];

    public static Dictionary<string, string[]> Check(IReadOnlyList<PaymentMethod> methods, string prefix)
    {
        ArgumentNullException.ThrowIfNull(methods);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        void Add(string field, string message) =>
            errors[field] = errors.TryGetValue(field, out var known) ? [.. known, message] : [message];

        for (var i = 0; i < methods.Count; i++)
        {
            var m = methods[i];
            var at = string.Create(CultureInfo.InvariantCulture, $"{prefix}[{i}].");
            if (!Currencies.Contains(m.Currency, StringComparer.Ordinal))
            {
                Add(at + "currency", $"Валюта платежа: {string.Join(", ", Currencies)}.");
            }

            if (m.ContractCurrencies.Count == 0)
            {
                Add(at + "contractCurrencies", "Укажите, для договоров в какой валюте этот способ.");
            }
            else if (m.ContractCurrencies.FirstOrDefault(c => !Currencies.Contains(c, StringComparer.Ordinal)) is { } unknown)
            {
                Add(at + "contractCurrencies", $"Договоров в {unknown} не бывает: {string.Join(", ", Currencies)}.");
            }

            if (m.Title is { Length: > 200 })
            {
                Add(at + "title", "Название способа: до 200 символов.");
            }

            if (m.Kind == PaymentMethodKind.Erip)
            {
                if (m.Currency != "BYN")
                {
                    Add(at + "currency", "Через ЕРИП платят только в BYN.");
                }

                if (string.IsNullOrWhiteSpace(m.EripPath) || m.EripPath.Length > 300)
                {
                    Add(at + "eripPath", "Укажите путь в дереве ЕРИП, до 300 символов.");
                }

                if (m.EripServiceCode is null || !ServiceCode().IsMatch(m.EripServiceCode))
                {
                    Add(at + "eripServiceCode", "Код услуги ЕРИП: от 1 до 12 цифр.");
                }
            }
            else
            {
                if (!Iban.IsValid(m.Account))
                {
                    Add(at + "account", "Счёт в формате IBAN: BY, 2 контрольные цифры, код банка и номер, 28 символов; контрольные цифры должны сходиться.");
                }

                if (string.IsNullOrWhiteSpace(m.BankName) || m.BankName.Length > 200)
                {
                    Add(at + "bankName", "Укажите банк, до 200 символов.");
                }

                if (m.Bic is null || !BicPattern().IsMatch(m.Bic))
                {
                    Add(at + "bic", "БИК: 8 или 11 латинских букв и цифр.");
                }
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < methods.Count; i++)
        {
            var key = methods[i].Kind == PaymentMethodKind.Erip ? $"erip:{methods[i].EripServiceCode}" : $"account:{methods[i].Account}";
            if (!seen.Add(key))
            {
                Add(string.Create(CultureInfo.InvariantCulture, $"{prefix}[{i}]"), "Такой способ уже есть в списке.");
            }
        }

        return errors;
    }

    [GeneratedRegex("^[0-9]{1,12}$")]
    private static partial Regex ServiceCode();

    [GeneratedRegex("^[A-Z0-9]{8}([A-Z0-9]{3})?$")]
    private static partial Regex BicPattern();
}

/// <summary>IBAN (ISO 13616): a Belarusian one is 28 characters; the check digits are verified by mod 97.</summary>
public static partial class Iban
{
    /// <summary>Capitals without spaces; <c>null</c> stays <c>null</c>.</summary>
    public static string? Compact(string? value) => value is null ? null : string.Concat(value.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    public static bool IsValid(string? value)
    {
        if (value is null || !Pattern().IsMatch(value) || (value.StartsWith("BY", StringComparison.Ordinal) && value.Length != 28))
        {
            return false;
        }

        var remainder = 0;
        foreach (var c in value[4..] + value[..4])
        {
            var digits = char.IsAsciiDigit(c) ? c - '0' : c - 'A' + 10;
            remainder = digits < 10 ? ((remainder * 10) + digits) % 97 : ((remainder * 100) + digits) % 97;
        }

        return remainder == 1;
    }

    /// <summary>Groups of four for reading: <c>BY20 OLMP 3135 0000 …</c>.</summary>
    public static string Format(string value) => string.Join(' ', value.Chunk(4).Select(c => new string(c)));

    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$")]
    private static partial Regex Pattern();
}
