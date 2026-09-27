using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Domain;

namespace LeaseCore.Catalog.Validation;

/// <summary>A characteristic of a published schema together with its definition.</summary>
public sealed record SchemaField(SchemaItem Item, CharacteristicDefinition Definition);

/// <summary>
/// CHR-4: checks asset values against a schema. A pure function: dictionary entries in force on the document
/// date are looked up by the caller and passed in. JSON shape per type: String, Date (<c>yyyy-MM-dd</c>) and
/// Dictionary are strings; Integer and Decimal are numbers; Boolean is true/false; MultiDictionary is an array
/// of codes; Money is <c>{"amount": number, "currency": "EUR"}</c>.
/// </summary>
public static class AssetValueValidator
{
    /// <summary>Dictionary whose entries are the valid currencies of Money values (REF-2).</summary>
    public const string CurrencyDictionary = "currencies";

    /// <param name="parents">CHR-6: parent entry code by entry code, per dictionary of a dependent field (марка → модель).</param>
    public static IReadOnlyList<AssetValueError> Validate(
        IReadOnlyList<SchemaField> fields,
        JsonObject values,
        IReadOnlyDictionary<string, IReadOnlySet<string>> activeCodes,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>>? parents = null)
    {
        var names = fields.ToDictionary(f => f.Definition.Code, f => f.Definition.Name, StringComparer.Ordinal);
        var errors = new List<AssetValueError>();
        var known = fields.Select(f => f.Definition.Code).ToHashSet(StringComparer.Ordinal);
        foreach (var unknown in values.Select(v => v.Key).Where(k => !known.Contains(k)))
        {
            errors.Add(new AssetValueError(unknown, "Такой характеристики нет в схеме вида."));
        }

        foreach (var field in fields)
        {
            var definition = field.Definition;
            values.TryGetPropertyValue(definition.Code, out var value);
            if (value is null)
            {
                if (field.Item.Required)
                {
                    errors.Add(new AssetValueError(definition.Code, $"«{definition.Name}»: обязательное значение."));
                }

                continue;
            }

            if ((Check(definition, value, activeCodes) ?? CheckParent(field, value, values, parents, names)) is { } message)
            {
                errors.Add(new AssetValueError(definition.Code, $"«{definition.Name}»: {message}"));
            }
        }

        return errors;
    }

    private static string? Check(CharacteristicDefinition definition, JsonNode value, IReadOnlyDictionary<string, IReadOnlySet<string>> activeCodes)
    {
        var rules = definition.Rules;
        switch (definition.Type)
        {
            case CharacteristicType.String:
                if (!TryString(value, out var text))
                {
                    return "ожидается строка.";
                }

                if (text.Length < (rules.MinLength ?? 0) || text.Length > (rules.MaxLength ?? int.MaxValue))
                {
                    return $"длина от {rules.MinLength ?? 0} до {rules.MaxLength?.ToString(CultureInfo.InvariantCulture) ?? "∞"} символов.";
                }

                return rules.Pattern is { } pattern && !Regex.IsMatch(text, $"^(?:{pattern})$", RegexOptions.None, TimeSpan.FromMilliseconds(100))
                    ? "значение не соответствует маске."
                    : null;

            case CharacteristicType.Integer:
                return !TryNumber(value, out var integer) || integer != decimal.Truncate(integer)
                    ? "ожидается целое число."
                    : CheckRange(integer, rules);

            case CharacteristicType.Decimal:
                return !TryNumber(value, out var number) ? "ожидается число." : CheckRange(number, rules) ?? CheckScale(number, rules);

            case CharacteristicType.Boolean:
                return value.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? null : "ожидается «да» или «нет».";

            case CharacteristicType.Date:
                return TryString(value, out var date) && DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                    ? null
                    : "ожидается дата в формате ГГГГ-ММ-ДД.";

            case CharacteristicType.Dictionary:
                return TryString(value, out var code) ? CheckEntries(definition.DictionaryCode!, [code], activeCodes) : "ожидается код записи справочника.";

            case CharacteristicType.MultiDictionary:
                if (value is not JsonArray array || array.Any(e => e is null || e.GetValueKind() != JsonValueKind.String))
                {
                    return "ожидается список кодов записей справочника.";
                }

                var codes = array.Select(e => e!.GetValue<string>()).ToList();
                return codes.Count != codes.Distinct(StringComparer.Ordinal).Count()
                    ? "значения повторяются."
                    : CheckEntries(definition.DictionaryCode!, codes, activeCodes);

            case CharacteristicType.Money:
                if (value is not JsonObject money
                    || !money.TryGetPropertyValue("amount", out var amountNode) || amountNode is null || !TryNumber(amountNode, out var amount)
                    || !money.TryGetPropertyValue("currency", out var currencyNode) || currencyNode is null || !TryString(currencyNode, out var currency)
                    || money.Count != 2)
                {
                    return "ожидается сумма и валюта: {\"amount\": 100.00, \"currency\": \"EUR\"}.";
                }

                return CheckRange(amount, rules) ?? CheckScale(amount, rules) ?? CheckEntries(CurrencyDictionary, [currency], activeCodes);

            default:
                return "неизвестный тип характеристики.";
        }
    }

    private static string? CheckParent(
        SchemaField field,
        JsonNode value,
        JsonObject values,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>>? parents,
        IReadOnlyDictionary<string, string> names)
    {
        if (field.Item.DependsOn is not { } master || !TryString(value, out var code))
        {
            return null;
        }

        var masterName = names.GetValueOrDefault(master, master);
        if (!values.TryGetPropertyValue(master, out var masterNode) || masterNode is null || !TryString(masterNode, out var masterCode))
        {
            return $"сначала выберите «{masterName}».";
        }

        return parents?.GetValueOrDefault(field.Definition.DictionaryCode!)?.GetValueOrDefault(code) == masterCode
            ? null
            : $"значение не относится к выбранному «{masterName}».";
    }

    private static string? CheckRange(decimal number, CharacteristicRules rules) =>
        number < (rules.Min ?? decimal.MinValue) || number > (rules.Max ?? decimal.MaxValue)
            ? $"значение от {rules.Min?.ToString(CultureInfo.InvariantCulture) ?? "−∞"} до {rules.Max?.ToString(CultureInfo.InvariantCulture) ?? "∞"}."
            : null;

    private static string? CheckScale(decimal number, CharacteristicRules rules) =>
        rules.Scale is { } scale && decimal.Round(number, scale) != number ? $"не больше {scale} знаков после запятой." : null;

    private static string? CheckEntries(string dictionaryCode, IReadOnlyList<string> codes, IReadOnlyDictionary<string, IReadOnlySet<string>> activeCodes)
    {
        if (!activeCodes.TryGetValue(dictionaryCode, out var active))
        {
            return $"справочник «{dictionaryCode}» не найден.";
        }

        var missing = codes.FirstOrDefault(c => !active.Contains(c));
        return missing is null ? null : $"записи «{missing}» нет в справочнике или она не действует на дату.";
    }

    private static bool TryString(JsonNode node, out string text)
    {
        text = node.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : string.Empty;
        return node.GetValueKind() == JsonValueKind.String;
    }

    private static bool TryNumber(JsonNode node, out decimal number)
    {
        // Parse the JSON text: nodes built in code hold int/double, which TryGetValue<decimal> does not convert.
        number = 0;
        return node.GetValueKind() == JsonValueKind.Number
            && decimal.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
    }
}
