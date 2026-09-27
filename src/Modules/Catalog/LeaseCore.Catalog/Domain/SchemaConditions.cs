using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Formulas;

namespace LeaseCore.Catalog.Domain;

/// <summary>What <see cref="SchemaConditions.Resolve"/> made of the values an object was filled with.</summary>
/// <param name="Values">The values with computed characteristics set (CHR-8) and hidden ones removed (CHR-6).</param>
/// <param name="Hidden">Codes of the characteristics a <see cref="SchemaItem.VisibleWhen"/> hides.</param>
/// <param name="Required">Codes required now: always required ones and those whose <see cref="SchemaItem.RequiredWhen"/> holds.</param>
/// <param name="Computed">Codes of the computed characteristics.</param>
public sealed record AssetResolution(JsonObject Values, IReadOnlySet<string> Hidden, IReadOnlySet<string> Required, IReadOnlySet<string> Computed);

/// <summary>
/// CHR-6 conditional visibility and requiredness, CHR-8 computed characteristics: formulas of section 4.12 over the
/// object's own characteristics <c>[item.chr.&lt;code&gt;]</c> and the document date <c>[app.date]</c>. Pure: no I/O.
/// </summary>
public static class SchemaConditions
{
    public const string DateVariable = "app.date";

    /// <summary>Formula type of a characteristic type; <c>null</c> for a multi-value dictionary.</summary>
    public static FormulaType? TypeOf(CharacteristicType type) => type switch
    {
        CharacteristicType.String or CharacteristicType.Dictionary => FormulaType.String,
        CharacteristicType.Integer or CharacteristicType.Decimal or CharacteristicType.Money => FormulaType.Decimal,
        CharacteristicType.Boolean => FormulaType.Boolean,
        CharacteristicType.Date => FormulaType.Date,
        _ => null,
    };

    /// <summary>FRM-4 for the schema's formulas: problems keyed by <c>items.&lt;code&gt;.&lt;field&gt;</c>; empty when it can be published.</summary>
    public static Dictionary<string, string[]> Check(IReadOnlyList<(SchemaItem Item, CharacteristicDefinition Definition)> items)
    {
        var problems = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var catalog = Catalog(items.Select(i => i.Definition));
        var byCode = items.ToDictionary(i => i.Definition.Code, StringComparer.Ordinal);
        foreach (var (item, definition) in items)
        {
            var key = $"items.{definition.Code}";
            foreach (var (field, expression) in new[] { ("visibleWhen", item.VisibleWhen), ("requiredWhen", item.RequiredWhen) })
            {
                if (expression is not null && FormulaEngine.Check(expression, FormulaType.Boolean, catalog) is { IsValid: false } check)
                {
                    problems[$"{key}.{field}"] = [.. check.Errors];
                }
            }

            if (item.Formula is { } formula)
            {
                if (TypeOf(definition.Type) is not { } type || definition.Type == CharacteristicType.Money)
                {
                    problems[$"{key}.formula"] = [$"«{definition.Name}»: вычислять можно строки, числа, даты и «да/нет»."];
                }
                else if (FormulaEngine.Check(formula, type, catalog) is { IsValid: false } check)
                {
                    problems[$"{key}.formula"] = [.. check.Errors];
                }
                else if (Reads(formula, definition.Code))
                {
                    problems[$"{key}.formula"] = [$"«{definition.Name}» не может вычисляться из самой себя."];
                }
            }

            if (item.DependsOn is { } parent)
            {
                if (definition.Type != CharacteristicType.Dictionary)
                {
                    problems[$"{key}.dependsOn"] = ["Зависимым может быть только значение справочника."];
                }
                else if (!byCode.TryGetValue(parent, out var master) || master.Definition.Type != CharacteristicType.Dictionary || parent == definition.Code)
                {
                    problems[$"{key}.dependsOn"] = [$"Характеристики-справочника «{parent}» нет в схеме."];
                }
            }
        }

        return problems;
    }

    /// <summary>
    /// Computes the formulas in schema order (a formula may read a characteristic computed before it), then hides and
    /// requires fields by their conditions. A condition that cannot be evaluated for lack of data counts as false.
    /// </summary>
    public static AssetResolution Resolve(IReadOnlyList<(SchemaItem Item, CharacteristicDefinition Definition)> items, JsonObject values, DateOnly date)
    {
        var resolved = (JsonObject)values.DeepClone();
        var computed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (item, definition) in items.OrderBy(i => i.Item.Order))
        {
            if (item.Formula is null || TypeOf(definition.Type) is not { } type)
            {
                continue;
            }

            computed.Add(definition.Code);
            var result = FormulaEngine.Evaluate(item.Formula, Variables(items, resolved, date), type);
            resolved[definition.Code] = result.Succeeded ? ToJson(definition.Type, result.Value) : null;
            if (resolved[definition.Code] is null)
            {
                resolved.Remove(definition.Code);
            }
        }

        var variables = Variables(items, resolved, date);
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var required = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (item, definition) in items)
        {
            if (item.VisibleWhen is { } visible && !Holds(visible, variables))
            {
                hidden.Add(definition.Code);
                resolved.Remove(definition.Code);
                continue;
            }

            if (item.Required || (item.RequiredWhen is { } condition && Holds(condition, variables)))
            {
                required.Add(definition.Code);
            }
        }

        return new AssetResolution(resolved, hidden, required, computed);
    }

    private static VariableCatalog Catalog(IEnumerable<CharacteristicDefinition> definitions) => new(
        definitions
            .Where(d => TypeOf(d.Type) is not null)
            .Select(d => new FormulaVariable($"item.chr.{d.Code}", TypeOf(d.Type)!.Value, d.Name))
            .Append(new FormulaVariable(DateVariable, FormulaType.Date, "Дата документа")));

    private static bool Reads(string formula, string code) => formula.Contains($"[item.chr.{code}]", StringComparison.Ordinal);

    private static bool Holds(string condition, IReadOnlyDictionary<string, object?> variables) =>
        FormulaEngine.Evaluate(condition, variables, FormulaType.Boolean) is { Succeeded: true, Value: true };

    private static Dictionary<string, object?> Variables(
        IReadOnlyList<(SchemaItem Item, CharacteristicDefinition Definition)> items, JsonObject values, DateOnly date)
    {
        var variables = new Dictionary<string, object?>(StringComparer.Ordinal) { [DateVariable] = date };
        foreach (var (_, definition) in items)
        {
            if (TypeOf(definition.Type) is not null)
            {
                variables[$"item.chr.{definition.Code}"] = values.TryGetPropertyValue(definition.Code, out var node) ? FromJson(definition.Type, node) : null;
            }
        }

        return variables;
    }

    private static object? FromJson(CharacteristicType type, JsonNode? node)
    {
        if (type == CharacteristicType.Money)
        {
            node = node is JsonObject money && money.TryGetPropertyValue("amount", out var amount) ? amount : null;
            type = CharacteristicType.Decimal;
        }

        if (node is not JsonValue value)
        {
            return null;
        }

        return type switch
        {
            CharacteristicType.Integer or CharacteristicType.Decimal when value.GetValueKind() == JsonValueKind.Number
                => decimal.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture),
            CharacteristicType.Boolean when value.TryGetValue<bool>(out var flag) => flag,
            CharacteristicType.Date when value.TryGetValue<string>(out var text)
                && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) => day,
            CharacteristicType.String or CharacteristicType.Dictionary when value.TryGetValue<string>(out var text) => text,
            _ => null,
        };
    }

    private static JsonNode? ToJson(CharacteristicType type, object? value) => value switch
    {
        // An integer characteristic keeps whole numbers only; the validator reports a fraction.
        decimal number when type == CharacteristicType.Integer && number == decimal.Truncate(number) => JsonValue.Create(decimal.ToInt64(number)),
        decimal number => JsonValue.Create(number),
        bool flag => JsonValue.Create(flag),
        DateOnly date => JsonValue.Create(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        string text => JsonValue.Create(text),
        _ => null,
    };
}
