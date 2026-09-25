using System.Text.RegularExpressions;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// УНП (taxpayer number of Belarus): 9 characters, digits or latin capitals. The check-digit rule
/// is not verified here: it is not in the spec and differs for legal entities and individuals.
/// </summary>
public static partial class Unp
{
    public static string Normalize(string value)
    {
        var unp = value.Trim().ToUpperInvariant();
        return IsValid(unp)
            ? unp
            : throw new DomainException($"УНП «{value}» некорректен: нужно 9 цифр или латинских заглавных букв.");
    }

    public static bool IsValid(string value) => Pattern().IsMatch(value);

    [GeneratedRegex("^[0-9A-Z]{9}$")]
    private static partial Regex Pattern();
}
