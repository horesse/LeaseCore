using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Formulas;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;

namespace LeaseCore.Products.Formulas;

/// <summary>
/// FRM-2: the variable catalog of a product version, built from the application form and the characteristics:
/// <c>[app.*]</c> (terms and additional fields <c>[app.chr.&lt;code&gt;]</c>), <c>[item.*]</c> with
/// <c>[item.chr.&lt;code&gt;]</c> from the published schemas of the allowed asset types, <c>[client.type]</c> and
/// <c>[product.*]</c>. Also turns application terms into variable values for evaluation.
/// </summary>
public static class ProductVariables
{
    public static VariableCatalog Build(
        IReadOnlyList<AssetSchemaInfo> schemas, IReadOnlyList<CharacteristicInfo> extraFields, IReadOnlyList<LookupTable>? tables = null)
    {
        List<FormulaVariable> variables =
        [
            new("app.date", FormulaType.Date, "Дата заявления"),
            new("app.term", FormulaType.Decimal, "Срок, мес."),
            new("app.advance", FormulaType.Decimal, "Аванс, %"),
            new("app.cost", FormulaType.Decimal, "Стоимость предметов лизинга"),
            new("app.amount", FormulaType.Decimal, "Сумма финансирования"),
            new("app.currency", FormulaType.String, "Валюта"),
            new("app.scheduleType", FormulaType.String, "Тип графика: Annuity, Differentiated, Seasonal"),
            new("item.assetType", FormulaType.String, "Код вида имущества"),
            new("item.cost", FormulaType.Decimal, "Стоимость предмета"),
            new("client.type", FormulaType.String, "Тип клиента: Individual, Entrepreneur, Organization"),
            new("product.code", FormulaType.String, "Код продукта"),
            new("product.baseRate", FormulaType.Decimal, "Ставка продукта, % годовых"),
            new("product.baseAdvance", FormulaType.Decimal, "Аванс продукта, %"),
            new("product.baseCommission", FormulaType.Decimal, "Комиссия продукта, %"),
            new("product.penaltyRate", FormulaType.Decimal, "Пеня, % в день"),
        ];

        foreach (var field in schemas.SelectMany(s => s.Fields))
        {
            if (TypeOf(field.Characteristic.Type) is { } type)
            {
                variables.Add(new FormulaVariable($"item.chr.{field.Characteristic.Code}", type, Describe(field.Characteristic)));
            }
        }

        foreach (var characteristic in extraFields)
        {
            if (TypeOf(characteristic.Type) is { } type)
            {
                variables.Add(new FormulaVariable($"app.chr.{characteristic.Code}", type, Describe(characteristic)));
            }
        }

        return new VariableCatalog(variables, tables);
    }

    /// <summary>Values of the <c>app.*</c>, <c>client.*</c> and <c>product.*</c> variables.</summary>
    public static Dictionary<string, object?> Application(
        string productCode, ProductTerms product, ApplicationTerms terms, IReadOnlyDictionary<string, CharacteristicKind> extraTypes)
    {
        var cost = terms.Items.Sum(i => i.Cost);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["app.date"] = terms.Date,
            ["app.term"] = (decimal)terms.TermMonths,
            ["app.advance"] = terms.AdvancePercent,
            ["app.cost"] = cost,
            ["app.amount"] = FinancedAmount(cost, terms.AdvancePercent),
            ["app.currency"] = terms.Currency,
            ["app.scheduleType"] = terms.ScheduleType.ToString(),
            ["client.type"] = terms.ClientType.ToString(),
            ["product.code"] = productCode,
            ["product.baseRate"] = product.Rate.Value,
            ["product.baseAdvance"] = product.Advance.Value,
            ["product.baseCommission"] = product.Commission.Value,
            ["product.penaltyRate"] = product.PenaltyRatePerDay,
        };

        AddCharacteristics(values, "app.chr.", terms.Extra, extraTypes);
        return values;
    }

    /// <summary>Application values plus the <c>item.*</c> variables of one item.</summary>
    public static Dictionary<string, object?> Item(
        Dictionary<string, object?> application, ApplicationItem item, AssetSchemaInfo? schema)
    {
        var values = new Dictionary<string, object?>(application, StringComparer.Ordinal)
        {
            ["item.assetType"] = schema?.Code,
            ["item.cost"] = item.Cost,
        };

        var types = schema?.Fields.ToDictionary(f => f.Characteristic.Code, f => f.Characteristic.Type, StringComparer.Ordinal)
            ?? new Dictionary<string, CharacteristicKind>(StringComparer.Ordinal);
        AddCharacteristics(values, "item.chr.", item.Characteristics, types);
        return values;
    }

    /// <summary>Cost less the advance. Not rounded: it only feeds checks and formulas, never a payment line.</summary>
    public static decimal FinancedAmount(decimal cost, decimal advancePercent) => cost - (cost * advancePercent / 100m);

    /// <summary>Formula type of a characteristic; <c>null</c> for a multi-value dictionary, which formulas cannot use.</summary>
    public static FormulaType? TypeOf(CharacteristicKind kind) => kind switch
    {
        CharacteristicKind.String or CharacteristicKind.Dictionary => FormulaType.String,
        CharacteristicKind.Integer or CharacteristicKind.Decimal or CharacteristicKind.Money => FormulaType.Decimal,
        CharacteristicKind.Boolean => FormulaType.Boolean,
        CharacteristicKind.Date => FormulaType.Date,
        _ => null,
    };

    private static void AddCharacteristics(
        Dictionary<string, object?> values, string prefix, JsonObject? source, IReadOnlyDictionary<string, CharacteristicKind> types)
    {
        foreach (var (code, kind) in types)
        {
            if (TypeOf(kind) is not null)
            {
                values[prefix + code] = source is not null && source.TryGetPropertyValue(code, out var node) ? Convert(kind, node) : null;
            }
        }
    }

    /// <summary>JSON value of a characteristic (shapes as in CHR-4) to a formula value; <c>null</c> if it does not fit.</summary>
    private static object? Convert(CharacteristicKind kind, JsonNode? node)
    {
        if (node is null)
        {
            return null;
        }

        if (kind == CharacteristicKind.Money)
        {
            node = node is JsonObject money && money.TryGetPropertyValue("amount", out var amount) ? amount : null;
            kind = CharacteristicKind.Decimal;
        }

        if (node is not JsonValue value)
        {
            return null;
        }

        return kind switch
        {
            CharacteristicKind.Integer or CharacteristicKind.Decimal when value.GetValueKind() == JsonValueKind.Number
                => decimal.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture),
            CharacteristicKind.Boolean when value.TryGetValue<bool>(out var flag) => flag,
            CharacteristicKind.Date when value.TryGetValue<string>(out var text)
                && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) => date,
            CharacteristicKind.String or CharacteristicKind.Dictionary when value.TryGetValue<string>(out var text) => text,
            _ => null,
        };
    }

    /// <summary>FRM-9: the inputs of an evaluation as invariant text.</summary>
    public static IReadOnlyList<FormulaTrace> Trace(IReadOnlyList<FormulaInput> inputs) =>
        inputs.Select(i => new FormulaTrace(i.Name, i.Value switch
        {
            null => null,
            decimal number => number.ToString("0.############################", CultureInfo.InvariantCulture),
            bool flag => flag ? "true" : "false",
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            var other => System.Convert.ToString(other, CultureInfo.InvariantCulture),
        })).ToList();

    private static string Describe(CharacteristicInfo characteristic) =>
        characteristic.Unit is { } unit ? $"{characteristic.Name}, {unit}" : characteristic.Name;
}
