using System.Text.RegularExpressions;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Catalog.Domain;

/// <summary>
/// A characteristic that asset types are built from (CHR-1). Once a published schema uses it, its type and
/// dictionary are frozen and it cannot be deleted, only archived so that new schema versions do not take it (CHR-5).
/// </summary>
public sealed partial class CharacteristicDefinition
{
    private CharacteristicDefinition()
    {
    }

    public long Id { get; private set; }

    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public CharacteristicType Type { get; private set; }

    /// <summary>Dictionary code in the reference data for <see cref="CharacteristicType.Dictionary"/> and <see cref="CharacteristicType.MultiDictionary"/>.</summary>
    public string? DictionaryCode { get; private set; }

    public string? Unit { get; private set; }

    public string? Hint { get; private set; }

    /// <summary>ORG-9: the value is masked for users without <c>pii.read</c>.</summary>
    public bool IsSensitive { get; private set; }

    public CharacteristicRules Rules { get; private set; } = CharacteristicRules.None;

    /// <summary>Set when a published schema version first includes the characteristic.</summary>
    public bool IsInUse { get; private set; }

    /// <summary>Archived characteristics stay in published schemas but cannot be added to new versions.</summary>
    public bool IsArchived { get; private set; }

    public static CharacteristicDefinition Create(
        string code, string name, CharacteristicType type, string? dictionaryCode, CharacteristicRules rules, string? unit, string? hint, bool isSensitive)
    {
        var definition = new CharacteristicDefinition { Code = ValidateCode(code) };
        definition.Update(name, type, dictionaryCode, rules, unit, hint, isSensitive);
        return definition;
    }

    public void Update(
        string name, CharacteristicType type, string? dictionaryCode, CharacteristicRules rules, string? unit, string? hint, bool isSensitive)
    {
        dictionaryCode = string.IsNullOrWhiteSpace(dictionaryCode) ? null : dictionaryCode.Trim();
        if (IsInUse && (type != Type || dictionaryCode != DictionaryCode))
        {
            throw new ConflictException(
                $"Характеристика «{Name}» уже используется в опубликованных видах имущества: тип и справочник менять нельзя. " +
                "Выведите её из новых версий схемы и создайте новую.");
        }

        Name = string.IsNullOrWhiteSpace(name) ? throw new DomainException("Название характеристики обязательно.") : name.Trim();
        Type = Enum.IsDefined(type) ? type : throw new DomainException("Неизвестный тип характеристики.");
        DictionaryCode = dictionaryCode;
        Rules = ValidateRules(type, dictionaryCode, rules ?? CharacteristicRules.None);
        Unit = string.IsNullOrWhiteSpace(unit) ? null : unit.Trim();
        Hint = string.IsNullOrWhiteSpace(hint) ? null : hint.Trim();
        IsSensitive = isSensitive;
    }

    public void EnsureCanBeDeleted()
    {
        if (IsInUse)
        {
            throw new ConflictException($"Характеристика «{Name}» уже используется: удалить нельзя, только вывести из новых версий схемы.");
        }
    }

    internal void MarkInUse() => IsInUse = true;

    public void Archive() => IsArchived = true;

    public void Restore() => IsArchived = false;

    public static string ValidateCode(string code) => CodePattern().IsMatch(code ?? string.Empty)
        ? code!
        : throw new DomainException("Код характеристики: латинские строчные буквы, цифры и «_», начинается с буквы, до 64 символов.");

    private static CharacteristicRules ValidateRules(CharacteristicType type, string? dictionaryCode, CharacteristicRules rules)
    {
        var isDictionary = type is CharacteristicType.Dictionary or CharacteristicType.MultiDictionary;
        if (isDictionary != dictionaryCode is not null)
        {
            throw new DomainException(isDictionary
                ? "Для характеристики-справочника укажите справочник НСИ."
                : "Справочник указывается только для характеристик типа «Справочник» и «Несколько значений справочника».");
        }

        var isNumber = type is CharacteristicType.Integer or CharacteristicType.Decimal or CharacteristicType.Money;
        Require(type == CharacteristicType.String || (rules.MinLength is null && rules.MaxLength is null && rules.Pattern is null),
            "Длина и маска задаются только для строк.");
        Require(isNumber || (rules.Min is null && rules.Max is null), "Минимум и максимум задаются только для чисел и денег.");
        Require(type is CharacteristicType.Decimal or CharacteristicType.Money || rules.Scale is null,
            "Точность задаётся только для дробных чисел и денег.");
        Require(rules.MinLength is null or >= 0 && rules.MaxLength is null or > 0, "Длина должна быть положительной.");
        Require(rules.MinLength is null || rules.MaxLength is null || rules.MinLength <= rules.MaxLength, "Минимальная длина больше максимальной.");
        Require(rules.Min is null || rules.Max is null || rules.Min <= rules.Max, "Минимум больше максимума.");
        Require(rules.Scale is null or >= 0 and <= 10, "Точность: от 0 до 10 знаков после запятой.");
        Require(!rules.Unique || type is CharacteristicType.String or CharacteristicType.Integer,
            "Уникальность среди договоров задаётся только для строк и целых чисел.");

        if (rules.Pattern is { } pattern)
        {
            try
            {
                _ = new Regex(pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
            }
            catch (ArgumentException)
            {
                throw new DomainException($"Маска «{pattern}» не является корректным регулярным выражением.");
            }
        }

        return rules;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new DomainException(message);
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{0,63}$")]
    private static partial Regex CodePattern();
}
