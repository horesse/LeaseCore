using System.Text.RegularExpressions;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Reference.Domain;

/// <summary>
/// A reference dictionary (REF-1): created from the UI without a release. System dictionaries (REF-2)
/// are seeded and cannot be renamed, archived or dropped, but their entries are maintained the same way.
/// A user dictionary can be renamed (the code stays: characteristics and formulas refer to it by code),
/// archived, and deleted while nothing refers to it (вне ТЗ).
/// </summary>
public sealed partial class ReferenceDictionary
{
    private ReferenceDictionary()
    {
    }

    public long Id { get; private set; }

    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public string? Description { get; private set; }

    public bool IsSystem { get; private set; }

    /// <summary>Entries may have a parent entry of the same dictionary (brand → model).</summary>
    public bool IsHierarchical { get; private set; }

    /// <summary>Not offered for new characteristics; entries keep working for documents that hold them.</summary>
    public bool IsArchived { get; private set; }

    /// <summary>Design R4: the fields of the entries beyond code, name and period.</summary>
    public IReadOnlyList<DictionaryField> Fields { get; private set; } = [];

    /// <summary>Replaces the fields: one that is kept by its key keeps its values, a removed one stops being shown.</summary>
    public void SetFields(IReadOnlyList<DictionaryFieldInput> fields) => Fields = DictionaryFields.Build(Fields, fields, Code);

    public static ReferenceDictionary Create(string code, string name, bool isHierarchical, bool isSystem = false) => new()
    {
        Code = ValidateCode(code),
        Name = string.IsNullOrWhiteSpace(name) ? throw new DomainException("Название справочника обязательно.") : name.Trim(),
        IsHierarchical = isHierarchical,
        IsSystem = isSystem,
    };

    public void Rename(string name, string? description)
    {
        EnsureUserDictionary("переименовать");
        Name = string.IsNullOrWhiteSpace(name) ? throw new DomainException("Название справочника обязательно.") : name.Trim();
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
    }

    public void Archive()
    {
        EnsureUserDictionary("перенести в архив");
        IsArchived = true;
    }

    public void Restore() => IsArchived = false;

    /// <param name="usedBy">What still refers to the dictionary by code; empty when nothing does.</param>
    public void EnsureCanBeDeleted(IReadOnlyCollection<string> usedBy)
    {
        EnsureUserDictionary("удалить");
        if (usedBy.Count > 0)
        {
            throw new ConflictException(
                $"Справочник «{Name}» используется ({string.Join("; ", usedBy)}): удалить нельзя, только перенести в архив.");
        }
    }

    private void EnsureUserDictionary(string action)
    {
        if (IsSystem)
        {
            throw new ConflictException($"Справочник «{Name}» системный: его нельзя {action}.");
        }
    }

    public static string ValidateCode(string code) => CodePattern().IsMatch(code)
        ? code
        : throw new DomainException("Код: латинские строчные буквы, цифры, «_» и «-», начинается с буквы, до 64 символов.");

    [GeneratedRegex("^[a-z][a-z0-9_-]{0,63}$")]
    private static partial Regex CodePattern();
}
