using System.Globalization;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Reference.Domain;

public enum DictionaryFieldType
{
    Text = 1,
    Number = 2,
    Date = 3,

    /// <summary>A code of an entry of another dictionary (<see cref="DictionaryField.DictionaryCode"/>).</summary>
    Dictionary = 4,
}

/// <summary>
/// Design R4: a field of the entries of a dictionary beyond code, name and period (the country of a brand). The key is
/// given once and stays, so a renamed field keeps its values; the values are text in <see cref="DictionaryEntry.Attributes"/>:
/// a number with a dot, a date as yyyy-MM-dd, an entry code.
/// </summary>
public sealed record DictionaryField(string Key, string Name, DictionaryFieldType Type, string? DictionaryCode, bool Required);

/// <summary>A field as the form sends it: without a key when it is new.</summary>
public sealed record DictionaryFieldInput(string? Key, string Name, DictionaryFieldType Type, string? DictionaryCode, bool Required);

internal static class DictionaryFields
{
    public const int Max = 20;

    public static IReadOnlyList<DictionaryField> Build(IReadOnlyList<DictionaryField> current, IReadOnlyList<DictionaryFieldInput> input, string selfCode)
    {
        var errors = new Dictionary<string, string[]>();
        if (input.Count > Max)
        {
            errors["fields"] = [$"Дополнительных полей не больше {Max}."];
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Код", "Название", "Действует с", "Состояние" };
        var next = current.Select(f => int.TryParse(f.Key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
        var fields = new List<DictionaryField>();
        for (var i = 0; i < input.Count; i++)
        {
            var f = input[i];
            var name = f.Name?.Trim() ?? "";
            if (name.Length is 0 or > 100)
            {
                errors[$"fields[{i}].name"] = ["Укажите название поля, до 100 символов."];
                continue;
            }

            if (!names.Add(name))
            {
                errors[$"fields[{i}].name"] = [$"Поле «{name}» уже есть."];
                continue;
            }

            if (!Enum.IsDefined(f.Type))
            {
                errors[$"fields[{i}].type"] = ["Неизвестный тип поля."];
                continue;
            }

            var dictionary = f.Type == DictionaryFieldType.Dictionary ? f.DictionaryCode?.Trim() : null;
            if (f.Type == DictionaryFieldType.Dictionary && (string.IsNullOrEmpty(dictionary) || dictionary == selfCode))
            {
                errors[$"fields[{i}].dictionaryCode"] = ["Выберите другой справочник, из которого берётся значение."];
                continue;
            }

            var key = f.Key is { } k && current.Any(c => c.Key == k) ? k : $"f{next++}";
            fields.Add(new DictionaryField(key, name, f.Type, dictionary, f.Required));
        }

        return errors.Count > 0 ? throw new DomainValidationException("Поля справочника не сохранены.", errors) : fields;
    }

    /// <summary>
    /// The values of an entry checked against the fields: required ones are filled, numbers and dates parse, an entry
    /// code exists in its dictionary. Values of fields the dictionary does not have are dropped.
    /// </summary>
    public static Dictionary<string, string> Check(
        IReadOnlyList<DictionaryField> fields, IReadOnlyDictionary<string, string?>? values, Func<string, IReadOnlySet<string>> codesOf)
    {
        var errors = new Dictionary<string, string[]>();
        var result = new Dictionary<string, string>();
        foreach (var field in fields)
        {
            var value = values is not null && values.TryGetValue(field.Key, out var v) ? v?.Trim() : null;
            if (string.IsNullOrEmpty(value))
            {
                if (field.Required)
                {
                    errors[$"attributes.{field.Key}"] = [$"Заполните поле «{field.Name}»."];
                }

                continue;
            }

            if (field.Type == DictionaryFieldType.Number && decimal.TryParse(Digits(value), NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
            {
                value = number.ToString(CultureInfo.InvariantCulture);
            }

            var problem = field.Type switch
            {
                DictionaryFieldType.Text => value.Length > 1000 ? "до 1000 символов." : null,
                DictionaryFieldType.Number => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _) ? null : "ожидается число.",
                DictionaryFieldType.Date => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? null : "ожидается дата.",
                DictionaryFieldType.Dictionary => codesOf(field.DictionaryCode!).Contains(value) ? null : "такой записи в справочнике нет.",
                _ => null,
            };
            if (problem is not null)
            {
                errors[$"attributes.{field.Key}"] = [$"«{field.Name}»: {problem}"];
                continue;
            }

            result[field.Key] = value;
        }

        return errors.Count > 0 ? throw new DomainValidationException("Запись не сохранена.", errors) : result;
    }

    private static string Digits(string value) =>
        string.Concat(value.Where(c => !char.IsWhiteSpace(c))).Replace(',', '.');
}
