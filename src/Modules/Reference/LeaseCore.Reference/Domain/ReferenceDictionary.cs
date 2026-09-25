using System.Text.RegularExpressions;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Reference.Domain;

/// <summary>
/// A reference dictionary (REF-1): created from the UI without a release. System dictionaries (REF-2)
/// are seeded and cannot be renamed or dropped, but their entries are maintained the same way.
/// </summary>
public sealed partial class ReferenceDictionary
{
    private ReferenceDictionary()
    {
    }

    public long Id { get; private set; }

    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public bool IsSystem { get; private set; }

    /// <summary>Entries may have a parent entry of the same dictionary (brand → model).</summary>
    public bool IsHierarchical { get; private set; }

    public static ReferenceDictionary Create(string code, string name, bool isHierarchical, bool isSystem = false) => new()
    {
        Code = ValidateCode(code),
        Name = string.IsNullOrWhiteSpace(name) ? throw new DomainException("Название справочника обязательно.") : name.Trim(),
        IsHierarchical = isHierarchical,
        IsSystem = isSystem,
    };

    public static string ValidateCode(string code) => CodePattern().IsMatch(code)
        ? code
        : throw new DomainException("Код: латинские строчные буквы, цифры, «_» и «-», начинается с буквы, до 64 символов.");

    [GeneratedRegex("^[a-z][a-z0-9_-]{0,63}$")]
    private static partial Regex CodePattern();
}
